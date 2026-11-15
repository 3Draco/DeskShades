using System.Reflection;
using System.Runtime.InteropServices;
using ComIDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;
using WpfDragDropEffects = System.Windows.DragDropEffects;
using WpfIDataObject = System.Windows.IDataObject;
using WpfPoint = System.Windows.Point;

namespace DeskShades.Services
{
    [StructLayout(LayoutKind.Sequential)]
    public struct Win32Point
    {
        public int X;
        public int Y;

        public Win32Point(int x, int y)
        {
            X = x;
            Y = y;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct DROPDESCRIPTION
    {
        public int Type; // 8 = DROPIMAGE_NOIMAGE (unterdrückt Drop-Description Text/Badge), -1 = DROPIMAGE_INVALID
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string SzMessage;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string SzInsert;
    }

    [ComImport]
    [Guid("4657278A-411B-11D2-839A-00C04FD918D0")]
    internal class DragDropHelperClass
    {
    }

    [ComImport]
    [Guid("4657278B-411B-11D2-839A-00C04FD918D0")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IDropTargetHelper
    {
        [PreserveSig]
        int DragEnter(
            [In] IntPtr hwndTarget,
            [In, MarshalAs(UnmanagedType.Interface)] ComIDataObject pDataObject,
            [In] ref Win32Point ppt,
            [In] int dwEffect);

        [PreserveSig]
        int DragLeave();

        [PreserveSig]
        int DragOver(
            [In] ref Win32Point ppt,
            [In] int dwEffect);

        [PreserveSig]
        int Drop(
            [In, MarshalAs(UnmanagedType.Interface)] ComIDataObject pDataObject,
            [In] ref Win32Point ppt,
            [In] int dwEffect);

        [PreserveSig]
        int Show(
            [In, MarshalAs(UnmanagedType.Bool)] bool fShow);
    }

    /// <summary>
    /// Verbindet WPF Drag-Events mit dem Windows Shell IDropTargetHelper,
    /// damit beim Ziehen von Windows Desktop-/Explorer-Icons das native, transparente
    /// Shell-Drag-Image (Icon-Vorschau) über dem Shade gerendert wird.
    /// Unterdrückt durch Setzen von DROPIMAGE_NOIMAGE (8) das zusätzliche "Verschieben"-Textbadge.
    /// </summary>
    public static class DropTargetHelperService
    {
        private static readonly IDropTargetHelper? _helper;
        private static uint _dropDescriptionFormat;

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern uint RegisterClipboardFormat(string lpszFormat);

        static DropTargetHelperService()
        {
            try
            {
                _helper = (IDropTargetHelper)new DragDropHelperClass();
            }
            catch
            {
                _helper = null;
            }

            try
            {
                _dropDescriptionFormat = RegisterClipboardFormat("DropDescription");
            }
            catch
            {
                _dropDescriptionFormat = 0;
            }
        }

        public static void DragEnter(IntPtr hwnd, WpfIDataObject data, WpfPoint screenPt, WpfDragDropEffects effect)
        {
            if (_helper == null) return;
            try
            {
                var comData = GetComDataObject(data);
                if (comData != null)
                {
                    ClearDropDescription(comData);
                    var pt = new Win32Point((int)screenPt.X, (int)screenPt.Y);
                    _helper.DragEnter(hwnd, comData, ref pt, 0);
                }
            }
            catch { }
        }

        public static void DragOver(WpfIDataObject data, WpfPoint screenPt, WpfDragDropEffects effect)
        {
            if (_helper == null) return;
            try
            {
                var comData = GetComDataObject(data);
                if (comData != null)
                {
                    ClearDropDescription(comData);
                }
                var pt = new Win32Point((int)screenPt.X, (int)screenPt.Y);
                _helper.DragOver(ref pt, 0);
            }
            catch { }
        }

        public static void DragLeave()
        {
            if (_helper == null) return;
            try
            {
                _helper.DragLeave();
            }
            catch { }
        }

        public static void Drop(WpfIDataObject data, WpfPoint screenPt, WpfDragDropEffects effect)
        {
            if (_helper == null) return;
            try
            {
                var comData = GetComDataObject(data);
                if (comData != null)
                {
                    var pt = new Win32Point((int)screenPt.X, (int)screenPt.Y);
                    _helper.Drop(comData, ref pt, (int)effect);
                }
            }
            catch { }
        }

        private static void ClearDropDescription(ComIDataObject comData)
        {
            if (_dropDescriptionFormat == 0) return;

            try
            {
                var formatetc = new System.Runtime.InteropServices.ComTypes.FORMATETC
                {
                    cfFormat = (short)_dropDescriptionFormat,
                    dwAspect = System.Runtime.InteropServices.ComTypes.DVASPECT.DVASPECT_CONTENT,
                    lindex = -1,
                    ptd = IntPtr.Zero,
                    tymed = System.Runtime.InteropServices.ComTypes.TYMED.TYMED_HGLOBAL
                };

                var desc = new DROPDESCRIPTION
                {
                    Type = 8, // DROPIMAGE_NOIMAGE -> Verhindert das "Verschieben"-Textbadge komplett
                    SzMessage = string.Empty,
                    SzInsert = string.Empty
                };

                int size = Marshal.SizeOf(desc);
                IntPtr hGlobal = Marshal.AllocHGlobal(size);
                Marshal.StructureToPtr(desc, hGlobal, false);

                var medium = new System.Runtime.InteropServices.ComTypes.STGMEDIUM
                {
                    tymed = System.Runtime.InteropServices.ComTypes.TYMED.TYMED_HGLOBAL,
                    unionmember = hGlobal,
                    pUnkForRelease = IntPtr.Zero
                };

                try
                {
                    // fRelease = true: bei Erfolg übernimmt das Datenobjekt den Speicher
                    comData.SetData(ref formatetc, ref medium, true);
                }
                catch
                {
                    // Bei Fehler gehört der Block weiter uns - sonst Leck bei jedem DragOver
                    Marshal.FreeHGlobal(hGlobal);
                    throw;
                }
            }
            catch
            {
            }
        }

        /// <summary>
        /// Holt das echte zugrundeliegende native COM IDataObject heraus,
        /// da WPFs Wrapper-Klasse (DataObject/OleConverter) SetData-Aufrufe standardmäßig blockiert.
        /// </summary>
        internal static ComIDataObject? GetComDataObject(WpfIDataObject data)
        {
            if (data == null) return null;

            object current = data;
            for (int i = 0; i < 5; i++)
            {
                var type = current.GetType();
                var field = type.GetField("_innerData", BindingFlags.NonPublic | BindingFlags.Instance);
                if (field != null)
                {
                    var val = field.GetValue(current);
                    if (val != null)
                    {
                        current = val;
                        continue;
                    }
                }
                break;
            }

            if (current is ComIDataObject comObj)
                return comObj;

            if (data is ComIDataObject fallbackCom)
                return fallbackCom;

            return null;
        }
    }
}
