using System.Windows;
using System.Windows.Input;
using DeskShades.Models;
using DeskShades.Services;
using DeskShades.ViewModels;
using WpfDragEventArgs = System.Windows.DragEventArgs;

namespace DeskShades.Views
{
    public partial class ShadeWindow
    {
        private ShadeTabViewModel? GetTabVmFromEvent(object sender)
        {
            if (sender is FrameworkElement fe)
            {
                if (fe.DataContext is ShadeTabViewModel tvm) return tvm;
                if (fe is MenuItem mi && mi.Parent is ContextMenu cm && cm.PlacementTarget is FrameworkElement pfe)
                    return pfe.DataContext as ShadeTabViewModel;
            }
            return null;
        }

        private void TabHeader_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            var vm = GetTabVmFromEvent(sender);
            if (vm != null)
            {
                if (e.ClickCount >= 2)
                {
                    RenameTab(vm.Model);
                    e.Handled = true;
                    return;
                }

                SelectTab(vm.Index);

                if (e.LeftButton == MouseButtonState.Pressed)
                {
                    DragMove();
                    SnapDockService.SnapShadePosition(this, ((App)System.Windows.Application.Current).OpenWindows, ((App)System.Windows.Application.Current).Settings);
                }
                e.Handled = true;
            }
        }

