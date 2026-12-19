using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace DeskShades.Services
{
    /// <summary>
    /// Natives Explorer-Kontextmenü (klassisch, wie "Weitere Optionen anzeigen") für Shade-Icons.
    /// Das neue Windows-11-Menü ist für Fremdprozesse nicht per API erreichbar.
    /// </summary>
    public static class ShellContextMenuService
    {
        // Shell-Befehle liegen in [ID_SHELL_FIRST, ID_SHELL_LAST], eigene Aktionen darüber
        private const uint ID_SHELL_FIRST = 1;
        private const uint ID_SHELL_LAST = 0x4FFF;

        /// <summary>Wird zurückgegeben, wenn der Benutzer "Umbenennen" gewählt hat (muss DeskShades selbst erledigen).</summary>
        public const int RESULT_RENAME = -2;
        /// <summary>"Löschen" bzw. "Ausschneiden" gewählt: erledigt DeskShades wie Entf bzw. Strg+X.</summary>
        public const int RESULT_DELETE = -3;
        public const int RESULT_CUT = -4;
        public const int RESULT_NONE = -1;

        public record CustomAction(int Id, string Title, IReadOnlyList<CustomAction>? Children = null)
        {
            public static CustomAction Separator { get; } = new(0, string.Empty);
        }

        /// <summary>
        /// "Dateipfad öffnen": öffnet den Ordner im Explorer und markiert das Element. Nutzt ein schon
        /// offenes Explorer-Fenster und kommt ohne Kommandozeile (explorer.exe /select) aus.
        /// </summary>
        public static bool OpenFolderAndSelectItem(string path)
        {
            var pidl = ILCreateFromPath(path);
            if (pidl == IntPtr.Zero) return false;
            try
            {
                return SHOpenFolderAndSelectItems(pidl, 0, IntPtr.Zero, 0) == 0;
            }
            finally
            {
                ILFree(pidl);
            }
        }

        /// <summary>
        /// Zeigt das Explorer-Kontextmenü für eine oder mehrere Dateien desselben Ordners.
        /// Gibt die ID einer gewählten CustomAction zurück, <see cref="RESULT_RENAME"/> oder <see cref="RESULT_NONE"/>.
        /// </summary>
        public static int ShowContextMenu(
            Window ownerWindow,
            IReadOnlyList<string> filePaths,
            System.Drawing.Point screenPoint,
            IReadOnlyList<CustomAction>? extraActions = null)
        {
            var paths = filePaths.Where(p => !string.IsNullOrWhiteSpace(p) && (File.Exists(p) || Directory.Exists(p) || VirtualShellItems.IsVirtual(p))).ToList();
            if (paths.Count == 0) return RESULT_NONE;

            // Shell-Menüs für Mehrfachauswahl funktionieren nur innerhalb eines Ordners
            var parentDir = Path.GetDirectoryName(paths[0]);
            paths = paths.Where(p => string.Equals(Path.GetDirectoryName(p), parentDir, StringComparison.OrdinalIgnoreCase)).ToList();

            var hwnd = new WindowInteropHelper(ownerWindow).Handle;
            var source = HwndSource.FromHwnd(hwnd);
            if (source == null) return RESULT_NONE;
            EnableDarkMenus(ownerWindow);

            var pidls = new List<IntPtr>();
            object? parentFolderObj = null;
            IContextMenu? contextMenu = null;
            IntPtr hMenu = IntPtr.Zero;
            HwndSourceHook? hook = null;

            try
            {
                var childPidls = new List<IntPtr>();
                foreach (var path in paths)
                {
                    var pidl = ILCreateFromPath(path);
                    if (pidl == IntPtr.Zero) continue;
                    pidls.Add(pidl);

                    var iidFolder = IID_IShellFolder;
                    if (SHBindToParent(pidl, ref iidFolder, out var folder, out var child) != 0) continue;

                    // Alle Elemente teilen sich denselben Elternordner - der erste reicht
                    if (parentFolderObj == null) parentFolderObj = folder;
                    else Marshal.ReleaseComObject(folder);
                    childPidls.Add(child);
                }

                if (parentFolderObj is not IShellFolder parentFolder || childPidls.Count == 0) return RESULT_NONE;

                var iidMenu = IID_IContextMenu;
                int hr = parentFolder.GetUIObjectOf(hwnd, (uint)childPidls.Count, childPidls.ToArray(), ref iidMenu, IntPtr.Zero, out var menuObj);
                if (hr != 0 || menuObj is not IContextMenu cm) return RESULT_NONE;
                contextMenu = cm;

                hMenu = CreatePopupMenu();
                if (hMenu == IntPtr.Zero) return RESULT_NONE;

                // Umbenennen erledigt DeskShades selbst - für virtuelle Objekte (Papierkorb …) gibt es keine Datei dazu
                uint flags = CMF_NORMAL | CMF_EXPLORE;
                if (!paths.Any(VirtualShellItems.IsVirtual)) flags |= CMF_CANRENAME;
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) flags |= CMF_EXTENDEDVERBS;
                contextMenu.QueryContextMenu(hMenu, 0, ID_SHELL_FIRST, ID_SHELL_LAST, flags);

                if (extraActions != null && extraActions.Count > 0)
                {
                    AppendMenu(hMenu, MF_SEPARATOR, IntPtr.Zero, null);
                    AppendActions(hMenu, extraActions);
                }

                // "Senden an", "Öffnen mit", Icons usw. werden erst über diese Nachrichten befüllt/gezeichnet
                var cm2 = contextMenu as IContextMenu2;
                var cm3 = contextMenu as IContextMenu3;
                hook = (IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
                {
                    if (msg != WM_INITMENUPOPUP && msg != WM_DRAWITEM && msg != WM_MEASUREITEM && msg != WM_MENUCHAR)
                        return IntPtr.Zero;
                    try
                    {
                        if (cm3 != null && cm3.HandleMenuMsg2((uint)msg, wParam, lParam, out var result) == 0)
                        {
                            handled = true;
                            return result;
                        }
                        if (cm2 != null && msg != WM_MENUCHAR && cm2.HandleMenuMsg((uint)msg, wParam, lParam) == 0)
                        {
                            handled = true;
                            return msg == WM_INITMENUPOPUP ? IntPtr.Zero : new IntPtr(1);
                        }
                    }
                    catch { }
                    return IntPtr.Zero;
                };
                source.AddHook(hook);

                // Ohne Vordergrund schließt das Menü nicht beim Klick daneben (Shades liegen auf HWND_BOTTOM)
                SetForegroundWindow(hwnd);
                int selected = TrackPopupMenuEx(hMenu, TPM_LEFTALIGN | TPM_RIGHTBUTTON | TPM_RETURNCMD, screenPoint.X, screenPoint.Y, hwnd, IntPtr.Zero);
                PostMessage(hwnd, WM_NULL, IntPtr.Zero, IntPtr.Zero);

                if (selected <= 0) return RESULT_NONE;
                if (selected > ID_SHELL_LAST) return selected;

                uint offset = (uint)selected - ID_SHELL_FIRST;
                var verb = GetVerb(contextMenu, offset);

                // Umbenennen braucht die Inline-Bearbeitung des Explorers - übernimmt DeskShades selbst
                if (string.Equals(verb, "rename", StringComparison.OrdinalIgnoreCase)) return RESULT_RENAME;
                // Löschen/Ausschneiden würde die Shell auch auf verknüpfte Ziele außerhalb des Desktops anwenden
                // (z.B. einen ganzen Ordner auf D: in den Papierkorb) - DeskShades fasst nur Desktop-Dateien an
                if (string.Equals(verb, "delete", StringComparison.OrdinalIgnoreCase)) return RESULT_DELETE;
                if (string.Equals(verb, "cut", StringComparison.OrdinalIgnoreCase)) return RESULT_CUT;

                var invoke = new CMINVOKECOMMANDINFOEX
                {
                    cbSize = (uint)Marshal.SizeOf<CMINVOKECOMMANDINFOEX>(),
                    fMask = CMIC_MASK_UNICODE | CMIC_MASK_PTINVOKE | ModifierMask(),
                    hwnd = hwnd,
                    lpVerb = new IntPtr(offset),
                    lpVerbW = new IntPtr(offset),
                    lpDirectory = string.IsNullOrEmpty(parentDir) ? null : parentDir,
                    lpDirectoryW = string.IsNullOrEmpty(parentDir) ? null : parentDir,
                    nShow = SW_SHOWNORMAL,
                    ptInvoke = new POINT { x = screenPoint.X, y = screenPoint.Y }
                };
                contextMenu.InvokeCommand(ref invoke);
                return RESULT_NONE;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[ShellContextMenu] Fehler: {ex.Message}");
                return RESULT_NONE;
            }
            finally
            {
                if (hook != null) source.RemoveHook(hook);
                if (hMenu != IntPtr.Zero) DestroyMenu(hMenu); // zerstört auch alle Untermenüs
                foreach (var pidl in pidls) ILFree(pidl);
                if (contextMenu != null) Marshal.ReleaseComObject(contextMenu);
                if (parentFolderObj != null) Marshal.ReleaseComObject(parentFolderObj);
            }
        }

        private static void AppendActions(IntPtr hMenu, IReadOnlyList<CustomAction> actions)
        {
            foreach (var action in actions)
            {
                if (action.Children != null)
                {
                    if (action.Children.Count == 0) continue;
                    var hSub = CreatePopupMenu();
                    AppendActions(hSub, action.Children);
                    AppendMenu(hMenu, MF_POPUP, hSub, action.Title);
                }
                else if (action.Id == 0)
                {
                    AppendMenu(hMenu, MF_SEPARATOR, IntPtr.Zero, null);
                }
                else
                {
                    AppendMenu(hMenu, MF_STRING, new IntPtr(action.Id), action.Title);
                }
            }
        }

        private static string? GetVerb(IContextMenu cm, uint offset)
        {
            try
            {
                var sb = new StringBuilder(256);
                return cm.GetCommandString(new UIntPtr(offset), GCS_VERBW, IntPtr.Zero, sb, (uint)sb.Capacity) == 0 ? sb.ToString() : null;
            }
            catch
            {
                return null;
            }
        }

        private static uint ModifierMask()
        {
            uint mask = 0;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) mask |= CMIC_MASK_SHIFT_DOWN;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) mask |= CMIC_MASK_CONTROL_DOWN;
            return mask;
        }

        #region Dark Mode

        [DllImport("uxtheme.dll", EntryPoint = "#133")]
        private static extern bool AllowDarkModeForWindow(IntPtr hwnd, bool allow);

        [DllImport("uxtheme.dll", EntryPoint = "#135")]
        private static extern int SetPreferredAppMode(int appMode);

        [DllImport("uxtheme.dll", EntryPoint = "#136")]
        private static extern void FlushMenuThemes();

        private const int APP_MODE_ALLOW_DARK = 1;

        /// <summary>Native Win32-Menüs folgen dem Windows-Farbmodus (hell/dunkel). Undokumentierte uxtheme-API, daher defensiv.</summary>
        private static void EnableDarkMenus(Window window)
        {
            try
            {
                SetPreferredAppMode(APP_MODE_ALLOW_DARK);
                var hwnd = new WindowInteropHelper(window).Handle;
                if (hwnd != IntPtr.Zero) AllowDarkModeForWindow(hwnd, true);
                FlushMenuThemes();
            }
            catch { }
        }

        #endregion

        #region Win32 / COM

        private const uint CMF_NORMAL = 0x00000000;
        private const uint CMF_EXPLORE = 0x00000004;
        private const uint CMF_CANRENAME = 0x00000010;
        private const uint CMF_EXTENDEDVERBS = 0x00000100;
        private const uint GCS_VERBW = 0x00000004;

        private const uint CMIC_MASK_SHIFT_DOWN = 0x10000000;
        private const uint CMIC_MASK_CONTROL_DOWN = 0x40000000;
        private const uint CMIC_MASK_UNICODE = 0x00004000;
        private const uint CMIC_MASK_PTINVOKE = 0x20000000;

        private const uint TPM_LEFTALIGN = 0x0000;
        private const uint TPM_RIGHTBUTTON = 0x0002;
        private const uint TPM_RETURNCMD = 0x0100;
        private const int SW_SHOWNORMAL = 1;

        private const uint MF_STRING = 0x00000000;
        private const uint MF_POPUP = 0x00000010;
        private const uint MF_SEPARATOR = 0x00000800;

        private const int WM_NULL = 0x0000;
        private const int WM_DRAWITEM = 0x002B;
        private const int WM_MEASUREITEM = 0x002C;
        private const int WM_INITMENUPOPUP = 0x0117;
        private const int WM_MENUCHAR = 0x0120;

        private static readonly Guid IID_IShellFolder = new("000214e6-0000-0000-c000-000000000046");
        private static readonly Guid IID_IContextMenu = new("000214e4-0000-0000-c000-000000000046");

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr ILCreateFromPath(string pszPath);

        [DllImport("shell32.dll")]
        private static extern void ILFree(IntPtr pidl);

        [DllImport("shell32.dll")]
        private static extern int SHOpenFolderAndSelectItems(IntPtr pidlFolder, uint cidl, IntPtr apidl, uint dwFlags);

        [DllImport("shell32.dll")]
        private static extern int SHBindToParent(IntPtr pidl, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppv, out IntPtr ppidlLast);

        [DllImport("user32.dll")]
        private static extern IntPtr CreatePopupMenu();

        [DllImport("user32.dll")]
        private static extern bool DestroyMenu(IntPtr hMenu);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool AppendMenu(IntPtr hMenu, uint uFlags, IntPtr uIDNewItem, string? lpNewItem);

        [DllImport("user32.dll")]
        private static extern int TrackPopupMenuEx(IntPtr hMenu, uint uFlags, int x, int y, IntPtr hWnd, IntPtr lpTPMParams);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int x;
            public int y;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct CMINVOKECOMMANDINFOEX
        {
            public uint cbSize;
            public uint fMask;
            public IntPtr hwnd;
            public IntPtr lpVerb;
            [MarshalAs(UnmanagedType.LPStr)] public string? lpParameters;
            [MarshalAs(UnmanagedType.LPStr)] public string? lpDirectory;
            public int nShow;
            public uint dwHotKey;
            public IntPtr hIcon;
            [MarshalAs(UnmanagedType.LPStr)] public string? lpTitle;
            public IntPtr lpVerbW;
            [MarshalAs(UnmanagedType.LPWStr)] public string? lpParametersW;
            [MarshalAs(UnmanagedType.LPWStr)] public string? lpDirectoryW;
            [MarshalAs(UnmanagedType.LPWStr)] public string? lpTitleW;
            public POINT ptInvoke;
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214e6-0000-0000-c000-000000000046")]
        private interface IShellFolder
        {
            void ParseDisplayName(IntPtr hwnd, IntPtr pbc, [MarshalAs(UnmanagedType.LPWStr)] string pszDisplayName, out uint pchEaten, out IntPtr ppidl, ref uint pdwAttributes);
            void EnumObjects(IntPtr hwnd, uint grfFlags, out IntPtr ppenumIDList);
            void BindToObject(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
            void BindToStorage(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
            void CompareIDs(IntPtr lParam, IntPtr pidl1, IntPtr pidl2);
            [PreserveSig] int CreateViewObject(IntPtr hwndOwner, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppv);
            void GetAttributesOf(uint cidl, [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] IntPtr[] apidl, ref uint rgfInOut);
            [PreserveSig] int GetUIObjectOf(IntPtr hwndOwner, uint cidl, [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] IntPtr[] apidl, ref Guid riid, IntPtr rgfReserved, [MarshalAs(UnmanagedType.Interface)] out object ppv);
            void GetDisplayNameOf(IntPtr pidl, uint uFlags, IntPtr lpName);
            void SetNameOf(IntPtr hwnd, IntPtr pidl, [MarshalAs(UnmanagedType.LPWStr)] string pszName, uint uFlags, out IntPtr ppidlOut);
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214e4-0000-0000-c000-000000000046")]
        private interface IContextMenu
        {
            [PreserveSig] int QueryContextMenu(IntPtr hMenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint uFlags);
            [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX pici);
            [PreserveSig] int GetCommandString(UIntPtr idCmd, uint uType, IntPtr pReserved, [MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, uint cchMax);
        }

        // COM-Interop kennt keine Vererbung: Basismethoden müssen in Reihenfolge wiederholt werden
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214f4-0000-0000-c000-000000000046")]
        private interface IContextMenu2
        {
            [PreserveSig] int QueryContextMenu(IntPtr hMenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint uFlags);
            [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX pici);
            [PreserveSig] int GetCommandString(UIntPtr idCmd, uint uType, IntPtr pReserved, [MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, uint cchMax);
            [PreserveSig] int HandleMenuMsg(uint uMsg, IntPtr wParam, IntPtr lParam);
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("bcfce0a0-ec17-11d0-8d10-00a0c90f2719")]
        private interface IContextMenu3
        {
            [PreserveSig] int QueryContextMenu(IntPtr hMenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint uFlags);
            [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX pici);
            [PreserveSig] int GetCommandString(UIntPtr idCmd, uint uType, IntPtr pReserved, [MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, uint cchMax);
            [PreserveSig] int HandleMenuMsg(uint uMsg, IntPtr wParam, IntPtr lParam);
            [PreserveSig] int HandleMenuMsg2(uint uMsg, IntPtr wParam, IntPtr lParam, out IntPtr plResult);
        }

        #endregion
    }
}
