using System.Windows.Media;
using ComboBox = System.Windows.Controls.ComboBox;

namespace DeskShades.Services
{
    /// <summary>
    /// Schriftartenliste für Auswahlfelder (Shade-Dialog und Einstellungsfenster).
    /// Eintrag 0 ist immer "Standard (System)" in der aktuellen Sprache und steht für "keine eigene Schrift".
    /// Verglichen wird über die Position, nicht über den (übersetzten) Text.
    /// </summary>
    public static class FontListProvider
    {
        public static List<string> Build()
        {
            var fonts = Fonts.SystemFontFamilies
                .Select(f => f.Source)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .ToList();
            fonts.Insert(0, LocalizationService.Instance.Get("Font_SystemDefault"));
            return fonts;
        }

        /// <summary>Befüllt die ComboBox und wählt die Schrift aus (null/leer = Systemstandard).</summary>
        public static void Fill(ComboBox combo, string? selectedFont)
        {
            combo.ItemsSource = Build();
            Select(combo, selectedFont);
        }

        public static void Select(ComboBox combo, string? selectedFont)
        {
            if (string.IsNullOrWhiteSpace(selectedFont))
            {
                combo.SelectedIndex = 0;
                return;
            }
            combo.SelectedItem = selectedFont;
            if (combo.SelectedIndex < 0) combo.SelectedIndex = 0;
        }

        /// <summary>Gewählte Schrift oder null für den Systemstandard.</summary>
        public static string? GetSelectedFont(ComboBox combo) =>
            combo.SelectedIndex <= 0 ? null : combo.SelectedItem as string;
    }
}
