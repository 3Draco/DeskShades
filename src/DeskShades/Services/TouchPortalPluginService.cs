using System.Diagnostics;
using System.IO;

namespace DeskShades.Services
{
    /// <summary>
    /// Touch-Portal-Plugin: erkennt Touch Portal und startet den Import des mitgelieferten Pakets
    /// (DeskShades.tpp neben DeskShades.exe). Touch Portal ist für .tpp-Dateien registriert und zeigt beim
    /// Öffnen seinen Import-Dialog. Ein künftiger Installer kann denselben Weg nutzen.
    /// </summary>
    public static class TouchPortalPluginService
    {
        /// <summary>Muss zur „id“ in der entry.tp passen – Touch Portal legt das Plugin unter diesem Ordner ab.</summary>
        public const string PluginId = "com.draco.deskshades";

        private const string PackageFileName = "DeskShades.tpp";

        private static string TouchPortalDataDir =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TouchPortal");

        /// <summary>Pfad zum Plugin-Paket neben der EXE, oder null, wenn es fehlt.</summary>
        public static string? PackagePath
        {
            get
            {
                var path = Path.Combine(AppContext.BaseDirectory, PackageFileName);
                return File.Exists(path) ? path : null;
            }
        }

        public static bool IsTouchPortalInstalled() => Directory.Exists(TouchPortalDataDir);

        public static bool IsPluginInstalled() =>
            File.Exists(Path.Combine(TouchPortalDataDir, "plugins", PluginId, "entry.tp"));

        /// <summary>Öffnet das Paket mit Touch Portal (Import-Dialog). false, wenn das nicht ging.</summary>
        public static bool StartImport()
        {
            var package = PackagePath;
            if (package == null) return false;
            try
            {
                Process.Start(new ProcessStartInfo(package) { UseShellExecute = true });
                return true;
            }
            catch (Exception)
            {
                // Keine Dateizuordnung für .tpp: Ordner zeigen, Import von Hand
                try
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{package}\"") { UseShellExecute = true });
                }
                catch { }
                return false;
            }
        }
    }
}
