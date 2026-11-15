using DeskShades.Remote;

namespace DeskShades.TouchPortal
{
    /// <summary>
    /// IDs aus der entry.tp und die Übersetzung einer Touch-Portal-Aktion in einen DeskShades-Befehl.
    /// IDs nie ändern – bestehende Buttons verweisen darauf.
    /// </summary>
    internal static class PluginActions
    {
        public const string PluginId = "com.draco.deskshades";

        public const string AllVisibility = PluginId + ".action.all.visibility";
        public const string AllFront = PluginId + ".action.all.front";
        public const string ShadeVisibility = PluginId + ".action.shade.visibility";
        public const string ShadeFront = PluginId + ".action.shade.front";
        public const string ShadePin = PluginId + ".action.shade.pin";

        /// <summary>Aktionen mit Shade-Auswahl – deren Liste wird zur Laufzeit gefüllt.</summary>
        public static readonly string[] ShadeActions = { ShadeVisibility, ShadeFront, ShadePin };

        public static string ModeDataId(string actionId) => actionId + ".mode";
        public static string ShadeDataId(string actionId) => actionId + ".shade";

        public const string StateRunning = PluginId + ".state.running";
        public const string StateHidden = PluginId + ".state.hidden";
        public const string StateFront = PluginId + ".state.front";
        public const string StateShadeCount = PluginId + ".state.shadecount";

        // Vom Plugin ausgelöste Events (triggerEvent), je eins pro Richtung, lokaler Wert: Shade-Name
        public const string EventShadePinned = PluginId + ".event.shade.pinned";
        public const string EventShadeUnpinned = PluginId + ".event.shade.unpinned";
        public const string EventShadeShown = PluginId + ".event.shade.shown";
        public const string EventShadeHidden = PluginId + ".event.shade.hidden";
        public const string EventShadeFront = PluginId + ".event.shade.front";
        public const string EventShadeBack = PluginId + ".event.shade.back";

        /// <summary>Alle vom Plugin ausgelösten Events (Rest der entry.tp-Events hängt an States).</summary>
        public static readonly string[] TriggeredEvents =
        {
            EventShadePinned, EventShadeUnpinned, EventShadeShown, EventShadeHidden, EventShadeFront, EventShadeBack
        };

        public static string LocalShadeName(string eventId) => eventId + ".shade";

        public const string On = "On";
        public const string Off = "Off";
        public static string ShadeStateId(string shadeId, string kind) => $"{PluginId}.state.shade.{shadeId}.{kind}";

        public static string OnOff(bool value) => value ? On : Off;

        /// <summary>Platzhalter in der Shade-Auswahl, solange DeskShades nicht verbunden ist oder keine Shades hat.</summary>
        public const string NoShades = "(no shades)";

        /// <summary>
        /// Verb für die Aktion mit dem gewählten Modus („Show“, „Bring to front“, „Toggle“ …), null bei
        /// unbekannter Aktion oder unbekanntem Modus.
        /// </summary>
        public static string? ToVerb(string actionId, string? mode)
        {
            switch (actionId)
            {
                case AllVisibility:
                case ShadeVisibility:
                    return mode switch
                    {
                        "Show" => ControlProtocol.Show,
                        "Hide" => ControlProtocol.Hide,
                        "Toggle" => ControlProtocol.Toggle,
                        _ => null
                    };
                case AllFront:
                case ShadeFront:
                    return mode switch
                    {
                        "Bring to front" => ControlProtocol.Peek,
                        "Back to desktop" => ControlProtocol.Unpeek,
                        "Toggle" => ControlProtocol.TogglePeek,
                        _ => null
                    };
                case ShadePin:
                    return mode switch
                    {
                        "Pin on top" => ControlProtocol.Pin,
                        "Unpin" => ControlProtocol.Unpin,
                        "Toggle" => ControlProtocol.TogglePin,
                        _ => null
                    };
                default:
                    return null;
            }
        }
    }
}
