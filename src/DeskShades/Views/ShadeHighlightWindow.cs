using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using WpfBorder = System.Windows.Controls.Border;
using WpfColor = System.Windows.Media.Color;

namespace DeskShades.Views
{
    /// <summary>
    /// Markiert einen Shade auf dem Desktop kurz mit einem pulsierenden Rahmen (z.B. bei Auswahl in der Übersicht der
    /// Einstellungen). Liegt über allen Fenstern, ist klickdurchlässig und schließt sich nach dem Ausblenden selbst.
    /// Es gibt immer nur eine Markierung: eine neue ersetzt die alte.
    /// </summary>
    internal sealed class ShadeHighlightWindow : Window
    {
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;

        // Abstand des Rahmens um den Shade, damit er auch bei Shades ohne eigenen Rand gut sichtbar ist
        private const double FrameGap = 6;
        private const double FrameThickness = 4;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        private static ShadeHighlightWindow? _current;

        /// <summary>Zeigt die Markierung um den Shade (in physischen Pixeln, passt auf jedem Monitor).</summary>
        public static void Flash(ShadeWindow shade)
        {
            _current?.Close();

            var bounds = Services.ScreenGeometry.GetPhysicalBounds(shade);
            if (bounds.IsEmpty) return;
            int gap = (int)Math.Round(FrameGap * Services.ScreenGeometry.ScaleOf(shade));
            bounds.Inflate(gap, gap);
            _current = new ShadeHighlightWindow(bounds);
            _current.Closed += (s, e) => { if (ReferenceEquals(_current, s)) _current = null; };
            _current.Show();
        }

        private ShadeHighlightWindow(System.Drawing.Rectangle physicalBounds)
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = System.Windows.Media.Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            ResizeMode = ResizeMode.NoResize;
            IsHitTestVisible = false;
            Focusable = false;
            ShowActivated = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            // Schon auf dem Zielmonitor anlegen (DIPs in dessen Maßstab): sonst entsteht das Fenster auf dem
            // Hauptmonitor, und beim Verschieben auf einen anders skalierten Monitor (Hochkant 175 %) skaliert
            // WPF es per WM_DPICHANGED mit – der Rahmen wäre zu groß und versetzt.
            double scale = Services.ScreenGeometry.ScaleAt(physicalBounds.Left + physicalBounds.Width / 2, physicalBounds.Top + physicalBounds.Height / 2);
            Left = physicalBounds.Left / scale;
            Top = physicalBounds.Top / scale;
            Width = physicalBounds.Width / scale;
            Height = physicalBounds.Height / scale;
            // Nach einem DPI-Wechsel genau auf die physischen Pixel zurücksetzen
            DpiChanged += (s, e) => Services.ScreenGeometry.SetPhysicalBounds(this, physicalBounds);

            SourceInitialized += (s, e) =>
            {
                Services.ScreenGeometry.SetPhysicalBounds(this, physicalBounds);
                var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
                    SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
                }
            };

            var accent = GetAccentColor();
            Content = new WpfBorder
            {
                BorderBrush = new SolidColorBrush(accent),
                BorderThickness = new Thickness(FrameThickness),
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(WpfColor.FromArgb(0x30, accent.R, accent.G, accent.B)),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { ShadowDepth = 0, BlurRadius = 18, Color = accent, Opacity = 0.9 },
            };

            Loaded += (s, e) => Animate();
        }

        /// <summary>Dreimal pulsieren, dann ausblenden und schließen (insgesamt etwa 2,5 s).</summary>
        private void Animate()
        {
            var pulse = new DoubleAnimationUsingKeyFrames();
            double t = 0;
            pulse.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            for (int i = 0; i < 3; i++)
            {
                pulse.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t += 0.25))));
                pulse.KeyFrames.Add(new EasingDoubleKeyFrame(0.35, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t += 0.3))));
            }
            pulse.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t += 0.25))));
            pulse.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t += 0.6))));
            pulse.Completed += (s, e) => Close();
            BeginAnimation(OpacityProperty, pulse);
        }

        /// <summary>Akzentfarbe des gewählten Designs, sonst die Windows-Akzentfarbe.</summary>
        private static WpfColor GetAccentColor()
        {
            if (System.Windows.Application.Current?.TryFindResource("DsAccentColor") is WpfColor themeColor) return themeColor;
            if (System.Windows.Application.Current?.TryFindResource("DsAccentBrush") is SolidColorBrush brush) return brush.Color;
            var glass = SystemParameters.WindowGlassColor;
            return glass.A > 0 ? WpfColor.FromRgb(glass.R, glass.G, glass.B) : System.Windows.Media.Colors.DeepSkyBlue;
        }
    }
}
