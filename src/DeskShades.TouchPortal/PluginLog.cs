namespace DeskShades.TouchPortal
{
    /// <summary>
    /// Fehlerprotokoll des Plugins: %AppData%\DeskShades\touchportal.log (wie error.log von DeskShades, max. 1 MB,
    /// danach .old.log). Touch Portal zeigt die Ausgabe des Plugins nicht an.
    /// </summary>
    internal static class PluginLog
    {
        private static readonly object Lock = new();

        private static readonly string LogPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeskShades", "touchportal.log");

        public static void Info(string message) => Write(message);

        public static void Error(string source, Exception ex) => Write($"{source}: {ex}");

        private static void Write(string text)
        {
            lock (Lock)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
                    var info = new FileInfo(LogPath);
                    if (info.Exists && info.Length > 1024 * 1024)
                    {
                        File.Move(LogPath, Path.ChangeExtension(LogPath, ".old.log"), overwrite: true);
                    }
                    File.AppendAllText(LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {text}{Environment.NewLine}");
                }
                catch { }
            }
        }
    }
}
