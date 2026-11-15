using System.Diagnostics;
using System.Text.Json.Nodes;
using DeskShades.Remote;
using Microsoft.Win32;

namespace DeskShades.TouchPortal
{
    /// <summary>
    /// Verbindet beide Seiten: Aktionen aus Touch Portal → Befehle an DeskShades; Zustand von DeskShades →
    /// States, Shade-Auswahllisten und Events in Touch Portal.
    /// States pro Shade legt das Plugin per createState an. Touch Portal 4.7 bindet sie an die Plugin-Instanz:
    /// nach einem Plugin-Neustart bei laufendem Touch Portal (z.B. Neu-Import) lehnt es Updates bereits bekannter
    /// Kennungen ab („Cannot update state … does not belong to the plugin“), bis Touch Portal neu startet.
    /// </summary>
    internal sealed class PluginHost
    {
        private const string ShadeGroup = "DeskShades Shades";

        private readonly TouchPortalClient _tp;
        private readonly DeskShadesLink _link;
        private readonly object _lock = new();

        // Zuletzt an Touch Portal gemeldet – nur Änderungen schicken
        private readonly Dictionary<string, string> _sentStates = new();
        private readonly Dictionary<string, string> _createdShadeStates = new(); // State-ID → Beschreibung
        private List<string>? _sentChoices;
        private List<(string Name, string Id)> _shadeNames = new();
        private ControlState? _lastState;
        private DateTime _lastStartAttemptUtc = DateTime.MinValue;

        // Befehl, der DeskShades gestartet hat – wird nach dem Verbinden nachgeschickt
        private static readonly TimeSpan PendingTimeout = TimeSpan.FromSeconds(30);
        private (ControlCommand Command, DateTime At)? _pending;

        public PluginHost(TouchPortalClient tp, DeskShadesLink link)
        {
            _tp = tp;
            _link = link;
            _tp.MessageReceived += OnTouchPortalMessage;
            _link.StateReceived += OnDeskShadesState;
            _link.ConnectionChanged += OnConnectionChanged;
        }

        /// <summary>Touch Portal hat die Verbindung neu aufgebaut: alles erneut melden.</summary>
        public void ResetTouchPortalCache()
        {
            lock (_lock)
            {
                _sentStates.Clear();
                _createdShadeStates.Clear();
                _sentChoices = null;
            }
        }

        public event Action? CloseRequested;

        private void OnTouchPortalMessage(JsonObject message)
        {
            switch ((string?)message["type"])
            {
                case "info":
                    PluginLog.Info($"Mit Touch Portal verbunden ({(string?)message["tpVersionString"]}).");
                    PushAll();
                    break;
                case "action":
                    HandleAction(message);
                    break;
                case "closePlugin":
                    CloseRequested?.Invoke();
                    break;
            }
        }

        private void HandleAction(JsonObject message)
        {
            var actionId = (string?)message["actionId"];
            if (actionId == null) return;
            var data = new Dictionary<string, string>();
            if (message["data"] is JsonArray items)
            {
                foreach (var item in items.OfType<JsonObject>())
                {
                    if ((string?)item["id"] is string id) data[id] = (string?)item["value"] ?? string.Empty;
                }
            }

            var verb = PluginActions.ToVerb(actionId, data.GetValueOrDefault(PluginActions.ModeDataId(actionId)));
            if (verb == null) return;

            string? shadeId = null;
            if (PluginActions.ShadeActions.Contains(actionId))
            {
                var name = data.GetValueOrDefault(PluginActions.ShadeDataId(actionId));
                lock (_lock) shadeId = _shadeNames.FirstOrDefault(n => n.Name == name).Id;
                if (shadeId == null) return;
            }

            var command = new ControlCommand(verb, shadeId);
            if (_link.Send(command)) return;

            // Nicht verbunden: für „alle Shades“ merken – der Befehl folgt, sobald die Verbindung steht.
            // Starten nur, wenn DeskShades wirklich nicht läuft (sonst nur gerade beim Neuverbinden).
            if (shadeId != null) return;
            lock (_lock) _pending = (command, DateTime.UtcNow);
            if (!IsDeskShadesRunning()) StartDeskShades();
        }

