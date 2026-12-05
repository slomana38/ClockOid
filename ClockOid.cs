using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Media;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace ClockOid
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClockOid");
            var application = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            application.Run(new ClockController(Path.Combine(folder, "settings.txt")).Window);
        }
    }

    internal sealed class ClockController
    {
        private enum Mode { Clock, Stopwatch, Alarm }

        private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");
        private static readonly CultureInfo Digits = CultureInfo.InvariantCulture;
        private readonly string settingsPath;
        private readonly Stopwatch stopwatch = new Stopwatch();
        private readonly DispatcherTimer timer = new DispatcherTimer();
        private readonly TranslateTransform switchShift = new TranslateTransform();
        private readonly SegmentDisplay display;
        private readonly Grid screenContent;
        private readonly Border alarmHighlight;
        private readonly TextBlock title;
        private readonly TextBlock state;
        private readonly TextBlock note;
        private readonly TextBox alarmInput;
        private readonly ToggleButton[] tabs;
        private readonly Grid[] actions;
        private readonly Button stopwatchStart;
        private readonly Button stopwatchReset;
        private readonly Button alarmSet;
        private readonly Button format;
        private readonly Button compactSize;
        private readonly ToggleButton theme;
        private readonly ToggleButton chime;
        private readonly ToggleButton pin;
        private Mode mode;
        private bool twelveHour;
        private bool compactWindow;
        private bool alarmOn;
        private bool ringing;
        private bool invalidAlarm;
        private TimeSpan alarmTime = TimeSpan.FromHours(7);
        private DateTime lastAlarmDate = DateTime.MinValue;
        private DateTime lastChimeHour;
        private DateTime nextRing;

        public Window Window { get; private set; }

        public ClockController(string settingsPath)
        {
            this.settingsPath = settingsPath;
            using (Stream markup = Assembly.GetExecutingAssembly().GetManifestResourceStream("ClockWindow.xaml"))
                Window = (Window)XamlReader.Load(markup);

            title = Find<TextBlock>("ScreenTitle");
            state = Find<TextBlock>("ScreenState");
            note = Find<TextBlock>("ScreenNote");
            screenContent = Find<Grid>("ScreenContent");
            alarmHighlight = Find<Border>("AlarmHighlight");
            display = new SegmentDisplay((Brush)Window.FindResource("Phosphor"), (Brush)Window.FindResource("Forest"));
            Find<Border>("Readout").Child = display;
            tabs = new[] { Find<ToggleButton>("ClockTab"), Find<ToggleButton>("StopwatchTab"), Find<ToggleButton>("AlarmTab") };
            actions = new[] { Find<Grid>("ClockActions"), Find<Grid>("StopwatchActions"), Find<Grid>("AlarmActions") };
            stopwatchStart = Find<Button>("StopwatchStart");
            stopwatchReset = Find<Button>("StopwatchReset");
            alarmSet = Find<Button>("AlarmSet");
            alarmInput = Find<TextBox>("AlarmInput");
            format = Find<Button>("Format");
            compactSize = Find<Button>("CompactSize");
            theme = Find<ToggleButton>("Theme");
            chime = Find<ToggleButton>("Chime");
            pin = Find<ToggleButton>("Pin");

            LoadSettings();
            ApplyWindowSize();
            ApplyTheme(false);
            lastChimeHour = HourOf(DateTime.Now);
            alarmInput.Text = FormatAlarmTime();
            Window.Topmost = pin.IsChecked == true;

            tabs[0].Click += (sender, args) => SwitchTo(Mode.Clock);
            tabs[1].Click += (sender, args) => SwitchTo(Mode.Stopwatch);
            tabs[2].Click += (sender, args) => SwitchTo(Mode.Alarm);
            stopwatchStart.Click += (sender, args) => ToggleStopwatch();
            stopwatchReset.Click += (sender, args) => { stopwatch.Reset(); Refresh(DateTime.Now); };
            alarmSet.Click += (sender, args) => ApplyAlarm();
            alarmInput.TextChanged += (sender, args) => { invalidAlarm = false; Refresh(DateTime.Now); };
            alarmInput.KeyDown += (sender, args) =>
            {
                if (args.Key != Key.Enter) return;
                args.Handled = true;
                ApplyAlarm();
            };
            format.Click += (sender, args) => { twelveHour = !twelveHour; SaveSettings(); Refresh(DateTime.Now); };
            theme.Click += (sender, args) => { ApplyTheme(true); SaveSettings(); };
            theme.Loaded += (sender, args) => AttachSwitchThumb();
            chime.Click += (sender, args) => { SaveSettings(); Refresh(DateTime.Now); };
            pin.Click += (sender, args) => { Window.Topmost = pin.IsChecked == true; SaveSettings(); };
            compactSize.Click += (sender, args) =>
            {
                compactWindow = !compactWindow;
                ApplyWindowSize();
                SaveSettings();
            };
            Find<Button>("Minimize").Click += (sender, args) => Window.WindowState = WindowState.Minimized;
            Find<Button>("Close").Click += (sender, args) => Window.Close();
            Find<Grid>("TitleBar").MouseLeftButtonDown += (sender, args) =>
            {
                if (!args.Handled && args.ButtonState == MouseButtonState.Pressed) Window.DragMove();
            };

            timer.Tick += (sender, args) => Tick(DateTime.Now);
            Window.Closed += (sender, args) => timer.Stop();
            SwitchTo(Mode.Clock);
        }

        private T Find<T>(string name) where T : class
        {
            return (T)Window.FindName(name);
        }

        private void ApplyWindowSize()
        {
            Window.Width = compactWindow ? 350 : 412;
            Window.Height = compactWindow ? 275 : 324;
            string label = compactWindow ? "Pencereyi normal boyuta getir" : "Pencereyi küçült";
            compactSize.ToolTip = label;
            AutomationProperties.SetName(compactSize, label);
        }

        private void ApplyTheme(bool animate)
        {
            bool darkTheme = theme.IsChecked == true;
            animate = animate && SystemParameters.ClientAreaAnimation;
            var palettes = Window.Resources.MergedDictionaries;
            var palette = (ResourceDictionary)Window.Resources[darkTheme ? "DarkPalette" : "LightPalette"];
            if (palettes.Count == 0) palettes.Add(palette);
            else palettes[0] = animate ? BlendPalette(palettes[0], palette) : palette;

            double target = darkTheme ? 40 : 0;
            double current = switchShift.X;
            switchShift.X = target;
            switchShift.BeginAnimation(TranslateTransform.XProperty,
                animate ? EaseTo(current, target, 230) : null);
            theme.ToolTip = darkTheme ? "Aydınlık temaya geç" : "Karanlık temaya geç";
        }

        private void AttachSwitchThumb()
        {
            var thumb = (Border)theme.Template.FindName("Thumb", theme);
            thumb.RenderTransform = switchShift;
        }

        private static ResourceDictionary BlendPalette(ResourceDictionary current, ResourceDictionary target)
        {
            var blended = new ResourceDictionary();
            foreach (object key in target.Keys)
            {
                var from = (SolidColorBrush)current[key];
                var to = (SolidColorBrush)target[key];
                var brush = new SolidColorBrush(to.Color);
                brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(from.Color, to.Color, TimeSpan.FromMilliseconds(220))
                {
                    FillBehavior = FillBehavior.Stop,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                });
                blended.Add(key, brush);
            }
            return blended;
        }

        private void SwitchTo(Mode next)
        {
            bool animate = mode != next && SystemParameters.ClientAreaAnimation;
            mode = next;
            for (int index = 0; index < tabs.Length; index++)
            {
                bool active = index == (int)mode;
                tabs[index].IsChecked = active;
                actions[index].Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            }
            Refresh(DateTime.Now);
            if (animate)
            {
                Reveal(screenContent);
                Reveal(actions[(int)mode]);
            }
        }

        private static void Reveal(UIElement view)
        {
            var shift = new TranslateTransform();
            view.RenderTransform = shift;
            shift.BeginAnimation(TranslateTransform.YProperty, EaseTo(5, 0, 200));
            view.BeginAnimation(UIElement.OpacityProperty, EaseTo(0.55, 1, 170));
        }

        private static DoubleAnimation EaseTo(double from, double to, int milliseconds)
        {
            return new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(milliseconds))
            {
                FillBehavior = FillBehavior.Stop,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
        }

        private void UpdateAlarmHighlight()
        {
            alarmHighlight.Opacity = ringing ? 0.65 : 0;
            DoubleAnimation pulse = null;
            if (ringing && SystemParameters.ClientAreaAnimation)
            {
                pulse = new DoubleAnimation(0.25, 0.85, TimeSpan.FromMilliseconds(690))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                };
            }
            alarmHighlight.BeginAnimation(UIElement.OpacityProperty, pulse);
        }

        private void ToggleStopwatch()
        {
            if (stopwatch.IsRunning) stopwatch.Stop();
            else stopwatch.Start();
            Refresh(DateTime.Now);
        }

        private void ApplyAlarm()
        {
            if (ringing)
            {
                ringing = false;
                UpdateAlarmHighlight();
            }
            else if (alarmOn && alarmInput.Text == FormatAlarmTime())
            {
                alarmOn = false;
            }
            else
            {
                TimeSpan parsed;
                if (!TryReadAlarm(alarmInput.Text, out parsed))
                {
                    invalidAlarm = true;
                    alarmInput.Focus();
                    Refresh(DateTime.Now);
                    return;
                }

                DateTime now = DateTime.Now;
                alarmTime = parsed;
                alarmOn = true;
                lastAlarmDate = now.TimeOfDay >= alarmTime ? now.Date : DateTime.MinValue;
                alarmInput.Text = FormatAlarmTime();
            }
            SaveSettings();
            Refresh(DateTime.Now);
        }

        private void Tick(DateTime now)
        {
            if (alarmOn && lastAlarmDate != now.Date && now.Hour == alarmTime.Hours && now.Minute == alarmTime.Minutes)
            {
                lastAlarmDate = now.Date;
                ringing = true;
                nextRing = now;
                SaveSettings();
                Window.WindowState = WindowState.Normal;
                Window.Activate();
                SwitchTo(Mode.Alarm);
                UpdateAlarmHighlight();
                alarmSet.Focus();
            }

            DateTime hour = HourOf(now);
            if (lastChimeHour != hour)
            {
                lastChimeHour = hour;
                if (chime.IsChecked == true && !ringing && now.Minute == 0)
                    SystemSounds.Asterisk.Play();
            }
            if (ringing && now >= nextRing)
            {
                SystemSounds.Exclamation.Play();
                nextRing = now.AddSeconds(1.5);
            }

            Refresh(now);
        }

        private void Refresh(DateTime now)
        {
            TimeSpan elapsed = stopwatch.Elapsed;
            TimeSpan interval = mode == Mode.Stopwatch && stopwatch.IsRunning ? TimeSpan.FromMilliseconds(25) : TimeSpan.FromMilliseconds(180);
            if (timer.Interval != interval) timer.Interval = interval;
            if (!timer.IsEnabled) timer.Start();

            note.Foreground = (Brush)Window.FindResource("ScreenMuted");
            switch (mode)
            {
                case Mode.Clock:
                    string clock = now.ToString(twelveHour ? "hh:mm" : "HH:mm", Digits);
                    string seconds = now.ToString("ss", Digits);
                    string period = now.ToString("tt", Digits);
                    ShowReadout(clock, seconds, ":", twelveHour ? clock + ":" + seconds + " " + period : clock + ":" + seconds);
                    title.Text = "Yerel saat";
                    state.Text = twelveHour ? period + " / 12 saat" : "24 saat";
                    note.Text = now.ToString("d MMMM yyyy, dddd", Turkish);
                    format.Content = twelveHour ? "24 saate geç" : "12 saate geç";
                    chime.Content = chime.IsChecked == true ? "Saat başı sesi açık" : "Saat başı sesi kapalı";
                    break;
                case Mode.Stopwatch:
                    bool showHours = elapsed.TotalHours >= 1;
                    bool showDays = elapsed.TotalHours >= 100;
                    int hours = showDays ? elapsed.Hours : (int)elapsed.TotalHours;
                    string start = showHours ? string.Format(Digits, "{0:00}:{1:00}", hours, elapsed.Minutes) : elapsed.ToString(@"mm\:ss", Digits);
                    string end = showHours ? elapsed.ToString("ss", Digits) : elapsed.ToString("ff", Digits);
                    ShowReadout(start, end, showHours ? ":" : ".", start + (showHours ? ":" : ".") + end);
                    title.Text = "Geçen süre";
                    state.Text = showHours ? "Saat / dk / sn" : "Dk / sn / 1⁄100";
                    note.Text = stopwatch.IsRunning ? "Ölçüm sürüyor" : elapsed == TimeSpan.Zero ? "Ölçüme hazır" : "Ölçüm duraklatıldı";
                    if (showDays) note.Text = elapsed.Days.ToString(Turkish) + " gün + ekrandaki süre";
                    stopwatchStart.Content = stopwatch.IsRunning ? "Duraklat" : elapsed == TimeSpan.Zero ? "Başlat" : "Devam et";
                    stopwatchReset.IsEnabled = !stopwatch.IsRunning && elapsed != TimeSpan.Zero;
                    break;
                case Mode.Alarm:
                    string alarm = FormatAlarmTime();
                    ShowReadout(alarm, "", "", alarm);
                    title.Text = "Günlük alarm";
                    state.Text = ringing ? "Çalıyor" : alarmOn ? "Açık" : "Kapalı";
                    note.Text = invalidAlarm ? "Saati SS:DD biçiminde gir. Örnek 07:30."
                        : ringing ? "Alarmı susturmak için düğmeye bas."
                        : alarmOn ? "Uygulama açıkken her gün çalar." : "Uygulama açıkken ses verir.";
                    if (invalidAlarm) note.Foreground = (Brush)Window.FindResource("ScreenError");
                    alarmInput.IsEnabled = !ringing;
                    alarmSet.Content = ringing ? "Sustur" : !alarmOn ? "Alarmı aç"
                        : alarmInput.Text == alarm ? "Alarmı kapat" : "Saati kaydet";
                    break;
            }
        }

        private void ShowReadout(string main, string secondary, string separator, string accessibleTime)
        {
            display.Show(main, secondary, separator);
            if (AutomationProperties.GetName(display) != accessibleTime)
                AutomationProperties.SetName(display, accessibleTime);
        }

        private string FormatAlarmTime()
        {
            return alarmTime.ToString(@"hh\:mm", Digits);
        }

        private static bool TryReadAlarm(string input, out TimeSpan time)
        {
            return TimeSpan.TryParseExact(input, new[] { @"hh\:mm", @"h\:mm" }, Digits, out time);
        }

        private static DateTime HourOf(DateTime now)
        {
            return now.Date.AddHours(now.Hour);
        }

        private void LoadSettings()
        {
            try
            {
                string[] values = File.ReadAllLines(settingsPath);
                TimeSpan time;
                DateTime last;
                if (values.Length < 6 || !TryReadAlarm(values[0], out time)) return;
                alarmTime = time;
                alarmOn = values[1] == "1";
                twelveHour = values[2] == "1";
                chime.IsChecked = values[3] == "1";
                pin.IsChecked = values[4] == "1";
                if (DateTime.TryParseExact(values[5], "yyyy-MM-dd", Digits, DateTimeStyles.None, out last)) lastAlarmDate = last;
                theme.IsChecked = values.Length > 6 && values[6] == "1";
                compactWindow = values.Length > 7 && values[7] == "1";
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private void SaveSettings()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));
                string temporary = settingsPath + ".tmp";
                File.WriteAllLines(temporary, new[] { FormatAlarmTime(), Flag(alarmOn), Flag(twelveHour),
                    Flag(chime.IsChecked == true), Flag(pin.IsChecked == true), lastAlarmDate.ToString("yyyy-MM-dd", Digits),
                    Flag(theme.IsChecked == true), Flag(compactWindow) });
                if (File.Exists(settingsPath)) File.Replace(temporary, settingsPath, null);
                else File.Move(temporary, settingsPath);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static string Flag(bool value)
        {
            return value ? "1" : "0";
        }
    }
}
