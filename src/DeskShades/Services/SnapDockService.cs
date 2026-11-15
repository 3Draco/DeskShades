using DeskShades.Models;
using DeskShades.Views;

namespace DeskShades.Services
{
    public static class SnapDockService
    {
        public static void SnapShadePosition(ShadeWindow movingWindow, IEnumerable<ShadeWindow> allWindows, AppSettings settings)
        {
            if (!settings.EnableDocking) return;

            // Alles in physischen Pixeln (Fenster auf verschieden skalierten Monitoren sind so vergleichbar);
            // Fangbereich, Abstand und Nähe sind DIP-Einstellungen im Maßstab des bewegten Shades
            var moving = ScreenGeometry.GetPhysicalBounds(movingWindow);
            if (moving.IsEmpty) return;
            double scale = ScreenGeometry.ScaleOf(movingWindow);
            double snapThreshold = Math.Max(25, settings.DockSnapDistance) * scale;
            double marginGap = settings.DockMarginGap * scale;
            double near = 150 * scale;

            double currentLeft = moving.Left;
            double currentTop = moving.Top;
            double currentRight = moving.Right;
            double currentBottom = moving.Bottom;

            double bestLeft = currentLeft;
            double bestTop = currentTop;
            double minDiffX = double.MaxValue;
            double minDiffY = double.MaxValue;

            foreach (var other in allWindows)
            {
                if (other == movingWindow || !other.IsVisible) continue;

                var o = ScreenGeometry.GetPhysicalBounds(other);
                if (o.IsEmpty) continue;
                double oLeft = o.Left;
                double oTop = o.Top;
                double oRight = o.Right;
                double oBottom = o.Bottom;

                // Vertikale Überlappung (auf gleicher Höhe für horizontales Nebeneinander-Andocken)
                bool verticalOverlap = (currentTop < oBottom + snapThreshold) && (currentBottom > oTop - snapThreshold);

                // Horizontale Überlappung (auf gleicher Spalte für vertikales Übereinander-Andocken)
                bool horizontalOverlap = (currentLeft < oRight + snapThreshold) && (currentRight > oLeft - snapThreshold);

                // Vertikale Nähe (z.B. übereinander gestapelt mit Gap)
                bool verticalNearOrStacked = Math.Abs(currentTop - (oBottom + marginGap)) < near
                                          || Math.Abs(currentBottom - (oTop - marginGap)) < near
                                          || verticalOverlap;

                // Horizontale Nähe (z.B. nebeneinander platziert mit Gap)
                bool horizontalNearOrAdjacent = Math.Abs(currentLeft - (oRight + marginGap)) < near
                                             || Math.Abs(currentRight - (oLeft - marginGap)) < near
                                             || horizontalOverlap;

                // --- 1. Horizontales Andocken (Nebeneinander mit Gap) ---
                if (verticalOverlap)
                {
                    // Meine linke Kante dockt an fremde rechte Kante + Gap
                    ConsiderTarget(ref bestLeft, ref minDiffX, currentLeft, oRight + marginGap, snapThreshold);

                    // Meine rechte Kante dockt an fremde linke Kante - Gap
                    ConsiderTarget(ref bestLeft, ref minDiffX, currentRight, oLeft - marginGap, snapThreshold, offset: -moving.Width);
                }

                // --- 2. Bündig Ausrichten Vertikal / Seitlich (Linke oder rechte Kanten bündig) ---
                // Greift insbesondere, wenn der Shade über/unter einem anderen Shade verschoben wird!
                if (verticalNearOrStacked || horizontalOverlap)
                {
                    // Linke Kante bündig ausrichten
                    ConsiderTarget(ref bestLeft, ref minDiffX, currentLeft, oLeft, snapThreshold);

                    // Rechte Kante bündig ausrichten
                    ConsiderTarget(ref bestLeft, ref minDiffX, currentRight, oRight, snapThreshold, offset: -moving.Width);
                }

                // --- 3. Vertikales Andocken (Übereinander mit Gap) ---
                if (horizontalOverlap)
                {
                    // Meine obere Kante dockt an fremde untere Kante + Gap
                    ConsiderTarget(ref bestTop, ref minDiffY, currentTop, oBottom + marginGap, snapThreshold);

                    // Meine untere Kante dockt an fremde obere Kante - Gap
                    ConsiderTarget(ref bestTop, ref minDiffY, currentBottom, oTop - marginGap, snapThreshold, offset: -moving.Height);
                }

                // --- 4. Bündig Ausrichten Horizontal (Obere oder untere Kanten bündig) ---
                // Greift insbesondere, wenn der Shade links/rechts neben einem anderen Shade verschoben wird!
                if (horizontalNearOrAdjacent || verticalOverlap)
                {
                    // Obere Kante bündig ausrichten
                    ConsiderTarget(ref bestTop, ref minDiffY, currentTop, oTop, snapThreshold);

                    // Untere Kante bündig ausrichten
                    ConsiderTarget(ref bestTop, ref minDiffY, currentBottom, oBottom, snapThreshold, offset: -moving.Height);
                }
            }

            // Monitorkanten (jeder Monitor einzeln – bei verschieden großen/versetzten Monitoren passt das besser
            // als der Rand des gesamten virtuellen Bildschirms)
            foreach (var screen in System.Windows.Forms.Screen.AllScreens)
            {
                var b = screen.Bounds;
                ConsiderTarget(ref bestLeft, ref minDiffX, currentLeft, b.Left, snapThreshold);
                ConsiderTarget(ref bestLeft, ref minDiffX, currentRight, b.Right, snapThreshold, offset: -moving.Width);
                ConsiderTarget(ref bestTop, ref minDiffY, currentTop, b.Top, snapThreshold);
                ConsiderTarget(ref bestTop, ref minDiffY, currentBottom, b.Bottom, snapThreshold, offset: -moving.Height);
            }

            if (Math.Abs(moving.Left - bestLeft) > 0.5 || Math.Abs(moving.Top - bestTop) > 0.5)
                ScreenGeometry.MovePhysical(movingWindow, (int)Math.Round(bestLeft), (int)Math.Round(bestTop));
        }

