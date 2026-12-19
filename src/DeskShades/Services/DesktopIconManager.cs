using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace DeskShades.Services
{
    public class DesktopIconInfo
    {
        public int Index { get; set; }
        public string Name { get; set; } = string.Empty;

        /// <summary>Position im Client-Bereich des Desktop-ListViews (Pixel, für LVM_SETITEMPOSITION).</summary>
        public System.Drawing.Point Position { get; set; }

        /// <summary>
        /// Position in physischen Bildschirmkoordinaten. Weicht von Position ab, sobald ein Monitor
        /// links/oberhalb des Hauptmonitors liegt (der ListView beginnt dann bei negativen Koordinaten).
        /// </summary>
        public System.Drawing.Point ScreenPosition { get; set; }
    }

    public static class DesktopIconManager
    {
        private const uint LVM_FIRST = 0x1000;
        private const uint LVM_GETITEMCOUNT = LVM_FIRST + 4;
        private const uint LVM_GETITEMTEXTW = LVM_FIRST + 115;
        private const uint LVM_GETITEMPOSITION = LVM_FIRST + 16;
        private const uint LVM_SETITEMPOSITION = LVM_FIRST + 15;

        private const uint PROCESS_VM_OPERATION = 0x0008;
        private const uint PROCESS_VM_READ = 0x0010;
        private const uint PROCESS_VM_WRITE = 0x0020;
        private const uint MEM_COMMIT = 0x1000;
        private const uint MEM_RELEASE = 0x8000;
        private const uint PAGE_READWRITE = 0x0004;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr FindWindow(string lpClassName, string? lpWindowName);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr FindWindowEx(IntPtr parentHandle, IntPtr childAfter, string className, string? windowTitle);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

        private const uint SMTO_ABORTIFHUNG = 0x0002;
        private const uint ExplorerTimeoutMs = 2000;

        /// <summary>
        /// Nachricht an den Desktop-ListView des Explorers. Mit Timeout statt SendMessage: hängt der
        /// Explorer, darf DeskShades (UI-Thread) nicht mit hängen. Liefert bei Timeout -1.
        /// </summary>
        private static IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            return SendMessageTimeout(hWnd, msg, wParam, lParam, SMTO_ABORTIFHUNG, ExplorerTimeoutMs, out var result) == IntPtr.Zero
                ? new IntPtr(-1)
                : result;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr VirtualAllocEx(IntPtr hProcess, IntPtr lpAddress, uint dwSize, uint flAllocationType, uint flProtect);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool VirtualFreeEx(IntPtr hProcess, IntPtr lpAddress, uint dwSize, uint dwFreeType);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ReadProcessMemory(IntPtr hProcess, IntPtr lpBaseAddress, byte[] lpBuffer, uint nSize, out IntPtr lpNumberOfBytesRead);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool WriteProcessMemory(IntPtr hProcess, IntPtr lpBaseAddress, byte[] lpBuffer, uint nSize, out IntPtr lpNumberOfBytesWritten);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        private const int SW_HIDE = 0;
        private const int SW_SHOW = 5;

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool InvalidateRect(IntPtr hWnd, IntPtr lpRect, bool bErase);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UpdateWindow(IntPtr hWnd);

        /// <summary>
        /// LVM_SETITEMPOSITION aktualisiert nur die interne Positions-Angabe des Desktop-ListViews,
        /// löst aber kein Neuzeichnen aus - ohne diesen Aufruf bleibt das Icon optisch an der alten
        /// (oder gar keiner sichtbaren) Stelle hängen, obwohl seine Position korrekt geändert wurde.
        /// </summary>
        private static void ForceRedraw(IntPtr hListView)
        {
            InvalidateRect(hListView, IntPtr.Zero, true);
            UpdateWindow(hListView);
        }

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

        private const uint SHGFI_DISPLAYNAME = 0x000000200;
        private const uint SHGFI_TYPENAME = 0x000000400;

        /// <summary>Dateityp wie in der Explorer-Spalte „Typ“ (z.B. „Textdokument“, „Dateiordner“).</summary>
        public static string GetShellTypeName(string path)
        {
            var shinfo = new SHFILEINFO();
            SHGetFileInfo(path, 0, ref shinfo, (uint)Marshal.SizeOf(shinfo), SHGFI_TYPENAME);
            return shinfo.szTypeName ?? string.Empty;
        }

        /// <summary>
        /// Liefert den Namen, wie ihn der Desktop-ListView anzeigen würde
        /// (z.B. ohne ".lnk", oder ohne Dateiendung wenn "Erweiterungen ausblenden" aktiv ist).
        /// Wird u.a. genutzt, um das passende echte Desktop-Icon zu einem Shade-Item zu finden.
        /// </summary>
        public static string GetShellDisplayName(string path)
        {
            if (VirtualShellItems.IsVirtual(path)) return VirtualShellItems.GetDisplayName(path) ?? path;

            // Kurzzeit-Cache: der Park-Wächter fragt regelmäßig alle Einträge ab. Eine geänderte Explorer-Einstellung
            // „Dateinamenerweiterungen“ wird spätestens nach Ablauf übernommen; Umbenennen ergibt einen neuen Pfad.
            var now = Environment.TickCount64;
            if (now - _displayNameCacheStamp > DisplayNameCacheMs)
            {
                _displayNameCache.Clear();
                _displayNameCacheStamp = now;
            }
            if (_displayNameCache.TryGetValue(path, out var cached)) return cached;

            var shinfo = new SHFILEINFO();
            SHGetFileInfo(path, 0, ref shinfo, (uint)Marshal.SizeOf(shinfo), SHGFI_DISPLAYNAME);
            if (string.IsNullOrEmpty(shinfo.szDisplayName))
            {
                // Nicht cachen: die Datei existiert evtl. noch nicht (z.B. mitten im Verschieben)
                return System.IO.Path.GetFileName(path);
            }
            _displayNameCache[path] = shinfo.szDisplayName;
            return shinfo.szDisplayName;
        }

        private const long DisplayNameCacheMs = 30_000;
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _displayNameCache = new(StringComparer.OrdinalIgnoreCase);
        private static long _displayNameCacheStamp = Environment.TickCount64;

        [StructLayout(LayoutKind.Sequential)]
        private struct LVITEM
        {
            public uint mask;
            public int iItem;
            public int iSubItem;
            public uint state;
            public uint stateMask;
            public IntPtr pszText;
            public int cchTextMax;
            public int iImage;
            public IntPtr lParam;
            public int iIndent;
            public int iGroupId;
            public uint cColumns;
            public IntPtr puColumns;
            public IntPtr piColFmt;
            public int iGroup;
        }

        public static IntPtr GetDesktopListViewHandle()
        {
            IntPtr hDesktop = IntPtr.Zero;

            // 1. Suche über Progman
            IntPtr progman = FindWindow("Progman", null);
            if (progman != IntPtr.Zero)
            {
                IntPtr shellView = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (shellView != IntPtr.Zero)
                {
                    hDesktop = FindWindowEx(shellView, IntPtr.Zero, "SysListView32", null);
                }
            }

            // 2. Suche über WorkerW (Windows 10/11 Wallpaper Layer). Nur WorkerW-Fenster: Auch alte Dateidialoge
            // haben ein SHELLDLL_DefView mit Liste - deren Symbole dürfen nie versteckt oder verschoben werden.
            if (hDesktop == IntPtr.Zero)
            {
                IntPtr worker = IntPtr.Zero;
                while ((worker = FindWindowEx(IntPtr.Zero, worker, "WorkerW", null)) != IntPtr.Zero)
                {
                    IntPtr shellView = FindWindowEx(worker, IntPtr.Zero, "SHELLDLL_DefView", null);
                    if (shellView == IntPtr.Zero) continue;
                    hDesktop = FindWindowEx(shellView, IntPtr.Zero, "SysListView32", null);
                    if (hDesktop != IntPtr.Zero) break;
                }
            }

            return hDesktop;
        }

        /// <summary>
        /// Windows-Einstellung „Desktopsymbole anzeigen“ (Rechtsklick auf den Desktop → Ansicht) ist ausgeschaltet.
        /// Dann zeigen nur noch die Shades Icons – DeskShades darf die Symbole nie wieder einschalten.
        /// </summary>
        public static bool AreIconsHiddenByWindows()
        {
            try
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
                return key?.GetValue("HideIcons") is int value && value != 0;
            }
            catch
            {
                return false;
            }
        }

        public static void SetDesktopIconsVisibility(bool visible)
        {
            if (visible && AreIconsHiddenByWindows()) return;

            var hListView = GetDesktopListViewHandle();
            if (hListView != IntPtr.Zero)
            {
                ShowWindow(hListView, visible ? SW_SHOW : SW_HIDE);
            }
        }

        public static List<DesktopIconInfo> GetAllDesktopIcons()
        {
            var result = new List<DesktopIconInfo>();
            var hListView = GetDesktopListViewHandle();
            if (hListView == IntPtr.Zero) return result;

            var clientOrigin = new NativePoint();
            ClientToScreen(hListView, ref clientOrigin);

            using var reader = ListViewReader.Open(hListView);
            if (reader == null) return result;
            for (int i = 0; i < reader.Count; i++)
            {
                if (!reader.TryReadPosition(i, out var pos)) continue;
                if (!reader.TryReadName(i, out var name)) continue;
                result.Add(new DesktopIconInfo
                {
                    Index = i,
                    Name = name,
                    Position = pos,
                    ScreenPosition = new System.Drawing.Point(pos.X + clientOrigin.X, pos.Y + clientOrigin.Y)
                });
            }
            return result;
        }

        /// <summary>
        /// Liest Namen und Positionen der Desktop-Icons aus dem Explorer-Prozess (Fremdpuffer per VirtualAllocEx,
        /// weil LVM_GETITEM* nur Zeiger in den Adressraum des ListViews annimmt).
        /// </summary>
        private sealed class ListViewReader : IDisposable
        {
            // Getrennte Bereiche im Fremdpuffer: schlägt eine Nachricht fehl, darf kein Rest aus dem
            // vorherigen Durchlauf (z.B. LVITEM.mask/iItem) als Position oder Name gelesen werden.
            private const int PointOffset = 0, LviOffset = 16, TextOffset = 128, TextChars = 260;
            private const uint BufferSize = 1024;

            private readonly IntPtr _hListView, _hProcess, _buffer;
            private readonly int _lviSize = Marshal.SizeOf<LVITEM>();
            private readonly byte[] _emptyText = new byte[TextChars * 2];

            public int Count { get; }

            private ListViewReader(IntPtr hListView, IntPtr hProcess, IntPtr buffer, int count)
            {
                _hListView = hListView;
                _hProcess = hProcess;
                _buffer = buffer;
                Count = count;
            }

            public static ListViewReader? Open(IntPtr hListView)
            {
                int count = (int)SendMessage(hListView, LVM_GETITEMCOUNT, IntPtr.Zero, IntPtr.Zero);
                if (count <= 0 || LviOffset + Marshal.SizeOf<LVITEM>() > TextOffset) return null;

                GetWindowThreadProcessId(hListView, out uint processId);
                IntPtr hProcess = OpenProcess(PROCESS_VM_OPERATION | PROCESS_VM_READ | PROCESS_VM_WRITE, false, processId);
                if (hProcess == IntPtr.Zero) return null;
                IntPtr buffer = VirtualAllocEx(hProcess, IntPtr.Zero, BufferSize, MEM_COMMIT, PAGE_READWRITE);
                if (buffer == IntPtr.Zero)
                {
                    CloseHandle(hProcess);
                    return null;
                }
                return new ListViewReader(hListView, hProcess, buffer, count);
            }

            /// <summary>LVM_GETITEMPOSITION liefert FALSE bei Fehler, -1 bei Timeout.</summary>
            public bool TryReadPosition(int index, out System.Drawing.Point position)
            {
                position = default;
                IntPtr remotePoint = _buffer + PointOffset;
                var posResult = SendMessage(_hListView, LVM_GETITEMPOSITION, (IntPtr)index, remotePoint);
                if (posResult == IntPtr.Zero || posResult == new IntPtr(-1)) return false;

                byte[] pointBytes = new byte[8];
                if (!ReadProcessMemory(_hProcess, remotePoint, pointBytes, 8, out _)) return false;
                position = new System.Drawing.Point(BitConverter.ToInt32(pointBytes, 0), BitConverter.ToInt32(pointBytes, 4));
                return true;
            }

            public bool TryReadName(int index, out string name)
            {
                name = string.Empty;
                IntPtr remoteLvi = _buffer + LviOffset;
                IntPtr remoteText = _buffer + TextOffset;
                var lvi = new LVITEM
                {
                    mask = 0x0001, // LVIF_TEXT
                    iItem = index,
                    iSubItem = 0,
                    pszText = remoteText,
                    cchTextMax = TextChars
                };

                byte[] lviBytes = new byte[_lviSize];
                IntPtr ptr = Marshal.AllocHGlobal(lviBytes.Length);
                Marshal.StructureToPtr(lvi, ptr, false);
                Marshal.Copy(ptr, lviBytes, 0, lviBytes.Length);
                Marshal.FreeHGlobal(ptr);

                // Textpuffer leeren, damit bei einem Fehler nicht der Name des vorherigen Icons stehen bleibt
                if (!WriteProcessMemory(_hProcess, remoteText, _emptyText, (uint)_emptyText.Length, out _)) return false;
                if (!WriteProcessMemory(_hProcess, remoteLvi, lviBytes, (uint)lviBytes.Length, out _)) return false;
                if (SendMessage(_hListView, LVM_GETITEMTEXTW, (IntPtr)index, remoteLvi) == new IntPtr(-1)) return false;

                byte[] textBytes = new byte[TextChars * 2];
                if (!ReadProcessMemory(_hProcess, remoteText, textBytes, (uint)textBytes.Length, out _)) return false;
                name = Encoding.Unicode.GetString(textBytes).Split('\0')[0];
                return name.Length > 0;
            }

            public void Dispose()
            {
                VirtualFreeEx(_hProcess, _buffer, 0, MEM_RELEASE);
                CloseHandle(_hProcess);
            }
        }

        private const uint LVM_HITTEST = LVM_FIRST + 18;

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ScreenToClient(IntPtr hWnd, ref NativePoint lpPoint);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ClientToScreen(IntPtr hWnd, ref NativePoint lpPoint);

        /// <summary>
        /// Rechnet einen Punkt in physischen Bildschirmkoordinaten in ListView-Client-Koordinaten um
        /// (die Einheit von LVM_SETITEMPOSITION).
        /// </summary>
        public static System.Drawing.Point ScreenToListViewClient(int screenX, int screenY)
        {
            var pt = new NativePoint { X = screenX, Y = screenY };
            var hListView = GetDesktopListViewHandle();
            if (hListView != IntPtr.Zero) ScreenToClient(hListView, ref pt);
            return new System.Drawing.Point(pt.X, pt.Y);
        }

        /// <summary>
        /// Prüft per LVM_HITTEST, ob an der Bildschirmposition ein (sichtbares) Desktop-Icon liegt.
        /// Wird genutzt, damit ein Doppelklick auf ein Icon (Datei öffnen) nicht die Shades ausblendet.
        /// </summary>
        public static bool IsIconAtScreenPoint(int screenX, int screenY)
        {
            var hListView = GetDesktopListViewHandle();
            // Bei ausgeblendeten Desktop-Icons (Quick-Hide) muss der Doppelklick überall zum Einblenden taugen
            if (hListView == IntPtr.Zero || !IsWindowVisible(hListView)) return false;

            var pt = new NativePoint { X = screenX, Y = screenY };
            if (!ScreenToClient(hListView, ref pt)) return false;

            GetWindowThreadProcessId(hListView, out uint processId);
            IntPtr hProcess = OpenProcess(PROCESS_VM_OPERATION | PROCESS_VM_READ | PROCESS_VM_WRITE, false, processId);
            if (hProcess == IntPtr.Zero) return false;

            try
            {
                // LVHITTESTINFO: POINT pt; UINT flags; int iItem; int iSubItem; int iGroup
                const uint size = 24;
                IntPtr remote = VirtualAllocEx(hProcess, IntPtr.Zero, size, MEM_COMMIT, PAGE_READWRITE);
                if (remote == IntPtr.Zero) return false;
                try
                {
                    var buffer = new byte[size];
                    BitConverter.GetBytes(pt.X).CopyTo(buffer, 0);
                    BitConverter.GetBytes(pt.Y).CopyTo(buffer, 4);
                    if (!WriteProcessMemory(hProcess, remote, buffer, size, out _)) return false;

                    int index = (int)SendMessage(hListView, LVM_HITTEST, IntPtr.Zero, remote);
                    return index >= 0;
                }
                finally
                {
                    VirtualFreeEx(hProcess, remote, 0, MEM_RELEASE);
                }
            }
            finally
            {
                CloseHandle(hProcess);
            }
        }

        /// <summary>
        /// Verschiebt ein vorher gelesenes Icon. Der Index kann inzwischen veraltet sein (z.B. neue Datei auf dem
        /// Desktop) – deshalb wird der Name am Index geprüft und das Icon sonst per Namen neu gesucht.
        /// </summary>
        public static void SetIconPosition(DesktopIconInfo icon, int x, int y)
        {
            var hListView = GetDesktopListViewHandle();
            if (hListView == IntPtr.Zero) return;

            int index = icon.Index;
            using (var reader = ListViewReader.Open(hListView))
            {
                if (reader == null) return;
                if (!reader.TryReadName(index, out var current) || !string.Equals(current, icon.Name, StringComparison.OrdinalIgnoreCase))
                {
                    index = -1;
                    for (int i = 0; i < reader.Count; i++)
                    {
                        if (reader.TryReadName(i, out var name) && string.Equals(name, icon.Name, StringComparison.OrdinalIgnoreCase))
                        {
                            index = i;
                            break;
                        }
                    }
                    if (index < 0) return;
                }
            }

            IntPtr lParam = (IntPtr)((y << 16) | (x & 0xFFFF));
            SendMessage(hListView, LVM_SETITEMPOSITION, (IntPtr)index, lParam);
            ForceRedraw(hListView);
        }

        public static void SetIconPositionByName(string name, int x, int y)
        {
            var icons = GetAllDesktopIcons();
            var icon = icons.Find(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase));
            if (icon != null)
            {
                SetIconPosition(icon, x, y);
            }
        }

        // Frühere Park-Position weit außerhalb jedes Monitors. Neuere Explorer-Versionen (gesehen unter Windows 11
        // 25H2) klemmen solche Positionen an den Rand der Desktop-Ansicht - das Icon landet dann sichtbar oben links.
        // Bleibt nur noch Rückfall, wenn es keinen unsichtbaren Bereich gibt (siehe FindHiddenSpot).
        private const int ParkedX = -32000;
        private const int ParkedY = -32000;

        private const uint LVM_GETITEMSPACING = LVM_FIRST + 51;

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo
        {
            public int cbSize;
            public NativeRect rcMonitor;
            public NativeRect rcWork;
            public uint dwFlags;
        }

        private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, ref NativeRect rect, IntPtr data);

        [DllImport("user32.dll")]
        private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

        [DllImport("user32.dll")]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfo info);

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr hWnd, out NativeRect rect);

        [DllImport("user32.dll")]
        private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr dpiContext);

        private static readonly IntPtr DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = new(-4);

        /// <summary>
        /// Momentaufnahme für das Parken: Ursprung der Desktop-Ansicht, Monitore und das Versteck – alles in
        /// physischen Pixeln. DeskShades ist nur System-DPI-aware; ohne den Wechsel auf Per-Monitor-Koordinaten
        /// wären Monitore mit anderer Skalierung (z.B. ein Hochkant-Monitor mit 175 %) falsch vermessen.
        /// </summary>
        private sealed class ParkContext
        {
            public NativePoint Origin;
            public List<NativeRect> Monitors = new();
            public System.Drawing.Size IconFootprint;

            /// <summary>
            /// Unsichtbare Rasterplätze in ListView-Client-Koordinaten, am weitesten von allen Monitoren entfernte
            /// zuerst. Jedes Icon braucht einen eigenen Platz: liegt schon eines dort, sucht Explorer den nächsten
            /// freien Platz nur auf den sichtbaren Monitoren und das Icon taucht wieder auf.
            /// </summary>
            public List<System.Drawing.Point> HiddenSlots = new();

            /// <summary>Positionen bereits versteckter Icons (belegte Plätze).</summary>
            public List<System.Drawing.Point> Occupied = new();

            public bool HasHiddenArea => HiddenSlots.Count > 0;

            /// <summary>Nächster freier unsichtbarer Platz, oder null, wenn keiner (mehr) frei ist.</summary>
            public System.Drawing.Point? TakeFreeSlot()
            {
                foreach (var slot in HiddenSlots)
                {
                    bool taken = Occupied.Exists(o =>
                        Math.Abs(o.X - slot.X) < IconFootprint.Width / 2 && Math.Abs(o.Y - slot.Y) < IconFootprint.Height / 2);
                    if (taken) continue;
                    Occupied.Add(slot);
                    return slot;
                }
                return null;
            }

            /// <summary>Liegt ein Icon (ListView-Koordinaten) auf keinem Monitor, ist es versteckt.</summary>
            public bool IsHidden(System.Drawing.Point clientPos)
            {
                if (clientPos.X <= ParkedX / 2 && clientPos.Y <= ParkedY / 2) return true;
                if (Monitors.Count == 0) return false;
                // Mitte des Symbols (ohne Beschriftung) in Bildschirmkoordinaten
                int x = clientPos.X + Origin.X + IconFootprint.Width / 4;
                int y = clientPos.Y + Origin.Y + IconFootprint.Height / 4;
                foreach (var m in Monitors)
                {
                    if (x >= m.Left && x < m.Right && y >= m.Top && y < m.Bottom) return false;
                }
                return true;
            }
        }

        private static ParkContext CreateParkContext(IntPtr hListView, IEnumerable<DesktopIconInfo>? currentIcons = null)
        {
            var ctx = new ParkContext();
            var previous = SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
            try
            {
                ClientToScreen(hListView, ref ctx.Origin);
                GetClientRect(hListView, out var client);

                EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMonitor, IntPtr hdc, ref NativeRect rect, IntPtr data) =>
                {
                    var info = new MonitorInfo { cbSize = Marshal.SizeOf<MonitorInfo>() };
                    if (GetMonitorInfo(hMonitor, ref info)) ctx.Monitors.Add(info.rcMonitor);
                    return true;
                }, IntPtr.Zero);

                // Rasterabstand der Desktop-Icons (Breite/Höhe einer Zelle inkl. Beschriftung)
                long spacing = (long)SendMessage(hListView, LVM_GETITEMSPACING, IntPtr.Zero, IntPtr.Zero);
                int cellW = (int)(spacing & 0xFFFF), cellH = (int)((spacing >> 16) & 0xFFFF);
                if (spacing <= 0 || cellW < 32 || cellH < 32) { cellW = 150; cellH = 150; }
                ctx.IconFootprint = new System.Drawing.Size(cellW, cellH);

                ctx.HiddenSlots = FindHiddenSlots(ctx, client);
            }
            finally
            {
                if (previous != IntPtr.Zero) SetThreadDpiAwarenessContext(previous);
            }

            if (currentIcons != null)
            {
                foreach (var icon in currentIcons)
                {
                    if (ctx.IsHidden(icon.Position)) ctx.Occupied.Add(icon.Position);
                }
            }
            return ctx;
        }

        /// <summary>
        /// Sucht in der Desktop-Ansicht Rasterplätze, die auf keinem Monitor liegen – die Lücke, die entsteht, wenn
        /// Monitore unterschiedlich groß oder versetzt angeordnet sind. Explorer akzeptiert dort Icons (die Ansicht
        /// umfasst das ganze umschließende Rechteck aller Monitore), angezeigt werden sie aber nirgends.
        /// Um jeden Platz bleibt eine Zelle Abstand zu allen Monitoren, weil Explorer Icons noch ans Raster rückt.
        /// Bei einem einzelnen Monitor gibt es keine solchen Plätze.
        /// </summary>
        private static List<System.Drawing.Point> FindHiddenSlots(ParkContext ctx, NativeRect client)
        {
            var slots = new List<(System.Drawing.Point Pos, long Distance)>();
            if (ctx.Monitors.Count < 2) return new List<System.Drawing.Point>();

            int cellW = ctx.IconFootprint.Width, cellH = ctx.IconFootprint.Height;
            for (int cy = client.Top + cellH; cy + 2 * cellH <= client.Bottom; cy += cellH)
            {
                for (int cx = client.Left + cellW; cx + 2 * cellW <= client.Right; cx += cellW)
                {
                    // Zelle plus eine Zelle Rand ringsum in Bildschirmkoordinaten
                    int left = cx + ctx.Origin.X - cellW, top = cy + ctx.Origin.Y - cellH;
                    int right = left + 3 * cellW, bottom = top + 3 * cellH;

                    long minDistance = long.MaxValue;
                    foreach (var m in ctx.Monitors)
                    {
                        if (left < m.Right && right > m.Left && top < m.Bottom && bottom > m.Top)
                        {
                            minDistance = -1;
                            break;
                        }
                        long dx = Math.Max(0, Math.Max(m.Left - right, left - m.Right));
                        long dy = Math.Max(0, Math.Max(m.Top - bottom, top - m.Bottom));
                        minDistance = Math.Min(minDistance, dx * dx + dy * dy);
                    }
                    if (minDistance >= 0) slots.Add((new System.Drawing.Point(cx, cy), minDistance));
                }
            }
            return slots.OrderByDescending(s => s.Distance).Select(s => s.Pos).ToList();
        }

        private static void ParkIcon(DesktopIconInfo icon, ParkContext ctx)
        {
            var spot = ctx.TakeFreeSlot() ?? new System.Drawing.Point(ParkedX, ParkedY);
            SetIconPosition(icon, spot.X, spot.Y);
        }

        /// <summary>
        /// Ein Durchgang des Park-Wächters (darf auf einem Hintergrund-Thread laufen): liest die Desktop-Icons
        /// nur EINMAL aus, parkt die sichtbaren, für die shouldPark true liefert, und meldet, wie viele davon
        /// sichtbar waren und ob es ein Versteck gab (ein Lesedurchgang statt mehrerer).
        /// </summary>
        /// <param name="releaseVersion">
        /// <see cref="ReleaseVersion"/> zum Zeitpunkt, als die Liste für <paramref name="shouldPark"/> erstellt wurde.
        /// Wurde seitdem ein Icon zurückgeholt, ist die Liste veraltet – dann wird nichts geparkt (sonst verschwände
        /// das gerade zurückgeholte Icon wieder, z.B. beim Beenden oder Herausziehen).
        /// </param>
        public static (List<string> Visible, bool CanHide) CheckAndParkVisibleIcons(Func<string, bool> shouldPark, int releaseVersion)
        {
            lock (ParkLock)
            {
                if (releaseVersion != _releaseVersion) return (new List<string>(), true);
                var icons = GetAllDesktopIcons();
                var hListView = GetDesktopListViewHandle();
                if (icons.Count == 0 || hListView == IntPtr.Zero) return (new List<string>(), false);

                var ctx = CreateParkContext(hListView, icons);
                var visible = icons.Where(i => shouldPark(i.Name) && !ctx.IsHidden(i.Position)).ToList();
                if (visible.Count > 0 && ctx.HasHiddenArea)
                {
                    foreach (var icon in visible) ParkIcon(icon, ctx);
                }
                return (visible.Select(i => i.Name).ToList(), ctx.HasHiddenArea);
            }
        }

        /// <summary>
        /// Parken teilt sich die freien Verstecke: liefen Wächter (Hintergrund) und Drop-Code (UI) gleichzeitig,
        /// könnten zwei Icons denselben Platz bekommen und Explorer schöbe eines davon zurück auf einen Monitor.
        /// </summary>
        private static readonly object ParkLock = new();

        private static int _releaseVersion;

        /// <summary>Zählt jedes Zurückholen von Icons (siehe <see cref="CheckAndParkVisibleIcons"/>).</summary>
        public static int ReleaseVersion => Volatile.Read(ref _releaseVersion);

        /// <summary>
        /// Schiebt das echte Desktop-Icon unsichtbar aus dem sichtbaren Bereich, weil ein Shade nun
        /// sein eigenes Icon-Bild für diese Datei zeichnet. LVM_SETITEMPOSITION reicht dafür, weil hier
        /// (anders als beim Versuch, ein Icon an eine neue SICHTBARE Stelle zu verschieben) niemand
        /// zusieht, ob die Shell sauber neu zeichnet - "irgendwo weit draußen" reicht.
        /// Gibt die ursprüngliche Position zurück (für spätere Wiederherstellung), oder null wenn das
        /// Icon nicht gefunden wurde (z.B. weil Explorer eine gerade erst verschobene Datei noch nicht
        /// registriert hat).
        /// </summary>
        public static System.Drawing.Point? ParkIconByDisplayName(string displayName)
        {
            lock (ParkLock) return ParkIconByDisplayNameCore(displayName);
        }

        private static System.Drawing.Point? ParkIconByDisplayNameCore(string displayName)
        {
            var icons = GetAllDesktopIcons();
            var icon = icons.Find(i => string.Equals(i.Name, displayName, StringComparison.OrdinalIgnoreCase));
            if (icon == null) return null;

            var hListView = GetDesktopListViewHandle();
            if (hListView == IntPtr.Zero) return null;
            var ctx = CreateParkContext(hListView, icons);

            // Bereits geparkt (z.B. schon in einem anderen Shade): die Park-Position darf nie als
            // "Originalposition" gespeichert werden, sonst bliebe das Icon beim Wiederherstellen unsichtbar.
            if (ctx.IsHidden(icon.Position)) return null;

            var original = icon.Position;
            ParkIcon(icon, ctx);
            return original;
        }

        public static void RestoreIcon(string displayName, int x, int y)
        {
            lock (ParkLock)
            {
                Interlocked.Increment(ref _releaseVersion);
                SetIconPositionByName(displayName, x, y);
            }
        }


        /// <summary>
        /// Parkt alle sichtbaren Desktop-Icons, für die shouldPark(Anzeigename) true liefert.
        /// Gibt die Originalpositionen je Anzeigename zurück, oder null, wenn die Desktop-Ansicht
        /// (noch) nicht verfügbar ist bzw. keine Icons enthält (z.B. direkt nach der Anmeldung).
        /// </summary>
        public static Dictionary<string, System.Drawing.Point>? ParkIcons(Func<string, bool> shouldPark)
        {
            lock (ParkLock) return ParkIconsCore(shouldPark);
        }

        private static Dictionary<string, System.Drawing.Point>? ParkIconsCore(Func<string, bool> shouldPark)
        {
            var icons = GetAllDesktopIcons();
            if (icons.Count == 0) return null;
            var hListView = GetDesktopListViewHandle();
            if (hListView == IntPtr.Zero) return null;
            var ctx = CreateParkContext(hListView, icons);

            var originals = new Dictionary<string, System.Drawing.Point>(StringComparer.OrdinalIgnoreCase);
            foreach (var icon in icons)
            {
                if (ctx.IsHidden(icon.Position) || !shouldPark(icon.Name)) continue;

                originals.TryAdd(icon.Name, icon.Position);
                ParkIcon(icon, ctx);
            }
            return originals;
        }

        /// <summary>
        /// Holt geparkte Desktop-Icons zurück in den sichtbaren Bereich, für die shouldRestore(Anzeigename)
        /// true liefert. Ziel ist die von originalPosition gelieferte Stelle; ist keine (gültige) bekannt,
        /// werden die Icons in einem Raster oben links abgelegt, damit sie garantiert wieder sichtbar sind.
        /// </summary>
        public static int RestoreParkedIcons(Func<string, bool> shouldRestore, Func<string, System.Drawing.Point?> originalPosition)
        {
            // Wartet auf einen laufenden Wächter-Durchgang; danach parkt dieser mit seiner alten Liste nichts mehr
            lock (ParkLock)
            {
                Interlocked.Increment(ref _releaseVersion);
                return RestoreParkedIconsCore(shouldRestore, originalPosition);
            }
        }

        private static int RestoreParkedIconsCore(Func<string, bool> shouldRestore, Func<string, System.Drawing.Point?> originalPosition)
        {
            int restored = 0;
            int fallbackSlot = 0;
            System.Drawing.Point? fallbackOrigin = null;
            var hListView = GetDesktopListViewHandle();
            if (hListView == IntPtr.Zero) return 0;
            var ctx = CreateParkContext(hListView);
            foreach (var icon in GetAllDesktopIcons())
            {
                if (!ctx.IsHidden(icon.Position) || !shouldRestore(icon.Name)) continue;

                var target = originalPosition(icon.Name);
                if (target == null || ctx.IsHidden(target.Value))
                {
                    // Oben links auf dem Hauptmonitor (in ListView-Koordinaten umgerechnet)
                    var primary = System.Windows.Forms.Screen.PrimaryScreen?.WorkingArea.Location ?? System.Drawing.Point.Empty;
                    fallbackOrigin ??= ScreenToListViewClient(primary.X + 20, primary.Y + 20);
                    target = new System.Drawing.Point(fallbackOrigin.Value.X + (fallbackSlot / 8) * 100, fallbackOrigin.Value.Y + (fallbackSlot % 8) * 100);
                    fallbackSlot++;
                }

                SetIconPosition(icon, target.Value.X, target.Value.Y);
                restored++;
            }
            return restored;
        }

        /// <summary>
        /// Anzeigename → Pfad für alle Einträge beider Desktop-Ordner. Für viele Abfragen am Stück
        /// (z.B. "Desktop-Icons erfassen") einmal bauen statt pro Icon alle Ordner neu zu durchsuchen.
        /// Bei mehrdeutigen Anzeigenamen gewinnt der erste Eintrag (Benutzer-Desktop vor öffentlichem).
        /// </summary>
        public static Dictionary<string, string> GetDesktopDisplayNameMap()
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var dir in new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)
            })
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;

                foreach (var entry in Directory.EnumerateFileSystemEntries(dir))
                {
                    map.TryAdd(GetShellDisplayName(entry), entry);
                }
            }
            // Papierkorb, Dieser PC usw. liegen in keinem Ordner
            foreach (var (name, path) in VirtualShellItems.GetKnownDesktopItems()) map.TryAdd(name, path);
            return map;
        }

    }
}
