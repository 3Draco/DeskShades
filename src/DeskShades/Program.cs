namespace DeskShades
{
    public static class Program
    {
        // Pro Benutzersitzung nur eine Instanz: zwei Prozesse würden doppelte Shades anzeigen,
        // Dateien doppelt routen und sich gegenseitig die shades.json überschreiben.
        private const string SingleInstanceMutexName = @"Local\DeskShades.SingleInstance";

        /// <summary>Kennzeichnet einen Neustart: dann auf das Ende der alten Instanz warten statt abzubrechen.</summary>
        public const string RestartArgument = "--restart";

        /// <summary>Kennzeichnet den Start durch den Windows-Autostart (Run-Schlüssel oder Schnellstart-Aufgabe).</summary>
        public const string AutostartArgument = "--autostart";

        public static bool LaunchedByAutostart { get; private set; }

        /// <summary>Befehl aus der Kommandozeile (z.B. --hide → „hide“), den die App nach dem Start ausführt.</summary>
        public static string? StartupCommand { get; private set; }

        [STAThread]
        public static void Main(string[] args)
        {
            LaunchedByAutostart = Array.IndexOf(args, AutostartArgument) >= 0;
            StartupCommand = Services.ControlPipeService.FindCommand(args);

            using var mutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
            if (!createdNew && Array.IndexOf(args, RestartArgument) >= 0)
            {
                try
                {
                    createdNew = mutex.WaitOne(TimeSpan.FromSeconds(15));
                }
                catch (AbandonedMutexException)
                {
                    // Alte Instanz hat sich beendet, ohne den Mutex freizugeben – er gehört jetzt uns
                    createdNew = true;
                }
            }
            // Schnellstart-Aufgabe und Run-Schlüssel starten beide: der zweite Autostart geht still
            if (!createdNew && LaunchedByAutostart) return;
            // --exit ohne laufende Instanz: nichts zu beenden, also auch nicht starten
            if (createdNew && StartupCommand == Remote.ControlProtocol.Exit) return;
            // Fernsteuerung: Befehl an die laufende Instanz geben und still beenden
            if (!createdNew && StartupCommand != null)
            {
                Services.ControlPipeService.TrySend(StartupCommand);
                return;
            }
            if (!createdNew)
            {
                var loc = Services.LocalizationService.Instance;
                loc.SetLanguage(ReadConfiguredLanguage());
                System.Windows.MessageBox.Show(loc.Get("App_AlreadyRunning"), "DeskShades",
                    System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
                return;
            }

            if (LaunchedByAutostart)
            {
                // Bei der Anmeldung konkurrieren viele Programme um die CPU: bis die Shades stehen, Vorrang
                // geben (App setzt danach auf Normal zurück)
                try { System.Diagnostics.Process.GetCurrentProcess().PriorityClass = System.Diagnostics.ProcessPriorityClass.AboveNormal; }
                catch { }
            }

            try
            {
                var app = new App();
                app.InitializeComponent();
                app.Run();
            }
            catch (Exception ex)
            {
                try
                {
                    var logDir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeskShades");
                    System.IO.Directory.CreateDirectory(logDir);
                    System.IO.File.AppendAllText(
                        System.IO.Path.Combine(logDir, "startup_crash.log"),
                        $"{DateTime.Now}: {ex}\n\n"
                    );
                }
                catch { }
            }
        }

        /// <summary>
        /// Liest nur die eingestellte Sprache aus shades.json (für Meldungen, bevor die App geladen ist).
        /// </summary>
        private static string ReadConfiguredLanguage()
        {
            try
            {
                var path = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeskShades", "shades.json");
                using var doc = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(path));
                if (doc.RootElement.TryGetProperty("Language", out var lang) && lang.GetString() is string value)
                {
                    return value;
                }
            }
            catch { }
            return "de-DE";
        }
    }
}
