using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DeskShades.Services
{
    public static class IconExtractorService
    {
        // Größe, in der die Shell-Vorschau angefordert wird - 256px Jumbo für gestochen scharfe
        // Vorschauen auch bei 300% Skalierung im Shade.
        private const int ThumbnailRequestSize = 256;

        [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [ComImport]
        private interface IShellItemImageFactory
        {
            void GetImage(NativeSize size, SIIGBF flags, out IntPtr phbm);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeSize
        {
            public int cx;
            public int cy;
        }

        [Flags]
        private enum SIIGBF
        {
            ResizeToFit = 0x00,
            BiggerSizeOk = 0x01,
            MemoryOnly = 0x02,
            IconOnly = 0x04,
            ThumbnailOnly = 0x08,
            InCacheOnly = 0x10,
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHCreateItemFromParsingName(
            string path,
            IntPtr pbc,
            ref Guid riid,
            [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory ppv);

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeleteObject(IntPtr hObject);

        [DllImport("shell32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
            public string szTypeName;
        }

        private const uint SHGFI_ICON = 0x000000100;
        private const uint SHGFI_LARGEICON = 0x000000000;
        private const uint SHGFI_USEFILEATTRIBUTES = 0x000000010;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        /// <summary>
        /// Liefert dieselbe Vorschau, die auch der echte Windows-Desktop/Explorer anzeigen würde:
        /// für Bilder, Videos, PDFs, Office-Dokumente etc. den tatsächlichen Inhalts-Thumbnail
        /// (per Shell-<c>IShellItemImageFactory</c>), sonst automatisch das generische Datei-typ-Icon.
        /// Bei hideShortcutArrows = true wird für .lnk-Dateien das Original-Icon des Ziels ohne Verknüpfungspfeil geladen.
        /// </summary>
        public static ImageSource? GetFileIcon(string filePath, bool hideShortcutArrows = false)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return null;

            string effectivePath = filePath;
            if (hideShortcutArrows && filePath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    string? target = ResolveShortcutTarget(filePath);
                    if (!string.IsNullOrWhiteSpace(target) && (File.Exists(target) || Directory.Exists(target)))
                    {
                        effectivePath = target;
                    }
                }
                catch { }
            }

            return GetShellThumbnail(effectivePath) ?? GetShellTypeIcon(effectivePath);
        }

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        private class ShellLinkCoClass { }

        // Nur die ersten Methoden der Vtable werden genutzt - Reihenfolge muss der Deklaration in ShObjIdl.h entsprechen.
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        private interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);
        }

        /// <summary>
        /// Liest das Ziel einer .lnk-Datei direkt über IShellLinkW (statt pro Aufruf eine WScript.Shell-
        /// Instanz per late binding zu erzeugen). COM-Objekt wird auch im Fehlerfall freigegeben.
        /// </summary>
        private static string? ResolveShortcutTarget(string shortcutPath)
        {
            object? link = null;
            try
            {
                link = new ShellLinkCoClass();
                ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Load(shortcutPath, 0 /* STGM_READ */);
                var sb = new System.Text.StringBuilder(260);
                ((IShellLinkW)link).GetPath(sb, sb.Capacity, IntPtr.Zero, 0);
                var target = sb.ToString();
                return string.IsNullOrWhiteSpace(target) ? null : target;
            }
            catch
            {
                return null;
            }
            finally
            {
                if (link != null) Marshal.FinalReleaseComObject(link);
            }
        }

        // ---- Asynchrones Laden --------------------------------------------------------------------
        // Thumbnails (256 px, ggf. Video/PDF-Rendering, Netzwerkpfade) blockierten den Start, weil jedes
        // Item im Konstruktor synchron geladen wurde. Jetzt: ein STA-Worker (Shell-COM braucht STA) plus
        // Cache je Pfad; das Ergebnis ist eingefroren und darf daher im UI-Thread verwendet werden.

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string path, bool hideArrows), ImageSource?> _cache = new();

        // Der Worker braucht eine echte Nachrichtenschleife (Dispatcher): manche Vorschaubilder (z.B. für
        // .url-Verknüpfungen) erzeugt die Shell über Out-of-Process-Provider bzw. asynchron und liefert
        // ohne Message-Pump nur ein Platzhalter-Icon im Rahmen.
        private static readonly Lazy<System.Windows.Threading.Dispatcher> _workerDispatcher = new(() =>
        {
            System.Windows.Threading.Dispatcher? dispatcher = null;
            using var ready = new System.Threading.ManualResetEventSlim(false);
            var thread = new System.Threading.Thread(() =>
            {
                dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
                ready.Set();
                System.Windows.Threading.Dispatcher.Run();
            })
            {
                IsBackground = true,
                Name = "DeskShades.IconLoader"
            };
            thread.SetApartmentState(System.Threading.ApartmentState.STA);
            thread.Start();
            ready.Wait();
            return dispatcher!;
        });

        /// <summary>
        /// Lädt das Icon im Hintergrund und ruft onLoaded im UI-Thread auf. Bei einem Cache-Treffer sofort.
        /// forceReload umgeht den Cache (z.B. nach Umbenennen oder geänderter Pfeil-Einstellung).
        /// </summary>
        public static void GetFileIconAsync(string filePath, bool hideShortcutArrows, Action<ImageSource?> onLoaded, bool forceReload = false)
        {
            var key = (filePath ?? string.Empty, hideShortcutArrows);
            if (!forceReload && _cache.TryGetValue(key, out var cached))
            {
                onLoaded(cached);
                return;
            }

            var uiDispatcher = System.Windows.Application.Current?.Dispatcher;
            _workerDispatcher.Value.BeginInvoke(() =>
            {
                ImageSource? image = null;
                try { image = GetFileIcon(key.Item1, hideShortcutArrows); } catch { }
                _cache[key] = image;
                uiDispatcher?.BeginInvoke(() => onLoaded(image), System.Windows.Threading.DispatcherPriority.Background);
            }, System.Windows.Threading.DispatcherPriority.Background);
        }

        // Dateitypen, deren Darstellung ein Icon ist (kein Inhalts-Vorschaubild)
        private static readonly string[] IconOnlyExtensions = { ".url", ".website", ".lnk", ".exe", ".ico", ".appref-ms", ".msi", ".bat", ".cmd" };

        private static bool IsIconOnlyType(string path) =>
            VirtualShellItems.IsVirtual(path) ||
            !Directory.Exists(path) && Array.Exists(IconOnlyExtensions, e => e.Equals(Path.GetExtension(path), StringComparison.OrdinalIgnoreCase));

        // Größe für Icons, die im 256-px-Bild nur einen kleinen Teil belegen (übliche größte ICO-Stufe)
        private const int SmallIconFallbackSize = 48;

        private static BitmapSource? RenderImage(IShellItemImageFactory factory, int size, SIIGBF flags)
        {
            factory.GetImage(new NativeSize { cx = size, cy = size }, flags, out var hBitmap);
            if (hBitmap == IntPtr.Zero) return null;

            try
            {
                var imageSource = Imaging.CreateBitmapSourceFromHBitmap(
                    hBitmap,
                    IntPtr.Zero,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                imageSource.Freeze();
                return imageSource;
            }
            finally
            {
                DeleteObject(hBitmap);
            }
        }

        /// <summary>Anteil vollständig transparenter Pixel (0..1).</summary>
        private static double TransparentShare(BitmapSource image)
        {
            var bgra = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            int w = bgra.PixelWidth, h = bgra.PixelHeight;
            if (w == 0 || h == 0) return 0;

            var pixels = new byte[w * h * 4];
            bgra.CopyPixels(pixels, w * 4, 0);
            int transparent = 0;
            for (int i = 3; i < pixels.Length; i += 4)
            {
                if (pixels[i] == 0) transparent++;
            }
            return (double)transparent / (w * h);
        }

        private static ImageSource? GetShellThumbnail(string filePath)
        {
            if (!File.Exists(filePath) && !Directory.Exists(filePath) && !VirtualShellItems.IsVirtual(filePath)) return null;

            try
            {
                var iid = typeof(IShellItemImageFactory).GUID;
                if (SHCreateItemFromParsingName(filePath, IntPtr.Zero, ref iid, out var factory) != 0 || factory == null)
                {
                    return null;
                }

                try
                {
                    // Für Inhalte (Bilder, Videos, PDFs ...) entscheidet die Shell wie Explorer: echter
                    // Thumbnail wenn vorhanden, sonst Typ-Icon. Für Verknüpfungen/Programme das Icon selbst.
                    bool iconType = IsIconOnlyType(filePath);
                    var flags = iconType ? SIIGBF.IconOnly : SIIGBF.ResizeToFit;
                    var image = RenderImage(factory, ThumbnailRequestSize, flags);

                    // Hat das Icon selbst nur z.B. 48 px (typisch für Steam-.url-Icons), liefert die Shell bei
                    // 256 px ein fast leeres Bild mit dem kleinen Icon in der Mitte und einem dünnen Rahmen -
                    // im Shade auf 32 px verkleinert bleibt davon nur ein Punkt im dunklen Kasten. Dann das Icon
                    // in seiner echten Größe holen, damit es die Fläche ausfüllt.
                    if (iconType && image != null && TransparentShare(image) > 0.6)
                    {
                        image = RenderImage(factory, SmallIconFallbackSize, flags) ?? image;
                    }
                    return image;
                }
                finally
                {
                    Marshal.ReleaseComObject(factory);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error extracting shell thumbnail: {ex.Message}");
                return null;
            }
        }

        private static ImageSource? GetShellTypeIcon(string filePath)
        {
            try
            {
                var shinfo = new SHFILEINFO();
                var flags = SHGFI_ICON | SHGFI_LARGEICON;

                if (!File.Exists(filePath) && !Directory.Exists(filePath))
                {
                    flags |= SHGFI_USEFILEATTRIBUTES;
                }

                var res = SHGetFileInfo(filePath, 0, ref shinfo, (uint)Marshal.SizeOf(shinfo), flags);
                if (res != IntPtr.Zero && shinfo.hIcon != IntPtr.Zero)
                {
                    try
                    {
                        var imageSource = Imaging.CreateBitmapSourceFromHIcon(
                            shinfo.hIcon,
                            Int32Rect.Empty,
                            BitmapSizeOptions.FromEmptyOptions());
                        imageSource.Freeze();
                        return imageSource;
                    }
                    finally
                    {
                        DestroyIcon(shinfo.hIcon);
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error extracting icon: {ex.Message}");
            }

            return null;
        }
    }
}

