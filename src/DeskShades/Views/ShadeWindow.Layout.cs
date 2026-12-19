using System.IO;
using System.Windows;
using DeskShades.Services;
using DeskShades.ViewModels;

namespace DeskShades.Views
{
    public partial class ShadeWindow
    {
        public void ArrangeItems()
        {
            double mainWidth = Math.Max(50.0, Width - 8.0);
            double mainHeight = Math.Max(50.0, Height - 8.0);

            bool isTitleVisible = (TitleBorder.Visibility == Visibility.Visible) ||
                                  (Shade.TitleBarMode == 2) ||
                                  (Shade.TitleBarMode == 1 && _isMouseOverShade) ||
                                  (Shade.TitleBarMode != 0 && Shade.ShowTitleBar);
            // titleHeight wird nur für die Umrechnung der Form-Maske gebraucht (die Maske deckt das ganze
            // Fenster inkl. Titelzeile ab). Der Icon-Canvas liegt bereits UNTER der Titelzeile, daher
            // beginnen die Icons ohne Maske mit dem normalen Innenabstand direkt darunter.
            double titleHeight = isTitleVisible ? 28.0 : 0.0;
            const double topOffset = 8.0;

            int columns = Math.Max(1, (int)((mainWidth - 16) / ActiveCellWidth));
            
            // Wenn eine Maske aktiv ist, prüfen wir, ob die Koordinate innerhalb der Maske liegt
            var mask = GetMaskInfo(Shade.CustomShapePath);
            var maskBmp = mask?.Bitmap;

            {
                if (mask != null && maskBmp != null)
                {
                    bool hasExplicitSafeArea = mask.HasExplicitSafeArea;
                    double minNormX = mask.MinNormX;
                    double maxNormX = mask.MaxNormX;
                    double minNormY = mask.MinNormY;
                    double maxNormY = mask.MaxNormY;

                    double safeLeft = hasExplicitSafeArea ? (minNormX * mainWidth + 6.0) : 8.0;
                    double safeRight = hasExplicitSafeArea ? (maxNormX * mainWidth - 6.0) : (mainWidth - 8.0);
                    double safeTopWin = hasExplicitSafeArea ? (minNormY * mainHeight + 6.0) : (titleHeight + 8.0);
                    double safeBottomWin = hasExplicitSafeArea ? (maxNormY * mainHeight - 6.0) : (mainHeight - 8.0);

                    double canvasSafeTop = Math.Max(6.0, safeTopWin - titleHeight);
                    double canvasSafeBottom = Math.Max(canvasSafeTop + ActiveCellHeight, safeBottomWin - titleHeight);
                    double canvasSafeLeft = Math.Max(4.0, safeLeft);
                    double canvasSafeRight = Math.Max(canvasSafeLeft + ActiveCellWidth, safeRight);

                    double stepX = ActiveCellWidth + 4.0;
                    double stepY = ActiveCellHeight + 6.0;

                    int currentItemIndex = 0;
                    for (double y = canvasSafeTop; y + ActiveCellHeight <= canvasSafeBottom + 12.0 && currentItemIndex < ItemViewModels.Count; y += stepY)
                    {
                        for (double x = canvasSafeLeft; x + ActiveCellWidth <= canvasSafeRight + 12.0 && currentItemIndex < ItemViewModels.Count; x += stepX)
                        {
                            if (IsCellInsideMask(maskBmp, mainWidth, mainHeight, titleHeight, x, y, ActiveCellWidth, ActiveCellHeight, hasExplicitSafeArea))
                            {
                                var vm = ItemViewModels[currentItemIndex];
                                vm.X = x;
                                vm.Y = y;
                                currentItemIndex++;
                            }
                        }
                    }

                    // Falls Items übrig bleiben, die wegen extremer Form nicht passten, Fallback-Reihe unterhalb
                    double fallbackY = canvasSafeTop;
                    if (currentItemIndex > 0)
                    {
                        fallbackY = ItemViewModels.Take(currentItemIndex).Max(vm => vm.Y) + stepY;
                    }
                    int fallbackCols = Math.Max(1, (int)((canvasSafeRight - canvasSafeLeft) / stepX));
                    int fallbackIdx = 0;
                    while (currentItemIndex < ItemViewModels.Count)
                    {
                        var vm = ItemViewModels[currentItemIndex];
                        vm.X = canvasSafeLeft + (fallbackIdx % fallbackCols) * stepX;
                        vm.Y = fallbackY + (fallbackIdx / fallbackCols) * stepY;
                        currentItemIndex++;
                        fallbackIdx++;
                    }
                }
                else
                {
                    int count = ItemViewModels.Count;
                    int rows = (count + columns - 1) / columns;

                    // Senkrecht: Block mittig, solange er in den sichtbaren Bereich passt (sonst oben, scrollbar)
                    double startY = topOffset;
                    if (Shade.CenterVertically)
                    {
                        double visibleHeight = IconsScrollViewer.ViewportHeight > 0 ? IconsScrollViewer.ViewportHeight : mainHeight - titleHeight;
                        startY += Math.Max(0, Math.Floor((visibleHeight - 2 * topOffset - rows * ActiveCellHeight) / 2));
                    }

                    // Waagerecht: jede Reihe (auch die letzte, unvollständige) mittig – sonst die freie Restbreite
                    // gleichmäßig auf die Spalten verteilen, statt rechts einen Streifen frei zu lassen
                    double stepX = Shade.CenterHorizontally ? ActiveCellWidth : Math.Max(ActiveCellWidth, (mainWidth - 16) / columns);
                    double cellOffset = (stepX - ActiveCellWidth) / 2;

                    for (int i = 0; i < count; i++)
                    {
                        int row = i / columns, col = i % columns;
                        double startX = 8 + cellOffset;
                        if (Shade.CenterHorizontally)
                        {
                            int inRow = Math.Min(columns, count - row * columns);
                            double rowWidth = (inRow - 1) * ActiveCellWidth + ActiveItemWidth;
                            startX = 8 + Math.Max(0, ((mainWidth - 16) - rowWidth) / 2);
                        }
                        ItemViewModels[i].X = Math.Round(startX + col * stepX);
                        ItemViewModels[i].Y = startY + row * ActiveCellHeight;
                    }
                }
            }

            OnPropertyChangedRaise(nameof(ContentHeight));
            SettingsChanged?.Invoke();
        }

