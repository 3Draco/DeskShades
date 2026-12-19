using System.Collections.Concurrent;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfPoint = System.Windows.Point;

namespace DeskShades.Services
{
    public class ShapeInfo
    {
        public string Key { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string? RelativePath { get; set; }
        public bool IsPreset { get; set; }
    }

    public static class ShapeService
    {
        // Eingebaute Vektor-Presets mit exakten SVG/XAML Path-Daten
        private static readonly Dictionary<string, string> BuiltInPresets = new(StringComparer.OrdinalIgnoreCase)
        {
            ["tech_folder"] = "M 35,8 L 315,8 L 365,60 L 504,60 L 504,477 L 477,504 L 35,504 L 8,477 L 8,35 Z",
            ["diamond"] = "M 256,8 L 504,256 L 256,504 L 8,256 Z",
            ["hexagon"] = "M 130,8 L 382,8 L 504,256 L 382,504 L 130,504 L 8,256 Z",
            ["octagon_chamfer"] = "M 45,8 L 467,8 L 504,45 L 504,467 L 467,504 L 45,504 L 8,467 L 8,45 Z",
            ["plakette"] = "M 8,8 L 460,8 L 504,52 L 504,460 L 460,504 L 52,504 L 8,460 Z",
            ["shield"] = "M 8,8 L 504,8 L 504,300 L 256,504 L 8,300 Z",
            ["slanted_box"] = "M 45,8 L 504,8 L 467,504 L 8,504 Z"
        };

        // Geometry null = Datei ließ sich nicht laden; wird gemerkt, sonst versucht jedes Layout es erneut
        private static readonly ConcurrentDictionary<string, (DateTime LastModified, Geometry? Geometry)> GeometryCache = new(StringComparer.OrdinalIgnoreCase);

        // Grenzen für Formdateien: Die Form wird auf die Shade-Größe gezogen, mehr braucht es nie. Ohne Grenze
        // legt ein riesiges Bild oder eine präparierte SVG die Oberfläche bei jedem Start lahm.
        private const long MaxTextShapeBytes = 1024 * 1024;
        private const long MaxImageShapeBytes = 50L * 1024 * 1024;
        private const long MaxImageShapePixels = 100_000_000;
        private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(200);

        /// <summary>
        /// Rechteck mit abgeschrägten Ecken in genau dieser Größe (0,0 bis width,height), damit Füllung und
        /// Maske ohne Verzerrung passen. Die Schräge ist höchstens halb so groß wie die kürzere Seite.
        /// </summary>
        public static Geometry CreateChamferGeometry(double width, double height, double cut)
        {
            width = Math.Max(1, width);
            height = Math.Max(1, height);
            cut = Math.Clamp(cut, 0, Math.Min(width, height) / 2);

            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                ctx.BeginFigure(new System.Windows.Point(cut, 0), isFilled: true, isClosed: true);
                ctx.PolyLineTo(new[]
                {
                    new System.Windows.Point(width - cut, 0),
                    new System.Windows.Point(width, cut),
                    new System.Windows.Point(width, height - cut),
                    new System.Windows.Point(width - cut, height),
                    new System.Windows.Point(cut, height),
                    new System.Windows.Point(0, height - cut),
                    new System.Windows.Point(0, cut),
                }, isStroked: true, isSmoothJoin: false);
            }
            geometry.Freeze();
            return geometry;
        }

        /// <summary>
        /// Liefert die Vektorgeometrie für ein Preset oder einen Dateipfad (.png, .svg, .path).
        /// </summary>
        public static Geometry? GetShapeGeometry(string? shapePathOrKey)
        {
            if (string.IsNullOrWhiteSpace(shapePathOrKey))
                return null;

            var keyName = Path.GetFileNameWithoutExtension(shapePathOrKey);

            // 1. Prüfen auf eingebaute Presets
            if (BuiltInPresets.TryGetValue(keyName, out var presetPathData))
            {
                // Wird pro ApplyVisualChanges mehrfach abgefragt - geparste Presets zwischenspeichern
                if (GeometryCache.TryGetValue("preset:" + keyName, out var cachedPreset))
                {
                    return cachedPreset.Geometry;
                }
                try
                {
                    var geom = Geometry.Parse(presetPathData);
                    geom.Freeze();
                    GeometryCache["preset:" + keyName] = (DateTime.MinValue, geom);
                    return geom;
                }
                catch
                {
                    // Fallback
                }
            }

            // 2. Pfad auflösen (relativ oder absolut)
            var fullPath = Path.IsPathRooted(shapePathOrKey)
                ? shapePathOrKey
                : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, shapePathOrKey);

