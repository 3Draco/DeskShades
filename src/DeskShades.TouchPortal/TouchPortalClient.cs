using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using DeskShades.Remote;

namespace DeskShades.TouchPortal
{
    /// <summary>
    /// Verbindung zu Touch Portal: TCP 127.0.0.1:12136, je eine JSON-Nachricht pro Zeile (UTF-8).
    /// Nach dem Verbinden „pair“ senden; Touch Portal antwortet mit „info“.
    /// </summary>
    internal sealed class TouchPortalClient : IDisposable
    {
        private const string Host = "127.0.0.1";
        private const int Port = 12136;
        private const int MaxMessageBytes = 4 * 1024 * 1024;

        private readonly string _pluginId;
        private readonly object _writeLock = new();
        private TcpClient? _tcp;
        private NetworkStream? _stream;

        public TouchPortalClient(string pluginId) => _pluginId = pluginId;

        /// <summary>Jede Nachricht von Touch Portal (Lese-Thread).</summary>
        public event Action<JsonObject>? MessageReceived;

        public async Task ConnectAsync(CancellationToken token)
        {
            _tcp = new TcpClient { NoDelay = true };
            await _tcp.ConnectAsync(Host, Port, token).ConfigureAwait(false);
            var stream = _tcp.GetStream();
            // „pair“ muss die erste Nachricht sein: erst danach dürfen andere Threads über _stream senden
            var pair = Encoding.UTF8.GetBytes(new JsonObject { ["type"] = "pair", ["id"] = _pluginId }.ToJsonString() + "\n");
            await stream.WriteAsync(pair, token).ConfigureAwait(false);
            _stream = stream;
        }

        /// <summary>Liest bis Touch Portal die Verbindung schließt oder abgebrochen wird.</summary>
        public async Task RunAsync(CancellationToken token)
        {
            if (_stream == null) throw new InvalidOperationException("Nicht verbunden.");
            // Schutz gegen einen fremden Dienst auf dem Port, der nie einen Zeilenumbruch schickt
            var reader = new LineReader(_stream, MaxMessageBytes);
            while (!token.IsCancellationRequested)
            {
                var line = (await reader.ReadLineAsync(token).ConfigureAwait(false))?.Trim();
                if (line == null) return;
                if (line.Length == 0) continue;

                // Eine kaputte Nachricht darf die Leseschleife nicht beenden – sonst reagieren alle Buttons nicht mehr
                try
                {
                    if (JsonNode.Parse(line) is JsonObject message) MessageReceived?.Invoke(message);
                }
                catch (Exception ex)
                {
                    PluginLog.Error("TP-Nachricht", ex);
                }
            }
        }

        public void Send(JsonObject message)
        {
            var stream = _stream;
            if (stream == null) return;
            var bytes = Encoding.UTF8.GetBytes(message.ToJsonString() + "\n");
            lock (_writeLock)
            {
                try
                {
                    stream.Write(bytes, 0, bytes.Length);
                }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException)
                {
                    // Verbindung weg – RunAsync endet ebenfalls, Program verbindet neu
                }
            }
        }

        public void StateUpdate(string id, string value) =>
            Send(new JsonObject { ["type"] = "stateUpdate", ["id"] = id, ["value"] = value });

        /// <summary>
        /// Legt einen State zur Laufzeit an (bzw. ändert seine Beschreibung). Gehört danach dieser Plugin-Instanz –
        /// siehe <see cref="PluginHost"/>.
        /// </summary>
        public void CreateState(string id, string desc, string value, string parentGroup) =>
            Send(new JsonObject
            {
                ["type"] = "createState",
                ["id"] = id,
                ["desc"] = desc,
                ["defaultValue"] = value,
                ["parentGroup"] = parentGroup
            });

        public void RemoveState(string id) => Send(new JsonObject { ["type"] = "removeState", ["id"] = id });

        /// <summary>Löst ein Event aus; <paramref name="localStates"/> sind dessen lokale Werte (nur Text).</summary>
        public void TriggerEvent(string eventId, IReadOnlyDictionary<string, string> localStates)
        {
            var states = new JsonObject();
            foreach (var (key, value) in localStates) states[key] = value;
            Send(new JsonObject { ["type"] = "triggerEvent", ["eventId"] = eventId, ["states"] = states });
        }

        public void ChoiceUpdate(string dataId, IEnumerable<string> values) =>
            Send(new JsonObject
            {
                ["type"] = "choiceUpdate",
                ["id"] = dataId,
                ["value"] = new JsonArray(values.Select(v => (JsonNode?)JsonValue.Create(v)).ToArray())
            });

        public void Dispose()
        {
            try { _stream?.Dispose(); } catch { }
            try { _tcp?.Dispose(); } catch { }
            _stream = null;
        }
    }
}