        /// <summary>Geladene und analysierte PNG-Maske (Safe Area = weißer Bereich).</summary>
        private sealed class MaskInfo
        {
            public required System.Drawing.Bitmap Bitmap { get; init; }
            public required DateTime LastWriteUtc { get; init; }
            public bool HasExplicitSafeArea { get; init; }
            public double MinNormX { get; init; }
            public double MaxNormX { get; init; } = 1.0;
            public double MinNormY { get; init; }
            public double MaxNormY { get; init; } = 1.0;
        }

        // ArrangeItems läuft bei jedem Resize - Maske daher nur einmal pro Datei(stand) laden und analysieren.
        private static readonly Dictionary<string, MaskInfo> MaskCache = new(StringComparer.OrdinalIgnoreCase);
        // Dateien (Stand), die keine Bildmaske liefern (.path/.svg, defekt, zu groß) - nicht bei jedem Resize neu versuchen
        private static readonly Dictionary<string, DateTime> MaskFailures = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Formbild verkleinert (wie die Kontur in <see cref="ShapeService"/>) als GDI-Bitmap für die Pixelabfrage.</summary>
        private static System.Drawing.Bitmap LoadMaskBitmap(string path)
        {
            var source = new System.Windows.Media.Imaging.FormatConvertedBitmap(
                ShapeService.LoadImageDownscaled(path, ShapeService.MaxTraceSize), System.Windows.Media.PixelFormats.Bgra32, null, 0);
            int width = source.PixelWidth, height = source.PixelHeight;
            var bmp = new System.Drawing.Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            var data = bmp.LockBits(new System.Drawing.Rectangle(0, 0, width, height),
                System.Drawing.Imaging.ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                // Bgra32 entspricht im Speicher Format32bppArgb
                source.CopyPixels(Int32Rect.Empty, data.Scan0, data.Stride * height, data.Stride);
            }
            finally
            {
                bmp.UnlockBits(data);
            }
            return bmp;
        }