            if (!File.Exists(fullPath))
            {
                // Vielleicht liegt die Datei im shapes/ Ordner
                var fallbackShapes = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "shapes", Path.GetFileName(shapePathOrKey));
                if (File.Exists(fallbackShapes))
                {
                    fullPath = fallbackShapes;
                }
                else
                {
                    return null;
                }
            }

            var lastWrite = File.GetLastWriteTimeUtc(fullPath);
            if (GeometryCache.TryGetValue(fullPath, out var cached) && cached.LastModified == lastWrite)
            {
                return cached.Geometry;
            }

            var ext = Path.GetExtension(fullPath).ToLowerInvariant();
            Geometry? result = null;

            try
            {
                switch (ext)
                {
                    case ".svg":
                        result = LoadGeometryFromSvg(fullPath);
                        break;

                    case ".path":
                    case ".txt":
                        var pathData = ReadTextShape(fullPath).Trim();
                        result = Geometry.Parse(pathData);
                        break;

                    case ".png":
                    case ".bmp":
                    case ".jpg":
                    case ".jpeg":
                        result = TracePngContour(fullPath);
                        break;
                }

                result?.Freeze();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[ShapeService] Fehler beim Laden der Form {fullPath}: {ex.Message}");
                result = null;
            }

            GeometryCache[fullPath] = (lastWrite, result);
            return result;
        }

        /// <summary>
        /// Gibt alle verfügbaren Formen (Presets + Dateien im shapes-Ordner) zurück.
        /// </summary>
        public static List<ShapeInfo> GetAvailableShapes()
        {
            // Anzeigenamen der Presets kommen aus der Sprachdatei ("Shape_<Key>")
            var loc = LocalizationService.Instance;
            ShapeInfo Preset(string key, string? path) =>
                new ShapeInfo { Key = key, DisplayName = loc.Get("Shape_" + key), RelativePath = path, IsPreset = true };

            var list = new List<ShapeInfo>
            {
                Preset("default", null),
                Preset("tech_folder", "shapes/tech_folder.png"),
                Preset("diamond", "shapes/diamond.png"),
                Preset("hexagon", "shapes/hexagon.png"),
                Preset("octagon_chamfer", "shapes/octagon_chamfer.png"),
                Preset("plakette", "shapes/plakette.path"),
                Preset("shield", "shapes/shield.path"),
                Preset("slanted_box", "shapes/slanted_box.path")
            };

            var shapesDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "shapes");
            if (Directory.Exists(shapesDir))
            {
                var files = Directory.GetFiles(shapesDir, "*.*")
                    .Where(f =>
                    {
                        var e = Path.GetExtension(f).ToLowerInvariant();
                        return e is ".png" or ".svg" or ".path";
                    });

                foreach (var file in files)
                {
                    var filename = Path.GetFileName(file);
                    var nameWithoutExt = Path.GetFileNameWithoutExtension(file);

                    // Wenn bereits als Preset enthalten, nicht doppelt listen
                    if (list.Any(i => string.Equals(i.Key, nameWithoutExt, StringComparison.OrdinalIgnoreCase)))
                        continue;

                    var cleanName = nameWithoutExt.Replace('_', ' ');
                    var ext = Path.GetExtension(file).ToUpperInvariant().TrimStart('.');
                    list.Add(new ShapeInfo
                    {
                        Key = nameWithoutExt,
                        DisplayName = cleanName,
                        RelativePath = Path.Combine("shapes", filename),
                        IsPreset = false
                    });
                }
            }

            return list;
        }

        #region SVG Parsing

        private static string ReadTextShape(string filePath)
        {
            if (new FileInfo(filePath).Length > MaxTextShapeBytes) throw new InvalidDataException("Formdatei zu groß.");
            return File.ReadAllText(filePath);
        }

        private static Geometry? LoadGeometryFromSvg(string filePath)
        {
            var content = ReadTextShape(filePath);

            // Suche nach path d="..."
            var match = Regex.Match(content, @"<path[^>]*\sd=[""']([^""']+)[""']", RegexOptions.IgnoreCase, RegexTimeout);
            if (match.Success)
            {
                var d = match.Groups[1].Value;
                return Geometry.Parse(d);
            }

            // Suche nach polygon points="..."
            var polyMatch = Regex.Match(content, @"<polygon[^>]*\spoints=[""']([^""']+)[""']", RegexOptions.IgnoreCase, RegexTimeout);
            if (polyMatch.Success)
            {
                var pointsStr = polyMatch.Groups[1].Value.Trim();
                var parts = Regex.Split(pointsStr, @"[\s,]+", RegexOptions.None, RegexTimeout).Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => double.Parse(p, System.Globalization.CultureInfo.InvariantCulture)).ToList(); // SVG nutzt immer "." als Dezimaltrenner
                if (parts.Count >= 6)
                {
                    var streamGeom = new StreamGeometry();
                    using (var ctx = streamGeom.Open())
                    {
                        ctx.BeginFigure(new WpfPoint(parts[0], parts[1]), true, true);
                        var ptList = new List<WpfPoint>();
                        for (int i = 2; i < parts.Count - 1; i += 2)
                        {
                            ptList.Add(new WpfPoint(parts[i], parts[i + 1]));
                        }
                        ctx.PolyLineTo(ptList, true, false);
                    }
                    return streamGeom;
                }
            }

            return null;
        }

        #endregion

        #region PNG Alpha Contour Tracer

        /// <summary>
        /// Analysiert eine PNG-Datei und extrahiert alle Außenkonturen aller separaten Formteile
        /// (Connected Components / Inseln) in ein sauberes, geschlossenes Vektor-Polygon (StreamGeometry).
        /// </summary>
        internal const int MaxTraceSize = 1024;

        /// <summary>
        /// Lädt ein Formbild höchstens <paramref name="maxSide"/> Pixel groß. Die Größe kommt aus dem Dateikopf, dekodiert
        /// wird gleich verkleinert – sonst belegte z.B. ein 12000×8000-Poster als Form beim Laden Hunderte MB.
        /// Zu große Dateien bzw. Pixelzahlen werden abgelehnt (InvalidDataException).
        /// </summary>
        internal static BitmapSource LoadImageDownscaled(string path, int maxSide)
        {
            if (new FileInfo(path).Length > MaxImageShapeBytes) throw new InvalidDataException("Formbild zu groß.");

            int width, height;
            using (var stream = File.OpenRead(path))
            {
                var frame = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                width = frame.PixelWidth;
                height = frame.PixelHeight;
            }
            if (width <= 0 || height <= 0 || (long)width * height > MaxImageShapePixels) throw new InvalidDataException("Formbild zu groß.");

            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.UriSource = new Uri(path, UriKind.Absolute);
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            if (Math.Max(width, height) > maxSide)
            {
                // Nur eine Seite setzen, das Seitenverhältnis bleibt erhalten
                if (width >= height) bitmap.DecodePixelWidth = maxSide;
                else bitmap.DecodePixelHeight = maxSide;
            }
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }

        private static Geometry? TracePngContour(string pngPath)
        {
            // Läuft beim ersten Laden auf dem UI-Thread: sehr große Bilder (4K/8K) verkleinert laden.
            // Die Form wird per Stretch="Fill" auf die Shade-Größe gezogen, die Pixelgröße spielt keine Rolle.
            var source = LoadImageDownscaled(pngPath, MaxTraceSize);

            // In Bgra32 konvertieren für direkten Pixelzugriff
            var converted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            int width = converted.PixelWidth;
            int height = converted.PixelHeight;

            if (width <= 0 || height <= 0) return null;

            int stride = width * 4;
            byte[] pixels = new byte[height * stride];
            converted.CopyPixels(pixels, stride, 0);

            // Alpha-Schwellenwert (z.B. > 30 = sichtbar)
            const byte alphaThreshold = 30;
            bool[] isSolid = new bool[width * height];
            for (int y = 0; y < height; y++)
            {
                int rowOffset = y * stride;
                int gridOffset = y * width;
                for (int x = 0; x < width; x++)
                {
                    isSolid[gridOffset + x] = pixels[rowOffset + x * 4 + 3] >= alphaThreshold;
                }
            }

            bool[] visited = new bool[width * height];
            var allFigures = new List<List<WpfPoint>>();

            int[] dx = { 1, 1, 0, -1, -1, -1, 0, 1 };
            int[] dy = { 0, 1, 1, 1, 0, -1, -1, -1 };

            // Alle Komponenten / Inseln finden
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int startIdx = y * width + x;
                    if (!isSolid[startIdx] || visited[startIdx])
                        continue;

                    // BFS / Flood-Fill: Alle zusammenhängenden Pixel dieser Komponente markieren
                    var compPixels = new List<(int X, int Y)>();
                    var queue = new Queue<(int X, int Y)>();
                    queue.Enqueue((x, y));
                    visited[startIdx] = true;

                    while (queue.Count > 0)
                    {
                        var (cx, cy) = queue.Dequeue();
                        compPixels.Add((cx, cy));

                        for (int i = 0; i < 8; i++)
                        {
                            int nx = cx + dx[i];
                            int ny = cy + dy[i];
                            if (nx >= 0 && nx < width && ny >= 0 && ny < height)
                            {
                                int nIdx = ny * width + nx;
                                if (isSolid[nIdx] && !visited[nIdx])
                                {
                                    visited[nIdx] = true;
                                    queue.Enqueue((nx, ny));
                                }
                            }
                        }
                    }

                    // Rauschen ignorieren
                    if (compPixels.Count < 10)
                        continue;

                    // Außenkontur dieser Komponente abfahren
                    int startX = x;
                    int startY = y;

                    int firstFoundX = -1, firstFoundY = -1;
                    int startDir = -1;

                    for (int i = 0; i < 8; i++)
                    {
                        int nx = startX + dx[i];
                        int ny = startY + dy[i];
                        if (nx >= 0 && nx < width && ny >= 0 && ny < height && isSolid[ny * width + nx])
                        {
                            firstFoundX = nx;
                            firstFoundY = ny;
                            startDir = i;
                            break;
                        }
                    }

                    if (firstFoundX == -1 || startDir == -1)
                        continue;

                    var rawContour = new List<WpfPoint> { new WpfPoint(startX, startY) };
                    int curX = firstFoundX;
                    int curY = firstFoundY;
                    int backtrack = (startDir + 4) % 8;

                    int maxSteps = width * height * 4;
                    int step = 0;

                    while (step++ < maxSteps)
                    {
                        rawContour.Add(new WpfPoint(curX, curY));
                        bool found = false;

                        for (int i = 0; i < 8; i++)
                        {
                            int nd = (backtrack + 1 + i) % 8;
                            int nx = curX + dx[nd];
                            int ny = curY + dy[nd];

                            if (nx >= 0 && nx < width && ny >= 0 && ny < height && isSolid[ny * width + nx])
                            {
                                if (curX == startX && curY == startY && nd == startDir)
                                {
                                    found = true;
                                    goto FinishedFigure;
                                }

                                curX = nx;
                                curY = ny;
                                backtrack = (nd + 4) % 8;
                                found = true;
                                break;
                            }
                        }

                        if (!found) break;
                    }

                FinishedFigure:
                    if (rawContour.Count >= 3)
                    {
                        var simplified = DouglasPeucker(rawContour, 2.0);
                        if (simplified.Count < 3)
                            simplified = rawContour;

                        allFigures.Add(simplified);
                    }
                }
            }

            if (allFigures.Count == 0)
                return null;

            // StreamGeometry aus allen Komponenten/Figuren erzeugen
            var geometry = new StreamGeometry { FillRule = FillRule.Nonzero };
            using (var ctx = geometry.Open())
            {
                foreach (var figure in allFigures)
                {
                    ctx.BeginFigure(figure[0], true, true);
                    if (figure.Count > 1)
                    {
                        ctx.PolyLineTo(figure.Skip(1).ToList(), true, true);
                    }
                }
            }

            return geometry;
        }

        /// <summary>
        /// Douglas-Peucker über Indexbereiche mit eigenem Stack statt Rekursion und Teillisten-Kopien:
        /// lange, verrauschte Konturen dürfen weder den Aufruf-Stack sprengen noch viel Speicher kopieren.
        /// </summary>
        internal static List<WpfPoint> DouglasPeucker(List<WpfPoint> points, double epsilon)
        {
            if (points.Count < 3) return new List<WpfPoint>(points);

            var keep = new bool[points.Count];
            keep[0] = true;
            keep[points.Count - 1] = true;

            var ranges = new Stack<(int Start, int End)>();
            ranges.Push((0, points.Count - 1));

            while (ranges.Count > 0)
            {
                var (start, end) = ranges.Pop();
                if (end - start < 2) continue;

                double maxDist = 0;
                int index = start;
                var p1 = points[start];
                var p2 = points[end];

                for (int i = start + 1; i < end; i++)
                {
                    double dist = PerpendicularDistance(points[i], p1, p2);
                    if (dist > maxDist)
                    {
                        maxDist = dist;
                        index = i;
                    }
                }

                if (maxDist > epsilon)
                {
                    keep[index] = true;
                    ranges.Push((start, index));
                    ranges.Push((index, end));
                }
            }

            var result = new List<WpfPoint>();
            for (int i = 0; i < points.Count; i++)
            {
                if (keep[i]) result.Add(points[i]);
            }
            return result;
        }

        private static double PerpendicularDistance(WpfPoint pt, WpfPoint lineStart, WpfPoint lineEnd)
        {
            double dx = lineEnd.X - lineStart.X;
            double dy = lineEnd.Y - lineStart.Y;
            double mag = Math.Sqrt(dx * dx + dy * dy);
            if (mag < 1e-6)
            {
                return Math.Sqrt((pt.X - lineStart.X) * (pt.X - lineStart.X) + (pt.Y - lineStart.Y) * (pt.Y - lineStart.Y));
            }
            return Math.Abs(dy * pt.X - dx * pt.Y + lineEnd.X * lineStart.Y - lineEnd.Y * lineStart.X) / mag;
        }

        #endregion
    }
}
