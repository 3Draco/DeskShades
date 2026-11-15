using System.IO;
using System.Text.RegularExpressions;
using DeskShades.Models;

namespace DeskShades.Services
{
    public class RoutingCategory
    {
        public string Key { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string Icon { get; set; } = string.Empty;
        public HashSet<string> Extensions { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public static class FileRoutingService
    {
        public static readonly List<RoutingCategory> PredefinedCategories = new()
        {
            new RoutingCategory
            {
                Key = "Folders",
                DisplayName = "Ordner / Verzeichnisse",
                Icon = "📁",
                Extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            },
            new RoutingCategory
            {
                Key = "Documents",
                DisplayName = "Dokumente & Texte",
                Icon = "📄",
                Extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx",
                    ".txt", ".csv", ".rtf", ".odt", ".ods", ".odp", ".epub",
                    ".md", ".json", ".xml", ".log"
                }
            },
            new RoutingCategory
            {
                Key = "Images",
                DisplayName = "Bilder & Grafiken",
                Icon = "🖼️",
                Extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".svg",
                    ".ico", ".tif", ".tiff", ".psd", ".ai", ".raw", ".heic"
                }
            },
            new RoutingCategory
            {
                Key = "Media",
                DisplayName = "Medien & Audio/Video",
                Icon = "🎬",
                Extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".flv", ".webm",
                    ".mp3", ".wav", ".flac", ".aac", ".ogg", ".m4a", ".wma", ".mid"
                }
            },
            new RoutingCategory
            {
                Key = "Installers",
                DisplayName = "Installer & Setups",
                Icon = "💾",
                Extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    ".exe", ".msi", ".bat", ".cmd", ".ps1", ".vbs"
                }
            },
            new RoutingCategory
            {
                Key = "Archives",
                DisplayName = "Archive & Packdateien",
                Icon = "🗜️",
                Extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    ".zip", ".rar", ".7z", ".tar", ".gz", ".bz2", ".xz", ".iso", ".cab"
                }
            },
            new RoutingCategory
            {
                Key = "Web",
                DisplayName = "Web- & Protokoll-Links",
                Icon = "🌐",
                Extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    ".url", ".website"
                }
            },
            new RoutingCategory
            {
                Key = "Shortcuts",
                DisplayName = "Programmverknüpfungen",
                Icon = "🚀",
                Extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    ".lnk"
                }
            }
        };

        /// <summary>
        /// Ermittelt den passenden Ziel-Shade und Ziel-Tab für eine neu erstellte/abgelegte Desktop-Datei.
        /// </summary>
        public static (ShadeModel? Shade, ShadeTabModel? Tab) MatchTarget(string filePath, IEnumerable<ShadeModel> shades)
        {
            var shadeList = shades.ToList();
            if (shadeList.Count == 0) return (null, null);

            bool isDirectory = Directory.Exists(filePath);
            string ext = isDirectory ? "" : Path.GetExtension(filePath).ToLowerInvariant();
            string fileName = Path.GetFileName(filePath);
            string? urlContent = null;

            // Wenn es eine .url Datei ist (Internet Shortcut), lese den Inhalt (z.B. steam://rungameid/...)
            if (ext == ".url" && File.Exists(filePath))
            {
                try
                {
                    // Läuft auf dem UI-Thread: nur den Kopf lesen, falls eine riesige Datei auf ".url" endet
                    foreach (var line in File.ReadLines(filePath).Take(100))
                    {
                        if (line.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))
                        {
                            urlContent = line.Substring(4).Trim();
                            break;
                        }
                    }
                }
                catch { }
            }

            // 1. Spezifische benutzerdefinierte Regeln pro Tab/Shade prüfen (höchste Priorität)
            foreach (var shade in shadeList)
            {
                shade.EnsureTabs();
                for (int t = 0; t < shade.Tabs.Count; t++)
                {
                    var tab = shade.Tabs[t];
                    var rulesStr = !string.IsNullOrWhiteSpace(tab.AutoOrganizeRules)
                        ? tab.AutoOrganizeRules
                        : shade.AutoOrganizeExtensions;

                    if (string.IsNullOrWhiteSpace(rulesStr)) continue;

                    if (MatchesRule(rulesStr, isDirectory, ext, fileName, urlContent))
                    {
                        return (shade, tab);
                    }
                }
            }

            // 2. Alles andere landet in der Haupt-Inbox (Eingangs-Tab, sonst aktiver Tab)
            var inbox = GetMainInbox(shadeList);
            if (inbox != null)
            {
                return (inbox, inbox.Tabs.FirstOrDefault(IsInboxTab) ?? inbox.ActiveTab);
            }

            // Keinerlei Auto-Routing Treffer
            return (null, null);
        }

        /// <summary>
        /// Eingangs-Tab der Haupt-Inbox. Ein Tab mit Regeln ist nie Auffang-Tab, auch wenn sein Flag gesetzt ist
        /// (ältere Versionen setzten es zusammen mit den Regeln).
        /// </summary>
        private static bool IsInboxTab(ShadeTabModel tab) => tab.IsAutoOrganizer && string.IsNullOrWhiteSpace(tab.AutoOrganizeRules);

        /// <summary>
        /// Die Haupt-Inbox: der eine Shade, der alle neuen Desktop-Dateien bekommt, für die keine Regel greift.
        /// Sind (aus älteren Konfigurationen) mehrere markiert, gilt der erste.
        /// </summary>
        public static ShadeModel? GetMainInbox(IEnumerable<ShadeModel> shades)
            => shades.FirstOrDefault(s => s.IsAutoOrganizer || s.Tabs.Any(IsInboxTab));

        /// <summary>Macht <paramref name="inbox"/> zur einzigen Haupt-Inbox (null = keine) und entfernt die Markierung überall sonst.</summary>
        public static void SetMainInbox(IEnumerable<ShadeModel> shades, ShadeModel? inbox)
        {
            foreach (var shade in shades)
            {
                bool isInbox = shade == inbox;
                shade.IsAutoOrganizer = isInbox;
                // Eingangs-Tab bleibt nur im Inbox-Shade erhalten, und dort höchstens einer
                bool tabKept = false;
                foreach (var tab in shade.Tabs.Where(IsInboxTab))
                {
                    tab.IsAutoOrganizer = isInbox && !tabKept;
                    tabKept = true;
                }
            }
        }

        /// <summary>Beim Laden: mehrere markierte Inbox-Shades auf den ersten (der bisher alles bekam) reduzieren.</summary>
        public static void NormalizeMainInbox(IList<ShadeModel> shades) => SetMainInbox(shades, GetMainInbox(shades));

        private static bool MatchesRule(string ruleConfig, bool isDirectory, string ext, string fileName, string? urlContent)
        {
            var parts = ruleConfig.Split(new[] { ';', ',', '|' }, StringSplitOptions.RemoveEmptyEntries)
                                  .Select(p => p.Trim())
                                  .Where(p => !string.IsNullOrEmpty(p));

            foreach (var part in parts)
            {
                // Kategorie-Matches
                if (part.StartsWith("Category:", StringComparison.OrdinalIgnoreCase))
                {
                    var catKey = part.Substring("Category:".Length).Trim();
                    if (catKey.Equals("Folders", StringComparison.OrdinalIgnoreCase) && isDirectory)
                        return true;

                    var cat = PredefinedCategories.FirstOrDefault(c => c.Key.Equals(catKey, StringComparison.OrdinalIgnoreCase));
                    if (cat != null && !isDirectory && cat.Extensions.Contains(ext))
                        return true;
                }

                // Ordner-Prüfung
                if ((part.Equals("folder", StringComparison.OrdinalIgnoreCase) || part.Equals("folders", StringComparison.OrdinalIgnoreCase) || part.Equals("ordner", StringComparison.OrdinalIgnoreCase)) && isDirectory)
                {
                    return true;
                }

                // Dateiendungs-Prüfung (z. B. ".exe" oder "exe")
                if (!isDirectory && !string.IsNullOrEmpty(ext))
                {
                    var normPart = part.StartsWith(".") ? part : "." + part;
                    if (string.Equals(ext, normPart, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }

                // URL / Protokoll-Prüfung (z. B. "steam://", "steam://rungameid/", "http://", "https://")
                if (!string.IsNullOrEmpty(urlContent))
                {
                    if (urlContent.StartsWith(part, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }

                    if (HasWildcard(part) && IsWildcardMatch(urlContent, part))
                    {
                        return true;
                    }
                }

                // Namensmuster (z. B. "Setup*", "*Draft*", "Bild??")
                if (HasWildcard(part) && IsWildcardMatch(fileName, part))
                {
                    return true;
                }
            }

            return false;
        }

        private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(100);

        private static bool HasWildcard(string pattern) => pattern.Contains('*') || pattern.Contains('?');

        /// <summary>
        /// Wildcard-Regel („*“ = beliebig viele Zeichen, „?“ = genau eins), für Namen und URLs gleich.
        /// Mit Timeout, damit ein ungünstiges Muster den UI-Thread nicht blockiert.
        /// </summary>
        internal static bool IsWildcardMatch(string input, string pattern)
        {
            var regexPattern = "^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$";
            try
            {
                return Regex.IsMatch(input, regexPattern, RegexOptions.IgnoreCase, RegexTimeout);
            }
            catch (RegexMatchTimeoutException)
            {
                return false;
            }
        }
    }
}
