using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace DeskShades.Services
{
    /// <summary>
    /// Bildschirmgeometrie unter Per-Monitor-DPI V2 (app.manifest). Win32 (Maus-Hook, Desktop-ListView,
    /// Screen.AllScreens, CopyFromScreen) und WPF-PointToScreen liefern physische Pixel; Window.Left/Top sind
    /// dagegen DIPs im Maßstab des Monitors, auf dem das Fenster gerade liegt – über Fenster auf verschieden
    /// skalierten Monitoren hinweg also nicht vergleichbar. Deshalb: Positionen immer in physischen Pixeln
    /// lesen (<see cref="GetPhysicalBounds"/>) und setzen (<see cref="MovePhysical"/>), Größen bleiben DIPs.
    /// </summary>
    public static class ScreenGeometry
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForSystem();

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(POINT pt, uint flags);

        [DllImport("shcore.dll")]
        private static extern int GetDpiForMonitor(IntPtr hMonitor, int dpiType, out uint dpiX, out uint dpiY);

        private const uint SWP_NOSIZE = 0x0001, SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010;
        private const uint MONITOR_DEFAULTTONEAREST = 2;

        private static IntPtr Handle(Window window) => new WindowInteropHelper(window).Handle;

        /// <summary>Fensterrechteck in physischen Pixeln (leer, solange das Fenster noch kein Handle hat).</summary>
        public static System.Drawing.Rectangle GetPhysicalBounds(Window window)
        {
            var hwnd = Handle(window);
            if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var r)) return System.Drawing.Rectangle.Empty;
            return System.Drawing.Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
        }

        /// <summary>Verschiebt das Fenster auf physische Pixel; Größe und Z-Reihenfolge bleiben.</summary>
        public static void MovePhysical(Window window, int x, int y)
        {
            var hwnd = Handle(window);
            if (hwnd != IntPtr.Zero) SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
        }

        /// <summary>Setzt Position und Größe in physischen Pixeln (z.B. Overlay über den ganzen virtuellen Bildschirm).</summary>
        public static void SetPhysicalBounds(Window window, System.Drawing.Rectangle bounds)
        {
            var hwnd = Handle(window);
            if (hwnd != IntPtr.Zero) SetWindowPos(hwnd, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height, SWP_NOZORDER | SWP_NOACTIVATE);
        }

        /// <summary>Pixel pro DIP auf dem Monitor des Fensters (1.0 bei 100 %, 1.75 bei 175 %).</summary>
        public static double ScaleOf(Window window)
        {
            var hwnd = Handle(window);
            uint dpi = hwnd != IntPtr.Zero ? GetDpiForWindow(hwnd) : 0;
            return dpi > 0 ? dpi / 96.0 : ScaleAt((int)window.Left, (int)window.Top);
        }

        /// <summary>Pixel pro DIP auf dem Monitor, der dem physischen Punkt am nächsten liegt.</summary>
        public static double ScaleAt(int x, int y)
        {
            try
            {
                var monitor = MonitorFromPoint(new POINT { X = x, Y = y }, MONITOR_DEFAULTTONEAREST);
                return GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 && dpi > 0 ? dpi / 96.0 : 1.0;
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
            {
                return 1.0;
            }
        }

        /// <summary>System-DPI (Hauptmonitor beim Anmelden) – nur für die Umrechnung alter Konfigurationen.</summary>
        public static double SystemScale
        {
            get
            {
                try
                {
                    var dpi = GetDpiForSystem();
                    return dpi > 0 ? dpi / 96.0 : 1.0;
                }
                catch (EntryPointNotFoundException)
                {
                    return 1.0;
                }
            }
        }
    }
}
