using System.IO;
using System.IO.Pipes;
using System.Text;
using DeskShades.Remote;

namespace DeskShades.Services
{
    /// <summary>
    /// Fernsteuerung über eine Named Pipe – für die Kommandozeile (zweiter Aufruf von DeskShades.exe mit
    /// --hide usw.) und das Touch-Portal-Plugin. Kein Netzwerk-Port; die Pipe ist nur für den eigenen Benutzer
    /// (CurrentUserOnly) in der eigenen Sitzung erreichbar. Angenommen werden nur die Befehle aus
    /// <see cref="ControlProtocol"/>; Clients, die „subscribe“ senden, bekommen jede Zustandsänderung als JSON-Zeile.
    /// </summary>
    public sealed class ControlPipeService : IDisposable
    {
        /// <summary>Kommandozeilen-Argumente → Befehl (nur für alle Shades). Reihenfolge = Anzeige im Reiter „Über“.</summary>
        public static readonly IReadOnlyList<(string Argument, string Verb)> CommandLineArguments = new[]
        {
            ("--show", ControlProtocol.Show),
            ("--hide", ControlProtocol.Hide),
            ("--toggle", ControlProtocol.Toggle),
            ("--peek", ControlProtocol.Peek),
            ("--unpeek", ControlProtocol.Unpeek),
            ("--toggle-peek", ControlProtocol.TogglePeek),
            ("--exit", ControlProtocol.Exit),
        };

        private const int MaxClients = 8;

        private readonly CancellationTokenSource _cts = new();
        private readonly object _lock = new();
        private readonly List<Client> _subscribers = new();
        private int _clientCount;
        private string? _lastState;

        /// <summary>Kommt von einem Pipe-Thread – Abonnenten müssen selbst auf den UI-Thread wechseln.</summary>
        internal event Action<ControlCommand>? CommandReceived;

        /// <summary>Fehler beim Öffnen der Pipe (Pipe-Thread; gleiche Meldung nur einmal).</summary>
        internal event Action<Exception>? ErrorOccurred;

        private string? _lastError;

        private void ReportErrorOnce(Exception ex)
        {
            if (ex.Message == _lastError) return;
            _lastError = ex.Message;
            ErrorOccurred?.Invoke(ex);
        }

        /// <summary>Erster bekannter Befehl unter den Argumenten, sonst null (Groß-/Kleinschreibung egal).</summary>
        public static string? FindCommand(string[] args)
        {
            foreach (var arg in args)
            {
                var normalized = arg.Trim().ToLowerInvariant();
                foreach (var (argument, verb) in CommandLineArguments)
                {
                    if (normalized == argument) return verb;
                }
            }
            return null;
        }

        /// <summary>
        /// Schickt den Befehl an die laufende Instanz. Wartet kurz, falls diese gerade erst startet und die Pipe
        /// noch nicht bereit ist.
        /// </summary>
        public static bool TrySend(string verb, int timeoutMs = 3000)
        {
            try
            {
                // InOut: GetNamedPipeServerProcessId braucht Lesezugriff auf das Handle
                using var client = ControlPipeClient.Create(PipeDirection.InOut);
                ControlPipeClient.Connect(client, timeoutMs);
                var bytes = Encoding.UTF8.GetBytes(verb + "\n");
                client.Write(bytes, 0, bytes.Length);
                client.Flush();
                return true;
            }
            catch
            {
                return false;
            }
        }

        public void Start()
        {
            var thread = new Thread(AcceptLoop) { IsBackground = true, Name = "DeskShades.ControlPipe" };
            thread.Start();
        }

        /// <summary>
        /// Neuen Zustand an alle angemeldeten Clients schicken (nur wenn er sich geändert hat). Darf vom UI-Thread
        /// aufgerufen werden – geschrieben wird im Hintergrund.
        /// </summary>
        internal void Publish(string stateJson)
        {
            Client[] targets;
            lock (_lock)
            {
                if (stateJson == _lastState) return;
                _lastState = stateJson;
                targets = _subscribers.ToArray();
            }
            foreach (var client in targets) _ = client.SendAsync(stateJson);
        }

