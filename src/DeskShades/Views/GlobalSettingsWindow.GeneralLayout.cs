using System.Windows;
using System.Windows.Controls;
using DeskShades.Models;
using DeskShades.Services;

namespace DeskShades.Views
{
    public partial class GlobalSettingsWindow
    {
        private void RefreshShadesList()
        {
            if (ShadesListBox != null)
            {
                ShadesListBox.ItemsSource = null;
                ShadesListBox.ItemsSource = Settings.Shades;
            }

            if (ShadeTargetComboBox == null) return;

            var prevUpdating = _isUpdatingUi;
            _isUpdatingUi = true;
            try
            {
                var targets = new System.Collections.Generic.List<ShadeTargetItem>
                {
                    new ShadeTargetItem { DisplayText = LocalizationService.Instance.Get("Target_AllShades"), Shade = null }
                };

                foreach (var f in Settings.Shades)
                {
                    targets.Add(new ShadeTargetItem { DisplayText = $"🗂️ {f.Title}", Shade = f });
                }

                // Auswahl über den Shade statt über den Index merken - nach dem Löschen würde der Index
                // sonst unbemerkt auf den nächsten Shade zeigen.
                var previousShade = (ShadeTargetComboBox.SelectedItem as ShadeTargetItem)?.Shade;
                ShadeTargetComboBox.ItemsSource = targets;
                var match = previousShade != null ? targets.FindIndex(t => t.Shade == previousShade) : 0;
                ShadeTargetComboBox.SelectedIndex = match >= 0 ? match : 0;

                RefreshMainInboxCombo();
            }
            finally
            {
                _isUpdatingUi = prevUpdating;
            }
        }

        /// <summary>Auswahl der Haupt-Inbox (Sortieren &amp; Inbox); übernommen wird sie erst beim Speichern.</summary>
        private void RefreshMainInboxCombo()
        {
            if (MainInboxCombo == null) return;
            // Vom Benutzer gewählte, noch nicht gespeicherte Auswahl bleibt beim Neuaufbau erhalten; sonst
            // den aktuellen Stand zeigen (kann sich im Shade-Dialog oder Kontextmenü geändert haben)
            var selected = _mainInboxChanged && MainInboxCombo.SelectedItem is ShadeTargetItem current
                ? current.Shade
                : FileRoutingService.GetMainInbox(Settings.Shades);

            var items = new System.Collections.Generic.List<ShadeTargetItem>
            {
                new ShadeTargetItem { DisplayText = LocalizationService.Instance.Get("Organize_NoInbox"), Shade = null }
            };
            foreach (var f in Settings.Shades)
            {
                items.Add(new ShadeTargetItem { DisplayText = $"📥 {(string.IsNullOrWhiteSpace(f.Title) ? "Shade" : f.Title)}", Shade = f });
            }
            var prevUpdating = _isUpdatingUi;
            _isUpdatingUi = true;
            MainInboxCombo.ItemsSource = items;
            var index = items.FindIndex(i => i.Shade == selected);
            MainInboxCombo.SelectedIndex = index >= 0 ? index : 0;
            _isUpdatingUi = prevUpdating;
        }

        private bool _mainInboxChanged;

