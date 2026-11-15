using DeskShades.Services;
using WpfPoint = System.Windows.Point;

namespace DeskShades.Tests
{
    public class DouglasPeuckerTests
    {
        [Fact]
        public void FewerThanThreePoints_ReturnedUnchanged()
        {
            var points = new List<WpfPoint> { new(0, 0), new(5, 5) };
            Assert.Equal(points, ShapeService.DouglasPeucker(points, 2.0));
        }

        [Fact]
        public void StraightLine_CollapsesToEndpoints()
        {
            var points = Enumerable.Range(0, 100).Select(i => new WpfPoint(i, 0)).ToList();

            var result = ShapeService.DouglasPeucker(points, 2.0);

            Assert.Equal(new[] { new WpfPoint(0, 0), new WpfPoint(99, 0) }, result);
        }

        [Fact]
        public void PixelSquareOutline_KeepsCorners()
        {
            // Umriss eines Quadrats wie aus dem Kontur-Tracer: jeder Randpixel ein Punkt
            var points = new List<WpfPoint>();
            for (int x = 0; x < 50; x++) points.Add(new(x, 0));
            for (int y = 0; y < 50; y++) points.Add(new(50, y));
            for (int x = 50; x > 0; x--) points.Add(new(x, 50));
            for (int y = 50; y >= 0; y--) points.Add(new(0, y));

            var result = ShapeService.DouglasPeucker(points, 2.0);

            Assert.Contains(new WpfPoint(50, 0), result);
            Assert.Contains(new WpfPoint(50, 50), result);
            Assert.Contains(new WpfPoint(0, 50), result);
            Assert.Equal(points[0], result[0]);
            Assert.Equal(points[^1], result[^1]);
            Assert.True(result.Count <= 8, $"Zu viele Punkte: {result.Count}");
        }

        [Theory]
        [InlineData(1)]
        [InlineData(7)]
        [InlineData(42)]
        public void SameResultAsRecursiveReference(int seed)
        {
            var random = new Random(seed);
            var points = new List<WpfPoint>();
            double x = 0, y = 0;
            for (int i = 0; i < 2000; i++)
            {
                x += random.NextDouble() * 4 - 1;
                y += random.NextDouble() * 4 - 2;
                points.Add(new WpfPoint(Math.Round(x), Math.Round(y)));
            }

            Assert.Equal(RecursiveReference(points, 2.0), ShapeService.DouglasPeucker(points, 2.0));
        }

        [Fact]
        public void VeryLongSpiral_CompletesWithEndpoints()
        {
            // Sehr lange, stark gekrümmte Kontur (wie aus einem großen, verrauschten PNG)
            var points = new List<WpfPoint>();
            // (Spirale ist der ungünstigste Fall: quadratische Laufzeit, daher nicht größer wählen)
            for (int i = 0; i < 50_000; i++)
            {
                double angle = i * 0.05;
                double radius = 10 + i * 0.5;
                points.Add(new WpfPoint(radius * Math.Cos(angle), radius * Math.Sin(angle)));
            }

            var result = ShapeService.DouglasPeucker(points, 2.0);

            Assert.Equal(points[0], result[0]);
            Assert.Equal(points[^1], result[^1]);
            Assert.True(result.Count > 2);
        }

        /// <summary>Die frühere, rekursive Umsetzung - dient als Referenz für das erwartete Ergebnis.</summary>
        private static List<WpfPoint> RecursiveReference(List<WpfPoint> points, double epsilon)
        {
            if (points.Count < 3) return new List<WpfPoint>(points);

            double maxDist = 0;
            int index = 0;
            var p1 = points[0];
            var p2 = points[^1];
            for (int i = 1; i < points.Count - 1; i++)
            {
                double dist = Distance(points[i], p1, p2);
                if (dist > maxDist)
                {
                    maxDist = dist;
                    index = i;
                }
            }

            if (maxDist <= epsilon) return new List<WpfPoint> { p1, p2 };

            var left = RecursiveReference(points.Take(index + 1).ToList(), epsilon);
            var right = RecursiveReference(points.Skip(index).ToList(), epsilon);
            return left.Take(left.Count - 1).Concat(right).ToList();
        }

        private static double Distance(WpfPoint pt, WpfPoint a, WpfPoint b)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y;
            double mag = Math.Sqrt(dx * dx + dy * dy);
            if (mag < 1e-6) return Math.Sqrt((pt.X - a.X) * (pt.X - a.X) + (pt.Y - a.Y) * (pt.Y - a.Y));
            return Math.Abs(dy * pt.X - dx * pt.Y + b.X * a.Y - b.Y * a.X) / mag;
        }
    }
}