        private void AcceptLoop()
        {
            var token = _cts.Token;
            while (!token.IsCancellationRequested)
            {
                NamedPipeServerStream? server = null;
                try
                {
                    server = new NamedPipeServerStream(ControlProtocol.PipeName, PipeDirection.InOut,
                        NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    server.WaitForConnectionAsync(token).GetAwaiter().GetResult();

                    if (Interlocked.Increment(ref _clientCount) > MaxClients)
                    {
                        Interlocked.Decrement(ref _clientCount);
                        server.Dispose();
                        continue;
                    }
                    var client = new Client(server);
                    server = null;
                    _ = Task.Run(() => HandleClientAsync(client, token));
                }
                catch (OperationCanceledException)
                {
                    server?.Dispose();
                    return;
                }
                catch (Exception ex)
                {
                    // Pipe-Name von einem fremden Prozess belegt (UnauthorizedAccessException), Pipe-Fehler o. ä.:
                    // nie den Thread verlassen – eine unbehandelte Ausnahme hier beendet den ganzen Prozess.
                    server?.Dispose();
                    ReportErrorOnce(ex);
                    if (token.WaitHandle.WaitOne(1000)) return;
                }
            }
        }

        private async Task HandleClientAsync(Client client, CancellationToken token)
        {
            try
            {
                // Überlange Zeile: kein gültiger Client – LineReader wirft IOException, die Verbindung wird getrennt
                var reader = new LineReader(client.Stream, ControlProtocol.MaxLineLength);
                while (!token.IsCancellationRequested)
                {
                    string? line;
                    if (IsSubscriber(client))
                    {
                        line = await reader.ReadLineAsync(token).ConfigureAwait(false);
                    }
                    else
                    {
                        // Ohne „subscribe“ schickt ein Client nur Befehle (Kommandozeile): bleibt er stumm, gibt er
                        // seinen Platz frei – sonst könnten untätige Verbindungen alle MaxClients Plätze belegen.
                        using var idle = CancellationTokenSource.CreateLinkedTokenSource(token);
                        idle.CancelAfter(IdleTimeout);
                        try
                        {
                            line = await reader.ReadLineAsync(idle.Token).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException) when (!token.IsCancellationRequested)
                        {
                            return;
                        }
                    }
                    if (line == null) return;
                    HandleLine(client, line);
                }
            }
            catch (OperationCanceledException) { }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            finally
            {
                lock (_lock) _subscribers.Remove(client);
                client.Dispose();
                Interlocked.Decrement(ref _clientCount);
            }
        }

        private static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(10);

        private bool IsSubscriber(Client client)
        {
            lock (_lock) return _subscribers.Contains(client);
        }

        private void HandleLine(Client client, string line)
        {
            if (!ControlProtocol.TryParse(line, out var command)) return;

            if (command.Verb == ControlProtocol.Subscribe)
            {
                string? state;
                lock (_lock)
                {
                    if (!_subscribers.Contains(client)) _subscribers.Add(client);
                    state = _lastState;
                }
                if (state != null) _ = client.SendAsync(state);
                return;
            }
            CommandReceived?.Invoke(command);
        }

        public void Dispose()
        {
            _cts.Cancel();
            lock (_lock)
            {
                foreach (var client in _subscribers) client.Dispose();
                _subscribers.Clear();
            }
        }

        private sealed class Client : IDisposable
        {
            private readonly SemaphoreSlim _writeLock = new(1, 1);

            public Client(NamedPipeServerStream stream) => Stream = stream;

            public NamedPipeServerStream Stream { get; }

            public async Task SendAsync(string line)
            {
                await _writeLock.WaitAsync().ConfigureAwait(false);
                try
                {
                    var bytes = Encoding.UTF8.GetBytes(line + "\n");
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    await Stream.WriteAsync(bytes, timeout.Token).ConfigureAwait(false);
                    await Stream.FlushAsync(timeout.Token).ConfigureAwait(false);
                }
                catch
                {
                    // Client weg oder hängt: Verbindung schließen, der Lese-Task räumt auf
                    Dispose();
                }
                finally
                {
                    _writeLock.Release();
                }
            }

            public void Dispose()
            {
                try { Stream.Dispose(); } catch { }
            }
        }
    }
}
