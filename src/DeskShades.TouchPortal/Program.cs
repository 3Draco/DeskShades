namespace DeskShades.TouchPortal
{
    /// <summary>
    /// Touch Portal startet dieses Programm beim eigenen Start (entry.tp) und schickt beim Beenden „closePlugin“.
    /// Die Verbindung zu DeskShades läuft unabhängig davon und wird bei Bedarf neu aufgebaut.
    /// </summary>
    internal static class Program
    {
        private static int Main()
        {
            using var singleInstance = new Mutex(true, @"Local\DeskShades.TouchPortal", out bool createdNew);
            if (!createdNew) return 0;

            using var cts = new CancellationTokenSource();
            var tp = new TouchPortalClient(PluginActions.PluginId);
            var link = new DeskShadesLink();
            var host = new PluginHost(tp, link);
            host.CloseRequested += cts.Cancel;

            var linkTask = Task.Run(() => link.RunAsync(cts.Token));
            try
            {
                RunTouchPortalAsync(tp, host, cts.Token).GetAwaiter().GetResult();
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                PluginLog.Error("Plugin", ex);
                return 1;
            }
            finally
            {
                cts.Cancel();
                tp.Dispose();
            }
            return 0;
        }

        /// <summary>
        /// Verbindet mit Touch Portal. Bricht die Verbindung ab (Touch Portal neu gestartet), wird erneut verbunden;
        /// ohne Touch Portal endet das Plugin nach einer Minute.
        /// </summary>
        private static async Task RunTouchPortalAsync(TouchPortalClient tp, PluginHost host, CancellationToken token)
        {
            var lastConnected = DateTime.UtcNow;
            while (!token.IsCancellationRequested)
            {
                bool connected = false;
                try
                {
                    await tp.ConnectAsync(token);
                    connected = true;
                    host.ResetTouchPortalCache();
                    await tp.RunAsync(token);
                }
                catch (System.Net.Sockets.SocketException) { }
                catch (IOException) { }
                finally
                {
                    tp.Dispose();
                    // Ab dem Verbindungsende läuft die Minute für das Wiederverbinden
                    if (connected) lastConnected = DateTime.UtcNow;
                }

                if (DateTime.UtcNow - lastConnected > TimeSpan.FromMinutes(1)) return;
                await Task.Delay(3000, token);
            }
        }
    }
}
