using System.IO;
using DeskShades.Models;
using WpfApplication = System.Windows.Application;

namespace DeskShades.Services
{
    public class DesktopWatcherService : IDisposable
    {
        private FileSystemWatcher? _userDesktopWatcher;
        private FileSystemWatcher? _publicDesktopWatcher;
        // Als Funktion statt Objekt: nach einem Snapshot-Restore ersetzt die App ihr AppSettings-Objekt
        private readonly Func<AppSettings> _settingsProvider;
        private AppSettings _settings => _settingsProvider();
        private readonly Action<string> _onNewFileDetected;
        private readonly Action<string>? _onFileDeleted;
        private readonly Action<string, string>? _onFileRenamed;

        public DesktopWatcherService(
            Func<AppSettings> settingsProvider,
            Action<string> onNewFileDetected,
            Action<string>? onFileDeleted = null,
            Action<string, string>? onFileRenamed = null)
        {
            _settingsProvider = settingsProvider;
            _onNewFileDetected = onNewFileDetected;
            _onFileDeleted = onFileDeleted;
            _onFileRenamed = onFileRenamed;
        }

        public void Start()
        {
            try
            {
                var userDesktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                if (Directory.Exists(userDesktop))
                {
                    _userDesktopWatcher = CreateWatcher(userDesktop);
                }

                var publicDesktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
                if (Directory.Exists(publicDesktop))
                {
                    _publicDesktopWatcher = CreateWatcher(publicDesktop);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to start DesktopWatcher: {ex.Message}");
            }
        }

        // Endungen unfertiger Downloads/Temp-Dateien: werden nicht einsortiert; erst die Umbenennung
        // in den endgültigen Namen zählt als "neue Datei".
        private static readonly string[] TemporaryExtensions = { ".crdownload", ".part", ".partial", ".download", ".tmp", ".opdownload" };

        private static bool IsTemporaryName(string path)
        {
            var name = Path.GetFileName(path);
            if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) return true;
            if (name.StartsWith("~$", StringComparison.Ordinal)) return true; // Office-Sperrdateien
            var ext = Path.GetExtension(name);
            return Array.Exists(TemporaryExtensions, t => t.Equals(ext, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Filtert Dateien, die nicht automatisch in eine Inbox wandern sollen.</summary>
        private static bool ShouldRoute(string path)
        {
            if (IsTemporaryName(path)) return false;
            try
            {
                var attr = File.GetAttributes(path);
                if ((attr & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.Temporary)) != 0) return false;
            }
            catch
            {
                return false; // schon wieder weg (z.B. kurzlebige Temp-Datei)
            }
            return true;
        }

        private void RouteNewFile(string fullPath)
        {
            if (!_settings.EnableAutoOrganize || !ShouldRoute(fullPath)) return;

            WpfApplication.Current?.Dispatcher?.BeginInvoke(() =>
            {
                _onNewFileDetected?.Invoke(fullPath);
            });
        }

        private FileSystemWatcher CreateWatcher(string path)
        {
            var watcher = new FileSystemWatcher(path)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.CreationTime,
                // Standard (8 KB) läuft beim Entpacken vieler Dateien auf den Desktop schnell über
                InternalBufferSize = 64 * 1024,
                EnableRaisingEvents = true
            };

            watcher.Created += (s, e) => RouteNewFile(e.FullPath);

            // Pufferüberlauf oder Desktop-Pfad kurz nicht erreichbar (OneDrive/Netzlaufwerk): danach
            // liefert der Watcher sonst dauerhaft nichts mehr - neu starten.
            watcher.Error += (s, e) =>
            {
                System.Diagnostics.Debug.WriteLine($"DesktopWatcher error for '{path}': {e.GetException().Message}");
                WpfApplication.Current?.Dispatcher?.BeginInvoke(RestartAfterError);
            };

            watcher.Deleted += (s, e) =>
            {
                // Ignoriere System-Dateien wie desktop.ini
                if (Path.GetFileName(e.FullPath).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
                    return;

                WpfApplication.Current?.Dispatcher?.BeginInvoke(() =>
                {
                    _onFileDeleted?.Invoke(e.FullPath);
                });
            };

            watcher.Renamed += (s, e) =>
            {
                // Ignoriere System-Dateien wie desktop.ini
                if (Path.GetFileName(e.FullPath).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
                    return;

                // Fertiger Download (z.B. "x.crdownload" -> "x.pdf") ist aus Sicht des Nutzers eine neue Datei
                if (IsTemporaryName(e.OldFullPath) && !IsTemporaryName(e.FullPath))
                {
                    RouteNewFile(e.FullPath);
                    return;
                }

                WpfApplication.Current?.Dispatcher?.BeginInvoke(() =>
                {
                    _onFileRenamed?.Invoke(e.OldFullPath, e.FullPath);
                });
            };

            return watcher;
        }

        private int _restartAttempts;
        private DateTime _lastErrorUtc = DateTime.MinValue;

        private void RestartAfterError()
        {
            Stop();

            // Vereinzelte Fehler über lange Laufzeit sollen die Überwachung nicht dauerhaft abschalten
            if (DateTime.UtcNow - _lastErrorUtc > TimeSpan.FromMinutes(10)) _restartAttempts = 0;
            _lastErrorUtc = DateTime.UtcNow;

            if (++_restartAttempts > 5)
            {
                System.Diagnostics.Debug.WriteLine("DesktopWatcher: zu viele Fehler, Überwachung bleibt aus.");
                return;
            }

            // Kurz warten, falls der Pfad (OneDrive/Netz) gerade erst wieder verfügbar wird
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                Start();
            };
            timer.Start();
        }

        public void Stop()
        {
            _userDesktopWatcher?.Dispose();
            _userDesktopWatcher = null;

            _publicDesktopWatcher?.Dispose();
            _publicDesktopWatcher = null;
        }

        public void Dispose()
        {
            Stop();
        }
    }
}

