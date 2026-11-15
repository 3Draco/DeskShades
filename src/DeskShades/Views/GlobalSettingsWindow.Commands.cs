using System.Windows;
using DeskShades.Services;
using Button = System.Windows.Controls.Button;
using Clipboard = System.Windows.Clipboard;

namespace DeskShades.Views
{
    /// <summary>
    /// Reiter „Über“: Kommandozeilen-Befehle zum Nachschlagen und Kopieren sowie die Touch-Portal-Anbindung.
    /// </summary>
    public partial class GlobalSettingsWindow
    {
        /// <param name="Display">Angezeigt: Programmpfad bzw. nur das Argument (--hide …), sonst sähe man vor lauter Pfad den Befehl nicht.</param>
        /// <param name="CopyText">Kopiert: immer der vollständige Aufruf.</param>
        private sealed record CommandEntry(string Label, string Display, string CopyText);

        private void RefreshCommandList()
        {
            if (CommandList == null) return;
            var loc = LocalizationService.Instance;
            var exe = Environment.ProcessPath ?? "DeskShades.exe";

            var entries = new List<CommandEntry> { new(loc.Get("Cmd_ProgramPath"), exe, exe) };
            foreach (var (argument, verb) in ControlPipeService.CommandLineArguments)
            {
                entries.Add(new(loc.Get("Cmd_" + verb.Replace("-", "_")), argument, $"\"{exe}\" {argument}"));
            }
            CommandList.ItemsSource = entries;
            RefreshTouchPortalStatus();
        }

        private void RefreshTouchPortalStatus()
        {
            if (TouchPortalStatus == null || BtnInstallTouchPortal == null) return;
            var loc = LocalizationService.Instance;

            if (!TouchPortalPluginService.IsTouchPortalInstalled())
            {
                TouchPortalStatus.Text = loc.Get("TP_NotFound");
                BtnInstallTouchPortal.Visibility = Visibility.Collapsed;
                return;
            }
            if (TouchPortalPluginService.PackagePath == null)
            {
                TouchPortalStatus.Text = loc.Get("TP_NoPackage");
                BtnInstallTouchPortal.Visibility = Visibility.Collapsed;
                return;
            }
            bool installed = TouchPortalPluginService.IsPluginInstalled();
            TouchPortalStatus.Text = loc.Get(installed ? "TP_Installed" : "TP_NotInstalled");
            BtnInstallTouchPortal.Content = loc.Get(installed ? "Btn_TPReinstall" : "Btn_TPInstall");
            BtnInstallTouchPortal.Visibility = Visibility.Visible;
        }

        private void InstallTouchPortal_Click(object sender, RoutedEventArgs e)
        {
            var loc = LocalizationService.Instance;
            if (!TouchPortalPluginService.StartImport())
            {
                MessageDialog.Show(this, loc.Get("TP_ImportFailed"), "DeskShades", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            TouchPortalStatus.Text = loc.Get("TP_ImportStarted");
        }

        private void CopyCommand_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { Tag: string text } button) return;
            try
            {
                Clipboard.SetText(text);
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                // Zwischenablage gerade von einem anderen Programm belegt
                return;
            }

            var loc = LocalizationService.Instance;
            button.Content = loc.Get("Btn_Copied");
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            timer.Tick += (s, args) =>
            {
                timer.Stop();
                button.Content = loc.Get("Btn_Copy");
            };
            timer.Start();
        }
    }
}
