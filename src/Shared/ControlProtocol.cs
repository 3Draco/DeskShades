using System.Collections.Generic;
using System.Diagnostics;
using System.Text.RegularExpressions;

// Gemeinsam genutzt von DeskShades und dem Touch-Portal-Plugin (als verlinkte Quelldatei, kein eigenes Assembly).
namespace DeskShades.Remote
{
    /// <summary>
    /// Steuerprotokoll über die Named Pipe. Client → DeskShades: eine Zeile pro Befehl, „verb“ oder
    /// „verb shadeId“ (z.B. „hide“, „pin 3f2a…“), dazu „subscribe“ für Zustandsmeldungen.
    /// DeskShades → Client (nur nach „subscribe“): eine Zeile JSON (<see cref="ControlState"/>) pro Änderung.
    /// </summary>
    internal static class ControlProtocol
    {
        public const string Show = "show";
        public const string Hide = "hide";
        public const string Toggle = "toggle";
        public const string Peek = "peek";
        public const string Unpeek = "unpeek";
        public const string TogglePeek = "toggle-peek";
        public const string Pin = "pin";
        public const string Unpin = "unpin";
        public const string TogglePin = "toggle-pin";
        public const string Subscribe = "subscribe";
        /// <summary>DeskShades sauber beenden (Icons zurückholen) – z.B. vor Update/Deinstallation.</summary>
        public const string Exit = "exit";

        /// <summary>Befehle, die für alle Shades oder (mit Shade-ID) für einen einzelnen gelten.</summary>
        public static readonly string[] VisibilityVerbs = { Show, Hide, Toggle, Peek, Unpeek, TogglePeek };

        /// <summary>Befehle, die nur mit Shade-ID gelten.</summary>
        public static readonly string[] ShadeOnlyVerbs = { Pin, Unpin, TogglePin };

        /// <summary>Längste Zeile, die angenommen wird – alles darüber trennt die Verbindung.</summary>
        public const int MaxLineLength = 256;

        /// <summary>Pro Windows-Sitzung eine Pipe (wie der Single-Instance-Mutex).</summary>
        public static string PipeName { get; } = $"DeskShades.Control.{Process.GetCurrentProcess().SessionId}";

        // Shade-IDs sind GUIDs; großzügig, aber ohne Leer- oder Sonderzeichen
        private static readonly Regex ShadeIdPattern = new("^[A-Za-z0-9-]{1,64}$", RegexOptions.CultureInvariant);

        public static bool TryParse(string? line, out ControlCommand command)
        {
            command = default!;
            if (string.IsNullOrWhiteSpace(line) || line.Length > MaxLineLength) return false;

            var parts = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length is < 1 or > 2) return false;
            var verb = parts[0].ToLowerInvariant();
            var shadeId = parts.Length == 2 ? parts[1] : null;

            if (shadeId != null && !ShadeIdPattern.IsMatch(shadeId)) return false;
            if (verb == Subscribe || verb == Exit)
            {
                if (shadeId != null) return false;
            }
            else if (ShadeOnlyVerbs.Contains(verb))
            {
                if (shadeId == null) return false;
            }
            else if (!VisibilityVerbs.Contains(verb))
            {
                return false;
            }

            command = new ControlCommand(verb, shadeId);
            return true;
        }

        public static string Format(ControlCommand command) =>
            command.ShadeId == null ? command.Verb : $"{command.Verb} {command.ShadeId}";
    }

    internal sealed record ControlCommand(string Verb, string? ShadeId);

    /// <summary>Zustand, den DeskShades an angemeldete Clients meldet.</summary>
    internal sealed class ControlState
    {
        /// <summary>Alle Shades ausgeblendet (Quick-Hide).</summary>
        public bool Hidden { get; set; }

        /// <summary>Alle Shades im Vordergrund (Peek).</summary>
        public bool Peek { get; set; }

        public List<ShadeState> Shades { get; set; } = new();
    }

    internal sealed class ShadeState
    {
        public string Id { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;

        /// <summary>Auf dem Desktop sichtbar (ohne Peek).</summary>
        public bool Visible { get; set; }

        /// <summary>Vorübergehend im Vordergrund (eigener oder globaler Peek).</summary>
        public bool Peek { get; set; }

        /// <summary>Dauerhaft im Vordergrund („Immer im Vordergrund“).</summary>
        public bool Pinned { get; set; }
    }

    /// <summary>
    /// Eindeutige Anzeigenamen für Auswahllisten: Shades mit gleichem Titel bekommen „ (2)“, „ (3)“ … angehängt,
    /// leere Titel einen Platzhalter.
    /// </summary>
    internal static class ShadeNames
    {
        public const string Untitled = "Shade";

        public static List<(string Name, string Id)> Build(IEnumerable<ShadeState> shades)
        {
            var result = new List<(string Name, string Id)>();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var shade in shades)
            {
                var baseName = string.IsNullOrWhiteSpace(shade.Title) ? Untitled : shade.Title.Trim();
                var name = baseName;
                for (int n = 2; !used.Add(name); n++) name = $"{baseName} ({n})";
                result.Add((name, shade.Id));
            }
            return result;
        }
    }
}
