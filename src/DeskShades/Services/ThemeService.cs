using Microsoft.Win32;
using System.Windows;
using System.Windows.Media;
using Application = System.Windows.Application;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;
using Control = System.Windows.Controls.Control;
using TextBox = System.Windows.Controls.TextBox;
using Color = System.Windows.Media.Color;

namespace DeskShades.Services
{
    /// <summary>
    /// Design der Bedienfenster (Control Center, Dialoge, Kontextmenüs). Wird einmal beim Start gesetzt;
    /// ein Wechsel wirkt nach Neustart, weil die Fenster ihre Ressourcen per StaticResource beziehen.
    /// Die Shades auf dem Desktop sind davon unabhängig (Themes/ShadeResources.xaml).
    /// </summary>
    public static class ThemeService
    {
        public const string System = "System";
        public const string Light = "Light";
        public const string Dark = "Dark";

        public static readonly string[] All = { System, Light, Dark };

        /// <summary>Beim Start geladenes Design (normalisiert).</summary>
        public static string Active { get; private set; } = System;

        /// <summary>True, wenn die Windows-Titelleiste dunkel gezeichnet werden soll (Fluent dunkel).</summary>
        public static bool UsesDarkTitleBar { get; private set; }

        /// <summary>
        /// Unbekannte oder fehlende Werte gelten als System – auch das 2026-11 entfernte Design „Cyber“
        /// (früher „Cyberpunk“).
        /// </summary>
        public static string Normalize(string? value) =>
            All.FirstOrDefault(t => string.Equals(t, value, StringComparison.OrdinalIgnoreCase)) ?? System;

        /// <summary>
        /// Lädt das Design in die Anwendungsressourcen. Schlägt Fluent fehl (die WPF-API gilt noch als
        /// experimentell), bleiben die eigenen Styles mit Ersatzwerten (WPF-Standardoptik) und der Fehler
        /// wird zurückgegeben.
        /// </summary>
        public static Exception? Apply(Application app, string? setting)
        {
            var theme = Normalize(setting);
            var dictionaries = app.Resources.MergedDictionaries;
            dictionaries.Clear();
            Active = theme;

            // Hoher Kontrast (Windows-Einstellung) hat Vorrang vor der Auswahl: Fluent.HC nimmt die Systemfarben
            bool highContrast = HighContrastOverride ?? SystemParameters.HighContrast;
            bool dark = !highContrast && (theme == Dark || (theme == System && !IsSystemLightTheme()));
            string variant = highContrast ? "HC" : dark ? "Dark" : "Light";
            IsHighContrast = highContrast;
            try
            {
                var fluent = new ResourceDictionary
                {
                    Source = new Uri($"pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.{variant}.xaml")
                };
                dictionaries.Add(fluent);
                dictionaries.Add(LoadOwn("Fluent.xaml"));
                dictionaries.Add(CreateFluentAliases(fluent, lightTheme: variant == "Light"));
                UsesDarkTitleBar = dark;
                return null;
            }
            catch (Exception ex)
            {
                dictionaries.Clear();
                dictionaries.Add(LoadOwn("Fluent.xaml"));
                dictionaries.Add(CreateFluentAliases(new ResourceDictionary(), lightTheme: false));
                UsesDarkTitleBar = false;
                return ex;
            }
        }

        /// <summary>True, wenn beim Start Hoher Kontrast aktiv war (Fluent.HC geladen).</summary>
        public static bool IsHighContrast { get; private set; }

        /// <summary>Nur für Tests/Render-Prüfungen: Hohen Kontrast erzwingen oder abschalten (null = Windows-Einstellung).</summary>
        internal static bool? HighContrastOverride { get; set; }

        private static ResourceDictionary LoadOwn(string file) =>
            new() { Source = new Uri($"pack://application:,,,/DeskShades;component/Themes/{file}") };

