using System.Windows;
using System.Windows.Controls;
using WpfRectangle = System.Windows.Shapes.Rectangle;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfColor = System.Windows.Media.Color;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace DeskShades.Views
{
    /// <summary>
    /// Bildschirmfüllendes, klickundurchlässiges Overlay-Fenster für die Rubber-Band-Auswahl,
    /// das sich über den gesamten Desktop (und alle Monitore) erstreckt.
    /// Dadurch bleibt das Markierungsrechteck nicht am Rand eines einzelnen Shades hängen,
    /// sondern zieht sich nahtlos über den gesamten Bildschirm und alle Shades hinweg.
    /// </summary>
    internal sealed class SelectionOverlayWindow : Window
    {
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        private readonly Canvas _canvas;
        private readonly WpfRectangle _selectionBox;

        public SelectionOverlayWindow()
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

            // Grob vorplatzieren; genau über den ganzen virtuellen Bildschirm in physischen Pixeln (alle Monitore,
            // auch verschieden skalierte) im SourceInitialized
            var virtualScreen = System.Windows.Forms.SystemInformation.VirtualScreen;
            Left = virtualScreen.Left;
            Top = virtualScreen.Top;
            Width = virtualScreen.Width;
            Height = virtualScreen.Height;

            SourceInitialized += (s, e) =>
            {
                Services.ScreenGeometry.SetPhysicalBounds(this, System.Windows.Forms.SystemInformation.VirtualScreen);
                var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
                    SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
                }
            };

            _canvas = new Canvas
            {
                Background = WpfBrushes.Transparent,
                IsHitTestVisible = false
            };

            _selectionBox = new WpfRectangle
            {
                Fill = new SolidColorBrush(WpfColor.FromArgb(0x28, 0xEB, 0x00, 0x00)),
                Stroke = new SolidColorBrush(WpfColor.FromRgb(0xEB, 0x00, 0x00)),
                StrokeThickness = 1,
                Visibility = Visibility.Collapsed
            };

            _canvas.Children.Add(_selectionBox);
            Content = _canvas;
        }

        public void UpdateSelectionRect(Rect screenRect)
        {
            if (screenRect.IsEmpty || screenRect.Width <= 0 || screenRect.Height <= 0)
            {
                _selectionBox.Visibility = Visibility.Collapsed;
                return;
            }

            // screenRect in physischen Pixeln → Koordinaten im Overlay (DIPs im Maßstab des Overlays)
            var topLeft = _canvas.PointFromScreen(screenRect.TopLeft);
            var bottomRight = _canvas.PointFromScreen(screenRect.BottomRight);

            Canvas.SetLeft(_selectionBox, topLeft.X);
            Canvas.SetTop(_selectionBox, topLeft.Y);
            _selectionBox.Width = Math.Max(0, bottomRight.X - topLeft.X);
            _selectionBox.Height = Math.Max(0, bottomRight.Y - topLeft.Y);
            _selectionBox.Visibility = Visibility.Visible;
        }
    }
}
