using System.Windows;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfColors = System.Windows.Media.Colors;
using WpfImage = System.Windows.Controls.Image;
using WpfImageSource = System.Windows.Media.ImageSource;
using WpfGrid = System.Windows.Controls.Grid;
using WpfBorder = System.Windows.Controls.Border;
using WpfTextBlock = System.Windows.Controls.TextBlock;
using WpfSolidColorBrush = System.Windows.Media.SolidColorBrush;
using WpfColor = System.Windows.Media.Color;

namespace DeskShades.Views
{
    /// <summary>
    /// Schwebendes, klickundurchlässiges Vorschau-Fenster für den Cross-Shade-Drag: zeigt ein Abbild des
    /// gezogenen Items unter dem Mauszeiger, während es über die Grenzen seines eigenen Shade-Fensters
    /// hinausgezogen wird (der Shade selbst kann ja nichts außerhalb seines eigenen Fensters zeichnen).
    /// Das Abbild ist ein Snapshot des echten Item-Elements - dadurch sind Größe und Lage von Icon und
    /// Text identisch und nichts springt beim Übergang.
    /// </summary>
    internal sealed class DragGhostWindow : Window
    {
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern int GetWindowLong(System.IntPtr hWnd, int nIndex);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern int SetWindowLong(System.IntPtr hWnd, int nIndex, int dwNewLong);

        /// <param name="snapshot">Abbild des Items (gleiche Größe wie im Shade).</param>
        /// <param name="width">Breite des Items in DIPs.</param>
        /// <param name="height">Höhe des Items in DIPs.</param>
        /// <param name="additionalCount">Anzahl weiterer mitgezogener Items (Badge "+N"), 0 = keins.</param>
        public DragGhostWindow(WpfImageSource? snapshot, double width, double height, int additionalCount = 0)
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = WpfBrushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            ResizeMode = ResizeMode.NoResize;
            IsHitTestVisible = false;
            Focusable = false;
            ShowActivated = false;
            Width = width;
            Height = height;

            SourceInitialized += (s, e) =>
            {
                var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                if (hwnd != System.IntPtr.Zero)
                {
                    int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
                    SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
                    Services.ScreenGeometry.MovePhysical(this, (int)_target.X, (int)_target.Y);
                }
            };

            var root = new WpfGrid { Opacity = 0.85 };
            if (snapshot != null)
            {
                root.Children.Add(new WpfImage { Source = snapshot, Width = width, Height = height });
            }

            if (additionalCount > 0)
            {
                root.Children.Add(new WpfBorder
                {
                    Background = new WpfSolidColorBrush(WpfColor.FromRgb(0xE6, 0x00, 0x00)),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(5, 0, 5, 1),
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top,
                    Child = new WpfTextBlock
                    {
                        Text = $"+{additionalCount}",
                        Foreground = WpfBrushes.White,
                        FontSize = 10,
                        FontWeight = FontWeights.Bold,
                        Effect = new System.Windows.Media.Effects.DropShadowEffect { ShadowDepth = 0, BlurRadius = 2, Color = WpfColors.Black, Opacity = 0.8 }
                    }
                });
            }

            Content = root;
            // Wie die Shades: unabhängig vom gewählten Design
            Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/DeskShades;component/Themes/ShadeResources.xaml") });
        }

        private System.Windows.Point _target;

        /// <summary>Linke obere Ecke in physischen Bildschirmpixeln (wie PointToScreen/Cursor.Position).</summary>
        public void MoveTo(System.Windows.Point screenTopLeft)
        {
            _target = screenTopLeft;
            if (new System.Windows.Interop.WindowInteropHelper(this).Handle == IntPtr.Zero)
            {
                // Noch kein Handle: grob vorplatzieren, genau setzt SourceInitialized
                double scale = Services.ScreenGeometry.ScaleAt((int)screenTopLeft.X, (int)screenTopLeft.Y);
                Left = screenTopLeft.X / scale;
                Top = screenTopLeft.Y / scale;
                return;
            }
            Services.ScreenGeometry.MovePhysical(this, (int)screenTopLeft.X, (int)screenTopLeft.Y);
        }
    }
}
