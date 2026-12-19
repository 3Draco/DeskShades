using System.Runtime.InteropServices;
using System.Text;

namespace DeskShades.Services
{
    public class DesktopHookService : IDisposable
    {
        private const int WH_MOUSE_LL = 14;
        private const int WM_MOUSEMOVE = 0x0200;
        private const int WM_LBUTTONDOWN = 0x0201;
        private const int WM_LBUTTONUP = 0x0202;

        private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);
        private LowLevelMouseProc? _proc;
        private IntPtr _hookId = IntPtr.Zero;

        private DateTime _lastClickTime = DateTime.MinValue;
        private POINT _lastClickPos;

        // Systemweite Doppelklick-Einstellungen des Nutzers statt fester Werte
        private readonly int _doubleClickTimeMs = (int)GetDoubleClickTime();
        private readonly int _doubleClickDistanceX = Math.Max(1, GetSystemMetrics(SM_CXDOUBLECLK) / 2);
        private readonly int _doubleClickDistanceY = Math.Max(1, GetSystemMetrics(SM_CYDOUBLECLK) / 2);

        /// <summary>
        /// Doppelklick auf die Desktop-Oberfläche (Bildschirmkoordinaten). Wird direkt im Hook-Callback auf dem
        /// eigenen Hook-Thread (nicht dem UI-Thread!) ausgelöst: Abonnenten müssen die eigentliche Arbeit per
        /// BeginInvoke auf den UI-Thread verschieben – sonst hängt die Systemmaus bzw. Windows entfernt den Hook
        /// nach dem LowLevelHooksTimeout stillschweigend.
        /// </summary>
        public event Action<int, int>? DesktopDoubleClicked;

        /// <summary>
        /// Linke Maustaste losgelassen, nachdem sie auf dem Desktop gedrückt wurde oder über dem Desktop (z.B. Icon
        /// verschoben). Gleiche Regel wie oben: Abonnenten verschieben ihre Arbeit per BeginInvoke.
        /// </summary>
        public event Action? DesktopMouseUp;

        /// <summary>
        /// Linke Maustaste auf dem Desktop gedrückt (nicht auf einem Shade), Bildschirmkoordinaten in physischen
        /// Pixeln. Arbeit per BeginInvoke verschieben.
        /// </summary>
        public event Action<int, int>? DesktopMouseDown;

        /// <summary>
        /// Maus bewegt, während die links auf dem Desktop gedrückte Taste noch gehalten wird (Auswahlrahmen oder
        /// Icon-Ziehen), Bildschirmkoordinaten. Feuert bei jeder Bewegung: Abonnenten bündeln selbst.
        /// </summary>
        public event Action<int, int>? DesktopDragMoved;

        private bool _leftDownOnDesktop;

        private const int SM_CXDOUBLECLK = 36;
        private const int SM_CYDOUBLECLK = 37;

