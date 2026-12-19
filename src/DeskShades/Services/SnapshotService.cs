using System.IO;
using System.Text.Json;
using DeskShades.Models;

namespace DeskShades.Services
{
    public static class SnapshotService
    {
        private static readonly string AppDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeskShades");
        private static readonly string SnapshotsDir = Path.Combine(AppDataDir, "snapshots");
        private static readonly string BackupsDir = Path.Combine(AppDataDir, "backups");

        static SnapshotService()
        {
            Directory.CreateDirectory(SnapshotsDir);
            Directory.CreateDirectory(BackupsDir);
        }

        public static string GetCurrentScreenResolutionString()
        {
            var screens = Screen.AllScreens;
            if (screens.Length == 1)
            {
                return $"{screens[0].Bounds.Width}x{screens[0].Bounds.Height}";
            }
            return $"{screens.Length} Displays ({string.Join(" + ", screens.Select(s => $"{s.Bounds.Width}x{s.Bounds.Height}"))})";
        }

        public static SnapshotInfoModel CreateSnapshot(string name, AppSettings settings)
        {
            Directory.CreateDirectory(SnapshotsDir);

            var safeName = string.Join("_", name.Split(Path.GetInvalidFileNameChars()));
            if (string.IsNullOrWhiteSpace(safeName)) safeName = "Snapshot";

            var fileName = $"{DateTime.Now:yyyyMMdd_HHmmss}_{safeName}.json";
            var filePath = Path.Combine(SnapshotsDir, fileName);

            var snapshot = new SnapshotInfoModel
            {
                Name = name,
                FilePath = filePath,
                CreatedAt = DateTime.Now,
                ScreenResolution = GetCurrentScreenResolutionString(),
                ShadeCount = settings.Shades.Count,
                IsAutoBackup = false
            };

            var payload = new SnapshotPayload
            {
                Info = snapshot,
                Settings = settings
            };

            var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(filePath, json);

            return snapshot;
        }

        public static void CreateDailyBackupIfNeeded(AppSettings settings)
        {
            try
            {
                Directory.CreateDirectory(BackupsDir);

                var todayString = DateTime.Now.ToString("yyyy-MM-dd");
                var fileName = $"daily_{todayString}.json";
                var filePath = Path.Combine(BackupsDir, fileName);

                if (!File.Exists(filePath))
                {
                    var snapshot = new SnapshotInfoModel
                    {
                        Name = $"Auto-Backup ({DateTime.Now:dd.MM.yyyy})",
                        FilePath = filePath,
                        CreatedAt = DateTime.Now,
                        ScreenResolution = GetCurrentScreenResolutionString(),
                        ShadeCount = settings.Shades.Count,
                        IsAutoBackup = true
                    };

                    var payload = new SnapshotPayload
                    {
                        Info = snapshot,
                        Settings = settings
                    };

                    var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
                    File.WriteAllText(filePath, json);
                }

                CleanupOldBackups(14);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to create daily backup: {ex.Message}");
            }
        }

        private static void CleanupOldBackups(int keepDays)
        {
            try
            {
                var files = Directory.GetFiles(BackupsDir, "daily_*.json");
                var cutoff = DateTime.Now.AddDays(-keepDays);

                foreach (var file in files)
                {
                    var creation = File.GetCreationTime(file);
                    if (creation < cutoff)
                    {
                        File.Delete(file);
                    }
                }
            }
            catch
            {
            }
        }

        public static List<SnapshotInfoModel> GetManualSnapshots()
        {
            return LoadSnapshotsFromDirectory(SnapshotsDir, isAutoBackup: false);
        }

        public static List<SnapshotInfoModel> GetAutoBackups()
        {
            return LoadSnapshotsFromDirectory(BackupsDir, isAutoBackup: true);
        }

        private static List<SnapshotInfoModel> LoadSnapshotsFromDirectory(string directory, bool isAutoBackup)
        {
            var list = new List<SnapshotInfoModel>();
            if (!Directory.Exists(directory)) return list;

            var files = Directory.GetFiles(directory, "*.json");
            foreach (var file in files)
            {
                try
                {
                    var json = File.ReadAllText(file);
                    var payload = JsonSerializer.Deserialize<SnapshotPayload>(json);
                    if (payload?.Info != null)
                    {
                        payload.Info.FilePath = file;
                        payload.Info.IsAutoBackup = isAutoBackup;
                        list.Add(payload.Info);
                    }
                    else
                    {
                        // Fallback falls Datei reines AppSettings-JSON war
                        var fi = new FileInfo(file);
                        list.Add(new SnapshotInfoModel
                        {
                            Name = Path.GetFileNameWithoutExtension(file),
                            FilePath = file,
                            CreatedAt = fi.CreationTime,
                            ScreenResolution = "Standard",
                            ShadeCount = 0,
                            IsAutoBackup = isAutoBackup
                        });
                    }
                }
                catch
                {
                }
            }

            return list.OrderByDescending(s => s.CreatedAt).ToList();
        }

        public static AppSettings? RestoreSnapshot(string filePath)
        {
            if (!File.Exists(filePath)) return null;

            try
            {
                var json = File.ReadAllText(filePath);
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;

                // Snapshot-Format (Info + Settings) oder reines AppSettings-Format (tägliche Backups). Ein Snapshot
                // ohne verwertbare Settings ist ein Fehler - früher wurde daraus still eine leere Konfiguration,
                // und „Wiederherstellen“ entfernte alle Shades.
                AppSettings? settings;
                if (doc.RootElement.TryGetProperty(nameof(SnapshotPayload.Settings), out _) || doc.RootElement.TryGetProperty(nameof(SnapshotPayload.Info), out _))
                {
                    settings = JsonSerializer.Deserialize<SnapshotPayload>(json)?.Settings;
                }
                else
                {
                    settings = JsonSerializer.Deserialize<AppSettings>(json);
                }
                if (settings == null) return null;

                // Erst bereinigen (z.B. "Shades": null), dann umrechnen
                SettingsSanitizer.Sanitize(settings);
                CoordinateMigration.Migrate(settings);
                return settings;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to restore snapshot: {ex.Message}");
                return null;
            }
        }

        public static bool DeleteSnapshot(string filePath)
        {
            try
            {
                if (File.Exists(filePath))
                {
                    File.Delete(filePath);
                    return true;
                }
            }
            catch
            {
            }
            return false;
        }

        private class SnapshotPayload
        {
            public SnapshotInfoModel? Info { get; set; }
            public AppSettings? Settings { get; set; }
        }
    }
}
