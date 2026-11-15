using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

// Gemeinsam genutzt von DeskShades (zweiter Aufruf per Kommandozeile) und dem Touch-Portal-Plugin.
namespace DeskShades.Remote
{
    /// <summary>
    /// Client-Seite der Steuer-Pipe. Bewusst ohne PipeOptions.CurrentUserOnly: das prüft, ob die Pipe dem
    /// Token-Besitzer gehört – bei einem erhöhten Prozess (z.B. Touch Portal „als Administrator“ und damit das
    /// Plugin) ist das die Gruppe Administratoren statt des Benutzers, die Verbindung zur normal laufenden
    /// DeskShades-Instanz scheitert dann immer. Stattdessen wird geprüft, dass am anderen Ende DeskShades.exe in
    /// derselben Windows-Sitzung sitzt. Die Pipe selbst bleibt per CurrentUserOnly auf den Benutzer beschränkt.
    /// </summary>
    internal static class ControlPipeClient
    {
        private const string ServerProcessName = "DeskShades";

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint serverProcessId);

        public static NamedPipeClientStream Create(PipeDirection direction, PipeOptions options = PipeOptions.None) =>
            new(".", ControlProtocol.PipeName, direction, options);

        /// <summary>Verbindet und prüft den Server; wirft UnauthorizedAccessException bei einem fremden Server.</summary>
        public static void Connect(NamedPipeClientStream pipe, int timeoutMs)
        {
            pipe.Connect(timeoutMs);
            EnsureDeskShadesServer(pipe);
        }

        public static async Task ConnectAsync(NamedPipeClientStream pipe, int timeoutMs, CancellationToken token)
        {
            await pipe.ConnectAsync(timeoutMs, token).ConfigureAwait(false);
            EnsureDeskShadesServer(pipe);
        }

        private static void EnsureDeskShadesServer(NamedPipeClientStream pipe)
        {
            if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var pid))
            {
                throw new UnauthorizedAccessException("Server der Steuer-Pipe nicht ermittelbar.");
            }
            using var server = Process.GetProcessById((int)pid);
            using var self = Process.GetCurrentProcess();
            if (!string.Equals(server.ProcessName, ServerProcessName, StringComparison.OrdinalIgnoreCase)
                || server.SessionId != self.SessionId)
            {
                throw new UnauthorizedAccessException($"Steuer-Pipe gehört nicht zu DeskShades ({server.ProcessName}).");
            }
        }
    }
}
