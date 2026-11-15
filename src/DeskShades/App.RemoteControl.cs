using System.Text.Json;
using DeskShades.Remote;
using DeskShades.Models;
using DeskShades.Services;
using DeskShades.Views;

namespace DeskShades
{
    /// <summary>
    /// Sichtbarkeit der Shades (Quick-Hide, Peek, einzeln ein-/ausblenden, festpinnen) und Fernsteuerung über
    /// die Kommandozeile bzw. das Touch-Portal-Plugin (<see cref="ControlPipeService"/>).
    /// </summary>
    public partial class App
    {
        /// <summary>Einzeln in den Vordergrund geholte Shades (nur für diese Sitzung).</summary>
        private readonly HashSet<string> _peekedShadeIds = new();

        private void StartRemoteControl()
        {
            RegisterExePathForPlugin();

            _controlPipe = new ControlPipeService();
            _controlPipe.CommandReceived += command => Dispatcher.BeginInvoke(() => ExecuteCommand(command));
            _controlPipe.ErrorOccurred += ex => LogError("ControlPipe", ex);
            PublishRemoteState();
            _controlPipe.Start();
            if (Program.StartupCommand != null) ExecuteCommand(new ControlCommand(Program.StartupCommand, null));
        }

        /// <summary>
        /// Pfad für das Touch-Portal-Plugin (startet DeskShades, falls es nicht läuft). Nur die lokale Installation
        /// trägt sich ein – Testläufe aus dem Build-Ordner auf dem Netzlaufwerk würden ihn sonst überschreiben, und das
        /// erhöht laufende Plugin sieht gemappte Laufwerke nicht. Ein ungültiger Eintrag wird immer ersetzt.
        /// </summary>
        private void RegisterExePathForPlugin()
        {
            try
            {
                var exe = Environment.ProcessPath;
                if (string.IsNullOrEmpty(exe)) return;
                using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\DeskShades");
                bool currentValid = key.GetValue("ExePath") is string stored && System.IO.File.Exists(stored);
                if (AutoStartService.IsRunningFromLocalProgramDirectory() || !currentValid)
                    key.SetValue("ExePath", exe);
            }
            catch (Exception ex) { LogError("RemoteControl", ex); }
        }

        /// <summary>Ob der Shade auf dem Bildschirm sein soll (Peek, einzeln gesetzt oder globales Ein-/Ausblenden).</summary>
        private bool IsShadeVisible(ShadeModel shade) => IsShadePeeked(shade) || IsShadeShown(shade);

        /// <summary>Sichtbar auf dem Desktop, ohne Peek.</summary>
        private bool IsShadeShown(ShadeModel shade) =>
            shade.HiddenOverride.HasValue
                ? !shade.HiddenOverride.Value
                : !_settings.IsHiddenGlobally || shade.ExcludeFromQuickHide;

        private bool IsShadePeeked(ShadeModel shade) => _isPeekActive || _peekedShadeIds.Contains(shade.Id);

        /// <summary>Zeigt/versteckt das Fenster laut Zustand und setzt die Ebene (Peek oder angepinnt = oben).</summary>
        private void ApplyShadeVisibility(ShadeWindow win)
        {
            if (!IsShadeVisible(win.Shade))
            {
                if (win.IsVisible) win.Hide();
                return;
            }
            if (!win.IsVisible) win.Show();
            if (IsShadePeeked(win.Shade))
            {
                WindowPlacementService.SetTopmostLevel(win);
            }
            else
            {
                win.ApplyWindowPlacementLevel();
            }
        }

        public void TogglePeek() => SetPeekActive(!_isPeekActive);

        /// <summary>
        /// Holt alle Shades über alle Fenster (true) bzw. legt sie zurück auf den Desktop (false). Zurücklegen
        /// beendet auch den Peek einzelner Shades.
        /// </summary>
        public void SetPeekActive(bool active)
        {
            if (active == _isPeekActive && (active || _peekedShadeIds.Count == 0)) return;
            _isPeekActive = active;
            if (!active) _peekedShadeIds.Clear();
            foreach (var win in _openWindows) ApplyShadeVisibility(win);
            if (active) _openWindows.FirstOrDefault(w => w.IsVisible)?.Activate();
            PublishRemoteState();
        }

        public void ToggleVisibility() => SetHiddenGlobally(!_settings.IsHiddenGlobally);

        /// <summary>
        /// Blendet alle Shades aus (true) bzw. ein (false) – außer „Immer sichtbar“. Einzeln gesetzte Shades folgen
        /// danach wieder dem globalen Zustand. Ein laufender Peek endet dabei, sonst blieben die Shades über allen
        /// Fenstern stehen.
        /// </summary>
        public void SetHiddenGlobally(bool hidden)
        {
            SetPeekActive(false);
            _settings.IsHiddenGlobally = hidden;
            foreach (var shade in _settings.Shades) shade.HiddenOverride = null;
            if (_settings.IsHiddenGlobally)
            {
                HideAllShades();
            }
            else
            {
                ShowAllShades();
            }
            SaveCurrentState();
        }

