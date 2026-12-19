using System.IO;
using System.Text.Json;

namespace DeskShades.Services
{
    public class LanguageInfo
    {
        public string Culture { get; set; } = "de-DE";
        public string DisplayName { get; set; } = "Deutsch";
        public Dictionary<string, string> Strings { get; set; } = new();

        public override string ToString() => DisplayName;
    }

    /// <summary>
    /// Sprachdienst. Texte kommen aus lang\*.json (de-DE ist die Referenz und Fallback).
    /// Bindbar: XAML nutzt {loc:Loc Schlüssel} (Binding auf den Indexer), bei Sprachwechsel wird
    /// "Item[]" gemeldet und alle gebundenen Texte aktualisieren sich live.
    /// </summary>
    public class LocalizationService : System.ComponentModel.INotifyPropertyChanged
    {
        private static LocalizationService? _instance;
        public static LocalizationService Instance => _instance ??= new LocalizationService();

        private readonly Dictionary<string, LanguageInfo> _languages = new(StringComparer.OrdinalIgnoreCase);
        private LanguageInfo _currentLanguage;

        public event Action? LanguageChanged;
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

        public string CurrentCulture => _currentLanguage.Culture;
        public IReadOnlyList<LanguageInfo> AvailableLanguages => _languages.Values.ToList();

        public LocalizationService()
        {
            _currentLanguage = new LanguageInfo
            {
                Culture = "de-DE",
                DisplayName = "Deutsch"
            };

            LoadAllLanguages();
        }

        public void LoadAllLanguages()
        {
            // Beim Neuladen die gewählte Sprache beibehalten (früher sprang sie immer auf de-DE zurück)
            var previousCulture = _currentLanguage?.Culture;
            _languages.Clear();

            var langDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "lang");
#if DEBUG
            if (!Directory.Exists(langDir))
            {
                // Fallback beim Entwickeln: Projekt-Pfad. Im Release nie aus dem Arbeitsverzeichnis laden
                // (das kann beim Start ein beliebiger fremder Ordner sein).
                var projectDir = Path.Combine(Directory.GetCurrentDirectory(), "lang");
                if (Directory.Exists(projectDir)) langDir = projectDir;
            }
#endif

            if (Directory.Exists(langDir))
            {
                var files = Directory.GetFiles(langDir, "*.json");
                foreach (var file in files)
                {
                    try
                    {
                        var json = File.ReadAllText(file);
                        var lang = JsonSerializer.Deserialize<LanguageInfo>(json);
                        if (lang != null && !string.IsNullOrWhiteSpace(lang.Culture))
                        {
                            // "Strings": null in einer (fremden/defekten) Sprachdatei ließ sonst jeden Text-Abruf abstürzen
                            lang.Strings ??= new();
                            _languages[lang.Culture] = lang;
                        }
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"Failed to load language file {file}: {ex.Message}");
                    }
                }
            }

            if (previousCulture != null && _languages.TryGetValue(previousCulture, out var previous))
            {
                _currentLanguage = previous;
            }
            else if (_languages.TryGetValue("de-DE", out var de))
            {
                _currentLanguage = de;
            }
            else if (_languages.Count > 0)
            {
                _currentLanguage = _languages.Values.First();
            }
        }

        public void SetLanguage(string culture)
        {
            if (string.IsNullOrWhiteSpace(culture)) return;

            if (_languages.TryGetValue(culture, out var lang))
            {
                _currentLanguage = lang;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs("Item[]"));
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(CurrentCulture)));
                LanguageChanged?.Invoke();
            }
        }

        /// <summary>Text mit Platzhaltern ({0}, {1} ...) aus der Sprachdatei.</summary>
        public string Format(string key, params object?[] args)
        {
            var template = Get(key);
            try
            {
                return string.Format(System.Globalization.CultureInfo.CurrentCulture, template, args);
            }
            catch (FormatException)
            {
                return template;
            }
        }

        public string Get(string key, string? defaultValue = null)
        {
            if (string.IsNullOrWhiteSpace(key)) return defaultValue ?? string.Empty;

            if (_currentLanguage.Strings.TryGetValue(key, out var val) && !string.IsNullOrEmpty(val))
            {
                return val;
            }

            // Fallback auf Deutsch
            if (_languages.TryGetValue("de-DE", out var de) && de.Strings.TryGetValue(key, out var deVal) && !string.IsNullOrEmpty(deVal))
            {
                return deVal;
            }

            return defaultValue ?? key;
        }

        public string this[string key] => Get(key);
    }
}