        /// <summary>DeskShades hält diesen Mutex, solange es läuft (siehe DeskShades.Program).</summary>
        private static bool IsDeskShadesRunning()
        {
            if (!Mutex.TryOpenExisting(@"Local\DeskShades.SingleInstance", out var mutex)) return false;
            mutex.Dispose();
            return true;
        }

        private void StartDeskShades()
        {
            // Mehrfaches Drücken während des Starts nicht mehrere Prozesse starten lassen (nur der TP-Lesethread ruft das)
            if (DateTime.UtcNow - _lastStartAttemptUtc < TimeSpan.FromSeconds(10)) return;
            _lastStartAttemptUtc = DateTime.UtcNow;
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\DeskShades");
                var exe = key?.GetValue("ExePath") as string;
                // Den Wert kann jeder Prozess des Benutzers setzen und das Plugin läuft evtl. als Administrator:
                // nur einen absoluten Pfad auf eine vorhandene DeskShades.exe starten (Komma trennt bei explorer.exe Argumente).
                if (string.IsNullOrEmpty(exe) || !Path.IsPathFullyQualified(exe) || exe.Contains(',')
                    || !string.Equals(Path.GetFileName(exe), "DeskShades.exe", StringComparison.OrdinalIgnoreCase)
                    || !File.Exists(exe))
                {
                    PluginLog.Info($"DeskShades nicht gestartet: ungültiger ExePath \"{exe}\".");
                    return;
                }

                // Läuft Touch Portal (und damit das Plugin) als Administrator, würde DeskShades sonst ebenfalls erhöht
                // starten – dann nimmt es keine Drag & Drops aus dem Explorer an. Über explorer.exe startet es normal.
                // Voller Pfad: sonst sucht CreateProcess zuerst im (beschreibbaren) Plugin-Ordner.
                var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                var info = IsElevated()
                    ? new ProcessStartInfo(explorer) { ArgumentList = { exe }, UseShellExecute = false }
                    : new ProcessStartInfo(exe) { UseShellExecute = false };
                Process.Start(info)?.Dispose();
            }
            catch (Exception ex)
            {
                PluginLog.Error("DeskShades starten", ex);
            }
        }

