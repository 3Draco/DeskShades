using System.IO;
using System.Text.Json;
using DeskShades.Models;

namespace DeskShades.Services
{
    public class StorageService
    {
        private readonly string _configFilePath;

        public StorageService()
        {
            var appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeskShades");
            Directory.CreateDirectory(appData);
            _configFilePath = Path.Combine(appData, "shades.json");
        }

        private readonly object _saveLock = new();

        private string BackupFilePath => _configFilePath + ".bak";

        /// <summary>
        /// Sprachschlüssel des Hinweises, falls die Konfiguration beim Laden beschädigt war (sonst null).
        /// Nur der Schlüssel, weil die Sprache beim Laden der Einstellungen noch nicht gesetzt ist.
        /// Platzhalter {0} = Pfad der beiseitegelegten Datei (<see cref="CorruptFilePath"/>).
        /// </summary>
        public string? LoadWarningKey { get; private set; }

        public string? CorruptFilePath { get; private set; }

        public AppSettings LoadSettings()
        {
            if (!File.Exists(_configFilePath))
            {
                // Kein Hauptfile, aber evtl. ein Backup (z.B. Abbruch zwischen Löschen und Umbenennen)
                return TryLoadFrom(BackupFilePath, out var fromBackup) ? fromBackup : CreateDefaultSettings();
            }

            if (TryLoadFrom(_configFilePath, out var settings))
            {
                return settings;
            }

            // Beschädigte Datei niemals still überschreiben: beiseitelegen, damit sie rettbar bleibt.
            var corruptPath = Path.Combine(Path.GetDirectoryName(_configFilePath)!, $"shades.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            try { File.Copy(_configFilePath, corruptPath, true); } catch { }

            if (TryLoadFrom(BackupFilePath, out var backup))
            {
                LoadWarningKey = "Storage_RestoredFromBackup";
                CorruptFilePath = corruptPath;
                return backup;
            }

            LoadWarningKey = "Storage_NoBackup";
            CorruptFilePath = corruptPath;
            return CreateDefaultSettings();
        }

        private static bool TryLoadFrom(string path, out AppSettings settings)
        {
            settings = null!;
            if (!File.Exists(path)) return false;
            try
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path));
                if (loaded == null) return false;
                SettingsSanitizer.Sanitize(loaded);
                settings = loaded;
                return true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to load settings from '{path}': {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Speichert atomar: erst in eine Temp-Datei schreiben, dann per File.Replace austauschen
        /// (alter Stand wandert nach shades.json.bak). Ein Absturz mitten im Schreiben kann die
        /// bestehende Konfiguration so nicht mehr zerstören.
        /// </summary>
        /// <summary>Speichern endgültig fehlgeschlagen (nach einem zweiten Versuch).</summary>
        public event Action<Exception>? SaveFailed;

        public void SaveSettings(AppSettings settings)
        {
            lock (_saveLock)
            {
                try
                {
                    TrySave(settings);
                }
                catch (IOException)
                {
                    // shades.json kurz gesperrt (Virenscanner, Indexer, Sync): einmal nachfassen
                    Thread.Sleep(200);
                    try { TrySave(settings); }
                    catch (Exception ex) { SaveFailed?.Invoke(ex); }
                }
                catch (Exception ex)
                {
                    SaveFailed?.Invoke(ex);
                }
            }
        }

        private void TrySave(AppSettings settings)
        {
            var tempPath = _configFilePath + ".tmp";
            try
            {
                var options = new JsonSerializerOptions { WriteIndented = true };
                var json = JsonSerializer.Serialize(settings, options);

                using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream))
                {
                    writer.Write(json);
                    writer.Flush();
                    stream.Flush(true);
                }

                if (File.Exists(_configFilePath))
                {
                    File.Replace(tempPath, _configFilePath, BackupFilePath, ignoreMetadataErrors: true);
                }
                else
                {
                    File.Move(tempPath, _configFilePath);
                }
            }
            catch
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
                throw;
            }
        }

        private AppSettings CreateDefaultSettings()
        {
            var settings = new AppSettings
            {
                // Neuinstallation: Sprache und Design wie Windows (deutsch bei deutschem Windows, sonst englisch)
                Language = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de" ? "de-DE" : "en-US",
                UiTheme = ThemeService.System,
                CoordinateVersion = CoordinateMigration.CurrentVersion,
                IsHiddenGlobally = false,
                EnableDesktopDoubleClickToggle = true,
                EnableAutoOrganize = true
            };
            
            // Standard-Shades mit Titeln in der gewählten Sprache
            var loc = LocalizationService.Instance;
            loc.SetLanguage(settings.Language);
            settings.Shades.Add(new ShadeModel
            {
                Title = loc.Get("DefaultShade_Games"),
                X = 200,
                Y = 60,
                Width = 720,
                Height = 180,
                BackgroundColorHex = "#88280606",
                BorderColorHex = "#33FF4444"
            });

            settings.Shades.Add(new ShadeModel
            {
                Title = loc.Get("DefaultShade_Inbox"),
                X = 200,
                Y = 260,
                Width = 600,
                Height = 200,
                BackgroundColorHex = "#88280606",
                BorderColorHex = "#33FF4444",
                IsAutoOrganizer = true
            });

            settings.Shades.Add(new ShadeModel
            {
                Title = loc.Get("DefaultShade_3D"),
                X = 200,
                Y = 480,
                Width = 350,
                Height = 240,
                BackgroundColorHex = "#88280606",
                BorderColorHex = "#33FF4444"
            });

            settings.Shades.Add(new ShadeModel
            {
                Title = loc.Get("DefaultShade_Dev"),
                X = 820,
                Y = 260,
                Width = 260,
                Height = 200,
                BackgroundColorHex = "#88280606",
                BorderColorHex = "#33FF4444"
            });

            return settings;
        }
    }
}