        public static void SnapShadeSize(ShadeWindow resizingWindow, WindowPlacementService.ResizeDirection direction, IEnumerable<ShadeWindow> allWindows, AppSettings settings)
        {
            if (!settings.EnableDocking) return;

            var current = ScreenGeometry.GetPhysicalBounds(resizingWindow);
            if (current.IsEmpty) return;
            double scale = ScreenGeometry.ScaleOf(resizingWindow);
            double snapThreshold = Math.Max(25, settings.DockSnapDistance) * scale;
            double marginGap = settings.DockMarginGap * scale;
            double near = 150 * scale;

            bool movesLeft = direction is WindowPlacementService.ResizeDirection.Left or WindowPlacementService.ResizeDirection.TopLeft or WindowPlacementService.ResizeDirection.BottomLeft;
            bool movesRight = direction is WindowPlacementService.ResizeDirection.Right or WindowPlacementService.ResizeDirection.TopRight or WindowPlacementService.ResizeDirection.BottomRight;
            bool movesTop = direction is WindowPlacementService.ResizeDirection.Top or WindowPlacementService.ResizeDirection.TopLeft or WindowPlacementService.ResizeDirection.TopRight;
            bool movesBottom = direction is WindowPlacementService.ResizeDirection.Bottom or WindowPlacementService.ResizeDirection.BottomLeft or WindowPlacementService.ResizeDirection.BottomRight;

            double curLeft = current.Left;
            double curTop = current.Top;
            double curRight = current.Right;
            double curBottom = current.Bottom;

            var others = allWindows.Where(w => w != resizingWindow && w.IsVisible)
                .Select(ScreenGeometry.GetPhysicalBounds).Where(r => !r.IsEmpty).ToList();
            // Kanten des Monitors, auf dem der Shade liegt
            var screenBounds = System.Windows.Forms.Screen.FromRectangle(current).Bounds;
            double screenLeft = screenBounds.Left, screenTop = screenBounds.Top, screenRight = screenBounds.Right, screenBottom = screenBounds.Bottom;

            if (movesLeft)
            {
                double best = curLeft, minDiff = double.MaxValue;
                Consider(ref best, ref minDiff, curLeft, screenLeft, snapThreshold);
                foreach (var o in others)
                {
                    bool relevant = VerticalOverlap(curTop, curBottom, o, snapThreshold)
                                 || Math.Abs(curTop - (o.Bottom + marginGap)) < near
                                 || Math.Abs(curBottom - (o.Top - marginGap)) < near;

                    if (!relevant) continue;
                    Consider(ref best, ref minDiff, curLeft, o.Right + marginGap, snapThreshold);
                    Consider(ref best, ref minDiff, curLeft, o.Left, snapThreshold);
                }
                if (Math.Abs(best - curLeft) > 0.01)
                {
                    // Erst verschieben, dann die Breite (DIPs) setzen
                    ScreenGeometry.MovePhysical(resizingWindow, (int)Math.Round(best), current.Top);
                    resizingWindow.Width = Math.Max(80, (curRight - best) / scale);
                }
            }

            if (movesRight)
            {
                double best = curRight, minDiff = double.MaxValue;
                Consider(ref best, ref minDiff, curRight, screenRight, snapThreshold);
                foreach (var o in others)
                {
                    bool relevant = VerticalOverlap(curTop, curBottom, o, snapThreshold)
                                 || Math.Abs(curTop - (o.Bottom + marginGap)) < near
                                 || Math.Abs(curBottom - (o.Top - marginGap)) < near;

                    if (!relevant) continue;
                    Consider(ref best, ref minDiff, curRight, o.Left - marginGap, snapThreshold);
                    Consider(ref best, ref minDiff, curRight, o.Right, snapThreshold);
                }
                if (Math.Abs(best - curRight) > 0.01)
                {
                    resizingWindow.Width = Math.Max(80, (best - curLeft) / scale);
                }
            }

            if (movesTop)
            {
                double best = curTop, minDiff = double.MaxValue;
                Consider(ref best, ref minDiff, curTop, screenTop, snapThreshold);
                foreach (var o in others)
                {
                    bool relevant = HorizontalOverlap(curLeft, curRight, o, snapThreshold)
                                 || Math.Abs(curLeft - (o.Right + marginGap)) < near
                                 || Math.Abs(curRight - (o.Left - marginGap)) < near;

                    if (!relevant) continue;
                    Consider(ref best, ref minDiff, curTop, o.Bottom + marginGap, snapThreshold);
                    Consider(ref best, ref minDiff, curTop, o.Top, snapThreshold);
                }
                if (Math.Abs(best - curTop) > 0.01)
                {
                    var now = ScreenGeometry.GetPhysicalBounds(resizingWindow);
                    ScreenGeometry.MovePhysical(resizingWindow, now.Left, (int)Math.Round(best));
                    resizingWindow.Height = Math.Max(60, (curBottom - best) / scale);
                }
            }

            if (movesBottom)
            {
                double best = curBottom, minDiff = double.MaxValue;
                Consider(ref best, ref minDiff, curBottom, screenBottom, snapThreshold);
                foreach (var o in others)
                {
                    bool relevant = HorizontalOverlap(curLeft, curRight, o, snapThreshold)
                                 || Math.Abs(curLeft - (o.Right + marginGap)) < near
                                 || Math.Abs(curRight - (o.Left - marginGap)) < near;

                    if (!relevant) continue;
                    Consider(ref best, ref minDiff, curBottom, o.Top - marginGap, snapThreshold);
                    Consider(ref best, ref minDiff, curBottom, o.Bottom, snapThreshold);
                }
                if (Math.Abs(best - curBottom) > 0.01)
                {
                    resizingWindow.Height = Math.Max(60, (best - curTop) / scale);
                }
            }
        }

        private static void ConsiderTarget(ref double bestResult, ref double minDiff, double currentEdge, double targetEdge, double threshold, double offset = 0)
        {
            double diff = Math.Abs(currentEdge - targetEdge);
            if (diff < threshold && diff < minDiff)
            {
                minDiff = diff;
                bestResult = targetEdge + offset;
            }
        }

        private static void Consider(ref double best, ref double minDiff, double current, double candidate, double threshold)
        {
            double diff = Math.Abs(current - candidate);
            if (diff < threshold && diff < minDiff)
            {
                minDiff = diff;
                best = candidate;
            }
        }

        private static bool VerticalOverlap(double top, double bottom, System.Drawing.Rectangle other, double threshold)
            => (top < other.Bottom + threshold) && (bottom > other.Top - threshold);

        private static bool HorizontalOverlap(double left, double right, System.Drawing.Rectangle other, double threshold)
            => (left < other.Right + threshold) && (right > other.Left - threshold);
    }
}