        private static bool IsElevated()
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            return new System.Security.Principal.WindowsPrincipal(identity)
                .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }

        private void OnConnectionChanged(bool connected)
        {
            ControlCommand? pending = null;
            lock (_lock)
            {
                if (!connected) _lastState = null;
                else if (_pending is var (command, at) && DateTime.UtcNow - at < PendingTimeout) pending = command;
                if (connected) _pending = null;
            }
            if (pending != null) _link.Send(pending);
            PushAll();
        }

        private void OnDeskShadesState(ControlState state)
        {
            ControlState? previous;
            lock (_lock)
            {
                previous = _lastState;
                _lastState = state;
            }
            PushAll();
            // Erster Zustand nach dem Verbinden: nichts hat sich „geändert“, keine Events
            if (previous != null) TriggerShadeEvents(previous, state);
        }

        /// <summary>Events für jeden Shade, dessen Sichtbarkeit, Vordergrund oder Festpinnen sich geändert hat.</summary>
        private void TriggerShadeEvents(ControlState previous, ControlState current)
        {
            // TryAdd: doppelte IDs (z. B. kopierte shades.json) dürfen die Events nicht ganz verhindern
            var before = new Dictionary<string, ShadeState>();
            foreach (var s in previous.Shades) before.TryAdd(s.Id, s);
            var names = ShadeNames.Build(current.Shades);
            for (int i = 0; i < current.Shades.Count; i++)
            {
                var shade = current.Shades[i];
                if (!before.TryGetValue(shade.Id, out var old)) continue; // neuer Shade
                var name = names[i].Name;
                if (old.Pinned != shade.Pinned) Trigger(shade.Pinned ? PluginActions.EventShadePinned : PluginActions.EventShadeUnpinned, name);
                if (old.Visible != shade.Visible) Trigger(shade.Visible ? PluginActions.EventShadeShown : PluginActions.EventShadeHidden, name);
                if (old.Peek != shade.Peek) Trigger(shade.Peek ? PluginActions.EventShadeFront : PluginActions.EventShadeBack, name);
            }
        }

        private void Trigger(string eventId, string shadeName) =>
            _tp.TriggerEvent(eventId, new Dictionary<string, string> { [PluginActions.LocalShadeName(eventId)] = shadeName });

        /// <summary>Gleicht alle States und Auswahllisten in Touch Portal mit dem letzten Zustand ab.</summary>
        private void PushAll()
        {
            lock (_lock)
            {
                var state = _lastState;
                SetState(PluginActions.StateRunning, PluginActions.OnOff(state != null));
                SetState(PluginActions.StateHidden, PluginActions.OnOff(state?.Hidden == true));
                SetState(PluginActions.StateFront, PluginActions.OnOff(state?.Peek == true));
                SetState(PluginActions.StateShadeCount, (state?.Shades.Count ?? 0).ToString());

                var shades = state?.Shades ?? new List<ShadeState>();
                _shadeNames = ShadeNames.Build(shades);

                // Auswahllisten: zur Laufzeit, ohne Touch-Portal-Neustart
                var choices = _shadeNames.Count > 0 ? _shadeNames.Select(n => n.Name).ToList() : new List<string> { PluginActions.NoShades };
                if (_sentChoices == null || !_sentChoices.SequenceEqual(choices))
                {
                    foreach (var action in PluginActions.ShadeActions) _tp.ChoiceUpdate(PluginActions.ShadeDataId(action), choices);
                    _sentChoices = choices;
                }

                // States pro Shade (an die Shade-ID gebunden, damit Umbenennen Buttons nicht bricht)
                var current = new HashSet<string>();
                for (int i = 0; i < shades.Count; i++)
                {
                    var shade = shades[i];
                    var name = _shadeNames[i].Name;
                    PushShadeState(current, shade.Id, "visible", $"DeskShades | {name} | Visible", shade.Visible);
                    PushShadeState(current, shade.Id, "front", $"DeskShades | {name} | In front", shade.Peek);
                    PushShadeState(current, shade.Id, "pinned", $"DeskShades | {name} | Pinned on top", shade.Pinned);
                }

                // Gelöschte Shades: States entfernen. Ohne Verbindung zu DeskShades bleiben sie stehen, damit
                // Buttons beim Neustart von DeskShades ihre Bedingungen behalten.
                if (state != null)
                {
                    foreach (var id in _createdShadeStates.Keys.Where(id => !current.Contains(id)).ToList())
                    {
                        _tp.RemoveState(id);
                        _createdShadeStates.Remove(id);
                        _sentStates.Remove(id);
                    }
                }
            }
        }

        private void PushShadeState(HashSet<string> current, string shadeId, string kind, string desc, bool value)
        {
            var id = PluginActions.ShadeStateId(shadeId, kind);
            current.Add(id);
            var text = PluginActions.OnOff(value);
            if (!_createdShadeStates.TryGetValue(id, out var sentDesc))
            {
                // Aktueller Wert als Startwert, kein sofortiges stateUpdate: Touch Portal arbeitet asynchron und
                // könnte das Update vor dem Anlegen verarbeiten (dann „does not belong to the plugin“)
                _tp.CreateState(id, desc, text, ShadeGroup);
                _createdShadeStates[id] = desc;
                _sentStates[id] = text;
                return;
            }
            if (sentDesc != desc)
            {
                // Shade umbenannt: Beschreibung erneuern, der State existiert schon
                _tp.CreateState(id, desc, text, ShadeGroup);
                _createdShadeStates[id] = desc;
            }
            SetState(id, text);
        }

        private void SetState(string id, string value)
        {
            if (_sentStates.TryGetValue(id, out var sent) && sent == value) return;
            _tp.StateUpdate(id, value);
            _sentStates[id] = value;
        }
    }
}
