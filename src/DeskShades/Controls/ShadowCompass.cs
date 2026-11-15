using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Brushes = System.Windows.Media.Brushes;
using Point = System.Windows.Point;

namespace DeskShades.Controls
{
    /// <summary>
    /// Richtungsrad für den Schattenwinkel (Shade-Dialog und Einstellungsfenster). Winkel wie beim
    /// DropShadowEffect: 0° = rechts, 90° = oben, 180° = links, 270° = unten. Klicken/Ziehen setzt den Winkel,
    /// <see cref="Angle"/> bindet man an den Slider daneben (standardmäßig zweiseitig).
    /// </summary>
    public class ShadowCompass : Grid
    {
        private const double Size = 74, Center = Size / 2, Radius = 24;

        public static readonly DependencyProperty AngleProperty =
            DependencyProperty.Register(nameof(Angle), typeof(double), typeof(ShadowCompass),
                new FrameworkPropertyMetadata(315.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((ShadowCompass)d).UpdateNeedle()));

        public double Angle
        {
            get => (double)GetValue(AngleProperty);
            set => SetValue(AngleProperty, value);
        }

        private readonly Canvas _canvas;
        private readonly Line _needle;
        private readonly Ellipse _tip;

        public ShadowCompass()
        {
            Width = Height = Size + 2;
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
            VerticalAlignment = System.Windows.VerticalAlignment.Center;

            var dial = new Ellipse { Width = Size, Height = Size, StrokeThickness = 1.5 };
            dial.SetResourceReference(Shape.StrokeProperty, "DsBorderMutedBrush");
            dial.SetResourceReference(Shape.FillProperty, "DsSurfaceBrush");

            var hub = new Ellipse { Width = 6, Height = 6 };
            hub.SetResourceReference(Shape.FillProperty, "DsAccentBrush");
            Canvas.SetLeft(hub, Center - 3);
            Canvas.SetTop(hub, Center - 3);

            _needle = new Line { X1 = Center, Y1 = Center, StrokeThickness = 2, StrokeEndLineCap = PenLineCap.Round };
            _needle.SetResourceReference(Shape.StrokeProperty, "DsAccentBrush");

            _tip = new Ellipse { Width = 8, Height = 8, Fill = Brushes.White, StrokeThickness = 2 };
            _tip.SetResourceReference(Shape.StrokeProperty, "DsAccentBrush");

            _canvas = new Canvas { Width = Size, Height = Size, Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand };
            _canvas.Children.Add(hub);
            _canvas.Children.Add(_needle);
            _canvas.Children.Add(_tip);
            _canvas.MouseLeftButtonDown += (_, e) => { _canvas.CaptureMouse(); SetAngleFrom(e.GetPosition(_canvas)); };
            _canvas.MouseMove += (_, e) => { if (_canvas.IsMouseCaptured) SetAngleFrom(e.GetPosition(_canvas)); };
            _canvas.MouseLeftButtonUp += (_, _) => _canvas.ReleaseMouseCapture();

            Children.Add(dial);
            Children.Add(_canvas);
            UpdateNeedle();
        }

        private void SetAngleFrom(Point pos)
        {
            // Canvas-Y wächst nach unten, der Winkel zählt gegen den Uhrzeigersinn
            double angle = Math.Atan2(Center - pos.Y, pos.X - Center) * 180.0 / Math.PI;
            if (angle < 0) angle += 360.0;
            Angle = Math.Round(angle);
        }

        private void UpdateNeedle()
        {
            double rad = Angle * Math.PI / 180.0;
            double x = Center + Radius * Math.Cos(rad);
            double y = Center - Radius * Math.Sin(rad);
            _needle.X2 = x;
            _needle.Y2 = y;
            Canvas.SetLeft(_tip, x - 4);
            Canvas.SetTop(_tip, y - 4);
        }
    }
}