        [DllImport("user32.dll")]
        private static extern uint GetDoubleClickTime();

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int nIndex);

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int x;
            public int y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSLLHOOKSTRUCT
        {
            public POINT pt;
            public uint mouseData;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(POINT Point);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);

        private const uint GA_ROOT = 2;

        [StructLayout(LayoutKind.Sequential)]
        private struct MSG
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public POINT pt;
        }

        [DllImport("user32.dll")]
        private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PostThreadMessage(uint idThread, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        private const uint WM_QUIT = 0x0012;

        private System.Threading.Thread? _hookThread;
        private uint _hookThreadId;

        /// <summary>
        /// Installiert den Hook auf einem eigenen Thread mit eigener Nachrichtenschleife. Windows ruft einen
        /// Low-Level-Maus-Hook für JEDE Mausbewegung im ganzen System auf dem Thread auf, der ihn installiert hat,
        /// und hält die Eingabe so lange an. Lag der Hook auf dem UI-Thread, ruckelte bzw. hing die Maus überall,
        /// sobald DeskShades dort beschäftigt war (Rendern, Icon-Abgleich mit dem Explorer, Speichern …).
        /// </summary>
        public void Start()
        {
            if (_hookThread != null) return;

            // Bewusst ohne using: läuft das Warten ab, ruft der Hook-Thread Set() evtl. erst danach auf – ein schon
            // freigegebenes Ereignis würfe dort eine Ausnahme, die den ganzen Prozess beendet
            var ready = new System.Threading.ManualResetEventSlim(false);
            _hookThread = new System.Threading.Thread(() =>
            {
                _hookThreadId = GetCurrentThreadId();
                _proc = HookCallback;
                _hookId = SetWindowsHookEx(WH_MOUSE_LL, _proc, IntPtr.Zero, 0);
                ready.Set();
                if (_hookId == IntPtr.Zero) return;

                try
                {
                    // Nur nötig, damit Windows den Hook bedienen kann; WM_QUIT (aus Stop) beendet die Schleife
                    while (GetMessage(out _, IntPtr.Zero, 0, 0) > 0) { }
                }
                finally
                {
                    UnhookWindowsHookEx(_hookId);
                    _hookId = IntPtr.Zero;
                }
            })
            {
                IsBackground = true,
                Name = "DeskShades Mouse Hook",
                // Kurze, seltene Arbeit; hohe Priorität hält die Systemmaus flüssig, auch wenn der Rechner ausgelastet ist
                Priority = System.Threading.ThreadPriority.Highest
            };
            _hookThread.Start();
            ready.Wait(TimeSpan.FromSeconds(5));
        }

        public void Stop()
        {
            var thread = _hookThread;
            if (thread == null) return;
            _hookThread = null;

            if (_hookThreadId != 0) PostThreadMessage(_hookThreadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            thread.Join(TimeSpan.FromSeconds(2));
            _hookThreadId = 0;
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && wParam == (IntPtr)WM_MOUSEMOVE)
            {
                if (_leftDownOnDesktop)
                {
                    var hookStruct = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                    DesktopDragMoved?.Invoke(hookStruct.pt.x, hookStruct.pt.y);
                }
            }
            else if (nCode >= 0 && wParam == (IntPtr)WM_LBUTTONDOWN)
            {
                var hookStruct = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                _leftDownOnDesktop = IsDesktopWindow(hookStruct.pt);
                if (_leftDownOnDesktop) DesktopMouseDown?.Invoke(hookStruct.pt.x, hookStruct.pt.y);
                CheckForDesktopDoubleClick(hookStruct.pt);
            }
            else if (nCode >= 0 && wParam == (IntPtr)WM_LBUTTONUP)
            {
                var hookStruct = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                if (_leftDownOnDesktop || IsDesktopWindow(hookStruct.pt)) DesktopMouseUp?.Invoke();
                _leftDownOnDesktop = false;
            }

            return CallNextHookEx(_hookId, nCode, wParam, lParam);
        }

        private void CheckForDesktopDoubleClick(POINT pt)
        {
            var now = DateTime.Now;
            var diffMs = (now - _lastClickTime).TotalMilliseconds;
            var distX = Math.Abs(pt.x - _lastClickPos.x);
            var distY = Math.Abs(pt.y - _lastClickPos.y);

            if (diffMs <= _doubleClickTimeMs && distX <= _doubleClickDistanceX && distY <= _doubleClickDistanceY)
            {
                // Prüfen, ob der Klick tatsächlich auf der Desktop-Oberfläche war (Progman, WorkerW oder SysListView32)
                if (IsDesktopWindow(pt))
                {
                    DesktopDoubleClicked?.Invoke(pt.x, pt.y);
                    _lastClickTime = DateTime.MinValue; // Reset
                    return;
                }
            }

            _lastClickTime = now;
            _lastClickPos = pt;
        }

        private bool IsDesktopWindow(POINT pt)
        {
            var hWnd = WindowFromPoint(pt);
            if (hWnd == IntPtr.Zero) return false;

            // Entscheidend ist das Hauptfenster: SysListView32/SHELLDLL_DefView gibt es auch in regedit, alten
            // Dateidialogen, 7-Zip … - dort darf ein Doppelklick die Shades nicht ausblenden und ein Auswahlrahmen
            // keine Shade-Icons markieren. Auf dem Desktop liegen sie unter Progman bzw. WorkerW.
            var root = GetAncestor(hWnd, GA_ROOT);
            if (root == IntPtr.Zero) root = hWnd;
            var className = new StringBuilder(256);
            GetClassName(root, className, className.Capacity);
            var rootCls = className.ToString();
            return rootCls == "Progman" || rootCls == "WorkerW";
        }

        public void Dispose()
        {
            Stop();
        }
    }
}