        /// <summary>Wendet den globalen Ausblende-Zustand an (inkl. Desktop-Symbole, falls so eingestellt).</summary>
        public void HideAllShades()
        {
            foreach (var win in _openWindows) ApplyShadeVisibility(win);

            if (_settings.HideNativeDesktopIconsWithShades)
            {
                DesktopIconManager.SetDesktopIconsVisibility(false);
            }
            UpdateTrayIconState();
        }

        /// <summary>Wendet den globalen Einblende-Zustand an (inkl. Desktop-Symbole, falls so eingestellt).</summary>
        public void ShowAllShades()
        {
            foreach (var win in _openWindows) ApplyShadeVisibility(win);

            if (_settings.HideNativeDesktopIconsWithShades)
            {
                DesktopIconManager.SetDesktopIconsVisibility(true);
            }
            UpdateTrayIconState();
        }

        /// <summary>Einen Shade einzeln ein- (false) oder ausblenden (true), unabhängig vom globalen Zustand.</summary>
        public void SetShadeHidden(ShadeWindow win, bool hidden)
        {
            win.Shade.HiddenOverride = hidden;
            if (hidden) _peekedShadeIds.Remove(win.Shade.Id);
            ApplyShadeVisibility(win);
            SaveCurrentState();
        }

        /// <summary>Einen Shade vorübergehend über alle Fenster holen bzw. zurücklegen.</summary>
        public void SetShadePeek(ShadeWindow win, bool peek)
        {
            if (peek)
            {
                _peekedShadeIds.Add(win.Shade.Id);
            }
            else
            {
                _peekedShadeIds.Remove(win.Shade.Id);
                // Beim globalen Peek zählt jeder Shade als „vorne“: diesen einen zurücklegen heißt, den globalen
                // Peek in Einzel-Peeks der übrigen umzuwandeln
                if (_isPeekActive)
                {
                    _isPeekActive = false;
                    foreach (var other in _openWindows.Where(w => w != win)) _peekedShadeIds.Add(other.Shade.Id);
                }
            }
            ApplyShadeVisibility(win);
            if (peek) win.Activate();
            PublishRemoteState();
        }

        /// <summary>Einen Shade dauerhaft über alle Fenster legen („Immer im Vordergrund“) bzw. lösen.</summary>
        public void SetShadePinned(ShadeWindow win, bool pinned)
        {
            win.Shade.IsAlwaysOnTop = pinned;
            ApplyShadeVisibility(win);
            SaveCurrentState();
        }

        private void ExecuteCommand(ControlCommand command)
        {
            if (command.ShadeId == null)
            {
                switch (command.Verb)
                {
                    case ControlProtocol.Show: SetHiddenGlobally(false); break;
                    case ControlProtocol.Hide: SetHiddenGlobally(true); break;
                    case ControlProtocol.Toggle: ToggleVisibility(); break;
                    case ControlProtocol.Peek: SetPeekActive(true); break;
                    case ControlProtocol.Unpeek: SetPeekActive(false); break;
                    case ControlProtocol.TogglePeek: TogglePeek(); break;
                    case ControlProtocol.Exit: ExitApp(); break;
                }
                return;
            }

            var win = _openWindows.FirstOrDefault(w => w.Shade.Id == command.ShadeId);
            if (win == null) return;
            var shade = win.Shade;
            switch (command.Verb)
            {
                case ControlProtocol.Show: SetShadeHidden(win, false); break;
                case ControlProtocol.Hide: SetShadeHidden(win, true); break;
                case ControlProtocol.Toggle: SetShadeHidden(win, IsShadeShown(shade)); break;
                case ControlProtocol.Peek: SetShadePeek(win, true); break;
                case ControlProtocol.Unpeek: SetShadePeek(win, false); break;
                case ControlProtocol.TogglePeek: SetShadePeek(win, !IsShadePeeked(shade)); break;
                case ControlProtocol.Pin: SetShadePinned(win, true); break;
                case ControlProtocol.Unpin: SetShadePinned(win, false); break;
                case ControlProtocol.TogglePin: SetShadePinned(win, !shade.IsAlwaysOnTop); break;
            }
        }

        /// <summary>
        /// Meldet den aktuellen Zustand an angemeldete Clients (Touch Portal). Wird bei jedem Speichern aufgerufen
        /// und erfasst so auch Änderungen über Kontextmenü, Einstellungen, Umbenennen oder Löschen; der Dienst
        /// verschickt nur, wenn sich etwas geändert hat.
        /// </summary>
        private void PublishRemoteState()
        {
            if (_controlPipe == null || _settings == null) return;
            var state = new ControlState
            {
                Hidden = _settings.IsHiddenGlobally,
                Peek = _isPeekActive,
                Shades = _settings.Shades.Select(s => new ShadeState
                {
                    Id = s.Id,
                    Title = s.Title,
                    Visible = IsShadeShown(s),
                    Peek = IsShadePeeked(s),
                    Pinned = s.IsAlwaysOnTop
                }).ToList()
            };
            _controlPipe.Publish(JsonSerializer.Serialize(state));
        }
    }
}
