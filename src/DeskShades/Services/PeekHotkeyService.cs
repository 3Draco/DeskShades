using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace DeskShades.Services
{
    public class PeekHotkeyService : IDisposable
    {
        private const int WM_HOTKEY = 0x0312;
        private const int HOTKEY_ID = 9001;

        // Modifiers
        private const uint MOD_ALT = 0x0001;
        private const uint MOD_CONTROL = 0x0002;
        private const uint MOD_SHIFT = 0x0004;
        private const uint MOD_WIN = 0x0008;
        private const uint MOD_NOREPEAT = 0x4000;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        private HwndSource? _source;
        private bool _isRegistered;
        public event Action? HotkeyPressed;

        public const string DefaultHotkey = "Ctrl+Alt+D";

        /// <summary>
        /// Von Windows selbst belegte Kombinationen, die frühere Versionen angeboten haben
        /// (Win+Leertaste = Eingabesprache, Win+Strg+D = neuer virtueller Desktop,
        /// Win+Alt+D = Datum/Uhrzeit unter Windows 11).
        /// </summary>
        public static bool IsReservedBySystem(string? hotkey) =>
            string.Equals(hotkey, "Win+Space", StringComparison.OrdinalIgnoreCase)
            || string.Equals(hotkey, "Win+Ctrl+D", StringComparison.OrdinalIgnoreCase)
            || string.Equals(hotkey, "Win+Alt+D", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Registriert den Hotkey. Gibt false zurück, wenn er ungültig ist oder bereits von Windows
        /// bzw. einer anderen Anwendung belegt ist.
        /// </summary>
        public bool Register(string hotkeyString)
        {
            Unregister();

            try
            {
                var parameters = new HwndSourceParameters("DeskShades_PeekHotkeyWindow")
                {
                    Width = 0,
                    Height = 0,
                    PositionX = 0,
                    PositionY = 0,
                    WindowStyle = 0
                };

                _source = new HwndSource(parameters);
                _source.AddHook(HwndHook);

                var (modifiers, vk) = ParseHotkey(hotkeyString);
                if (vk != 0 && modifiers != 0)
                {
                    _isRegistered = RegisterHotKey(_source.Handle, HOTKEY_ID, modifiers | MOD_NOREPEAT, vk);
                    if (!_isRegistered)
                    {
                        System.Diagnostics.Debug.WriteLine($"[PeekHotkeyService] RegisterHotKey fehlgeschlagen ({hotkeyString}), Win32-Fehler {Marshal.GetLastWin32Error()}");
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[PeekHotkeyService] Fehler beim Registrieren des Hotkeys: {ex.Message}");
            }
            return _isRegistered;
        }

        /// <summary>
        /// Zerlegt z.B. "Ctrl+Alt+D". Unbekannte Tasten oder fehlende Modifier liefern vk bzw.
        /// modifiers = 0 (statt still auf Win+Leertaste auszuweichen).
        /// </summary>
        private static (uint modifiers, uint vk) ParseHotkey(string hotkeyStr)
        {
            if (string.IsNullOrWhiteSpace(hotkeyStr))
                hotkeyStr = DefaultHotkey;

            uint mods = 0;
            uint vk = 0;

            var parts = hotkeyStr.Split('+', StringSplitOptions.RemoveEmptyEntries);
            foreach (var p in parts)
            {
                var clean = p.Trim().ToLowerInvariant();
                switch (clean)
                {
                    case "win":
                    case "windows":
                        mods |= MOD_WIN;
                        break;
                    case "ctrl":
                    case "control":
                    case "strg":
                        mods |= MOD_CONTROL;
                        break;
                    case "alt":
                        mods |= MOD_ALT;
                        break;
                    case "shift":
                    case "umschalt":
                        mods |= MOD_SHIFT;
                        break;
                    case "space":
                    case "leer":
                    case "leertaste":
                        vk = 0x20;
                        break;
                    case "d":
                        vk = 0x44;
                        break;
                    case "s":
                        vk = 0x53;
                        break;
                    case "f":
                        vk = 0x46;
                        break;
                    case "tab":
                        vk = 0x09;
                        break;
                    default:
                        if (clean.Length == 1)
                        {
                            char c = char.ToUpperInvariant(clean[0]);
                            if (c >= 'A' && c <= 'Z')
                                vk = (uint)c;
                            else if (c >= '0' && c <= '9')
                                vk = (uint)c;
                        }
                        else if (Enum.TryParse<Key>(p.Trim(), ignoreCase: true, out var key))
                        {
                            // F1-F12, Pfeiltasten, Home, End usw.
                            vk = (uint)KeyInterop.VirtualKeyFromKey(key);
                        }
                        break;
                }
            }

            return (mods, vk);
        }

        private IntPtr HwndHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_HOTKEY && wParam.ToInt32() == HOTKEY_ID)
            {
                HotkeyPressed?.Invoke();
                handled = true;
            }
            return IntPtr.Zero;
        }

        public void Unregister()
        {
            if (_source != null && _isRegistered)
            {
                try
                {
                    UnregisterHotKey(_source.Handle, HOTKEY_ID);
                }
                catch { }
                _isRegistered = false;
            }

            if (_source != null)
            {
                _source.RemoveHook(HwndHook);
                _source.Dispose();
                _source = null;
            }
        }

        public void Dispose()
        {
            Unregister();
        }
    }
}
