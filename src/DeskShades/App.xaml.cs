using System.Diagnostics;
using System.IO;
using System.Windows;
using DeskShades.Models;
using DeskShades.Services;
using DeskShades.Views;
using Application = System.Windows.Application;
using MessageBox = System.Windows.MessageBox;

namespace DeskShades
{
    public partial class App : Application
    {
        private StorageService _storageService = null!;
        private AppSettings _settings = null!;
        private DesktopHookService? _hookService;
        private DesktopWatcherService? _watcherService;
        private PeekHotkeyService? _peekService;
        private ControlPipeService? _controlPipe;
        private DisplayManagerService? _displayManagerService;
        private NotifyIcon? _trayIcon;
        private readonly List<ShadeWindow> _openWindows = new();
        private readonly HashSet<string> _pendingManualDrops = new(StringComparer.OrdinalIgnoreCase);
        private bool _isPeekActive;
        private string? _registeredPeekHotkey;
        private System.Windows.Threading.DispatcherTimer? _saveTimer;
        private System.Windows.Threading.DispatcherTimer? _recycleBinTimer;
        private bool? _recycleBinWasEmpty;
        private bool _recycleBinCheckRunning;
        private bool _parkWarningShown;
        private System.Windows.Threading.DispatcherTimer? _parkWatchTimer;
        private int _parkFailures;
        private DateTime _lastErrorDialogUtc = DateTime.MinValue;

        private static readonly string ErrorLogPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeskShades", "error.log");

