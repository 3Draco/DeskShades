using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfColor = System.Windows.Media.Color;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfSolidBrush = System.Windows.Media.SolidColorBrush;
using WpfPoint = System.Windows.Point;
using WpfHorizontalAlignment = System.Windows.HorizontalAlignment;
using WpfVerticalAlignment = System.Windows.VerticalAlignment;
using WpfCursors = System.Windows.Input.Cursors;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;
using WpfKey = System.Windows.Input.Key;
using WpfMouseEventArgs = System.Windows.Input.MouseEventArgs;
using WpfMouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;

namespace DeskShades.Services
{
    public class ScreenColorPickerService
    {
        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern uint GetPixel(IntPtr hdc, int nXPos, int nYPos);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        private class PickerOverlayWindow : Window
        {
            private readonly Action<WpfColor?> _onCompleted;
            private readonly Canvas _canvas;
            private readonly Border _loupeBorder;
            private readonly System.Windows.Controls.Image _loupeImage;
            private readonly TextBlock _hexTextBlock;
            private readonly System.Windows.Shapes.Rectangle _colorSampleRect;
            private readonly System.Windows.Shapes.Rectangle _crosshairH;
            private readonly System.Windows.Shapes.Rectangle _crosshairV;

            private const int LoupeSize = 130;
            private const int ZoomFactor = 6;
            private const int SampleArea = LoupeSize / ZoomFactor;

            public PickerOverlayWindow(Action<WpfColor?> onCompleted)
            {
                _onCompleted = onCompleted;

                WindowStyle = WindowStyle.None;
                AllowsTransparency = true;
                Background = new WpfSolidBrush(WpfColor.FromArgb(1, 0, 0, 0)); // fast transparent, fängt alle Mausklicks
                ShowInTaskbar = false;
                Topmost = true;
                Cursor = WpfCursors.Cross;

                // Gesamten virtuellen Bildschirm abdecken (physische Pixel, alle Monitore – auch verschieden skalierte)
                var virtualScreen = System.Windows.Forms.SystemInformation.VirtualScreen;
                Left = virtualScreen.Left;
                Top = virtualScreen.Top;
                Width = virtualScreen.Width;
                Height = virtualScreen.Height;
                SourceInitialized += (_, _) => ScreenGeometry.SetPhysicalBounds(this, System.Windows.Forms.SystemInformation.VirtualScreen);

                _canvas = new Canvas { IsHitTestVisible = false };

                // Lupe Container
                _loupeBorder = new Border
                {
                    Width = LoupeSize,
                    Height = LoupeSize + 28,
                    CornerRadius = new CornerRadius(8),
                    Background = new WpfSolidBrush(WpfColor.FromRgb(24, 24, 24)),
                    BorderBrush = new WpfSolidBrush(WpfColor.FromRgb(80, 80, 80)),
                    BorderThickness = new Thickness(2),
                    Effect = new System.Windows.Media.Effects.DropShadowEffect
                    {
                        BlurRadius = 16,
                        ShadowDepth = 4,
                        Opacity = 0.7,
                        Color = System.Windows.Media.Colors.Black
                    }
                };

                var loupeStack = new StackPanel();

                // Lupe Bildbereich mit Fadenkreuz
                var loupeGrid = new Grid
                {
                    Width = LoupeSize - 4,
                    Height = LoupeSize - 4,
                    ClipToBounds = true
                };

                _loupeImage = new System.Windows.Controls.Image
                {
                    Stretch = Stretch.UniformToFill
                };
                RenderOptions.SetBitmapScalingMode(_loupeImage, BitmapScalingMode.NearestNeighbor);

                _crosshairH = new System.Windows.Shapes.Rectangle
                {
                    Height = 1,
                    Width = LoupeSize,
                    Fill = new WpfSolidBrush(WpfColor.FromArgb(180, 255, 0, 0)),
                    VerticalAlignment = WpfVerticalAlignment.Center
                };

                _crosshairV = new System.Windows.Shapes.Rectangle
                {
                    Width = 1,
                    Height = LoupeSize,
                    Fill = new WpfSolidBrush(WpfColor.FromArgb(180, 255, 0, 0)),
                    HorizontalAlignment = WpfHorizontalAlignment.Center
                };

                loupeGrid.Children.Add(_loupeImage);
                loupeGrid.Children.Add(_crosshairH);
                loupeGrid.Children.Add(_crosshairV);

                // Farbcode & Farbkästchen Zeile
                var infoGrid = new Grid
                {
                    Height = 26,
                    Margin = new Thickness(4, 2, 4, 2)
                };
                infoGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
                infoGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                _colorSampleRect = new System.Windows.Shapes.Rectangle
                {
                    Width = 16,
                    Height = 16,
                    RadiusX = 3,
                    RadiusY = 3,
                    Stroke = new WpfSolidBrush(WpfColor.FromRgb(100, 100, 100)),
                    StrokeThickness = 1,
                    HorizontalAlignment = WpfHorizontalAlignment.Left
                };

                _hexTextBlock = new TextBlock
                {
                    Foreground = WpfBrushes.White,
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = WpfVerticalAlignment.Center,
                    HorizontalAlignment = WpfHorizontalAlignment.Center,
                    Text = "#FFFFFF"
                };

                Grid.SetColumn(_colorSampleRect, 0);
                Grid.SetColumn(_hexTextBlock, 1);

                infoGrid.Children.Add(_colorSampleRect);
                infoGrid.Children.Add(_hexTextBlock);

                loupeStack.Children.Add(loupeGrid);
                loupeStack.Children.Add(infoGrid);
                _loupeBorder.Child = loupeStack;

                _canvas.Children.Add(_loupeBorder);
                Content = _canvas;

                MouseMove += Overlay_MouseMove;
                MouseLeftButtonDown += Overlay_MouseLeftButtonDown;
                KeyDown += Overlay_KeyDown;
            }

            private void Overlay_MouseMove(object sender, WpfMouseEventArgs e)
            {
                var screenPoint = PointToScreen(e.GetPosition(this));
                int x = (int)screenPoint.X;
                int y = (int)screenPoint.Y;

                UpdateLoupe(x, y, e.GetPosition(this));
            }

            private void UpdateLoupe(int screenX, int screenY, WpfPoint mousePos)
            {
                // Position der Lupe leicht versetzt zur Maus
                double loupeX = mousePos.X + 20;
                double loupeY = mousePos.Y + 20;

                if (loupeX + LoupeSize + 40 > ActualWidth) loupeX = mousePos.X - LoupeSize - 20;
                if (loupeY + LoupeSize + 50 > ActualHeight) loupeY = mousePos.Y - LoupeSize - 30;

                Canvas.SetLeft(_loupeBorder, loupeX);
                Canvas.SetTop(_loupeBorder, loupeY);

                // Pixel um Mauszeiger erfassen
                try
                {
                    int captureLeft = screenX - (SampleArea / 2);
                    int captureTop = screenY - (SampleArea / 2);

                    using var bmp = new Bitmap(SampleArea, SampleArea, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.CopyFromScreen(captureLeft, captureTop, 0, 0, new System.Drawing.Size(SampleArea, SampleArea), CopyPixelOperation.SourceCopy);
                    }

                    var centerPixel = bmp.GetPixel(SampleArea / 2, SampleArea / 2);
                    var wpfColor = WpfColor.FromRgb(centerPixel.R, centerPixel.G, centerPixel.B);

                    _colorSampleRect.Fill = new WpfSolidBrush(wpfColor);
                    _hexTextBlock.Text = $"#{centerPixel.R:X2}{centerPixel.G:X2}{centerPixel.B:X2}";

                    var handle = bmp.GetHbitmap();
                    try
                    {
                        var imgSource = Imaging.CreateBitmapSourceFromHBitmap(handle, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                        imgSource.Freeze();
                        _loupeImage.Source = imgSource;
                    }
                    finally
                    {
                        DeleteObject(handle);
                    }
                }
                catch { }
            }

            private void Overlay_MouseLeftButtonDown(object sender, WpfMouseButtonEventArgs e)
            {
                var screenPoint = PointToScreen(e.GetPosition(this));
                int x = (int)screenPoint.X;
                int y = (int)screenPoint.Y;

                WpfColor pickedColor = System.Windows.Media.Colors.White;
                try
                {
                    IntPtr hdc = GetDC(IntPtr.Zero);
                    uint pixel;
                    try
                    {
                        pixel = GetPixel(hdc, x, y);
                    }
                    finally
                    {
                        ReleaseDC(IntPtr.Zero, hdc);
                    }

                    byte r = (byte)(pixel & 0x000000FF);
                    byte g = (byte)((pixel & 0x0000FF00) >> 8);
                    byte b = (byte)((pixel & 0x00FF0000) >> 16);
                    pickedColor = WpfColor.FromRgb(r, g, b);
                }
                catch { }

                Close();
                _onCompleted(pickedColor);
            }

            private void Overlay_KeyDown(object sender, WpfKeyEventArgs e)
            {
                if (e.Key == WpfKey.Escape)
                {
                    Close();
                    _onCompleted(null);
                }
            }
        }

        /// <summary>
        /// Startet den interaktiven Pipetten-Modus mit Lupe.
        /// </summary>
        public static void PickColor(Action<WpfColor?> callback)
        {
            var overlay = new PickerOverlayWindow(callback);
            overlay.ShowDialog();
        }
    }
}
