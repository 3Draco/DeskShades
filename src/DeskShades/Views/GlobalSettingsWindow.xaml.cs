using System.Windows;
using System.Windows.Controls;
using DeskShades.Models;
using DeskShades.Services;

namespace DeskShades.Views
{
    public partial class GlobalSettingsWindow : ThemedWindow
    {
        public AppSettings Settings { get; }
        private readonly App _app;
        private bool _isUpdatingUi = true;

        private readonly PropertySnapshot _settingsSnapshot;
        private readonly System.Collections.Generic.Dictionary<ShadeModel, PropertySnapshot> _shadeSnapshots = new();

        /// <summary>
        /// true = Änderungen behalten (Speichern &amp; Anwenden oder Snapshot-Restore). Sonst wird beim
        /// Schließen alles auf den Stand beim Öffnen zurückgesetzt.
        /// </summary>
        private bool _keepChanges;

        private class ShadeTargetItem
        {
            public string DisplayText { get; set; } = string.Empty;
            public ShadeModel? Shade { get; set; }

            public override string ToString() => DisplayText;
        }

        public GlobalSettingsWindow(AppSettings settings, App app)
        {
            Settings = settings;
            _app = app;
            _isUpdatingUi = true;

            DataContext = this;
            InitializeComponent();
            WindowPlacementService.ApplyAppIcon(this);

            ApplyVersionTexts();

            if (TextDockGap != null) TextDockGap.Text = Settings.DockMarginGap.ToString("0");
            if (TextSnapDistance != null) TextSnapDistance.Text = Settings.DockSnapDistance.ToString("0");
            if (GlobalIconScaleSlider != null) GlobalIconScaleSlider.Value = Math.Round((Settings.GlobalIconScale > 0 ? Settings.GlobalIconScale : 1.0) * 100);

            SelectThemeComboItem();

            // Autostart synchronisieren
            Settings.AutoStartWithWindows = AutoStartService.IsAutoStartEnabled();
            Settings.AutoStartFast = Settings.AutoStartWithWindows && AutoStartService.IsFastStartEnabled();
            if (CheckAutoStart != null) CheckAutoStart.IsChecked = Settings.AutoStartWithWindows;
            if (CheckAutoStartFast != null) CheckAutoStartFast.IsChecked = Settings.AutoStartFast;

            // Ausgangszustand für "Abbrechen" sichern (Regler wirken live und werden sofort gespeichert).
            // IsHiddenGlobally ausnehmen: ein Desktop-Doppelklick während das Fenster offen ist, zählt nicht.
            _settingsSnapshot = new PropertySnapshot(Settings, new[] { nameof(AppSettings.IsHiddenGlobally) });
            foreach (var shade in Settings.Shades)
            {
                _shadeSnapshots[shade] = new PropertySnapshot(shade, ShadeSettingsDialog.NonDialogProperties);
            }

            // Peek Hotkey initialisieren
            if (PeekHotkeyCombo != null)
            {
                foreach (ComboBoxItem item in PeekHotkeyCombo.Items)
                {
                    if (item.Tag is string tag && string.Equals(tag, Settings.PeekHotkey, StringComparison.OrdinalIgnoreCase))
                    {
                        PeekHotkeyCombo.SelectedItem = item;
                        break;
                    }
                }
                if (PeekHotkeyCombo.SelectedIndex == -1) PeekHotkeyCombo.SelectedIndex = 0;
            }

            RefreshShadesList();
            InitAppearancePage();
            InitGlobalFontFamilies();
            InitLanguages();
            UpdateLocalizedTexts();

            LocalizationService.Instance.LanguageChanged += OnLanguageChanged;

            _isUpdatingUi = false;
        }

        /// <summary>
        /// Versionsanzeige aus der Assembly (csproj &lt;Version&gt;) statt fest im XAML.
        /// </summary>
        private void ApplyVersionTexts()
        {
            var info = System.Reflection.Assembly.GetExecutingAssembly()
                .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
                .FirstOrDefault()?.InformationalVersion ?? "?";
            // .NET hängt ggf. "+<Commit-Hash>" an
            var version = "v" + info.Split('+')[0];
#if DEBUG
            const string buildType = "Debug";
#else
            const string buildType = "Release";
#endif
            if (TxtAboutVersion != null) TxtAboutVersion.Text = $"{version} ({buildType})";
        }

