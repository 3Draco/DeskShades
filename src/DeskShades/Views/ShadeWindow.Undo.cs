using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;
using DeskShades.Models;
using DeskShades.Services;
using DeskShades.ViewModels;

namespace DeskShades.Views
{
    /// <summary>Strg+Z / Strg+Y und die Bausteine, mit denen <see cref="ShadeUndoAction"/> Einträge zurücklegt.</summary>
    public partial class ShadeWindow
    {
        /// <summary>Fügt einen Eintrag in einen bestimmten Tab ein (unbekannter Tab = aktiver Tab).</summary>
        internal void InsertItem(ShadeItemModel model, string tabId)
        {
            Shade.EnsureTabs();
            var tab = Shade.Tabs.FirstOrDefault(t => t.Id == tabId) ?? Shade.ActiveTab;
            tab.Items.Add(model);
            if (tab == Shade.ActiveTab) AddItem(new ShadeItemViewModel(model, Shade.HideShortcutArrows));

            if (Shade.AutoArrangeIcons) ArrangeItems();
            else SettingsChanged?.Invoke();
        }

        /// <summary>Echtes Desktop-Icon eines (wieder) aufgenommenen Eintrags verstecken.</summary>
        internal void ParkIcon(ShadeItemModel model)
        {
            if (VirtualShellItems.IsVirtual(model.TargetPath)) return;
            _ = ParkRealIconWithRetryAsync(model, DesktopIconManager.GetShellDisplayName(model.TargetPath));
        }

        // async void als Einstieg aus Tastatur/Menü; Fehler fängt UndoService ab und liefert sie als Hinweise
        private async void UndoLast() => ShowUndoProblems(await ((App)System.Windows.Application.Current).UndoHistory.UndoAsync(), "Msg_UndoFailed");

        private async void RedoLast() => ShowUndoProblems(await ((App)System.Windows.Application.Current).UndoHistory.RedoAsync(), "Msg_RedoFailed");

        private void ShowUndoProblems(System.Collections.Generic.IReadOnlyList<string>? problems, string messageKey)
        {
            if (problems == null || problems.Count == 0) return;
            MessageDialog.Show(this, LocalizationService.Instance.Format(messageKey, string.Join("\n", problems)),
                "DeskShades", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
