using System.IO;

namespace DeskShades.Services
{
    /// <summary>
    /// Dateioperationen für Drag &amp; Drop und Umbenennen - ohne UI, damit sie testbar sind.
    /// </summary>
    internal static class FileTransferService
    {
        /// <summary>
        /// Liefert einen freien Zielpfad auf dem Desktop ("Bericht (2).pdf" usw.), statt eine
        /// gleichnamige vorhandene Datei zu überschreiben oder fälschlich als "die abgelegte" anzuzeigen.
        /// </summary>
        internal static string GetUniqueTargetPath(string directory, string fileName, bool isDirectory)
        {
            var candidate = Path.Combine(directory, fileName);
            if (!File.Exists(candidate) && !Directory.Exists(candidate)) return candidate;

            var baseName = isDirectory ? fileName : Path.GetFileNameWithoutExtension(fileName);
            var extension = isDirectory ? string.Empty : Path.GetExtension(fileName);
            for (int i = 2; ; i++)
            {
                candidate = Path.Combine(directory, $"{baseName} ({i}){extension}");
                if (!File.Exists(candidate) && !Directory.Exists(candidate)) return candidate;
            }
        }

        internal static void CopyDirectory(string sourceDir, string targetDir)
        {
            Directory.CreateDirectory(targetDir);
            foreach (var file in Directory.GetFiles(sourceDir))
            {
                File.Copy(file, Path.Combine(targetDir, Path.GetFileName(file)));
            }
            foreach (var dir in Directory.GetDirectories(sourceDir))
            {
                // Junctions/Symlinks nicht verfolgen: sie können auf Elternordner zeigen (Endlosschleife)
                // oder sind gesperrte Kompatibilitäts-Links wie "Anwendungsdaten" im Benutzerprofil.
                if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) continue;
                CopyDirectory(dir, Path.Combine(targetDir, Path.GetFileName(dir)));
            }
        }

        /// <summary>Liegt path gleich oder unterhalb von ancestor (normalisierte, vollständige Pfade)?</summary>
        internal static bool IsSameOrSubPath(string path, string ancestor)
        {
            var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(ancestor));
            return string.Equals(full, root, StringComparison.OrdinalIgnoreCase)
                || full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Kopiert oder verschiebt eine Datei bzw. einen Ordner. Verschieben über Laufwerksgrenzen
        /// (Umschalt gedrückt) wird als Kopieren + Löschen der Quelle umgesetzt.
        /// </summary>
        internal static void TransferToDesktop(string sourcePath, string targetPath, bool move)
        {
            bool isDirectory = Directory.Exists(sourcePath);

            // Desktop-Ordner selbst oder ein übergeordneter Ordner: das Ziel läge in der Quelle und
            // CopyDirectory würde die frisch angelegte Kopie immer wieder in sich selbst kopieren.
            if (isDirectory && IsSameOrSubPath(targetPath, sourcePath))
                throw new IOException(LocalizationService.Instance.Get("Msg_DropTargetInsideSource"));

            bool sameVolume = string.Equals(Path.GetPathRoot(sourcePath), Path.GetPathRoot(targetPath), StringComparison.OrdinalIgnoreCase);

            if (move && sameVolume)
            {
                if (isDirectory) Directory.Move(sourcePath, targetPath);
                else File.Move(sourcePath, targetPath);
                return;
            }

            if (isDirectory) CopyDirectory(sourcePath, targetPath);
            else File.Copy(sourcePath, targetPath);

            if (move)
            {
                if (isDirectory) Directory.Delete(sourcePath, recursive: true);
                else File.Delete(sourcePath);
            }
        }

        /// <summary>
        /// Bereitet einen eingegebenen Dateinamen fürs Umbenennen auf. Abschließende Punkte/Leerzeichen
        /// entfernt Windows beim Umbenennen stillschweigend - vorher kürzen, damit der gespeicherte Pfad
        /// zur echten Datei passt. "." und ".." werden dabei leer und als ungültig abgewiesen.
        /// </summary>
        internal static bool TryNormalizeFileName(string? input, out string name)
        {
            name = (input ?? string.Empty).Trim().TrimEnd('.', ' ');
            return name.Length > 0 && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !IsReservedDeviceName(name);
        }

        /// <summary>CON, PRN, AUX, NUL, COM1–9, LPT1–9 – auch mit Endung („nul.txt“) – sind unter Windows keine Dateinamen.</summary>
        internal static bool IsReservedDeviceName(string name) =>
            System.Text.RegularExpressions.Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])(\..*)?$",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>
        /// Macht einen Namen aus fremder Quelle (z.B. Registry) zu einem sicheren Dateinamen: ungültige Zeichen
        /// (auch \ / :) werden zu „_“, reservierte Gerätenamen bekommen ein „_“ angehängt. Leer → <paramref name="fallback"/>.
        /// </summary>
        internal static string SanitizeFileName(string? input, string fallback)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var chars = (input ?? string.Empty).Select(c => Array.IndexOf(invalid, c) >= 0 ? '_' : c).ToArray();
            var name = new string(chars).Trim().TrimEnd('.', ' ');
            if (name.Length == 0) name = fallback;
            return IsReservedDeviceName(name) ? name + "_" : name;
        }
    }
}
