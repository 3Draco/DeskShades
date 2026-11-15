using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace DeskShades.Services
{
    /// <summary>
    /// Autostart mit Windows über
    /// - den Run-Schlüssel (immer): Windows startet diese Programme nach der Anmeldung verzögert und nacheinander,
    /// - zusätzlich eine geplante Aufgabe mit Anmelde-Trigger („Schnellstart“): startet sofort bei der Anmeldung,
    ///   ohne die Autostart-Verzögerung, mit normaler statt der für Aufgaben üblichen niedrigen Priorität.
    /// Beim Schnellstart bleibt der Run-Schlüssel als Absicherung: liegt DeskShades z.B. auf einem Netzlaufwerk, ist
    /// die EXE bei der Anmeldung evtl. noch nicht erreichbar (Aufgabe scheitert mit „Datei nicht gefunden“). Startet
    /// die Aufgabe erfolgreich, beendet sich die zweite Instanz still (siehe <see cref="Program.AutostartArgument"/>).
    /// </summary>
    public static class AutoStartService
    {
        private const string RunRegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AppName = "DeskShades";

        // Pro Benutzer eigener Name: Aufgaben liegen rechnerweit im Stammordner der Aufgabenplanung
        private static string TaskName => $"DeskShades Autostart ({Environment.UserName})";

        public static bool IsAutoStartEnabled() => IsRunKeyEnabled() || IsFastStartEnabled();

        /// <summary>
        /// Lokaler Programmordner (%LOCALAPPDATA%\Programs\DeskShades, z.B. Installation oder lokale Kopie eines Builds), aus dem DeskShades
        /// gestartet werden soll – unabhängig von Netzlaufwerken und ohne dass Builds die laufende EXE sperren.
        /// </summary>
        public static string LocalProgramDirectory => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "DeskShades");

        public static bool IsRunningFromLocalProgramDirectory() => string.Equals(
            Path.GetDirectoryName(GetExecutablePath()), LocalProgramDirectory, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Zeigt ein vorhandener Autostart (Run-Schlüssel und/oder Schnellstart-Aufgabe) auf eine andere DeskShades.exe
        /// (z.B. noch auf den Build-Ordner), wird er auf diese EXE umgestellt. Schnellstart bleibt erhalten, wenn er an war.
        /// Nur für die Kopie im lokalen Programmordner aufrufen, sonst zöge jeder Testlauf den Autostart mit.
        /// </summary>
        public static void RepointToCurrentExecutable()
        {
            bool hasRunKey = HasRunKeyEntry();
            bool hasTask = RunSchtasks($"/Query /TN \"{TaskName}\"").ExitCode == 0;
            if (!hasRunKey && !hasTask) return;

            bool runKeyOk = !hasRunKey || IsRunKeyEnabled();
            bool taskOk = !hasTask || IsFastStartEnabled();
            if (runKeyOk && taskOk) return;

            SetAutoStart(true, hasTask);
        }

        private static bool HasRunKeyEntry()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunRegistryKey, false);
                return !string.IsNullOrEmpty(key?.GetValue(AppName) as string);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>true, wenn die Schnellstart-Aufgabe existiert und auf diese EXE zeigt.</summary>
        public static bool IsFastStartEnabled()
        {
            var (exitCode, output) = RunSchtasks($"/Query /TN \"{TaskName}\" /XML");
            if (exitCode != 0) return false;
            // <Command> per XML lesen und exakt vergleichen: ein Pfad mit „&“ steht im XML als „&amp;“, ein
            // Teilstring-Vergleich träfe auch andere Pfade
            try
            {
                var command = System.Xml.Linq.XDocument.Parse(output).Descendants()
                    .FirstOrDefault(e => e.Name.LocalName == "Command")?.Value.Trim().Trim('"');
                return string.Equals(command, GetExecutablePath(), StringComparison.OrdinalIgnoreCase);
            }
            catch (System.Xml.XmlException)
            {
                return false;
            }
        }

        /// <summary>
        /// Schaltet den Autostart. Schlägt das Anlegen der Schnellstart-Aufgabe fehl, wird auf den Run-Schlüssel
        /// zurückgefallen und false geliefert (Autostart ist dann trotzdem aktiv, nur ohne Schnellstart).
        /// </summary>
        public static bool SetAutoStart(bool enable, bool fastStart)
        {
            if (!enable)
            {
                DeleteFastStartTask();
                return SetRunKey(false);
            }

            if (fastStart && CreateFastStartTask())
            {
                SetRunKey(true);
                return true;
            }

            DeleteFastStartTask();
            return SetRunKey(true) && !fastStart;
        }

        private static bool IsRunKeyEnabled()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunRegistryKey, false);
                var value = key?.GetValue(AppName) as string;
                if (string.IsNullOrEmpty(value)) return false;

                var exePath = GetExecutablePath();
                return value.Contains(exePath, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to read autostart registry: {ex.Message}");
                return false;
            }
        }

        private static bool SetRunKey(bool enable)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunRegistryKey, true);
                if (key == null) return false;

                if (enable)
                {
                    var exePath = GetExecutablePath();
                    key.SetValue(AppName, $"\"{exePath}\" {Program.AutostartArgument}");
                }
                else
                {
                    key.DeleteValue(AppName, false);
                }
                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to write autostart registry: {ex.Message}");
                return false;
            }
        }

        private static bool CreateFastStartTask()
        {
            string? xmlPath = null;
            try
            {
                var user = SecurityElement.Escape(WindowsIdentity.GetCurrent().Name);
                var exe = SecurityElement.Escape(GetExecutablePath());
                var workDir = SecurityElement.Escape(Path.GetDirectoryName(GetExecutablePath()) ?? string.Empty);
                // Priority 4 = normal (Standard für Aufgaben wäre 7 = unter normal)
                var xml = $"""
                    <?xml version="1.0" encoding="UTF-16"?>
                    <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
                      <RegistrationInfo><Description>DeskShades bei der Anmeldung ohne Autostart-Verzögerung starten.</Description></RegistrationInfo>
                      <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{user}</UserId></LogonTrigger></Triggers>
                      <Principals><Principal id="Author"><UserId>{user}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>
                      <Settings>
                        <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                        <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                        <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                        <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                        <Priority>4</Priority>
                        <RestartOnFailure><Interval>PT1M</Interval><Count>3</Count></RestartOnFailure>
                      </Settings>
                      <Actions Context="Author"><Exec><Command>{exe}</Command><Arguments>{Program.AutostartArgument}</Arguments><WorkingDirectory>{workDir}</WorkingDirectory></Exec></Actions>
                    </Task>
                    """;
                xmlPath = Path.Combine(Path.GetTempPath(), $"DeskShades-task-{Guid.NewGuid():N}.xml");
                File.WriteAllText(xmlPath, xml, Encoding.Unicode);

                var (exitCode, output) = RunSchtasks($"/Create /TN \"{TaskName}\" /XML \"{xmlPath}\" /F");
                if (exitCode != 0) Debug.WriteLine($"Failed to create autostart task: {output}");
                return exitCode == 0;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to create autostart task: {ex.Message}");
                return false;
            }
            finally
            {
                if (xmlPath != null) try { File.Delete(xmlPath); } catch { }
            }
        }

        private static void DeleteFastStartTask()
        {
            if (RunSchtasks($"/Query /TN \"{TaskName}\"").ExitCode == 0)
            {
                RunSchtasks($"/Delete /TN \"{TaskName}\" /F");
            }
        }

        private static (int ExitCode, string Output) RunSchtasks(string arguments)
        {
            try
            {
                var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), arguments)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                };
                using var process = Process.Start(psi);
                if (process == null) return (-1, string.Empty);
                var stdout = process.StandardOutput.ReadToEndAsync();
                var stderr = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(10000))
                {
                    try { process.Kill(); } catch { }
                    return (-1, "timeout");
                }
                return (process.ExitCode, stdout.Result + stderr.Result);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"schtasks failed: {ex.Message}");
                return (-1, ex.Message);
            }
        }

        private static string GetExecutablePath()
        {
            // Beim Start über "dotnet DeskShades.dll" wäre ProcessPath/MainModule dotnet.exe - dann die
            // DeskShades.exe (apphost) neben der DLL verwenden.
            var processPath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(processPath) &&
                Path.GetFileName(processPath).Equals("DeskShades.exe", StringComparison.OrdinalIgnoreCase))
            {
                return processPath;
            }
            return Path.Combine(AppContext.BaseDirectory, "DeskShades.exe");
        }
    }
}
