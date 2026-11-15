using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Pen = System.Windows.Media.Pen;
using Brush = System.Windows.Media.Brush;
using Size = System.Windows.Size;

namespace DeskShades.Controls
{
    /// <summary>
    /// Karte der Bedienfenster: Fläche mit abgerundeten Ecken und Rahmen, Inhalt auf dieselbe Form beschnitten.
    /// Vorlage, Abstände und Farben kommen aus dem Design (Themes/Fluent.xaml).
    /// </summary>
    public class CardBorder : ContentControl
    {
        public static readonly DependencyProperty BackgroundBrushProperty =
            DependencyProperty.Register(nameof(BackgroundBrush), typeof(Brush), typeof(CardBorder),
                new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty RoundedRadiusProperty =
            DependencyProperty.Register(nameof(RoundedRadius), typeof(double), typeof(CardBorder),
                new FrameworkPropertyMetadata(8.0, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsArrange));

        public Brush BackgroundBrush
        {
            get => (Brush)GetValue(BackgroundBrushProperty);
            set => SetValue(BackgroundBrushProperty, value);
        }

        public double RoundedRadius
        {
            get => (double)GetValue(RoundedRadiusProperty);
            set => SetValue(RoundedRadiusProperty, value);
        }

        static CardBorder()
        {
            DefaultStyleKeyProperty.OverrideMetadata(typeof(CardBorder), new FrameworkPropertyMetadata(typeof(CardBorder)));
            ClipToBoundsProperty.OverrideMetadata(typeof(CardBorder), new FrameworkPropertyMetadata(true));
            // Rahmen hängt an BorderBrush/BorderThickness, ohne neu zu zeichnen bliebe die alte Linie stehen
            BorderBrushProperty.OverrideMetadata(typeof(CardBorder), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((CardBorder)d)._pen = null));
            BorderThicknessProperty.OverrideMetadata(typeof(CardBorder), new FrameworkPropertyMetadata(new Thickness(), FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((CardBorder)d)._pen = null));
        }

        private Pen? _pen;

        /// <summary>Einziger Beschnitt: Kinder (z. B. Listen) bleiben innerhalb der runden Ecken.</summary>
        protected override Geometry GetLayoutClip(Size layoutSlotSize)
        {
            if (ClipToBounds && RenderSize.Width > 0 && RenderSize.Height > 0)
            {
                var clip = new RectangleGeometry(new Rect(RenderSize), RoundedRadius, RoundedRadius);
                clip.Freeze();
                return clip;
            }
            return base.GetLayoutClip(layoutSlotSize);
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);

            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;

            double thickness = BorderThickness.Left;
            if (_pen == null && BorderBrush != null && thickness > 0)
            {
                _pen = new Pen(BorderBrush, thickness);
                if (_pen.CanFreeze) _pen.Freeze(); // Systemfarben-Pinsel (Hoher Kontrast) lassen sich nicht einfrieren
            }

            // Linie um die halbe Dicke nach innen, sonst schneidet der Beschnitt ihre äußere Hälfte ab
            double inset = _pen != null ? thickness / 2 : 0;
            var rect = new Rect(inset, inset, Math.Max(0, w - 2 * inset), Math.Max(0, h - 2 * inset));
            double radius = Math.Max(0, RoundedRadius - inset);
            dc.DrawRoundedRectangle(BackgroundBrush ?? Background, _pen, rect, radius, radius);
        }
    }
}
