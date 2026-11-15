using WpfColor = System.Windows.Media.Color;
using WpfColorConverter = System.Windows.Media.ColorConverter;

namespace DeskShades.Services
{
    public static class ColorHelper
    {
        /// <summary>
        /// Konvertiert HSV/HSB-Werte in eine WPF Color.
        /// </summary>
        /// <param name="hue">Farbton 0 bis 360</param>
        /// <param name="saturation">Sättigung 0 bis 100</param>
        /// <param name="intensity">Helligkeit / Intensität 0 bis 100</param>
        /// <param name="opacity">Deckkraft / Alpha 0 bis 100</param>
        public static WpfColor FromHsv(double hue, double saturation, double intensity, double opacity = 100)
        {
            hue = Math.Clamp(hue, 0, 360);
            double s = Math.Clamp(saturation, 0, 100) / 100.0;
            double v = Math.Clamp(intensity, 0, 100) / 100.0;
            byte a = (byte)Math.Clamp((opacity / 100.0) * 255.0, 0, 255);

            if (Math.Abs(s) < 0.0001)
            {
                byte val = (byte)Math.Round(v * 255.0);
                return WpfColor.FromArgb(a, val, val, val);
            }

            double h = (hue == 360) ? 0 : hue / 60.0;
            int i = (int)Math.Floor(h);
            double f = h - i;
            double p = v * (1.0 - s);
            double q = v * (1.0 - (s * f));
            double t = v * (1.0 - (s * (1.0 - f)));

            double r, g, b;
            switch (i)
            {
                case 0:
                    r = v; g = t; b = p;
                    break;
                case 1:
                    r = q; g = v; b = p;
                    break;
                case 2:
                    r = p; g = v; b = t;
                    break;
                case 3:
                    r = p; g = q; b = v;
                    break;
                case 4:
                    r = t; g = p; b = v;
                    break;
                default:
                    r = v; g = p; b = q;
                    break;
            }

            return WpfColor.FromArgb(
                a,
                (byte)Math.Clamp(Math.Round(r * 255.0), 0, 255),
                (byte)Math.Clamp(Math.Round(g * 255.0), 0, 255),
                (byte)Math.Clamp(Math.Round(b * 255.0), 0, 255)
            );
        }

        /// <summary>
        /// Wandelt eine WPF Color in HSV-Komponenten um.
        /// </summary>
        public static void ToHsv(WpfColor color, out double hue, out double saturation, out double intensity, out double opacity)
        {
            opacity = Math.Round((color.A / 255.0) * 100.0);

            double r = color.R / 255.0;
            double g = color.G / 255.0;
            double b = color.B / 255.0;

            double max = Math.Max(r, Math.Max(g, b));
            double min = Math.Min(r, Math.Min(g, b));
            double delta = max - min;

            intensity = Math.Round(max * 100.0);

            if (max > 0.0001)
            {
                saturation = Math.Round((delta / max) * 100.0);
            }
            else
            {
                saturation = 0;
            }

            if (delta < 0.00001)
            {
                hue = 0;
            }
            else
            {
                if (Math.Abs(r - max) < 0.00001)
                {
                    hue = (g - b) / delta;
                }
                else if (Math.Abs(g - max) < 0.00001)
                {
                    hue = 2.0 + (b - r) / delta;
                }
                else
                {
                    hue = 4.0 + (r - g) / delta;
                }

                hue *= 60.0;
                if (hue < 0) hue += 360.0;
                hue = Math.Round(hue);
            }
        }

        public static string ColorToHex(WpfColor color)
        {
            return $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";
        }

        public static WpfColor HexToColor(string hex, WpfColor defaultColor)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(hex)) return defaultColor;
                return (WpfColor)WpfColorConverter.ConvertFromString(hex);
            }
            catch
            {
                return defaultColor;
            }
        }

        /// <summary>
        /// Berechnet eine passende, leicht aufgehellte Rahmenfarbe passend zur Hintergrundfarbe.
        /// </summary>
        public static string CreateBorderColorHex(WpfColor backgroundColor)
        {
            byte borderA = 0x55;
            byte borderR = (byte)Math.Min(255, backgroundColor.R + 60);
            byte borderG = (byte)Math.Min(255, backgroundColor.G + 60);
            byte borderB = (byte)Math.Min(255, backgroundColor.B + 60);
            return $"#{borderA:X2}{borderR:X2}{borderG:X2}{borderB:X2}";
        }
    }
}