        private void TabHeader_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            var vm = GetTabVmFromEvent(sender);
            if (vm != null)
            {
                SelectTab(vm.Index);
            }
        }

        private void TabHeader_DragEnter(object sender, WpfDragEventArgs e)
        {
            var vm = GetTabVmFromEvent(sender);
            if (vm != null && !vm.IsActive)
            {
                _hoveredTabVm = vm;
                _tabHoverTimer?.Stop();
                _tabHoverTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
                _tabHoverTimer.Tick += (s, args) =>
                {
                    _tabHoverTimer?.Stop();
                    if (_hoveredTabVm != null)
                    {
                        SelectTab(_hoveredTabVm.Index);
                    }
                };
                _tabHoverTimer.Start();
            }
        }

        private void TabHeader_DragOver(object sender, WpfDragEventArgs e)
        {
            // Gleiche Logik wie das Fenster (Effekt + Shell-Drag-Bild weiterbewegen)
            ShadeWindow_DragOver(sender, e);
        }

        private void TabHeader_DragLeave(object sender, WpfDragEventArgs e)
        {
            _tabHoverTimer?.Stop();
            _hoveredTabVm = null;
        }

        private void TabHeader_Drop(object sender, WpfDragEventArgs e)
        {
            _tabHoverTimer?.Stop();
            var vm = GetTabVmFromEvent(sender);
            if (vm != null)
            {
                SelectTab(vm.Index);
            }
            ShadeWindow_Drop(sender, e);
        }

        private void AddTabButton_Click(object sender, RoutedEventArgs e)
        {
            CreateNewTab();
        }

        private void AddTabMenu_Click(object sender, RoutedEventArgs e)
        {
            CreateNewTab();
        }

        private void RenameTab_Click(object sender, RoutedEventArgs e)
        {
            var vm = GetTabVmFromEvent(sender);
            var tab = vm?.Model ?? Shade.ActiveTab;
            RenameTab(tab);
        }

        private void DeleteTab_Click(object sender, RoutedEventArgs e)
        {
            var vm = GetTabVmFromEvent(sender);
            var tab = vm?.Model ?? Shade.ActiveTab;
            DeleteTab(tab);
        }

        private void DetachTab_Click(object sender, RoutedEventArgs e)
        {
            var vm = GetTabVmFromEvent(sender);
            var tab = vm?.Model ?? Shade.ActiveTab;
            DetachTab(tab);
        }

        private void AutoOrgTab_Click(object sender, RoutedEventArgs e)
        {
            var vm = GetTabVmFromEvent(sender);
            var tab = vm?.Model ?? Shade.ActiveTab;
            var dialog = new InputDialog(LocalizationService.Instance.Get("Tab_AutoRoutingTitle"), LocalizationService.Instance.Get("Tab_AutoRoutingPrompt"), tab.AutoOrganizeRules ?? "") { Owner = this };
            if (dialog.ShowDialog() == true)
            {
                // Regeln allein reichen; das Inbox-Flag würde den Tab sonst auch zum Auffang-Tab machen
                tab.AutoOrganizeRules = dialog.Answer.Trim();
                RebuildTabViewModels();
                SettingsChanged?.Invoke();
            }
        }

        public void SelectTab(int index)
        {
            if (index < 0 || index >= Shade.Tabs.Count) return;
            if (index == Shade.ActiveTabIndex && ItemViewModels.Count > 0) return;

            SyncTabItems();
            Shade.ActiveTabIndex = index;
            for (int i = 0; i < TabViewModels.Count; i++)
            {
                TabViewModels[i].IsActive = (i == index);
                TabViewModels[i].Refresh();
            }
            LoadActiveTabItems();
            if (Shade.AutoArrangeIcons)
            {
                ArrangeItems();
            }
            SettingsChanged?.Invoke();
        }

        public void CreateNewTab(string? title = null)
        {
            SyncTabItems();
            var newTab = new ShadeTabModel
            {
                Title = title ?? LocalizationService.Instance.Format("Tab_DefaultTitle", Shade.Tabs.Count + 1),
                AutoArrangeIcons = true
            };
            Shade.Tabs.Add(newTab);
            RebuildTabViewModels();
            SelectTab(Shade.Tabs.Count - 1);
            SettingsChanged?.Invoke();
        }

        public void RenameTab(ShadeTabModel tab)
        {
            var dialog = new InputDialog(LocalizationService.Instance.Get("Tab_RenameTitle"), LocalizationService.Instance.Get("Tab_RenamePrompt"), tab.Title) { Owner = this };
            if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.Answer))
            {
                tab.Title = dialog.Answer.Trim();
                RebuildTabViewModels();
                SettingsChanged?.Invoke();
            }
        }

        public void DeleteTab(ShadeTabModel tab)
        {
            if (Shade.Tabs.Count <= 1)
            {
                MessageDialog.Show(this, LocalizationService.Instance.Get("Tab_MinOneTab"), LocalizationService.Instance.Get("Tab_CloseTitle"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var res = MessageDialog.Show(this, LocalizationService.Instance.Format("Tab_ConfirmDelete", tab.Title), LocalizationService.Instance.Get("Tab_DeleteTitle"), MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (res != MessageBoxResult.Yes) return;

            int idx = Shade.Tabs.IndexOf(tab);
            if (idx < 0) return;

            Shade.Tabs.RemoveAt(idx);
            if (idx < Shade.ActiveTabIndex)
            {
                Shade.ActiveTabIndex--;
            }
            if (Shade.ActiveTabIndex >= Shade.Tabs.Count)
            {
                Shade.ActiveTabIndex = Shade.Tabs.Count - 1;
            }
            RebuildTabViewModels();
            LoadActiveTabItems();
            ((App)System.Windows.Application.Current).ReleaseOrphanedDesktopIcons(tab.Items);
            SettingsChanged?.Invoke();
        }

        public void DetachTab(ShadeTabModel tab)
        {
            if (Shade.Tabs.Count <= 1)
            {
                MessageDialog.Show(this, LocalizationService.Instance.Get("Tab_DetachSingle"), LocalizationService.Instance.Get("Tab_DetachTitle"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // Komplette Kopie aller Einstellungen (Schatten, Schriften, Textfarben, Titelleiste, Tönung ...),
            // danach nur Identität, Position und Inhalt anpassen.
            var newShade = System.Text.Json.JsonSerializer.Deserialize<ShadeModel>(System.Text.Json.JsonSerializer.Serialize(Shade))!;
            newShade.Id = Guid.NewGuid().ToString();
            newShade.Title = tab.Title;
            newShade.X = Left + 30;
            newShade.Y = Top + 30;
            newShade.Width = Width;
            newShade.Height = Height;
            newShade.IsRolledUp = false;
            newShade.IsAutoOrganizer = false;
            newShade.AutoOrganizeExtensions = null;
            newShade.DisplayProfiles.Clear();
            newShade.Tabs.Clear();
            newShade.ActiveTabIndex = 0;

            newShade.Tabs.Add(new ShadeTabModel
            {
                Title = tab.Title,
                IsAutoOrganizer = tab.IsAutoOrganizer,
                AutoOrganizeRules = tab.AutoOrganizeRules,
                AutoArrangeIcons = tab.AutoArrangeIcons
            });
            foreach (var item in tab.Items)
            {
                newShade.Tabs[0].Items.Add(item);
            }

            int idx = Shade.Tabs.IndexOf(tab);
            Shade.Tabs.Remove(tab);
            if (idx >= 0 && idx < Shade.ActiveTabIndex) Shade.ActiveTabIndex--;
            if (Shade.ActiveTabIndex >= Shade.Tabs.Count) Shade.ActiveTabIndex = Shade.Tabs.Count - 1;
            RebuildTabViewModels();
            LoadActiveTabItems();
            SettingsChanged?.Invoke();

            var app = (App)System.Windows.Application.Current;
            app.Settings.Shades.Add(newShade);
            app.ApplySettingsToAllWindows();
            app.CreateShadeWindowDirect(newShade);
        }

        public void AddFileToTab(string filePath, ShadeTabModel? targetTab)
        {
            if (targetTab == null || targetTab == Shade.ActiveTab)
            {
                AddDroppedFile(filePath);
                return;
            }

            var displayName = DesktopIconManager.GetShellDisplayName(filePath);
            var model = CreateItemModel(filePath, displayName);
            targetTab.Items.Add(model);
            SettingsChanged?.Invoke();
            _ = ParkRealIconWithRetryAsync(model, displayName);
        }
    }
}
