using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace DeskShades.Services
{
    /// <summary>
    /// Virtuelle Shell-Objekte des Desktops (Papierkorb, Dieser PC, Netzwerk, Systemsteuerung …). Sie haben keinen
    /// Dateipfad; als TargetPath wird ihr Shell-Analysename gespeichert, z.B. "::{645FF040-5081-101B-9F08-00AA002F954E}".
    /// </summary>
    public static partial class VirtualShellItems
    {
        public const string RecycleBinPath = "::{645FF040-5081-101B-9F08-00AA002F954E}";

        // Desktop-Symbole, die Windows unter "Desktopsymboleinstellungen" anbietet (Benutzerdateien ist ein echter Ordner)
        private static readonly string[] KnownDesktopItems =
        {
            RecycleBinPath,
            "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", // Dieser PC
            "::{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}", // Netzwerk
            "::{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}", // Systemsteuerung
        };

        // Nur reine Namespace-Ordner ("::{GUID}" bzw. verschachtelt "::{GUID}\::{GUID}"), keine Elemente darin
        // (z.B. Dateien auf einem Smartphone), die ohne das Gerät nicht mehr erreichbar wären.
        [GeneratedRegex(@"^::\{[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}(\\::\{[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\})*$")]
        private static partial Regex VirtualPathRegex();

        public static bool IsVirtual(string? path) => !string.IsNullOrEmpty(path) && VirtualPathRegex().IsMatch(path);

        public static bool IsRecycleBin(string? path) => string.Equals(path, RecycleBinPath, StringComparison.OrdinalIgnoreCase);

        /// <summary>Argument für explorer.exe bzw. ShellExecute, das das Objekt öffnet.</summary>
        public static string GetLaunchTarget(string path) => "shell:" + path;

        /// <summary>Anzeigename wie auf dem Desktop (z.B. "Papierkorb"), oder null, wenn das Objekt unbekannt ist.</summary>
        public static string? GetDisplayName(string path)
        {
            if (SHParseDisplayName(path, IntPtr.Zero, out var pidl, 0, out _) != 0 || pidl == IntPtr.Zero) return null;
            try
            {
                return GetName(pidl, SIGDN_NORMALDISPLAY);
            }
            finally
            {
                Marshal.FreeCoTaskMem(pidl);
            }
        }

        /// <summary>Anzeigename → Analysename für die virtuellen Desktop-Symbole.</summary>
        public static IEnumerable<KeyValuePair<string, string>> GetKnownDesktopItems()
        {
            foreach (var path in KnownDesktopItems)
            {
                var name = GetDisplayName(path);
                if (!string.IsNullOrEmpty(name)) yield return new(name, path);
            }
        }

        public static bool IsRecycleBinEmpty()
        {
            var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
            return SHQueryRecycleBin(null, ref info) != 0 || info.i64NumItems == 0;
        }

        /// <summary>
        /// Verschiebt Dateien/Ordner in den Papierkorb (mit Rückgängig, Rückfrage je nach Explorer-Einstellung).
        /// Liefert false, wenn abgebrochen wurde oder ein Fehler auftrat.
        /// </summary>
        public static bool MoveToRecycleBin(IReadOnlyCollection<string> paths, IntPtr ownerHwnd)
            => DeleteFiles(paths, ownerHwnd, FOF_ALLOWUNDO);

        /// <summary>Löscht Dateien/Ordner endgültig (wie Umschalt+Entf im Explorer, mit dessen Rückfrage).</summary>
        public static bool DeletePermanently(IReadOnlyCollection<string> paths, IntPtr ownerHwnd)
            => DeleteFiles(paths, ownerHwnd, 0);

        private static bool DeleteFiles(IReadOnlyCollection<string> paths, IntPtr ownerHwnd, ushort flags)
        {
            if (paths.Count == 0) return false;
            var op = new SHFILEOPSTRUCT
            {
                hwnd = ownerHwnd,
                wFunc = FO_DELETE,
                // Doppelt nullterminierte Liste
                pFrom = string.Join("\0", paths) + "\0\0",
                fFlags = flags,
            };
            bool done = SHFileOperation(ref op) == 0 && !op.fAnyOperationsAborted;
            if (done) NotifyRecycleBinMayHaveChanged();
            return done;
        }

        /// <summary>
        /// DeskShades hat etwas in den Papierkorb gelegt oder herausgeholt. Die Füllstandsabfrage läuft sonst nur
        /// selten (sie liest die Papierkörbe aller Laufwerke) – so springt das Papierkorb-Icon trotzdem sofort um.
        /// Kann von jedem Thread kommen.
        /// </summary>
        public static event Action? RecycleBinMayHaveChanged;

        public static void NotifyRecycleBinMayHaveChanged() => RecycleBinMayHaveChanged?.Invoke();

        /// <summary>Ein per Drag &amp; Drop angebotenes Shell-Element.</summary>
        /// <param name="Path">Dateipfad oder (bei virtuellen Objekten) Analysename</param>
        /// <param name="FromDesktop">Liegt direkt auf dem Desktop (Ordnerinhalt oder Desktop-Symbol)</param>
        public record DroppedShellItem(string Path, bool IsFileSystem, bool FromDesktop);

        /// <summary>
        /// Liest das Format "Shell IDList Array" (CIDA), das Explorer bei jedem Drag mitliefert – auch für
        /// virtuelle Objekte ohne Dateipfad, für die es kein FileDrop gibt. null, wenn nicht vorhanden.
        /// </summary>
        public static List<DroppedShellItem>? ReadDroppedItems(System.Windows.IDataObject data)
        {
            try
            {
                if (!data.GetDataPresent(ShellIdListFormat) || data.GetData(ShellIdListFormat) is not MemoryStream stream) return null;
                var bytes = stream.ToArray();
                if (bytes.Length < 8) return null;

                int count = BitConverter.ToInt32(bytes, 0);
                // long: 4 * (count + 2) läuft bei großem count sonst über
                if (count <= 0 || count > MaxDroppedItems || bytes.Length < 4L * (count + 2)) return null;

                var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
                try
                {
                    var basePtr = handle.AddrOfPinnedObject();
                    int OffsetAt(int i) => BitConverter.ToInt32(bytes, 4 + 4 * i);

                    int parentOffset = OffsetAt(0);
                    if (!IsValidIdList(bytes, parentOffset)) return null;
                    var parent = basePtr + parentOffset;
                    // Leere ID-Liste (nur das abschließende 0-Feld) = Desktop-Wurzel
                    bool parentIsDesktop = BitConverter.ToUInt16(bytes, parentOffset) == 0;

                    var result = new List<DroppedShellItem>();
                    for (int i = 0; i < count; i++)
                    {
                        int childOffset = OffsetAt(i + 1);
                        if (!IsValidIdList(bytes, childOffset)) continue;

                        var absolute = ILCombine(parent, basePtr + childOffset);
                        if (absolute == IntPtr.Zero) continue;
                        try
                        {
                            var name = GetName(absolute, SIGDN_DESKTOPABSOLUTEPARSING);
                            if (string.IsNullOrEmpty(name)) continue;

                            // SHGFI_ATTR_SPECIFIED: nur das angefragte Attribut ermitteln (schnell, kein Laufwerkszugriff)
                            var info = new SHFILEINFO { dwAttributes = SFGAO_FILESYSTEM };
                            bool isFileSystem = SHGetFileInfo(absolute, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), SHGFI_PIDL | SHGFI_ATTRIBUTES | SHGFI_ATTR_SPECIFIED) != IntPtr.Zero
                                && (info.dwAttributes & SFGAO_FILESYSTEM) != 0;

                            result.Add(new DroppedShellItem(name, isFileSystem, parentIsDesktop));
                        }
                        finally
                        {
                            ILFree(absolute);
                        }
                    }
                    return result;
                }
                finally
                {
                    handle.Free();
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to read shell id list: {ex.Message}");
                return null;
            }
        }

        public const string ShellIdListFormat = "Shell IDList Array";

        private const int MaxDroppedItems = 10000;

        /// <summary>
        /// Prüft eine ID-Liste im Puffer, bevor sie an die Shell geht: jedes Element (cb ≥ 2) muss vollständig im
        /// Puffer liegen und die Liste mit einem 0-Feld enden. Sonst läsen ILCombine/SHGetNameFromIDList über das
        /// Pufferende hinaus – Daten kommen von beliebigen Programmen per Drag &amp; Drop.
        /// </summary>
        internal static bool IsValidIdList(byte[] bytes, int offset)
        {
            if (offset < 0) return false;
            long pos = offset;
            while (pos + 2 <= bytes.Length)
            {
                ushort cb = BitConverter.ToUInt16(bytes, (int)pos);
                if (cb == 0) return true;
                if (cb < 2 || pos + cb > bytes.Length) return false;
                pos += cb;
            }
            return false;
        }

        private static string? GetName(IntPtr pidl, uint sigdn)
        {
            if (SHGetNameFromIDList(pidl, sigdn, out var namePtr) != 0 || namePtr == IntPtr.Zero) return null;
            try
            {
                return Marshal.PtrToStringUni(namePtr);
            }
            finally
            {
                Marshal.FreeCoTaskMem(namePtr);
            }
        }

        private const uint SIGDN_NORMALDISPLAY = 0x00000000;
        private const uint SIGDN_DESKTOPABSOLUTEPARSING = 0x80028000;
        private const uint SFGAO_FILESYSTEM = 0x40000000;
        private const uint SHGFI_PIDL = 0x000000008;
        private const uint SHGFI_ATTRIBUTES = 0x000000800;
        private const uint SHGFI_ATTR_SPECIFIED = 0x000020000;
        private const uint FO_DELETE = 0x0003;
        private const ushort FOF_ALLOWUNDO = 0x0040;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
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

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd;
            public uint wFunc;
            public string pFrom;
            public string? pTo;
            public ushort fFlags;
            [MarshalAs(UnmanagedType.Bool)]
            public bool fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string? lpszProgressTitle;
        }

        // Unter 64 Bit ohne Packing (natürliche Ausrichtung)
        [StructLayout(LayoutKind.Sequential)]
        private struct SHQUERYRBINFO
        {
            public int cbSize;
            public long i64Size;
            public long i64NumItems;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHParseDisplayName(string name, IntPtr bindingContext, out IntPtr pidl, uint sfgaoIn, out uint sfgaoOut);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHGetNameFromIDList(IntPtr pidl, uint sigdnName, out IntPtr ppszName);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SHGetFileInfo(IntPtr pidl, uint fileAttributes, ref SHFILEINFO info, uint cbFileInfo, uint flags);

        [DllImport("shell32.dll")]
        private static extern IntPtr ILCombine(IntPtr pidl1, IntPtr pidl2);

        [DllImport("shell32.dll")]
        private static extern void ILFree(IntPtr pidl);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHFileOperation(ref SHFILEOPSTRUCT op);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHQueryRecycleBin(string? rootPath, ref SHQUERYRBINFO info);
    }
}