        /// <summary>
        /// Ds-Schlüssel, die im Fluent-Design direkt auf Fluent-Ressourcen zeigen. Die Fenster beziehen sie
        /// per StaticResource, deshalb muss jeder Schlüssel existieren – fehlt eine Fluent-Ressource, gilt ein Ersatz.
        /// </summary>
        private static ResourceDictionary CreateFluentAliases(ResourceDictionary fluent, bool lightTheme)
        {
            var aliases = new ResourceDictionary();

            void Brush(string key, params string[] candidates)
            {
                var found = candidates.FirstOrDefault(fluent.Contains);
                aliases[key] = found != null ? fluent[found] : new SolidColorBrush(Color.FromRgb(0x80, 0x80, 0x80));
            }

            Brush("DsSurfaceBrush", "SolidBackgroundFillColorSecondaryBrush", "LayerFillColorDefaultBrush");
            Brush("DsInsetBrush", "ControlFillColorInputActiveBrush", "ControlFillColorDefaultBrush");
            Brush("DsBorderMutedBrush", "CardStrokeColorDefaultBrush", "ControlStrokeColorDefaultBrush");
            Brush("DsCardStrokeBrush", "CardStrokeColorDefaultBrush");
            if (lightTheme)
            {
                // Fluent hell zeichnet Karten- und Listenrahmen mit 6 % Schwarz – auf Weiß kaum zu sehen
                aliases["DsBorderMutedBrush"] = Frozen(Color.FromRgb(0xC8, 0xC8, 0xC8));
                aliases["DsCardStrokeBrush"] = Frozen(Color.FromRgb(0xD4, 0xD4, 0xD4));
            }
            Brush("DsAccentBrush", "AccentFillColorDefaultBrush");
            Brush("DsAccentHoverBrush", "AccentFillColorSecondaryBrush", "AccentFillColorDefaultBrush");
            Brush("DsTextPrimaryBrush", "TextFillColorPrimaryBrush");
            Brush("DsTextSecondaryBrush", "TextFillColorSecondaryBrush");
            Brush("DsWarningBrush", "SystemFillColorCautionBrush");

            Style? Get(string key) => fluent.Contains(key) ? fluent[key] as Style : null;

            void Alias(string key, string fluentKey, Type targetType)
            {
                // Ohne Fluent-Style ein leerer Style: dann gilt die WPF-Standardoptik statt eines Ladefehlers
                aliases[key] = Get(fluentKey) ?? new Style(targetType);
            }

            Alias("DsButtonPrimary", "AccentButtonStyle", typeof(Button));
            Alias("DsButtonSecondary", "DefaultButtonStyle", typeof(Button));
            Alias("DsCheckBox", "DefaultCheckBoxStyle", typeof(CheckBox));
            Alias("DsTextBox", "DefaultTextBoxStyle", typeof(TextBox));
            Alias("DsComboBox", "DefaultComboBoxStyle", typeof(ComboBox));

            if (lightTheme)
            {
                // Fluent hell umrandet Buttons, Dropdowns und Textfelder fast unsichtbar: kräftigerer Rahmen, auch ohne eigenen Style
                var strongBorder = Frozen(Color.FromRgb(0xA8, 0xA8, 0xA8));
                if (Get("DefaultButtonStyle") is { } defaultButton)
                {
                    var button = new Style(typeof(Button), defaultButton);
                    button.Setters.Add(new Setter(Control.BorderBrushProperty, strongBorder));
                    aliases["DsButtonSecondary"] = button;
                    aliases[typeof(Button)] = button;
                }
                if (Get("DefaultComboBoxStyle") is { } defaultComboBox)
                {
                    var comboBox = new Style(typeof(ComboBox), defaultComboBox);
                    comboBox.Setters.Add(new Setter(Control.BorderBrushProperty, strongBorder));
                    aliases["DsComboBox"] = comboBox;
                    aliases[typeof(ComboBox)] = comboBox;
                }
                if (Get("DefaultTextBoxStyle") is { } defaultTextBox)
                {
                    var textBox = new Style(typeof(TextBox), defaultTextBox);
                    textBox.Setters.Add(new Setter(Control.BorderBrushProperty, strongBorder));
                    aliases["DsTextBox"] = textBox;
                    aliases[typeof(TextBox)] = textBox;
                }
            }

            var danger = new Style(typeof(Button), aliases["DsButtonSecondary"] as Style);
            if (fluent.Contains("SystemFillColorCriticalBrush"))
                danger.Setters.Add(new Setter(Control.ForegroundProperty, fluent["SystemFillColorCriticalBrush"]));
            aliases["DsButtonDanger"] = danger;

            return aliases;
        }

        private static SolidColorBrush Frozen(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        /// <summary>Windows-Einstellung „App-Modus“ (hell/dunkel). Fehlt der Wert, gilt hell (Windows-Standard).</summary>
        private static bool IsSystemLightTheme()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                return key?.GetValue("AppsUseLightTheme") is not int value || value != 0;
            }
            catch
            {
                return true;
            }
        }
    }
}
