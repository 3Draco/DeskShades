using System.Diagnostics;
using System.IO;

namespace DeskShades.Services
{
    /// <summary>
    /// Schreibt Diagnose-Zeilen zum Drag&amp;Drop-Ablauf nach %AppData%\DeskShades\dragdrop.log.
    /// Nur in Debug-Builds aktiv (die Log-Zeilen enthalten vollständige Dateipfade) und auf
    /// MaxLogSize begrenzt: wird die Datei zu groß, wird sie nach dragdrop.old.log rotiert.
    /// </summary>
    public static class DragDropLogger
    {
        private const long MaxLogSize = 1024 * 1024;

        private static readonly string LogPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeskShades", "dragdrop.log");

        [Conditional("DEBUG")]
        public static void Log(string message)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);

                var info = new FileInfo(LogPath);
                if (info.Exists && info.Length > MaxLogSize)
                {
                    File.Move(LogPath, Path.ChangeExtension(LogPath, ".old.log"), overwrite: true);
                }

                File.AppendAllText(LogPath, $"[{DateTime.Now:HH:mm:ss.fff}] {message}{Environment.NewLine}");
            }
            catch
            {
                // Logging darf niemals die eigentliche Funktion zum Absturz bringen
            }
        }
    }
}
