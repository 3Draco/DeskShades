using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using DeskShades.Remote;

namespace DeskShades.TouchPortal
{
    /// <summary>
    /// Verbindung zu DeskShades über die Named Pipe: meldet sich mit „subscribe“ an, liefert jeden gemeldeten
    /// Zustand und schickt Befehle. Läuft DeskShades nicht, wird etwa alle 4 s neu versucht (2 s Timeout + 2 s Pause).
    /// </summary>
    internal sealed class DeskShadesLink
    {
        private const int MaxStateLineBytes = 1024 * 1024;

        private readonly object _lock = new();
        private NamedPipeClientStream? _pipe;

        /// <summary>Neuer Zustand (Lese-Thread).</summary>
        public event Action<ControlState>? StateReceived;

        /// <summary>Verbindung zu DeskShades hergestellt (true) bzw. verloren (false).</summary>
        public event Action<bool>? ConnectionChanged;

        public bool IsConnected
        {
            get { lock (_lock) return _pipe?.IsConnected == true; }
        }

        public async Task RunAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                var pipe = ControlPipeClient.Create(PipeDirection.InOut, PipeOptions.Asynchronous);
                try
                {
                    await ControlPipeClient.ConnectAsync(pipe, 2000, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    pipe.Dispose();
                    return;
                }
                catch (Exception ex)
                {
                    // DeskShades läuft nicht (Timeout) oder fremder Server: weiter versuchen, nie die Schleife verlassen
                    if (ex is not TimeoutException) LogOnce(ex);
                    pipe.Dispose();
                    await Task.Delay(2000, token).ConfigureAwait(false);
                    continue;
                }

                lock (_lock) _pipe = pipe;
                _lastError = null;
                PluginLog.Info("Mit DeskShades verbunden.");
                try
                {
                    Write(pipe, ControlProtocol.Subscribe);
                    ConnectionChanged?.Invoke(true);
                    await ReadStatesAsync(pipe, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
                catch (Exception ex)
                {
                    PluginLog.Error("DeskShades-Verbindung", ex);
                }
                finally
                {
                    lock (_lock) _pipe = null;
                    pipe.Dispose();
                    ConnectionChanged?.Invoke(false);
                }
                await Task.Delay(1000, token).ConfigureAwait(false);
            }
        }

        private string? _lastError;

        /// <summary>Gleicher Fehler bei jedem Versuch (alle 2 s): nur einmal protokollieren.</summary>
        private void LogOnce(Exception ex)
        {
            if (ex.Message == _lastError) return;
            _lastError = ex.Message;
            PluginLog.Error("DeskShades verbinden", ex);
        }

        /// <summary>Schickt den Befehl, false wenn DeskShades nicht verbunden ist.</summary>
        public bool Send(ControlCommand command)
        {
            lock (_lock)
            {
                if (_pipe?.IsConnected != true) return false;
                try
                {
                    Write(_pipe, ControlProtocol.Format(command));
                    return true;
                }
                catch (IOException)
                {
                    return false;
                }
            }
        }

        private static void Write(Stream pipe, string line)
        {
            var bytes = Encoding.UTF8.GetBytes(line + "\n");
            pipe.Write(bytes, 0, bytes.Length);
            pipe.Flush();
        }

        private async Task ReadStatesAsync(Stream pipe, CancellationToken token)
        {
            // Kein gültiger Zustand ist so lang: Verbindung trennen statt unbegrenzt Speicher zu belegen
            var reader = new LineReader(pipe, MaxStateLineBytes, 16384);
            while (!token.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(token).ConfigureAwait(false);
                if (line == null) return;
                try
                {
                    var state = JsonSerializer.Deserialize<ControlState>(line);
                    if (state == null) continue;
                    state.Shades ??= new(); // "Shades": null im JSON
                    StateReceived?.Invoke(state);
                }
                catch (Exception ex)
                {
                    PluginLog.Error("DeskShades-Zustand", ex);
                }
            }
        }
    }
}
