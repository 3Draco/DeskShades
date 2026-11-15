using System.Runtime.InteropServices;
using ComIDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace DeskShades.Services
{
    /// <summary>
    /// Reicht einen Drag &amp; Drop an das echte Shell-Drop-Ziel eines Objekts weiter (z.B. den Papierkorb), damit sich
    /// das Ablegen auf dem Shade-Icon genau wie auf dem Desktop-Icon verhält: Effekt, Rückfrage, Rückgängig.
    /// </summary>
    public sealed class ShellDropTarget : IDisposable
    {
        private IDropTarget? _target;
        private bool _entered;

        public string Path { get; }

        private ShellDropTarget(string path, IDropTarget target)
        {
            Path = path;
            _target = target;
        }

        /// <summary>Drop-Ziel für einen Pfad oder Analysenamen, oder null, wenn das Objekt keines anbietet.</summary>
        public static ShellDropTarget? Create(string path, IntPtr ownerHwnd)
        {
            if (SHParseDisplayName(path, IntPtr.Zero, out var pidl, 0, out _) != 0 || pidl == IntPtr.Zero) return null;
            object? folderObj = null;
            try
            {
                var iidFolder = typeof(IShellFolder).GUID;
                if (SHBindToParent(pidl, ref iidFolder, out folderObj, out var child) != 0 || folderObj is not IShellFolder folder) return null;

                var iidDrop = typeof(IDropTarget).GUID;
                int hr = folder.GetUIObjectOf(ownerHwnd, 1, new[] { child }, ref iidDrop, IntPtr.Zero, out var dropObj);
                return hr == 0 && dropObj is IDropTarget target ? new ShellDropTarget(path, target) : null;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to get shell drop target: {ex.Message}");
                return null;
            }
            finally
            {
                if (folderObj != null) Marshal.ReleaseComObject(folderObj);
                Marshal.FreeCoTaskMem(pidl);
            }
        }

        /// <summary>DragEnter beim ersten Aufruf, danach DragOver. Liefert den vom Ziel gewählten Effekt.</summary>
        public int DragOver(ComIDataObject data, int keyState, int screenX, int screenY, int allowedEffects)
        {
            if (_target == null) return 0;
            int effect = allowedEffects;
            try
            {
                var pt = new POINTL { x = screenX, y = screenY };
                if (!_entered)
                {
                    _entered = true;
                    _target.DragEnter(data, keyState, pt, ref effect);
                }
                else
                {
                    _target.DragOver(keyState, pt, ref effect);
                }
            }
            catch
            {
                effect = 0;
            }
            return effect;
        }

        public int Drop(ComIDataObject data, int keyState, int screenX, int screenY, int allowedEffects)
        {
            if (_target == null) return 0;
            int effect = allowedEffects;
            try
            {
                var pt = new POINTL { x = screenX, y = screenY };
                if (!_entered) _target.DragEnter(data, keyState, pt, ref effect);
                effect = allowedEffects;
                _target.Drop(data, keyState, pt, ref effect);
                _entered = false;
                // Ziel ist meist der Papierkorb; Explorer löscht evtl. erst im Hintergrund (App prüft verzögert nach)
                VirtualShellItems.NotifyRecycleBinMayHaveChanged();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Shell drop failed: {ex.Message}");
                effect = 0;
            }
            return effect;
        }

        public void Dispose()
        {
            if (_target == null) return;
            try
            {
                if (_entered) _target.DragLeave();
            }
            catch { }
            Marshal.ReleaseComObject(_target);
            _target = null;
            _entered = false;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINTL
        {
            public int x;
            public int y;
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("00000122-0000-0000-C000-000000000046")]
        private interface IDropTarget
        {
            void DragEnter([MarshalAs(UnmanagedType.Interface)] ComIDataObject pDataObj, int grfKeyState, POINTL pt, ref int pdwEffect);
            void DragOver(int grfKeyState, POINTL pt, ref int pdwEffect);
            void DragLeave();
            void Drop([MarshalAs(UnmanagedType.Interface)] ComIDataObject pDataObj, int grfKeyState, POINTL pt, ref int pdwEffect);
        }

        // Nur bis GetUIObjectOf deklariert - Reihenfolge muss ShObjIdl.h entsprechen
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214E6-0000-0000-C000-000000000046")]
        private interface IShellFolder
        {
            void ParseDisplayName(IntPtr hwnd, IntPtr pbc, [MarshalAs(UnmanagedType.LPWStr)] string pszDisplayName, IntPtr pchEaten, out IntPtr ppidl, IntPtr pdwAttributes);
            void EnumObjects(IntPtr hwnd, int grfFlags, out IntPtr ppenumIDList);
            void BindToObject(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
            void BindToStorage(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
            [PreserveSig] int CompareIDs(IntPtr lParam, IntPtr pidl1, IntPtr pidl2);
            void CreateViewObject(IntPtr hwndOwner, ref Guid riid, out IntPtr ppv);
            void GetAttributesOf(uint cidl, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] apidl, ref uint rgfInOut);
            [PreserveSig] int GetUIObjectOf(IntPtr hwndOwner, uint cidl, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] apidl, ref Guid riid, IntPtr rgfReserved, [MarshalAs(UnmanagedType.Interface)] out object ppv);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHParseDisplayName(string name, IntPtr bindingContext, out IntPtr pidl, uint sfgaoIn, out uint sfgaoOut);

        [DllImport("shell32.dll")]
        private static extern int SHBindToParent(IntPtr pidl, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppv, out IntPtr ppidlLast);
    }
}
