using System.IO;
using DeskShades.Services;

namespace DeskShades
{
    /// <summary>
    /// Tray-Symbol: rot, solange die Shades sichtbar sind, grau, wenn sie global ausgeblendet sind.
    /// Beide ohne Kachel – mit Kachel ist das Symbol auf dunkler Taskleiste nicht erkennbar.
    /// </summary>
    public partial class App
    {
        private Icon? _trayIconShown;
        private Icon? _trayIconHidden;

        private void LoadTrayIcons()
        {
            var baseDir = AppDomain.CurrentDomain.BaseDirectory;
            _trayIconShown = LoadSmallIcon(Path.Combine(baseDir, "tray.ico"))
                ?? LoadSmallIcon(Path.Combine(baseDir, "app.ico"))
                ?? LoadExeIcon();
            _trayIconHidden = LoadSmallIcon(Path.Combine(baseDir, "tray-hidden.ico")) ?? _trayIconShown;
        }

        /// <summary>Lädt die zur Skalierung passende Größe (16 px bei 100 %, 20 bei 125 % …).</summary>
        private static Icon? LoadSmallIcon(string path)
        {
            try
            {
                return File.Exists(path) ? new Icon(path, SystemInformation.SmallIconSize) : null;
            }
            catch (Exception ex)
            {
                LogError($"Tray-Symbol {Path.GetFileName(path)}", ex);
                return null;
            }
        }

        private static Icon? LoadExeIcon()
        {
            try
            {
                var exePath = Environment.ProcessPath;
                return !string.IsNullOrEmpty(exePath) && File.Exists(exePath) ? Icon.ExtractAssociatedIcon(exePath) : null;
            }
            catch
            {
                return null;
            }
        }

        private static Image? _menuLogo;
        private static Font? _menuBoldFont;

        /// <summary>Halbfette Schrift für den Einstellungs-Eintrag (einmal erzeugt, nicht bei jedem Sprachwechsel neu).</summary>
        private static Font MenuBoldFont(Font baseFont) => _menuBoldFont ??= new Font(baseFont, FontStyle.Bold);

        /// <summary>Logo für den Einstellungs-Eintrag im Tray-Menü (eingebettete Ressource logo.png, einmal geladen).</summary>
        private static Image? LoadMenuLogo()
        {
            if (_menuLogo != null) return _menuLogo;
            try
            {
                var info = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/logo.png"));
                if (info == null) return null;
                using var stream = info.Stream;
                using var full = Image.FromStream(stream);
                _menuLogo = new Bitmap(full, SystemInformation.SmallIconSize);
            }
            catch (Exception ex)
            {
                LogError("Menü-Logo", ex);
            }
            return _menuLogo;
        }

        /// <summary>Passt Symbol und Tooltip an den globalen Ausblende-Zustand an.</summary>
        private void UpdateTrayIconState()
        {
            if (_trayIcon == null || _settings == null) return;
            bool hidden = _settings.IsHiddenGlobally;
            var icon = hidden ? _trayIconHidden : _trayIconShown;
            if (icon != null && !ReferenceEquals(_trayIcon.Icon, icon)) _trayIcon.Icon = icon;
            _trayIcon.Text = hidden
                ? LocalizationService.Instance.Get("Tray_TooltipHidden", "DeskShades – Shades ausgeblendet")
                : "DeskShades";
        }
    }
}