        private static void LogError(string source, Exception ex)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ErrorLogPath)!);
                var info = new FileInfo(ErrorLogPath);
                if (info.Exists && info.Length > 1024 * 1024)
                {
                    File.Move(ErrorLogPath, Path.ChangeExtension(ErrorLogPath, ".old.log"), overwrite: true);
                }
                File.AppendAllText(ErrorLogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {source}: {ex}{Environment.NewLine}{Environment.NewLine}");
            }
            catch { }
        }

        public StorageService StorageService => _storageService;
        public AppSettings Settings => _settings;

        /// <summary>Strg+Z / Strg+Y über alle Shades (nur für diese Sitzung).</summary>
        public UndoService UndoHistory { get; } = new();
        public IReadOnlyList<ShadeWindow> OpenWindows => _openWindows;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            DispatcherUnhandledException += (s, args) =>
            {
                LogError("UI", args.Exception);
                // Ein wiederkehrender Fehler (z.B. im Layout) darf keine MessageBox-Flut auslösen
                if (DateTime.UtcNow - _lastErrorDialogUtc > TimeSpan.FromSeconds(30))
                {
                    _lastErrorDialogUtc = DateTime.UtcNow;
                    MessageBox.Show(LocalizationService.Instance.Format("Err_Unexpected", args.Exception.Message), LocalizationService.Instance.Get("Err_Title"), MessageBoxButton.OK, MessageBoxImage.Error);
                }
                args.Handled = true;
            };

            AppDomain.CurrentDomain.UnhandledException += (s, args) =>
            {
                if (args.ExceptionObject is Exception ex) LogError("Fatal", ex);
                // Prozess endet gleich: wenigstens die geparkten Desktop-Icons zurückholen
                if (_settings != null) RestoreAllDesktopIcons();
            };

            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (s, args) =>
            {
                LogError("Task", args.Exception);
                args.SetObserved();
            };

            try
            {
                _storageService = new StorageService();
                _storageService.SaveFailed += ex => LogError("Save", ex);
                _settings = _storageService.LoadSettings();
                if (CoordinateMigration.NeedsMigration(_settings))
                {
                    // Positionen von vor Per-Monitor-DPI umrechnen – vorher sichern, falls etwas verrutscht
                    try { SnapshotService.CreateSnapshot("Vor Per-Monitor-DPI", _settings); } catch (Exception ex) { LogError("Snapshot", ex); }
                    CoordinateMigration.Migrate(_settings);
                    _storageService.SaveSettings(_settings);
                }
                FileRoutingService.NormalizeMainInbox(_settings.Shades);

                // Sprachdienst initialisieren
                LocalizationService.Instance.SetLanguage(_settings.Language);

                // Design der Bedienfenster – vor dem ersten Fenster
                var themeError = ThemeService.Apply(this, _settings.UiTheme);
                if (themeError != null) LogError("Theme", themeError);

                // Automatisches tägliches Layout-Backup
                SnapshotService.CreateDailyBackupIfNeeded(_settings);

                SetupTrayIcon();
                InitWindows();

                // Verwaiste geparkte Icons (z.B. nach Absturz oder Fehlern älterer Versionen) zurückholen
                ReleaseOrphanedDesktopIcons(Array.Empty<ShadeItemModel>());
                if (Program.LaunchedByAutostart)
                {
                    // Bei der Anmeldung baut Explorer den Desktop evtl. noch auf: länger warten und
                    // nachträglich geladene Icons später noch einmal parken
                    ParkAssignedDesktopIcons(attemptsLeft: 60);
                    ScheduleLateIconParking(5, 15, 30, 60);
                }
                else
                {
                    ParkAssignedDesktopIcons();
                }

                if (_storageService.LoadWarningKey != null)
                {
                    MessageDialog.Show(null, LocalizationService.Instance.Format(_storageService.LoadWarningKey, _storageService.CorruptFilePath),
                        "DeskShades", MessageBoxButton.OK, MessageBoxImage.Warning);
                }

                // Multi-Monitor & Resolution Manager
                _displayManagerService = new DisplayManagerService(() => _openWindows);
                // Neue Positionen nach Monitorwechsel sofort speichern, nicht erst beim nächsten Verschieben
                _displayManagerService.DisplayProfileChanged += SaveCurrentState;
                _displayManagerService.Start();

                StartRecycleBinMonitor();

                // Läuft die lokale Kopie, den Autostart dorthin umstellen (schtasks braucht etwas - im Hintergrund)
                if (AutoStartService.IsRunningFromLocalProgramDirectory())
                {
                    System.Threading.Tasks.Task.Run(() =>
                    {
                        try { AutoStartService.RepointToCurrentExecutable(); }
                        catch (Exception ex) { LogError("AutoStart", ex); }
                    });
                }
                StartParkWatchdog();

                // Andere Monitor-Anordnung = anderes Versteck für die Desktop-Icons: neu parken
                Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

                // Desktop-Hook: Doppelklick (Quick-Hide, falls eingeschaltet) und Loslassen der Maus auf dem Desktop
                // (Explorer ordnet dann evtl. neu an und holt versteckte Icons zurück) - läuft daher immer
                UpdateHookServiceStatus();

                // Peek Hotkey Service
                UpdatePeekServiceStatus();

                // Desktop Watcher für Auto-Routing & Live-Sync bei Dateilöschung/Umbenennung
                _watcherService = new DesktopWatcherService(() => _settings, OnNewFileDetected, OnFileDeleted, OnFileRenamed);
                _watcherService.Start();

                // Fernsteuerung: Named Pipe für Kommandozeile (DeskShades.exe --hide usw.) und Touch-Portal-Plugin
                StartRemoteControl();
            }
            catch (Exception ex)
            {
                LogError("Startup", ex);
                MessageBox.Show(LocalizationService.Instance.Format("Err_Startup", ex.Message), LocalizationService.Instance.Get("Err_Title"), MessageBoxButton.OK, MessageBoxImage.Error);
            }

            if (Program.LaunchedByAutostart)
            {
                // Vorrang aus Program.Main nur für den Start: sobald die Shades gezeichnet sind, wieder normal
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () =>
                {
                    try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.Normal; }
                    catch { }
                });
            }
        }

        /// <summary>
        /// Parkt nach den angegebenen Sekunden erneut: Icons, die Explorer erst nach dem ersten Parken in die
        /// Desktop-Liste geladen hat, wären sonst doppelt (im Shade und auf dem Desktop) zu sehen.
        /// Bereits geparkte Icons werden dabei übersprungen.
        /// </summary>
        private void ScheduleLateIconParking(params int[] delaysSeconds)
        {
            foreach (var delay in delaysSeconds)
            {
                var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(delay) };
                timer.Tick += (s, e) =>
                {
                    timer.Stop();
                    ParkAssignedDesktopIcons(attemptsLeft: 1);
                };
                timer.Start();
            }
        }

        /// <summary>
        /// Papierkorb-Icons in Shades zeigen wie auf dem Desktop „leer“ bzw. „voll“. SHQueryRecycleBin liest die
        /// Papierkörbe ALLER Laufwerke (inkl. Netzlaufwerke) – daher nur alle 15 s im Hintergrund und nur solange ein
        /// Shade einen Papierkorb enthält. Nach eigenen Lösch-/Wiederherstellen-Aktionen wird sofort nachgeprüft.
        /// </summary>
        private void StartRecycleBinMonitor()
        {
            _recycleBinTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
            _recycleBinTimer.Tick += (s, e) => CheckRecycleBin();
            _recycleBinTimer.Start();

            VirtualShellItems.RecycleBinMayHaveChanged += () => Dispatcher.BeginInvoke(() =>
            {
                // Sofort und noch einmal etwas später (Explorer löscht beim Ziehen auf den Papierkorb asynchron)
                CheckRecycleBin();
                var later = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                later.Tick += (s, e) =>
                {
                    later.Stop();
                    CheckRecycleBin();
                };
                later.Start();
            });
        }

        private async void CheckRecycleBin()
        {
            if (_recycleBinCheckRunning) return;
            var binItems = _openWindows
                .SelectMany(w => w.ItemViewModels.Where(vm => VirtualShellItems.IsRecycleBin(vm.Model.TargetPath)).Select(vm => (w, vm)))
                .ToList();
            if (binItems.Count == 0)
            {
                _recycleBinWasEmpty = null;
                return;
            }

            _recycleBinCheckRunning = true;
            try
            {
                bool isEmpty = await System.Threading.Tasks.Task.Run(VirtualShellItems.IsRecycleBinEmpty);
                if (_recycleBinWasEmpty != null && _recycleBinWasEmpty != isEmpty)
                {
                    foreach (var (window, vm) in binItems) vm.RefreshIcon(window.Shade.HideShortcutArrows);
                }
                _recycleBinWasEmpty = isEmpty;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Recycle bin check failed: {ex.Message}");
            }
            finally
            {
                _recycleBinCheckRunning = false;
            }
        }

        private void OnDisplaySettingsChanged(object? sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(() =>
            {
                // Explorer ordnet die Desktop-Ansicht erst nach der Umstellung neu an
                var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                timer.Tick += (s, args) =>
                {
                    timer.Stop();
                    ParkAssignedDesktopIcons(attemptsLeft: 5);
                };
                timer.Start();
            });
        }

        private void SetupTrayIcon()
        {
            LoadTrayIcons();

            _trayIcon = new NotifyIcon
            {
                Icon = _trayIconShown ?? System.Drawing.SystemIcons.Application,
                Visible = true,
                Text = "DeskShades"
            };

            UpdateTrayIconState();
            UpdateTrayMenu();
            _trayIcon.DoubleClick += (s, e) => OpenGlobalSettings();

            LocalizationService.Instance.LanguageChanged += UpdateTrayMenu;
            LocalizationService.Instance.LanguageChanged += UpdateTrayIconState;
        }

        private void UpdateTrayMenu()
        {
            if (_trayIcon == null) return;
            var loc = LocalizationService.Instance;

            var contextMenu = new ContextMenuStrip
            {
                BackColor = System.Drawing.Color.FromArgb(22, 24, 29),
                ForeColor = System.Drawing.Color.FromArgb(229, 233, 240),
                Renderer = new TrayMenuRenderer()
            };

            var settingsItem = contextMenu.Items.Add(loc.Get("Tray_GlobalSettings", "DeskShades-Einstellungen …"), LoadMenuLogo(), (s, e) => OpenGlobalSettings());
            settingsItem.Font = MenuBoldFont(contextMenu.Font);
            contextMenu.Items.Add(new ToolStripSeparator());
            contextMenu.Items.Add(loc.Get("Tray_NewShade", "Neuen Shade erstellen"), null, (s, e) => CreateNewShade());
            contextMenu.Items.Add(loc.Get("Tray_ToggleVisibility", "Alle Shades anzeigen/verstecken"), null, (s, e) => ToggleVisibility());
            contextMenu.Items.Add(new ToolStripSeparator());
            contextMenu.Items.Add(loc.Get("Tray_Restart", "Neu starten"), null, (s, e) => RestartApp());
            contextMenu.Items.Add(loc.Get("Tray_Exit", "Beenden"), null, (s, e) => ExitApp());

            var previousMenu = _trayIcon.ContextMenuStrip;
            _trayIcon.ContextMenuStrip = contextMenu;
            previousMenu?.Dispose();
        }

        /// <summary>Dunkles Tray-Menü; markierter Eintrag wie im Shade-Kontextmenü nur dezent hinterlegt (abgerundet, ohne Rahmen).</summary>
        private class TrayMenuRenderer : ToolStripProfessionalRenderer
        {
            private static readonly System.Drawing.Color HoverColor = System.Drawing.Color.FromArgb(41, 47, 59);

            public TrayMenuRenderer() : base(new TrayColorTable()) { }

            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                if (!e.Item.Selected || !e.Item.Enabled)
                {
                    base.OnRenderMenuItemBackground(e);
                    return;
                }

                var rect = new System.Drawing.Rectangle(4, 1, e.Item.Width - 8, e.Item.Height - 2);
                const int radius = 4;
                using var path = new System.Drawing.Drawing2D.GraphicsPath();
                path.AddArc(rect.Left, rect.Top, radius * 2, radius * 2, 180, 90);
                path.AddArc(rect.Right - radius * 2, rect.Top, radius * 2, radius * 2, 270, 90);
                path.AddArc(rect.Right - radius * 2, rect.Bottom - radius * 2, radius * 2, radius * 2, 0, 90);
                path.AddArc(rect.Left, rect.Bottom - radius * 2, radius * 2, radius * 2, 90, 90);
                path.CloseFigure();

                using var brush = new System.Drawing.SolidBrush(HoverColor);
                var previous = e.Graphics.SmoothingMode;
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                e.Graphics.FillPath(brush, path);
                e.Graphics.SmoothingMode = previous;
            }
        }

        private class TrayColorTable : ProfessionalColorTable
        {
            public override System.Drawing.Color MenuItemSelected => System.Drawing.Color.FromArgb(41, 47, 59);
            public override System.Drawing.Color MenuItemBorder => System.Drawing.Color.FromArgb(41, 47, 59);
            public override System.Drawing.Color MenuBorder => System.Drawing.Color.FromArgb(46, 52, 64);
            public override System.Drawing.Color ToolStripDropDownBackground => System.Drawing.Color.FromArgb(22, 24, 29);
            public override System.Drawing.Color ImageMarginGradientBegin => System.Drawing.Color.FromArgb(22, 24, 29);
            public override System.Drawing.Color ImageMarginGradientMiddle => System.Drawing.Color.FromArgb(22, 24, 29);
            public override System.Drawing.Color ImageMarginGradientEnd => System.Drawing.Color.FromArgb(22, 24, 29);
            public override System.Drawing.Color SeparatorDark => System.Drawing.Color.FromArgb(46, 52, 64);
            public override System.Drawing.Color SeparatorLight => System.Drawing.Color.Transparent;
        }

        private GlobalSettingsWindow? _globalSettingsWindow;

        public void OpenGlobalSettings()
        {
            // Nur eine Instanz: zwei offene Fenster würden sich gegenseitig die Werte überschreiben
            if (_globalSettingsWindow != null)
            {
                if (_globalSettingsWindow.WindowState == WindowState.Minimized) _globalSettingsWindow.WindowState = WindowState.Normal;
                _globalSettingsWindow.Activate();
                return;
            }

            _globalSettingsWindow = new GlobalSettingsWindow(_settings, this);
            try
            {
                _globalSettingsWindow.ShowDialog();
            }
            finally
            {
                _globalSettingsWindow = null;
            }
        }

        public void ApplySettingsToAllWindows()
        {
            UpdateHookServiceStatus();
            UpdatePeekServiceStatus();
            ApplyVisualsToAllWindows();
        }

        /// <summary>
        /// Nur Optik neu anwenden (für Live-Regler in den Einstellungen) - ohne Hook/Hotkey/Tray neu aufzubauen.
        /// </summary>
        public void ApplyVisualsToAllWindows()
        {
            foreach (var win in _openWindows)
            {
                win.ApplyVisualChanges();
            }
            SaveCurrentState();
        }

        public void UpdateHookServiceStatus()
        {
            // Der Hook wird auch fürs Neu-Parken gebraucht; ob der Doppelklick wirkt, prüft OnDesktopDoubleClicked
            if (_hookService != null) return;
            _hookService = new DesktopHookService();
            _hookService.DesktopDoubleClicked += OnDesktopDoubleClicked;
            _hookService.DesktopMouseUp += OnDesktopMouseUp;
            // Klick auf den Desktop hebt die Auswahl in den Shades auf (wie bei Desktop-Icons, Strg behält sie);
            // ein dort begonnener Auswahlrahmen markiert auch Shade-Icons
            _hookService.DesktopMouseDown += (x, y) => Dispatcher.BeginInvoke(() =>
            {
                if ((System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) == 0) ShadeWindow.ClearSelectionInAllShades();
                ShadeWindow.BeginDesktopSelection(x, y);
            });
            _hookService.DesktopDragMoved += OnDesktopDragMoved;
            _hookService.Start();
        }

        // Letzte Mausposition beim Rahmenziehen auf dem Desktop; der Hook liefert jede Bewegung, der UI-Thread
        // verarbeitet nur die jeweils neueste
        private long _desktopDragPoint;
        private int _desktopDragPending;

        private void OnDesktopDragMoved(int x, int y)
        {
            Interlocked.Exchange(ref _desktopDragPoint, ((long)x << 32) | (uint)y);
            if (Interlocked.Exchange(ref _desktopDragPending, 1) == 1) return;
            Dispatcher.BeginInvoke(() =>
            {
                Interlocked.Exchange(ref _desktopDragPending, 0);
                long point = Interlocked.Read(ref _desktopDragPoint);
                ShadeWindow.UpdateDesktopSelection((int)(point >> 32), (int)point);
            });
        }

        /// <summary>
        /// Nach dem Ablegen eines Icons auf dem Desktop ordnet Explorer (mit „Am Raster ausrichten“) neu an und holt
        /// dabei versteckte Shade-Icons zurück – sofort und kurz danach noch einmal prüfen statt auf den Wächter zu warten.
        /// </summary>
        private void OnDesktopMouseUp()
        {
            Dispatcher.BeginInvoke(() =>
            {
                ShadeWindow.EndDesktopSelection();
                foreach (var delayMs in new[] { 60, 300, 1000 })
                {
                    var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(delayMs) };
                    timer.Tick += (s, e) =>
                    {
                        timer.Stop();
                        CheckParkedIcons();
                    };
                    timer.Start();
                }
            });
        }

        public void UpdatePeekServiceStatus()
        {
            if (_settings.EnablePeek)
            {
                // Nur neu registrieren, wenn sich der Hotkey tatsächlich geändert hat
                if (_peekService != null && string.Equals(_registeredPeekHotkey, _settings.PeekHotkey, StringComparison.OrdinalIgnoreCase))
                    return;

                // Frühere Standard-/Auswahlwerte sind von Windows belegt und funktionierten nie
                if (PeekHotkeyService.IsReservedBySystem(_settings.PeekHotkey))
                {
                    _settings.PeekHotkey = PeekHotkeyService.DefaultHotkey;
                    SaveCurrentState();
                }

                if (_peekService == null)
                {
                    _peekService = new PeekHotkeyService();
                    _peekService.HotkeyPressed += () => Dispatcher.Invoke(TogglePeek);
                }
                // Nur bei Erfolg merken – sonst würde derselbe Hotkey später nie erneut versucht
                if (_peekService.Register(_settings.PeekHotkey))
                {
                    _registeredPeekHotkey = _settings.PeekHotkey;
                }
                else
                {
                    _registeredPeekHotkey = null;
                    _trayIcon?.ShowBalloonTip(5000, "DeskShades",
                        LocalizationService.Instance.Format("Peek_HotkeyTaken", _settings.PeekHotkey),
                        ToolTipIcon.Warning);
                }
            }
            else
            {
                _peekService?.Dispose();
                _peekService = null;
                _registeredPeekHotkey = null;
            }
        }

        private void InitWindows()
        {
            foreach (var win in _openWindows)
            {
                win.Close();
            }
            _openWindows.Clear();

            if (_settings.AlwaysShowOnStartup)
            {
                _settings.IsHiddenGlobally = false;
            }

            foreach (var shade in _settings.Shades)
            {
                CreateShadeWindow(shade);
            }

            if (_settings.IsHiddenGlobally)
            {
                HideAllShades();
            }
            else
            {
                // Sicherstellen, dass Desktop-Icons sichtbar sind
                DesktopIconManager.SetDesktopIconsVisibility(true);
            }
        }

        public void CreateShadeWindowDirect(ShadeModel shade)
        {
            CreateShadeWindow(shade);
        }

        private void CreateShadeWindow(ShadeModel shade)
        {
            var win = new ShadeWindow(shade);
            win.SettingsChanged += SaveCurrentState;
            win.DeleteRequested += OnDeleteShade;
            win.NewShadeRequested += CreateNewShade;
            
            _openWindows.Add(win);
            
            if (IsShadeVisible(shade))
            {
                win.Show();
            }
        }

        public void CreateNewShade()
        {
            var newShade = new ShadeModel
            {
                Title = LocalizationService.Instance.Get("App_NewShadeDefaultTitle"),
                X = 250,
                Y = 250,
                Width = 320,
                Height = 220,
                BackgroundColorHex = "#88280606",
                BorderColorHex = "#33FF4444",
                // Globale Vorgaben aus den Einstellungen übernehmen
                TitleTextColorHex = _settings.GlobalTitleTextColorHex,
                ItemTextColorHex = _settings.GlobalItemTextColorHex,
                TitleFontFamilyName = _settings.GlobalFontFamilyName,
                ItemFontFamilyName = _settings.GlobalFontFamilyName,
                IconScale = _settings.GlobalIconScale > 0 ? _settings.GlobalIconScale : 1.0
            };

            _settings.Shades.Add(newShade);
            CreateShadeWindow(newShade);
            SaveCurrentState();
        }

        /// <summary>
        /// Per "Aussehen kopieren" gemerktes Aussehen (nur im Speicher, nicht in der Windows-Zwischenablage).
        /// </summary>
        public ShadeAppearance? CopiedAppearance { get; set; }

        /// <summary>
        /// Legt einen leeren Shade mit Aussehen und Größe des Vorbilds leicht versetzt daneben an.
        /// Icons werden nicht mitkopiert - ein Desktop-Icon kann nur in einem Shade liegen.
        /// </summary>
        public void DuplicateShade(ShadeModel source)
        {
            var newShade = new ShadeModel
            {
                Title = source.Title,
                X = source.X + 30,
                Y = source.Y + 30,
                Width = source.Width,
                Height = source.IsRolledUp && source.ExpandedHeight > 40 ? source.ExpandedHeight : source.Height,
                ExpandedHeight = source.ExpandedHeight
            };
            ShadeAppearance.From(source).ApplyTo(newShade);

            _settings.Shades.Add(newShade);
            CreateShadeWindow(newShade);
            SaveCurrentState();
        }

        public void ApplyAppearanceToAll(ShadeAppearance appearance)
        {
            foreach (var win in _openWindows.ToList())
            {
                win.ApplyAppearance(appearance);
            }
        }

        public void OnDeleteShade(ShadeWindow win)
        {
            _settings.Shades.Remove(win.Shade);
            _openWindows.Remove(win);
            win.Close();
            ReleaseOrphanedDesktopIcons(win.Shade.AllItems);
            SaveCurrentState();
        }

        /// <summary>
        /// Holt alle geparkten Desktop-Icons zurück, die keinem Item in irgendeinem Shade/Tab mehr
        /// zugeordnet sind (z.B. nach Löschen eines Shades/Tabs, Snapshot-Restore oder Absturz).
        /// removedItems liefert die Originalpositionen der gerade entfernten Items.
        /// </summary>
        public void ReleaseOrphanedDesktopIcons(IEnumerable<ShadeItemModel> removedItems)
        {
            try
            {
                var assigned = GetAssignedDisplayNames();
                var originals = GetOriginalPositions(removedItems);

                DesktopIconManager.RestoreParkedIcons(
                    name => !assigned.Contains(name),
                    name => originals.TryGetValue(name, out var p) ? p : null);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to release parked desktop icons: {ex.Message}");
            }
        }

        /// <summary>
        /// Beim Beenden werden alle geparkten Icons an ihre Originalposition zurückgeholt, damit der
        /// Desktop auch ohne laufendes DeskShades (oder nach einer Deinstallation) vollständig ist.
        /// </summary>
        private void RestoreAllDesktopIcons()
        {
            try
            {
                var originals = GetOriginalPositions(_settings.Shades.SelectMany(s => s.AllItems));
                DesktopIconManager.RestoreParkedIcons(_ => true, name => originals.TryGetValue(name, out var p) ? p : null);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to restore desktop icons: {ex.Message}");
            }
        }

        /// <summary>
        /// Beim Start die Icons aller Shade-Items wieder parken (Gegenstück zu RestoreAllDesktopIcons).
        /// Direkt nach der Anmeldung ist die Desktop-Ansicht evtl. noch leer, daher mehrere Versuche.
        /// </summary>
        private void ParkAssignedDesktopIcons(int attemptsLeft = 15)
        {
            Dictionary<string, System.Drawing.Point>? parked = null;
            try
            {
                var assigned = GetAssignedDisplayNames();
                if (assigned.Count == 0) return;
                parked = DesktopIconManager.ParkIcons(assigned.Contains);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to park desktop icons: {ex.Message}");
            }

            if (parked == null)
            {
                if (attemptsLeft <= 1) return;
                var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                timer.Tick += (s, e) =>
                {
                    timer.Stop();
                    ParkAssignedDesktopIcons(attemptsLeft - 1);
                };
                timer.Start();
                return;
            }

            if (parked.Count == 0) return;
            foreach (var item in _settings.Shades.SelectMany(s => s.AllItems))
            {
                if (parked.TryGetValue(DesktopIconManager.GetShellDisplayName(item.TargetPath), out var original))
                {
                    item.OriginalDesktopX = original.X;
                    item.OriginalDesktopY = original.Y;
                }
            }
            SaveCurrentState();
        }

        /// <summary>
        /// Hält die Desktop-Icons der Shade-Einträge versteckt. Explorer holt Icons, die auf keinem Monitor liegen, bei
        /// jedem Neuordnen des Desktops zurück (z.B. „Desktopsymbole anzeigen“ aus/ein, Aktualisieren, Anzeige-
        /// änderung) – ohne dass DeskShades davon erfährt. Daher alle paar Sekunden prüfen und neu parken. Die
        /// gespeicherten Originalpositionen bleiben dabei unverändert (die zurückgeholte Stelle ist keine echte).
        /// Lässt sich nichts verstecken (keine Lücke zwischen den Monitoren), einmal pro Sitzung Bescheid geben.
        /// </summary>
        private void StartParkWatchdog()
        {
            _parkWatchTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            _parkWatchTimer.Tick += (s, e) => CheckParkedIcons();
            _parkWatchTimer.Start();
        }

        private bool _parkCheckRunning;

        /// <summary>
        /// Der Abgleich mit dem Explorer (alle Icons auslesen, ggf. neu parken) läuft im Hintergrund: auf dem
        /// UI-Thread blockierte er sonst alle paar Sekunden ~100 ms lang die Oberfläche. Bei ausgeschalteten
        /// Windows-Desktopsymbolen ist ohnehin nichts zu sehen – dann entfällt der Abgleich ganz.
        /// </summary>
        private async void CheckParkedIcons()
        {
            if (_parkCheckRunning) return;
            try
            {
                if (DesktopIconManager.AreIconsHiddenByWindows())
                {
                    _parkFailures = 0;
                    return;
                }

                // Nur schon einmal geparkte Icons: bei frisch hineingezogenen merkt sich der Drop-Code erst noch
                // die Originalposition, das Parken hier käme ihm zuvor. Stand vor dem Erstellen der Liste merken.
                int releaseVersion = DesktopIconManager.ReleaseVersion;
                var assigned = new HashSet<string>(
                    _settings.Shades.SelectMany(sh => sh.AllItems)
                        .Where(i => i.OriginalDesktopX != null)
                        .Select(i => DesktopIconManager.GetShellDisplayName(i.TargetPath)),
                    StringComparer.OrdinalIgnoreCase);
                if (assigned.Count == 0) return;

                _parkCheckRunning = true;
                var (visible, canHide) = await System.Threading.Tasks.Task.Run(
                    () => DesktopIconManager.CheckAndParkVisibleIcons(assigned.Contains, releaseVersion));
                if (visible.Count == 0)
                {
                    _parkFailures = 0;
                    return;
                }

                // Mehrmals hintereinander sichtbar trotz Parken: es gibt kein Versteck
                if (++_parkFailures >= 3 && !_parkWarningShown && !DesktopIconManager.AreIconsHiddenByWindows())
                {
                    _parkWarningShown = true;
                    LogError("Park", new InvalidOperationException(
                        $"{visible.Count} Desktop-Icon(s) konnten nicht versteckt werden (Versteck vorhanden: {canHide}): {string.Join(", ", visible.Take(10))}"));
                    _trayIcon?.ShowBalloonTip(10000, "DeskShades",
                        LocalizationService.Instance.Format("Msg_IconsNotHidden", visible.Count), ToolTipIcon.Warning);
                }
            }
            catch (Exception ex)
            {
                LogError("ParkWatchdog", ex);
            }
            finally
            {
                _parkCheckRunning = false;
            }
        }

        private HashSet<string> GetAssignedDisplayNames() => new(
            _settings.Shades.SelectMany(s => s.AllItems).Select(i => DesktopIconManager.GetShellDisplayName(i.TargetPath)),
            StringComparer.OrdinalIgnoreCase);

        private static Dictionary<string, System.Drawing.Point> GetOriginalPositions(IEnumerable<ShadeItemModel> items)
        {
            var originals = new Dictionary<string, System.Drawing.Point>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in items)
            {
                if (item.OriginalDesktopX is int x && item.OriginalDesktopY is int y)
                {
                    originals.TryAdd(DesktopIconManager.GetShellDisplayName(item.TargetPath), new System.Drawing.Point(x, y));
                }
            }
            return originals;
        }

        private void OnDesktopDoubleClicked(int screenX, int screenY)
        {
            // Läuft im Low-Level-Hook: sofort zurückkehren, Arbeit asynchron auf dem UI-Thread erledigen.
            Dispatcher.BeginInvoke(() =>
            {
                if (!_settings.EnableDesktopDoubleClickToggle) return;
                // Doppelklick auf ein Desktop-Icon öffnet die Datei - dann nicht zusätzlich die Shades ausblenden.
                if (DesktopIconManager.IsIconAtScreenPoint(screenX, screenY)) return;
                ToggleVisibility();
            });
        }

        /// <summary>
        /// Speichert gebündelt (Debounce): Verschieben eines Shades oder Ziehen eines Reglers löst sonst
        /// pro Pixel/Tick einen kompletten Schreibvorgang der Konfiguration aus.
        /// </summary>
        public void SaveCurrentState()
        {
            if (_saveTimer == null)
            {
                _saveTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                _saveTimer.Tick += (s, e) => SaveNow();
            }
            _saveTimer.Stop();
            _saveTimer.Start();
            PublishRemoteState();
        }

        public void SaveNow()
        {
            _saveTimer?.Stop();
            _storageService.SaveSettings(_settings);
            PublishRemoteState();
        }

        /// <summary>
        /// Meldet an, dass diese Datei gerade gezielt per Drag&amp;Drop einem bestimmten Shade
        /// zugewiesen wurde. Verhindert, dass der DesktopWatcher (Auto-Organizer) die neu
        /// entstandene Datei kurz danach in ein anderes Shade "stiehlt".
        /// </summary>
        public void RegisterManualDrop(string fileName)
        {
            lock (_pendingManualDrops)
            {
                _pendingManualDrops.Add(fileName);
            }

            // Kommt kein Created-Event (z.B. Auto-Organize aus), darf der Eintrag nicht ewig stehen bleiben
            // und später eine gleichnamige Datei am Routing hindern.
            _ = System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(10)).ContinueWith(_ => UnregisterManualDrop(fileName));
        }

        public void UnregisterManualDrop(string fileName)
        {
            lock (_pendingManualDrops)
            {
                _pendingManualDrops.Remove(fileName);
            }
        }

        private void OnNewFileDetected(string filePath)
        {
            var fileName = Path.GetFileName(filePath);
            lock (_pendingManualDrops)
            {
                if (_pendingManualDrops.Remove(fileName))
                {
                    return;
                }
            }

            // Intelligentes Datei-Routing über den FileRoutingService
            var (targetShade, targetTab) = FileRoutingService.MatchTarget(filePath, _settings.Shades);
            if (targetShade != null)
            {
                var win = _openWindows.FirstOrDefault(w => w.Shade == targetShade);
                if (win != null)
                {
                    win.AddFileToTab(filePath, targetTab);
                    SaveCurrentState();
                }
            }
        }

        private void OnFileDeleted(string filePath)
        {
            bool anyChanged = false;
            foreach (var win in _openWindows)
            {
                if (win.RemoveItemByPath(filePath))
                {
                    anyChanged = true;
                }
            }

            if (anyChanged)
            {
                SaveCurrentState();
            }
        }

        private void OnFileRenamed(string oldPath, string newPath)
        {
            bool anyChanged = false;
            foreach (var win in _openWindows)
            {
                if (win.RenameItemPath(oldPath, newPath))
                {
                    anyChanged = true;
                }
            }

            if (anyChanged)
            {
                SaveCurrentState();
            }
        }

        /// <summary>
        /// Ersetzt die aktuellen Einstellungen durch einen wiederhergestellten Snapshot und lädt alle Fenster neu.
        /// </summary>
        public void ReplaceSettingsAndReload(AppSettings newSettings)
        {
            var previousItems = _settings.Shades.SelectMany(s => s.AllItems).ToList();
            SettingsSanitizer.Sanitize(newSettings);
            _settings = newSettings;
            ReleaseOrphanedDesktopIcons(previousItems);
            SaveNow();
            InitWindows();
            ParkAssignedDesktopIcons();
        }

        /// <summary>
        /// Startet DeskShades neu (z. B. nach einem Designwechsel). Die neue Instanz wartet,
        /// bis diese beendet ist (Argument --restart, siehe Program).
        /// </summary>
        public void RestartApp()
        {
            try
            {
                var exe = Environment.ProcessPath;
                if (exe == null) return;
                Process.Start(new ProcessStartInfo(exe, Program.RestartArgument) { UseShellExecute = false });
            }
            catch (Exception ex)
            {
                LogError("Restart", ex);
                return;
            }
            ExitApp();
        }

        private void ExitApp()
        {
            // Aufräumen (Wächter stoppen, Icons zurückholen, Dienste freigeben) übernimmt OnExit –
            // vorher gab es das hier doppelt, und die Dienste waren schon weg, bevor OnExit die Icons zurückholte.
            SaveNow();
            Shutdown();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            // Wächter zuerst anhalten: er darf die gleich zurückgeholten Icons nicht wieder parken
            _parkWatchTimer?.Stop();
            DesktopIconManager.SetDesktopIconsVisibility(true);
            if (_settings != null)
            {
                if (_saveTimer?.IsEnabled == true) SaveNow();
                RestoreAllDesktopIcons();
            }
            _displayManagerService?.Dispose();
            _hookService?.Dispose();
            _peekService?.Dispose();
            _controlPipe?.Dispose();
            _watcherService?.Dispose();
            _trayIcon?.Dispose();
            _recycleBinTimer?.Stop();
            _parkWatchTimer?.Stop();
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            base.OnExit(e);
        }
    }
}
