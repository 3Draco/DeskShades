using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace DeskShades.Services
{
    public enum ShellNewKind { Folder, EmptyFile, Template, Data, Shortcut, Command }

    /// <summary>Ein Eintrag im Menü „Neu ▸“.</summary>
    /// <param name="Extension">Dateiendung (".docx"), bei Ordnern leer.</param>
    /// <param name="MenuText">Text im Menü („Microsoft Word-Dokument“).</param>
    /// <param name="BaseName">Name der neuen Datei ohne Endung („Neu Microsoft Word-Dokument“).</param>
    public sealed record ShellNewEntry(string Extension, string MenuText, string BaseName, ShellNewKind Kind,
        string? TemplatePath = null, byte[]? Data = null, string? Command = null);

    /// <summary>
    /// Liest die Einträge für „Neu ▸“ wie Explorer: aus dessen Liste unter
    /// <c>HKCU\…\Explorer\Discardable\PostSetup\ShellNew\Classes</c> (genau das, was das Desktop-Menü zeigt),
    /// sonst aus allen <c>ShellNew</c>-Schlüsseln in HKCR. Pro Endung liegt der Schlüssel unter
    /// <c>HKCR\.ext\ShellNew</c> oder <c>HKCR\.ext\&lt;ProgID&gt;\ShellNew</c> mit NullFile, FileName, Data oder Command.
    /// </summary>
    public static class ShellNewService
    {
        private static readonly Lazy<IReadOnlyList<ShellNewEntry>> Entries = new(Load);

        public static IReadOnlyList<ShellNewEntry> GetEntries() => Entries.Value;

        /// <summary>
        /// Zerlegt einen ShellNew-„Command“ in Programm und Argumente und setzt für %1 den Pfad ein (immer in
        /// Anführungszeichen, auch wenn der Eintrag sie vergessen hat). Ein Programmpfad ohne Anführungszeichen
        /// mit Leerzeichen wird wie bei CreateProcess über die kürzeste vorhandene Datei aufgelöst.
        /// </summary>
        public static bool TrySplitCommand(string? command, string path, out string exe, out string args)
        {
            exe = args = string.Empty;
            var line = Environment.ExpandEnvironmentVariables(command ?? string.Empty).Trim();
            if (line.Length == 0) return false;

            string rest;
            if (line[0] == '"')
            {
                int end = line.IndexOf('"', 1);
                if (end < 0) return false;
                exe = line.Substring(1, end - 1);
                rest = line.Substring(end + 1);
            }
            else
            {
                string? found = null;
                rest = string.Empty;
                for (int space = line.IndexOf(' '); ; space = line.IndexOf(' ', space + 1))
                {
                    var candidate = space < 0 ? line : line.Substring(0, space);
                    if (File.Exists(candidate) || File.Exists(candidate + ".exe"))
                    {
                        found = candidate;
                        rest = space < 0 ? string.Empty : line.Substring(space);
                        break;
                    }
                    if (space < 0) break;
                }
                if (found == null)
                {
                    // Programm aus PATH (z.B. „notepad.exe %1“)
                    int space = line.IndexOf(' ');
                    found = space < 0 ? line : line.Substring(0, space);
                    rest = space < 0 ? string.Empty : line.Substring(space);
                }
                exe = found;
            }
            if (exe.Length == 0) return false;

            // Ein Pfad enthält nie '"' – "%1" und %1 werden beide zu "<Pfad>"
            const string Marker = "\u0001";
            args = rest.Trim().Replace("\"%1\"", Marker).Replace("%1", Marker).Replace(Marker, $"\"{path}\"");
            return true;
        }

        private static IReadOnlyList<ShellNewEntry> Load()
        {
            var result = new List<ShellNewEntry>
            {
                new(string.Empty, LoadIndirect("@shell32.dll,-30317").Replace("&", "") is { Length: > 0 } folder ? folder : "Ordner",
                    LoadIndirect("@shell32.dll,-30396") is { Length: > 0 } name ? name : "Neuer Ordner", ShellNewKind.Folder)
            };

            var files = new List<ShellNewEntry>();
            foreach (var ext in GetCandidateExtensions())
            {
                try
                {
                    if (ReadEntry(ext) is { } entry) files.Add(entry);
                }
                catch
                {
                    // Kaputter Registry-Eintrag eines Programms: überspringen
                }
            }

            // Wie im Explorer: Verknüpfung direkt nach dem Ordner, der Rest alphabetisch
            result.AddRange(files.Where(f => f.Kind == ShellNewKind.Shortcut));
            result.AddRange(files.Where(f => f.Kind != ShellNewKind.Shortcut).OrderBy(f => f.MenuText, StringComparer.CurrentCultureIgnoreCase));
            return result;
        }

        private static IEnumerable<string> GetCandidateExtensions()
        {
            using var cache = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Discardable\PostSetup\ShellNew");
            if (cache?.GetValue("Classes") is string[] classes && classes.Length > 0)
            {
                return classes.Where(c => c.StartsWith('.')).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            }
            return Registry.ClassesRoot.GetSubKeyNames().Where(n => n.StartsWith('.')).ToList();
        }

        private static ShellNewEntry? ReadEntry(string ext)
        {
            using var extKey = Registry.ClassesRoot.OpenSubKey(ext);
            if (extKey == null) return null;
            var progId = extKey.GetValue(string.Empty) as string;
            using var shellNew = extKey.OpenSubKey("ShellNew")
                ?? (string.IsNullOrEmpty(progId) ? null : extKey.OpenSubKey(progId + @"\ShellNew"));
            if (shellNew == null) return null;

            var values = shellNew.GetValueNames();
            bool Has(string name) => values.Any(v => v.Equals(name, StringComparison.OrdinalIgnoreCase));
            object? Get(string name) => values.FirstOrDefault(v => v.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } real ? shellNew.GetValue(real) : null;

            var menuText = Get("MenuText") is string mt && LoadIndirect(mt) is { Length: > 0 } resolved ? resolved : GetTypeName(ext);
            if (string.IsNullOrWhiteSpace(menuText)) return null;
            var baseName = Get("ItemName") is string itemName && LoadIndirect(itemName) is { Length: > 0 } item
                ? item
                : LocalizationService.Instance.Format("NewFile_Name", menuText);

            if (ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase))
                return new ShellNewEntry(ext, menuText, baseName, ShellNewKind.Shortcut);
            if (Has("NullFile"))
                return new ShellNewEntry(ext, menuText, baseName, ShellNewKind.EmptyFile);
            if (Get("FileName") is string fileName && ResolveTemplate(fileName) is { } template)
                return new ShellNewEntry(ext, menuText, baseName, ShellNewKind.Template, TemplatePath: template);
            if (Get("Data") is { } data)
                return new ShellNewEntry(ext, menuText, baseName, ShellNewKind.Data,
                    Data: data as byte[] ?? Encoding.Default.GetBytes(data.ToString() ?? string.Empty));
            if (Get("Command") is string command && command.Length > 0)
                return new ShellNewEntry(ext, menuText, baseName, ShellNewKind.Command, Command: Environment.ExpandEnvironmentVariables(command));
            return null;
        }

        /// <summary>Vorlage: absoluter Pfad oder Dateiname in den Vorlagen-Ordnern bzw. %WINDIR%\ShellNew.</summary>
        private static string? ResolveTemplate(string fileName)
        {
            var expanded = Environment.ExpandEnvironmentVariables(fileName);
            if (Path.IsPathRooted(expanded)) return File.Exists(expanded) ? expanded : null;
            var folders = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.Templates),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonTemplates),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "ShellNew"),
            };
            return folders.Where(f => !string.IsNullOrEmpty(f))
                .Select(f => Path.Combine(f, expanded))
                .FirstOrDefault(File.Exists);
        }

        /// <summary>Löst "@datei.dll,-123" auf; normaler Text bleibt, wie er ist.</summary>
        private static string LoadIndirect(string source)
        {
            if (!source.StartsWith('@')) return source;
            var buffer = new StringBuilder(512);
            return SHLoadIndirectString(source, buffer, buffer.Capacity, IntPtr.Zero) == 0 ? buffer.ToString() : string.Empty;
        }

        private static string GetTypeName(string ext)
        {
            var info = new SHFILEINFO();
            SHGetFileInfo("x" + ext, FILE_ATTRIBUTE_NORMAL, ref info, (uint)Marshal.SizeOf(info), SHGFI_TYPENAME | SHGFI_USEFILEATTRIBUTES);
            return info.szTypeName ?? string.Empty;
        }

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        private static extern int SHLoadIndirectString(string pszSource, StringBuilder pszOutBuf, int cchOutBuf, IntPtr ppvReserved);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
            public string szTypeName;
        }

        private const uint FILE_ATTRIBUTE_NORMAL = 0x80;
        private const uint SHGFI_TYPENAME = 0x400;
        private const uint SHGFI_USEFILEATTRIBUTES = 0x10;
    }
}