        private static MaskInfo? GetMaskInfo(string? shapePath)
        {
            if (string.IsNullOrWhiteSpace(shapePath)) return null;

            string? fullPath = null;
            DateTime lastWrite = default;
            try
            {
                fullPath = Path.IsPathRooted(shapePath)
                    ? shapePath
                    : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, shapePath);
                if (!File.Exists(fullPath)) return null;

                lastWrite = File.GetLastWriteTimeUtc(fullPath);
                if (MaskCache.TryGetValue(fullPath, out var cached) && cached.LastWriteUtc == lastWrite)
                {
                    return cached;
                }
                if (MaskFailures.TryGetValue(fullPath, out var failedStand) && failedStand == lastWrite) return null;

                var bmp = LoadMaskBitmap(fullPath);

                // Prüfen, ob die Maske sowohl dunkle (Body) als auch weiße (Safe Area) Pixel hat
                bool hasWhite = false;
                bool hasDark = false;
                int minX = int.MaxValue, maxX = 0;
                int minY = int.MaxValue, maxY = 0;

                int sampleStep = Math.Max(1, bmp.Width / 64);
                for (int y = 0; y < bmp.Height; y += sampleStep)
                {
                    for (int x = 0; x < bmp.Width; x += sampleStep)
                    {
                        var p = bmp.GetPixel(x, y);
                        if (p.A > 80)
                        {
                            if (p.R > 180 && p.G > 180 && p.B > 180)
                            {
                                hasWhite = true;
                                if (x < minX) minX = x;
                                if (x > maxX) maxX = x;
                                if (y < minY) minY = y;
                                if (y > maxY) maxY = y;
                            }
                            else if (p.R < 100 && p.G < 100 && p.B < 100)
                            {
                                hasDark = true;
                            }
                        }
                    }
                }
                bool hasExplicitSafeArea = hasWhite && hasDark;
                bool hasBounds = hasExplicitSafeArea && minX <= maxX && minY <= maxY;

                var info = new MaskInfo
                {
                    Bitmap = bmp,
                    LastWriteUtc = lastWrite,
                    HasExplicitSafeArea = hasExplicitSafeArea,
                    MinNormX = hasBounds ? (double)minX / (bmp.Width - 1) : 0.0,
                    MaxNormX = hasBounds ? (double)maxX / (bmp.Width - 1) : 1.0,
                    MinNormY = hasBounds ? (double)minY / (bmp.Height - 1) : 0.0,
                    MaxNormY = hasBounds ? (double)maxY / (bmp.Height - 1) : 1.0
                };

                if (MaskCache.TryGetValue(fullPath, out var old)) old.Bitmap.Dispose();
                MaskCache[fullPath] = info;
                return info;
            }
            catch
            {
                if (fullPath != null && lastWrite != default) MaskFailures[fullPath] = lastWrite;
                return null;
            }
        }

