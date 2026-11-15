using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using DeskShades.Services;
using DeskShades.ViewModels;

namespace DeskShades.Views
{
    /// <summary>Tooltip beim Überfahren eines Icons wie auf dem Desktop: Typ, Größe, Änderungsdatum.</summary>
    public partial class ShadeWindow
    {
        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr StrFormatByteSizeW(long qdw, StringBuilder pszBuf, int cchBuf);

        // Erst beim Öffnen berechnet - beim Laden hunderter Icons wäre das zu teuer. Typ/Größe/Datum kommen
        // aus dem Hintergrund: ein nicht erreichbares Netzlaufwerk ließ sonst die Oberfläche hängen.
        private void IconItem_ToolTipOpening(object sender, ToolTipEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.DataContext is not ShadeItemViewModel vm || _draggingItem != null || IsRenaming)
            {
                e.Handled = true;
                return;
            }
            // Ohne Namen unter den Icons steht der Name im Tooltip
            string? name = Shade.ShowItemLabels ? null : LocalizationService.Instance.Format("InfoTip_Name", vm.Title);
            if (VirtualShellItems.IsVirtual(vm.Model.TargetPath))
            {
                if (name == null) e.Handled = true;
                else fe.ToolTip = vm.Title;
                return;
            }
            var tip = new System.Windows.Controls.ToolTip { Content = name ?? "…" };
            fe.ToolTip = tip;
            _ = FillInfoTipAsync(tip, vm.Model.TargetPath, name);
        }

        private static async Task FillInfoTipAsync(System.Windows.Controls.ToolTip tip, string path, string? name)
        {
            var text = await Task.Run(() => BuildInfoTip(path));
            if (name != null) text = string.IsNullOrEmpty(text) ? name : name + Environment.NewLine + text;
            if (string.IsNullOrEmpty(text)) tip.IsOpen = false;
            else tip.Content = text;
        }

        private static string BuildInfoTip(string path)
        {
            var loc = LocalizationService.Instance;
            var lines = new StringBuilder();
            try
            {
                var type = DesktopIconManager.GetShellTypeName(path);
                if (!string.IsNullOrEmpty(type)) lines.AppendLine(loc.Format("InfoTip_Type", type));

                if (File.Exists(path))
                {
                    var info = new FileInfo(path);
                    var size = new StringBuilder(32);
                    StrFormatByteSizeW(info.Length, size, size.Capacity);
                    lines.AppendLine(loc.Format("InfoTip_Size", size));
                    lines.Append(loc.Format("InfoTip_Modified", info.LastWriteTime.ToString("g")));
                }
                else if (Directory.Exists(path))
                {
                    lines.Append(loc.Format("InfoTip_Modified", Directory.GetLastWriteTime(path).ToString("g")));
                }
            }
            catch
            {
                // Netzlaufwerk weg o.ä.: dann eben ohne Tooltip
            }
            return lines.ToString().TrimEnd();
        }
    }
}
