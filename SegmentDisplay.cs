using System;
using System.Windows;
using System.Windows.Media;

namespace ClockOid
{
    internal sealed class SegmentDisplay : FrameworkElement
    {
        private static readonly int[] Digits = { 63, 6, 91, 79, 102, 109, 125, 7, 127, 111 };
        private static readonly Geometry[] Segments =
        {
            Shape("M5,1 H36 L40,5 L36,9 H5 L1,5 Z"),
            Shape("M41,7 L45,11 V31 L41,35 L37,31 V11 Z"),
            Shape("M41,39 L45,43 V63 L41,67 L37,63 V43 Z"),
            Shape("M5,65 H36 L40,69 L36,73 H5 L1,69 Z"),
            Shape("M4,39 L8,43 V63 L4,67 L0,63 V43 Z"),
            Shape("M4,7 L8,11 V31 L4,35 L0,31 V11 Z"),
            Shape("M9,33 H35 L39,37 L35,41 H9 L5,37 Z")
        };

        private readonly Brush lit;
        private readonly Brush dormant;
        private string main = "00:00";
        private string secondary = "00";
        private string separator = ":";

        public SegmentDisplay(Brush lit, Brush dormant)
        {
            this.lit = lit;
            this.dormant = dormant;
            IsHitTestVisible = false;
        }

        public void Show(string mainText, string secondaryText, string secondarySeparator)
        {
            if (main == mainText && secondary == secondaryText && separator == secondarySeparator) return;
            main = mainText;
            secondary = secondaryText;
            separator = secondarySeparator;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext context)
        {
            double scale = Math.Min(ActualWidth / 323, ActualHeight / 74);
            if (scale <= 0) return;
            context.PushTransform(new TranslateTransform((ActualWidth - 323 * scale) / 2, (ActualHeight - 74 * scale) / 2));
            context.PushTransform(new ScaleTransform(scale, scale));

            double position = 0;
            foreach (char digit in main)
            {
                if (digit == ':')
                {
                    DrawSeparator(context, position + 6, 1, ":");
                    position += 22;
                    continue;
                }
                DrawDigit(context, digit, position, 0, 1);
                position += 53;
            }

            if (secondary.Length > 0)
            {
                DrawSeparator(context, position + 3, 0.61, separator);
                position += 18;
                foreach (char digit in secondary)
                {
                    DrawDigit(context, digit, position, 29, 0.61);
                    position += 34;
                }
            }
            context.Pop();
            context.Pop();
        }

        private void DrawDigit(DrawingContext context, char digit, double x, double y, double scale)
        {
            int mask = digit >= '0' && digit <= '9' ? Digits[digit - '0'] : 0;
            context.PushTransform(new TranslateTransform(x, y));
            context.PushTransform(new ScaleTransform(scale, scale));
            for (int index = 0; index < Segments.Length; index++)
                context.DrawGeometry((mask & (1 << index)) != 0 ? lit : dormant, null, Segments[index]);
            context.Pop();
            context.Pop();
        }

        private void DrawSeparator(DrawingContext context, double x, double scale, string symbol)
        {
            double size = 8 * scale;
            double bottom = symbol == "." ? 73 : 60;
            context.DrawRoundedRectangle(lit, null, new Rect(x, bottom - size, size, size), 1, 1);
            if (symbol == ":")
                context.DrawRoundedRectangle(lit, null, new Rect(x, bottom - size - 24 * scale, size, size), 1, 1);
        }

        private static Geometry Shape(string path)
        {
            Geometry shape = Geometry.Parse(path);
            shape.Freeze();
            return shape;
        }
    }
}