        private void MainInboxCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_isUpdatingUi) _mainInboxChanged = true;
        }

        /// <summary>Ausgewählten Shade auf dem Desktop kurz markieren, damit man sieht, welcher es ist.</summary>
        private void ShadesListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ShadesListBox?.SelectedItem is not ShadeModel shade || _app == null) return;
            var window = _app.OpenWindows.FirstOrDefault(w => w.Shade == shade);
            if (window != null) ShadeHighlightWindow.Flash(window);
        }

        private void CreateNewShade_Click(object sender, RoutedEventArgs e)
        {
            _app?.CreateNewShade();
            RefreshShadesList();
        }

        private void EditSelectedShade_Click(object sender, RoutedEventArgs e)
        {
            if (ShadesListBox?.SelectedItem is ShadeModel selectedShade)
            {
                var dialog = new ShadeSettingsDialog(selectedShade, Settings) { Owner = this };
                void Refresh()
                {
                    // Der Dialog kann den (globalen) Andock-Abstand ändern - Feld hier nachziehen,
                    // sonst schreibt "Speichern & Anwenden" den alten Wert zurück.
                    if (TextDockGap != null) TextDockGap.Text = Settings.DockMarginGap.ToString("0");
                    _app?.ApplySettingsToAllWindows();
                    RefreshShadesList();
                    LoadSelectedShadeAppearance();
                }
                dialog.Applied += Refresh;
                dialog.ShowDialog();
                Refresh();
            }
        }

        private void DeleteSelectedShade_Click(object sender, RoutedEventArgs e)
        {
            if (ShadesListBox?.SelectedItem is ShadeModel selectedShade)
            {
                var res = MessageDialog.Show(this, LocalizationService.Instance.Format("Shade_ConfirmDelete", selectedShade.Title), LocalizationService.Instance.Get("Shade_DeleteTitle"), MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (res != MessageBoxResult.Yes) return;

                var win = _app?.OpenWindows.FirstOrDefault(w => w.Shade == selectedShade);
                if (win != null)
                {
                    _app?.OnDeleteShade(win);
                    RefreshShadesList();
                    LoadSelectedShadeAppearance();
                }
            }
        }

        private void ShowAll_Click(object sender, RoutedEventArgs e)
        {
            _app?.SetHiddenGlobally(false);
        }

        private void HideAll_Click(object sender, RoutedEventArgs e)
        {
            _app?.SetHiddenGlobally(true);
        }

        private void ShowAllTitles_Click(object sender, RoutedEventArgs e)
        {
            if (Settings == null) return;
            foreach (var f in Settings.Shades)
            {
                f.TitleBarMode = 2;
                f.ShowTitleBar = true;
            }
            _app?.ApplySettingsToAllWindows();
            LoadSelectedShadeAppearance();
        }

        private void HideAllTitles_Click(object sender, RoutedEventArgs e)
        {
            if (Settings == null) return;
            foreach (var f in Settings.Shades)
            {
                f.TitleBarMode = 0;
                f.ShowTitleBar = false;
            }
            _app?.ApplySettingsToAllWindows();
            LoadSelectedShadeAppearance();
        }

        private void ApplyGlobalIconScale_Click(object sender, RoutedEventArgs e)
        {
            if (Settings == null || GlobalIconScaleSlider == null) return;
            double scale = Math.Clamp(GlobalIconScaleSlider.Value / 100.0, 0.5, 3.0);
            Settings.GlobalIconScale = scale;
            foreach (var shade in Settings.Shades)
            {
                shade.IconScale = scale;
            }
            if (_app != null)
            {
                foreach (var win in _app.OpenWindows)
                {
                    win.SetIconScale(scale);
                }
                _app.SaveCurrentState();
            }
            MessageDialog.Show(this, LocalizationService.Instance.Format("Msg_IconScaleSetAll", GlobalIconScaleSlider.Value.ToString("F0")), "DeskShades", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void CheckAutoStart_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi || CheckAutoStart == null || Settings == null) return;
            bool enable = CheckAutoStart.IsChecked ?? false;
            bool fast = CheckAutoStartFast?.IsChecked ?? false;
            Settings.AutoStartWithWindows = enable;
            Settings.AutoStartFast = fast;
            if (!AutoStartService.SetAutoStart(enable, fast) && enable && fast)
            {
                // Aufgabe ließ sich nicht anlegen - Autostart läuft dann über den normalen Weg
                _isUpdatingUi = true;
                Settings.AutoStartFast = false;
                CheckAutoStartFast!.IsChecked = false;
                _isUpdatingUi = false;
                MessageDialog.Show(this, LocalizationService.Instance.Get("Msg_AutoStartFastFailed"), "DeskShades", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void PeekHotkeyCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingUi) return;
            if (PeekHotkeyCombo.SelectedItem is ComboBoxItem item && item.Tag is string tag)
            {
                Settings.PeekHotkey = tag;
                _app?.UpdatePeekServiceStatus();
            }
        }

        private void SelectThemeComboItem()
        {
            if (ThemeCombo == null) return;
            var current = ThemeService.Normalize(Settings.UiTheme);
            ThemeCombo.SelectedItem = ThemeCombo.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == current);
            UpdateThemeRestartHint();
        }

        private void ThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingUi || ThemeCombo?.SelectedItem is not ComboBoxItem item) return;
            Settings.UiTheme = (string)item.Tag;
            UpdateThemeRestartHint();
        }

        private void UpdateThemeRestartHint()
        {
            if (TxtThemeRestartHint == null) return;
            TxtThemeRestartHint.Visibility = ThemeService.Normalize(Settings.UiTheme) != ThemeService.Active
                ? Visibility.Visible : Visibility.Collapsed;
        }

        private void SaveAndApply_Click(object sender, RoutedEventArgs e)
        {
            if (Settings == null) return;

            if (CheckEnableDocking != null) Settings.EnableDocking = CheckEnableDocking.IsChecked ?? true;
            if (CheckDoubleClickToggle != null) Settings.EnableDesktopDoubleClickToggle = CheckDoubleClickToggle.IsChecked ?? true;
            if (CheckHideNativeIcons != null) Settings.HideNativeDesktopIconsWithShades = CheckHideNativeIcons.IsChecked ?? false;
            if (CheckAlwaysShowStartup != null) Settings.AlwaysShowOnStartup = CheckAlwaysShowStartup.IsChecked ?? true;
            if (CheckAutoOrganize != null) Settings.EnableAutoOrganize = CheckAutoOrganize.IsChecked ?? true;
            if (_mainInboxChanged && MainInboxCombo?.SelectedItem is ShadeTargetItem inboxItem)
            {
                _mainInboxChanged = false;
                FileRoutingService.SetMainInbox(Settings.Shades, inboxItem.Shade);
                if (_app != null) foreach (var win in _app.OpenWindows) win.RebuildTabViewModels();
            }
            if (CheckEnablePeek != null) Settings.EnablePeek = CheckEnablePeek.IsChecked ?? true;
            if (GlobalIconScaleSlider != null) Settings.GlobalIconScale = Math.Clamp(GlobalIconScaleSlider.Value / 100.0, 0.5, 3.0);

            if (TextDockGap != null && double.TryParse(TextDockGap.Text, out double gap))
            {
                Settings.DockMarginGap = Math.Clamp(gap, 0, 100);
            }

            if (TextSnapDistance != null && double.TryParse(TextSnapDistance.Text, out double snap))
            {
                Settings.DockSnapDistance = Math.Clamp(snap, 5, 100);
            }

            _app?.ApplySettingsToAllWindows();
            _app?.SaveCurrentState();
            _keepChanges = true;

            bool restart = ThemeService.Normalize(Settings.UiTheme) != ThemeService.Active
                && MessageDialog.Show(this, LocalizationService.Instance.Get("Theme_RestartQuestion"),
                       LocalizationService.Instance.Get("Theme_RestartTitle"), MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

            Close();
            if (restart) _app?.RestartApp();
        }
    }
}
