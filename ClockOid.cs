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
using System.Windows.Media.Imaging;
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
        private TimeSpan stopwatchBaseElapsed;
        private DateTime nextStopwatchCheckpointUtc = DateTime.MinValue;
        private string alarmDraft;
        private readonly DispatcherTimer timer = new DispatcherTimer();
        private readonly TranslateTransform switchShift = new TranslateTransform();
        private readonly ScaleTransform layoutScale = new ScaleTransform(1, 1);
        private readonly SegmentDisplay display;
        private readonly Grid layoutRoot;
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
        private readonly TextBlock pinLabel;
        private readonly System.Windows.Shapes.Path pinIcon;
        private readonly Image logo;
        private readonly BitmapFrame windowIcon;
        private readonly ToggleButton theme;
        private readonly ToggleButton chime;
        private readonly ToggleButton pin;
        private Mode mode;
        private bool twelveHour;
        private bool compactWindow;
        private bool alarmOn;
        private bool ringing;
        private bool invalidAlarm;
        private double normalWindowWidth = 412;
        private double compactWindowWidth = 350;
        private double resizeStartPointerX;
        private double resizeStartWidth;
        private double resizeStartRight;
        private Matrix resizeTransformFromDevice = Matrix.Identity;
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

            layoutRoot = Find<Grid>("LayoutRoot");
            layoutRoot.LayoutTransform = layoutScale;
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
            pinLabel = Find<TextBlock>("PinLabel");
            pinIcon = Find<System.Windows.Shapes.Path>("PinIcon");
            logo = Find<Image>("Logo");
            theme = Find<ToggleButton>("Theme");
            chime = Find<ToggleButton>("Chime");
            pin = Find<ToggleButton>("Pin");

            using (Stream icon = Assembly.GetExecutingAssembly().GetManifestResourceStream("ClockOid.ico"))
            {
                var decoder = new IconBitmapDecoder(icon, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                BitmapFrame largestFrame = decoder.Frames[0];
                foreach (BitmapFrame frame in decoder.Frames)
                    if (frame.PixelWidth > largestFrame.PixelWidth) largestFrame = frame;
                windowIcon = largestFrame;
            }
            Window.Icon = windowIcon;
            logo.Source = windowIcon;

            LoadSettings();
            ApplyWindowSize();
            ApplyTheme(false);
            lastChimeHour = HourOf(DateTime.Now);
            alarmInput.Text = alarmDraft ?? FormatAlarmTime();
            Window.Topmost = pin.IsChecked == true;

            tabs[0].Click += (sender, args) => SwitchTo(Mode.Clock);
            tabs[1].Click += (sender, args) => SwitchTo(Mode.Stopwatch);
            tabs[2].Click += (sender, args) => SwitchTo(Mode.Alarm);
            stopwatchStart.Click += (sender, args) => ToggleStopwatch();
            stopwatchReset.Click += (sender, args) =>
            {
                stopwatch.Reset();
                stopwatchBaseElapsed = TimeSpan.Zero;
                SaveSettings();
                Refresh(DateTime.Now);
            };
            alarmSet.Click += (sender, args) => ApplyAlarm();
            alarmInput.TextChanged += (sender, args) =>
            {
                invalidAlarm = false;
                TimeSpan draftTime;
                alarmDraft = TryReadAlarm(alarmInput.Text, out draftTime) ? alarmInput.Text : null;
                Refresh(DateTime.Now);
            };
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
                SaveCurrentWindowWidth();
                compactWindow = !compactWindow;
                ApplyWindowSize();
                SaveSettings();
            };
            Thumb leftResize = Find<Thumb>("LeftResize");
            leftResize.DragStarted += (sender, args) => BeginHorizontalResize();
            leftResize.DragDelta += (sender, args) => UpdateHorizontalResize(true);
            leftResize.DragCompleted += (sender, args) => CompleteHorizontalResize();
            Thumb rightResize = Find<Thumb>("RightResize");
            rightResize.DragStarted += (sender, args) => BeginHorizontalResize();
            rightResize.DragDelta += (sender, args) => UpdateHorizontalResize(false);
            rightResize.DragCompleted += (sender, args) => CompleteHorizontalResize();
            Find<Button>("Minimize").Click += (sender, args) => Window.WindowState = WindowState.Minimized;
            Find<Button>("Close").Click += (sender, args) => Window.Close();
            Find<Grid>("TitleBar").MouseLeftButtonDown += (sender, args) =>
            {
                if (!args.Handled && args.ButtonState == MouseButtonState.Pressed) Window.DragMove();
            };

            timer.Tick += (sender, args) => Tick(DateTime.Now);
            Window.SizeChanged += (sender, args) => UpdateLayoutSize();
            Window.Closed += (sender, args) =>
            {
                SaveSettings();
                timer.Stop();
            };
            SwitchTo(mode);
        }

        private T Find<T>(string name) where T : class
        {
            return (T)Window.FindName(name);
        }

        private void ApplyWindowSize()
        {
            Window.MinWidth = compactWindow ? 320 : 380;
            Window.MinHeight = compactWindow ? 275 : 324;
            Window.Width = compactWindow ? compactWindowWidth : normalWindowWidth;
            Window.Height = compactWindow ? 275 : 324;
            string label = compactWindow ? "Pencereyi normal boyuta getir" : "Pencereyi küçült";
            compactSize.ToolTip = label;
            AutomationProperties.SetName(compactSize, label);
            UpdateLayoutSize();
        }

        private void UpdateLayoutSize()
        {
            double scale = compactWindow ? 0.85 : 1.0;
            double windowWidth = Window.ActualWidth > 0 ? Window.ActualWidth : Window.Width;
            double windowHeight = Window.ActualHeight > 0 ? Window.ActualHeight : Window.Height;
            layoutScale.ScaleX = scale;
            layoutScale.ScaleY = scale;
            layoutRoot.Width = Math.Max(1, (windowWidth - 32) / scale);
            layoutRoot.Height = Math.Max(1, (windowHeight - 24) / scale);
            bool compactHeader = layoutRoot.Width < 365;
            pinLabel.Visibility = compactHeader ? Visibility.Collapsed : Visibility.Visible;
            pinIcon.Visibility = compactHeader ? Visibility.Visible : Visibility.Collapsed;
        }

        private void BeginHorizontalResize()
        {
            PresentationSource source = PresentationSource.FromVisual(Window);
            resizeTransformFromDevice = source == null || source.CompositionTarget == null
                ? Matrix.Identity : source.CompositionTarget.TransformFromDevice;
            resizeStartPointerX = CurrentPointerScreenX();
            resizeStartWidth = Window.Width;
            resizeStartRight = Window.Left + resizeStartWidth;
        }

        private void UpdateHorizontalResize(bool fromLeft)
        {
            double horizontalChange = CurrentPointerScreenX() - resizeStartPointerX;
            ApplyHorizontalResize(horizontalChange, fromLeft);
        }

        private double CurrentPointerScreenX()
        {
            Point pointerInScreenPixels = Window.PointToScreen(Mouse.GetPosition(Window));
            return resizeTransformFromDevice.Transform(pointerInScreenPixels).X;
        }

        private void ApplyHorizontalResize(double horizontalChange, bool fromLeft)
        {
            double minimumWidth = compactWindow ? 320 : 380;
            double width = Math.Max(minimumWidth, resizeStartWidth + (fromLeft ? -horizontalChange : horizontalChange));
            Window.Width = width;
            if (fromLeft) Window.Left = resizeStartRight - width;
        }

        private void CompleteHorizontalResize()
        {
            SaveCurrentWindowWidth();
            SaveSettings();
        }

        private void SaveCurrentWindowWidth()
        {
            if (compactWindow) compactWindowWidth = Window.Width;
            else normalWindowWidth = Window.Width;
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
            SaveSettings();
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
            if (stopwatch.IsRunning)
            {
                stopwatch.Stop();
                stopwatchBaseElapsed = AddElapsed(stopwatchBaseElapsed, stopwatch.Elapsed);
                stopwatch.Reset();
            }
            else stopwatch.Start();
            SaveSettings();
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
                alarmDraft = null;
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
                alarmDraft = null;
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

            CheckpointStopwatchIfNeeded();
            Refresh(now);
        }

        private void Refresh(DateTime now)
        {
            TimeSpan elapsed = GetStopwatchElapsed();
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
            string[] values = null;
            try
            {
                values = File.ReadAllLines(settingsPath);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            if (values == null) return;

            TimeSpan parsedTime = TimeSpan.Zero;
            bool hasAlarmTime = values.Length > 0 && TryReadAlarm(values[0], out parsedTime);
            if (hasAlarmTime) alarmTime = parsedTime;
            if (values.Length > 1) alarmOn = hasAlarmTime && values[1] == "1";
            if (values.Length > 2) twelveHour = values[2] == "1";
            if (values.Length > 3) chime.IsChecked = values[3] == "1";
            if (values.Length > 4) pin.IsChecked = values[4] == "1";

            DateTime lastAlarm;
            if (values.Length > 5 && DateTime.TryParseExact(values[5], "yyyy-MM-dd", Digits, DateTimeStyles.None, out lastAlarm))
                lastAlarmDate = lastAlarm;
            if (values.Length > 6) theme.IsChecked = values[6] == "1";
            if (values.Length > 7) compactWindow = values[7] == "1";

            double storedWidth;
            if (values.Length > 8 && TryReadWidth(values[8], 380, out storedWidth)) normalWindowWidth = storedWidth;
            if (values.Length > 9 && TryReadWidth(values[9], 320, out storedWidth)) compactWindowWidth = storedWidth;

            TimeSpan parsedDraft;
            if (values.Length > 10 && TryReadAlarm(values[10], out parsedDraft)) alarmDraft = values[10];

            long stopwatchTicks = 0;
            bool hasStopwatchElapsed = values.Length > 11
                && long.TryParse(values[11], NumberStyles.Integer, Digits, out stopwatchTicks)
                && stopwatchTicks >= 0;
            if (hasStopwatchElapsed)
                stopwatchBaseElapsed = TimeSpan.FromTicks(stopwatchTicks);

            bool resumeStopwatch = values.Length > 12 && values[12] == "1";
            DateTime savedAtUtc = DateTime.MinValue;
            DateTime currentUtc = DateTime.UtcNow;
            bool hasStopwatchCheckpoint = values.Length > 13
                && DateTime.TryParseExact(values[13], "o", Digits, DateTimeStyles.RoundtripKind, out savedAtUtc);
            if (resumeStopwatch && hasStopwatchElapsed && hasStopwatchCheckpoint)
            {
                TimeSpan closedDuration = currentUtc - savedAtUtc.ToUniversalTime();
                if (closedDuration > TimeSpan.Zero)
                    stopwatchBaseElapsed = AddElapsed(stopwatchBaseElapsed, closedDuration);
                stopwatch.Start();
            }
            nextStopwatchCheckpointUtc = currentUtc.AddSeconds(10);

            int savedMode;
            if (values.Length > 14 && int.TryParse(values[14], NumberStyles.None, Digits, out savedMode)
                && savedMode >= (int)Mode.Clock && savedMode <= (int)Mode.Alarm)
                mode = (Mode)savedMode;
        }

        private void SaveSettings()
        {
            DateTime savedAtUtc = DateTime.UtcNow;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));
                string temporary = settingsPath + "." + Process.GetCurrentProcess().Id.ToString(Digits) + ".tmp";
                File.WriteAllLines(temporary, new[] { FormatAlarmTime(), Flag(alarmOn), Flag(twelveHour),
                    Flag(chime.IsChecked == true), Flag(pin.IsChecked == true), lastAlarmDate.ToString("yyyy-MM-dd", Digits),
                    Flag(theme.IsChecked == true), Flag(compactWindow), normalWindowWidth.ToString("R", Digits),
                    compactWindowWidth.ToString("R", Digits), alarmDraft ?? string.Empty,
                    GetStopwatchElapsed().Ticks.ToString(Digits), Flag(stopwatch.IsRunning),
                    savedAtUtc.ToString("o", Digits), ((int)mode).ToString(Digits) });
                if (File.Exists(settingsPath)) File.Replace(temporary, settingsPath, null);
                else File.Move(temporary, settingsPath);
                nextStopwatchCheckpointUtc = savedAtUtc.AddSeconds(10);
            }
            catch (IOException) { nextStopwatchCheckpointUtc = DateTime.UtcNow.AddSeconds(5); }
            catch (UnauthorizedAccessException) { nextStopwatchCheckpointUtc = DateTime.UtcNow.AddSeconds(5); }
        }

        private void CheckpointStopwatchIfNeeded()
        {
            if (stopwatch.IsRunning && DateTime.UtcNow >= nextStopwatchCheckpointUtc)
                SaveSettings();
        }

        private TimeSpan GetStopwatchElapsed()
        {
            return AddElapsed(stopwatchBaseElapsed, stopwatch.Elapsed);
        }

        private static TimeSpan AddElapsed(TimeSpan elapsed, TimeSpan additional)
        {
            if (additional <= TimeSpan.Zero) return elapsed;
            if (elapsed.Ticks > TimeSpan.MaxValue.Ticks - additional.Ticks) return TimeSpan.MaxValue;
            return TimeSpan.FromTicks(elapsed.Ticks + additional.Ticks);
        }

        private static string Flag(bool value)
        {
            return value ? "1" : "0";
        }

        private static bool TryReadWidth(string value, double minimumWidth, out double width)
        {
            return double.TryParse(value, NumberStyles.Float, Digits, out width)
                && !double.IsNaN(width) && !double.IsInfinity(width) && width >= minimumWidth;
        }
    }
}