        private void BuyMeACoffee_Click(object sender, RoutedEventArgs e)
        {
            const string url = "https://buymeacoffee.com/svendracoa";
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
            }
            catch (Exception ex)
            {
                // Kein Standardbrowser o. ä.: Adresse zeigen, damit man sie selbst öffnen kann
                MessageDialog.Show(this, $"{ex.Message}\n\n{url}", "DeskShades", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
            if (!_keepChanges)
            {
                RevertChanges();
            }
            base.OnClosed(e);
        }

        /// <summary>
        /// "Abbrechen": alle Einstellungen und Shade-Eigenschaften auf den Stand beim Öffnen zurücksetzen.
        /// Aktionen wie Shade anlegen/löschen bleiben bestehen (die wurden bereits ausdrücklich bestätigt).
        /// </summary>
        private void RevertChanges()
        {
            bool autoStartChanged = Settings.AutoStartWithWindows != (bool)_settingsSnapshot.GetOriginal(nameof(AppSettings.AutoStartWithWindows))!
                || Settings.AutoStartFast != (bool)_settingsSnapshot.GetOriginal(nameof(AppSettings.AutoStartFast))!;
            bool languageChanged = !string.Equals(Settings.Language, _settingsSnapshot.GetOriginal(nameof(AppSettings.Language)) as string, StringComparison.OrdinalIgnoreCase);

            _settingsSnapshot.Restore();
            foreach (var (shade, snapshot) in _shadeSnapshots)
            {
                if (Settings.Shades.Contains(shade)) snapshot.Restore();
            }

            if (autoStartChanged) AutoStartService.SetAutoStart(Settings.AutoStartWithWindows, Settings.AutoStartFast);
            if (languageChanged) LocalizationService.Instance.SetLanguage(Settings.Language);

            if (_app != null)
            {
                _app.ApplySettingsToAllWindows();
                foreach (var win in _app.OpenWindows)
                {
                    if (win.Shade.AutoArrangeIcons) win.ArrangeItems();
                }
            }
        }

        private void OnLanguageChanged()
        {
            Dispatcher.Invoke(() =>
            {
                UpdateLocalizedTexts();
            });
        }

        public void UpdateLocalizedTexts()
        {
            var loc = LocalizationService.Instance;

            // Alle festen Texte sind per {loc:Loc ...} im XAML gebunden und aktualisieren sich selbst.
            // Hier nur, was im Code zusammengesetzt wird bzw. als Daten in Listen steht.
            Title = loc.Get("Settings_WindowTitle");
            RefreshCommandList();

            if (!_isUpdatingUi)
            {
                // "🌟 Alle Shades" und "Standard (System)" stehen als Einträge in Listen.
                // Neu aufbauen, ohne dass die Auswahl-Handler dabei etwas an den Shades ändern.
                _isUpdatingUi = true;
                try
                {
                    RefreshShadesList();
                    InitGlobalFontFamilies();
                }
                finally
                {
                    _isUpdatingUi = false;
                }
                LoadSelectedShadeAppearance();
            }
        }

        private void InitLanguages()
        {
            if (LanguageComboBox == null) return;
            var languages = LocalizationService.Instance.AvailableLanguages;
            LanguageComboBox.ItemsSource = languages;
            LanguageComboBox.DisplayMemberPath = "DisplayName";
            LanguageComboBox.SelectedValuePath = "Culture";

            var currentLang = string.IsNullOrWhiteSpace(Settings.Language) ? "de-DE" : Settings.Language;
            LanguageComboBox.SelectedValue = currentLang;
        }

        private void LanguageComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingUi || LanguageComboBox?.SelectedValue is not string langCode) return;
            Settings.Language = langCode;
            LocalizationService.Instance.SetLanguage(langCode);
            _app?.ApplySettingsToAllWindows();
        }

        private void Nav_Checked(object sender, RoutedEventArgs e)
        {
            if (PageHome == null || PageAppearance == null || PageGeneral == null || PageLayout == null || PageOrganize == null || PageSnapshots == null || PageRemote == null || PageAbout == null)
                return;

            PageHome.Visibility = Visibility.Collapsed;
            PageGeneral.Visibility = Visibility.Collapsed;
            PageAppearance.Visibility = Visibility.Collapsed;
            PageLayout.Visibility = Visibility.Collapsed;
            PageOrganize.Visibility = Visibility.Collapsed;
            PageSnapshots.Visibility = Visibility.Collapsed;
            PageRemote.Visibility = Visibility.Collapsed;
            PageAbout.Visibility = Visibility.Collapsed;

            if (NavHome?.IsChecked == true) PageHome.Visibility = Visibility.Visible;
            else if (NavGeneral?.IsChecked == true) PageGeneral.Visibility = Visibility.Visible;
            else if (NavAppearance?.IsChecked == true) PageAppearance.Visibility = Visibility.Visible;
            else if (NavLayout?.IsChecked == true) PageLayout.Visibility = Visibility.Visible;
            else if (NavOrganize?.IsChecked == true) PageOrganize.Visibility = Visibility.Visible;
            else if (NavSnapshots?.IsChecked == true)
            {
                PageSnapshots.Visibility = Visibility.Visible;
                RefreshSnapshotsList();
            }
            else if (NavRemote?.IsChecked == true)
            {
                PageRemote.Visibility = Visibility.Visible;
                RefreshTouchPortalStatus();
            }
            else if (NavAbout?.IsChecked == true) PageAbout.Visibility = Visibility.Visible;
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