        private static bool IsCellInsideMask(System.Drawing.Bitmap mask, double mainWidth, double mainHeight, double titleHeight, double posX, double posY, double cellW, double cellH, bool hasExplicitSafeArea)
        {
            double margin = 8.0;
            (double X, double Y)[] testPoints = new[]
            {
                (posX + margin, posY + margin),
                (posX + cellW - margin, posY + margin),
                (posX + margin, posY + cellH - margin),
                (posX + cellW - margin, posY + cellH - margin),
                (posX + cellW / 2.0, posY + cellH / 2.0)
            };

            foreach (var (ptX, ptY) in testPoints)
            {
                double normX = ptX / mainWidth;
                double normY = (ptY + titleHeight) / mainHeight;

                if (normX < 0 || normX > 1.0 || normY < 0 || normY > 1.0) return false;

                int px = Math.Clamp((int)(normX * (mask.Width - 1)), 0, mask.Width - 1);
                int py = Math.Clamp((int)(normY * (mask.Height - 1)), 0, mask.Height - 1);

                var pixel = mask.GetPixel(px, py);
                if (pixel.A < 80) return false; // Transparent (Außenbereich)

                if (hasExplicitSafeArea)
                {
                    if (pixel.R < 150 || pixel.G < 150 || pixel.B < 150) return false;
                }
            }

            return true;
        }

        public void CaptureDesktopIconsInsideBounds()
        {
            try
            {
                var allIcons = DesktopIconManager.GetAllDesktopIcons();
                // Icon-Positionen sind physische Bildschirmpixel – das Fensterrechteck ebenso
                var currentBounds = ScreenGeometry.GetPhysicalBounds(this);
                var alreadyAssigned = new HashSet<string>(
                    Shade.AllItems.Select(i => i.TargetPath), StringComparer.OrdinalIgnoreCase);
                var pathsByName = DesktopIconManager.GetDesktopDisplayNameMap();

                foreach (var icon in allIcons)
                {
                    if (!currentBounds.Contains(icon.ScreenPosition)) continue;

                    if (!pathsByName.TryGetValue(icon.Name, out var path) || alreadyAssigned.Contains(path)) continue;

                    // In Koordinaten des Icon-Canvas umrechnen (berücksichtigt Titelleiste, Rahmen und Scroll-Position)
                    var local = IconsItemsControl.PointFromScreen(new System.Windows.Point(icon.ScreenPosition.X, icon.ScreenPosition.Y));
                    AddRealDesktopIconAsShadeItem(path, icon.Name, local.X, local.Y, icon.Position);
                }

                if (Shade.AutoArrangeIcons)
                {
                    ArrangeItems();
                }
                else
                {
                    SettingsChanged?.Invoke();
                }
            }
            catch
            {
            }
        }

        private void AddRealDesktopIconAsShadeItem(string path, string displayName, double relativeX, double relativeY, System.Drawing.Point? originalPosition)
        {
            var model = CreateItemModel(path, displayName, Math.Max(4, relativeX), Math.Max(4, relativeY), originalPosition);
            AddItemToActiveTab(model);

            var parked = DesktopIconManager.ParkIconByDisplayName(displayName);
            if (parked != null)
            {
                model.OriginalDesktopX = parked.Value.X;
                model.OriginalDesktopY = parked.Value.Y;
            }
        }

        private void ApplySortedList(List<ShadeItemViewModel> sorted)
        {
            for (int i = 0; i < sorted.Count; i++)
            {
                var item = sorted[i];
                int oldIdx = ItemViewModels.IndexOf(item);
                if (oldIdx != i && oldIdx >= 0)
                {
                    ItemViewModels.Move(oldIdx, i);
                }
            }
            SyncTabItems();
            ArrangeItems();
        }

        private void ReorderItemsByVisualPosition()
        {
            if (ItemViewModels.Count <= 1) return;

            double rowHeight = Math.Max(20.0, ActiveCellHeight * 0.75);
            var sortedList = ItemViewModels
                .OrderBy(vm => (int)(Math.Max(0, vm.Y) / rowHeight))
                .ThenBy(vm => vm.X)
                .ToList();

            bool changed = false;
            for (int i = 0; i < sortedList.Count; i++)
            {
                var item = sortedList[i];
                int oldIdx = ItemViewModels.IndexOf(item);
                if (oldIdx != i && oldIdx >= 0)
                {
                    ItemViewModels.Move(oldIdx, i);
                    changed = true;
                }
            }

            if (changed)
            {
                SyncTabItems();
            }
        }
    }
}
