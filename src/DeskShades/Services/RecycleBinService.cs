using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace DeskShades.Services
{
    /// <summary>
    /// Holt Elemente aus dem Papierkorb an ihren Ursprungsort zurück. Windows bietet dafür keine einfache API;
    /// der Papierkorb liegt pro Laufwerk unter <c>$Recycle.Bin\&lt;SID&gt;</c>: zu jedem gelöschten Element
    /// gehört eine Datei <c>$R…</c> (Inhalt) und eine <c>$I…</c> (Metadaten mit Originalpfad und Löschzeit).
    /// Wiederherstellen = <c>$R…</c> zurückverschieben und <c>$I…</c> löschen - genau das macht auch Explorer.
    /// </summary>
    public static class RecycleBinService
    {
        /// <summary>Stellt das zuletzt gelöschte Element mit diesem Originalpfad wieder her (gelöscht nach <paramref name="deletedAfterUtc"/>).</summary>
        public static bool TryRestore(string originalPath, DateTime deletedAfterUtc)
        {
            var root = Path.GetPathRoot(originalPath);
            var sid = WindowsIdentity.GetCurrent().User?.Value;
            if (string.IsNullOrEmpty(root) || sid == null) return false;

            var binDir = Path.Combine(root, "$Recycle.Bin", sid);
            if (!RestoreFrom(binDir, originalPath, deletedAfterUtc)) return false;

            SHChangeNotify(SHCNE_UPDATEDIR, SHCNF_PATHW, binDir, IntPtr.Zero);
            VirtualShellItems.NotifyRecycleBinMayHaveChanged();
            return true;
        }

        /// <summary>Kern von <see cref="TryRestore"/> mit frei wählbarem Papierkorb-Ordner (testbar).</summary>
        internal static bool RestoreFrom(string binDir, string originalPath, DateTime deletedAfterUtc)
        {
            if (!Directory.Exists(binDir) || File.Exists(originalPath) || Directory.Exists(originalPath)) return false;

            // Kleine Toleranz: Löschzeit stammt aus der Shell, Vergleichszeit aus DeskShades. Zeiten in der Zukunft
            // sind untergeschoben (z.B. $I-Datei auf einem Wechseldatenträger) – sie gewännen sonst immer.
            var threshold = deletedAfterUtc - TimeSpan.FromSeconds(5);
            var latest = DateTime.UtcNow + TimeSpan.FromMinutes(1);
            var match = Directory.EnumerateFiles(binDir, "$I*")
                .Select(info => (Info: info, Entry: TryReadInfoFile(info)))
                .Where(m => m.Entry is { } e
                    && string.Equals(e.OriginalPath, originalPath, StringComparison.OrdinalIgnoreCase)
                    && e.DeletedUtc >= threshold && e.DeletedUtc <= latest)
                .OrderBy(m => m.Entry!.Value.DeletedUtc - deletedAfterUtc < TimeSpan.Zero
                    ? deletedAfterUtc - m.Entry!.Value.DeletedUtc
                    : m.Entry!.Value.DeletedUtc - deletedAfterUtc)
                .FirstOrDefault();
            if (match.Info == null) return false;

            var dataPath = Path.Combine(binDir, "$R" + Path.GetFileName(match.Info).Substring(2));
            if (Directory.Exists(dataPath)) Directory.Move(dataPath, originalPath);
            else if (File.Exists(dataPath)) File.Move(dataPath, originalPath);
            else return false;

            File.Delete(match.Info);
            return true;
        }

        private static (string OriginalPath, DateTime DeletedUtc)? TryReadInfoFile(string path)
        {
            try
            {
                return ParseInfoFile(File.ReadAllBytes(path));
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Liest eine <c>$I…</c>-Datei. Aufbau: Version (8 Byte), Größe (8), Löschzeit als FILETIME (8), dann
        /// Version 1 (Vista/7): Pfad als 260 UTF-16-Zeichen; Version 2 (ab Windows 10): Länge in Zeichen (4) + Pfad.
        /// </summary>
        internal static (string OriginalPath, DateTime DeletedUtc)? ParseInfoFile(byte[] data)
        {
            if (data.Length < 28) return null;
            long version = BitConverter.ToInt64(data, 0);
            var deleted = DateTime.FromFileTimeUtc(BitConverter.ToInt64(data, 16));

            string path;
            if (version == 2)
            {
                int chars = BitConverter.ToInt32(data, 24);
                if (chars <= 0 || 28 + chars * 2 > data.Length) return null;
                path = Encoding.Unicode.GetString(data, 28, chars * 2);
            }
            else if (version == 1)
            {
                path = Encoding.Unicode.GetString(data, 24, Math.Min(520, data.Length - 24));
            }
            else
            {
                return null;
            }
            return (path.TrimEnd('\0').Split('\0')[0], deleted);
        }

        private const int SHCNE_UPDATEDIR = 0x00001000;
        private const uint SHCNF_PATHW = 0x0005;

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern void SHChangeNotify(int wEventId, uint uFlags, string dwItem1, IntPtr dwItem2);
    }
}
