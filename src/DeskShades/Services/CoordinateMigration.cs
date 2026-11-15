using DeskShades.Models;

namespace DeskShades.Services
{
    /// <summary>
    /// Stellt Konfigurationen von vor Per-Monitor-DPI (bis 2026-11) auf physische Pixel um. Damals war die App
    /// System-DPI-aware: Windows rechnete jeden Monitor mit anderer Skalierung als der Hauptmonitor herunter
    /// (z.B. 1080×3840 bei 175 % → 617×2194, linke obere Ecke bleibt), und X/Y waren System-DIPs.
    /// Größen (Width/Height) bleiben DIPs und brauchen keine Umrechnung.
    /// </summary>
    internal static class CoordinateMigration
    {
        public const int CurrentVersion = 1;

        /// <summary>Monitor in physischen Pixeln mit seinem Skalierungsfaktor (Pixel pro DIP).</summary>
        internal readonly record struct Monitor(System.Drawing.Rectangle Bounds, double Scale);

        public static bool NeedsMigration(AppSettings settings) => settings.CoordinateVersion < CurrentVersion;

        /// <summary>Mit den aktuell angeschlossenen Monitoren umrechnen (beim Start, vor dem ersten Fenster).</summary>
        public static void Migrate(AppSettings settings)
        {
            if (!NeedsMigration(settings)) return;
            var monitors = System.Windows.Forms.Screen.AllScreens
                .Select(s => new Monitor(s.Bounds, ScreenGeometry.ScaleAt(s.Bounds.Left + s.Bounds.Width / 2, s.Bounds.Top + s.Bounds.Height / 2)))
                .ToList();
            Migrate(settings, monitors, ScreenGeometry.SystemScale);
        }

        internal static void Migrate(AppSettings settings, IReadOnlyList<Monitor> monitors, double systemScale)
        {
            if (!NeedsMigration(settings)) return;

            // Profilschlüssel der alten (heruntergerechneten) Anordnung → neuer physischer Schlüssel
            string legacyKey = ProfileKey(monitors.Select(m => LegacyBounds(m, systemScale)));
            string currentKey = ProfileKey(monitors.Select(m => m.Bounds));

            foreach (var shade in settings.Shades)
            {
                (shade.X, shade.Y) = ToPhysical(shade.X, shade.Y, monitors, systemScale);

                var migrated = new Dictionary<string, DisplayPositionModel>(StringComparer.OrdinalIgnoreCase);
                foreach (var (key, pos) in shade.DisplayProfiles)
                {
                    // Nur die aktuelle Anordnung lässt sich genau umrechnen; andere bekommen den Systemfaktor
                    if (string.Equals(key, legacyKey, StringComparison.OrdinalIgnoreCase))
                    {
                        (pos.X, pos.Y) = ToPhysical(pos.X, pos.Y, monitors, systemScale);
                        migrated[currentKey] = pos;
                    }
                    else
                    {
                        pos.X *= systemScale;
                        pos.Y *= systemScale;
                        migrated.TryAdd(key, pos);
                    }
                }
                shade.DisplayProfiles = migrated;
            }
            settings.CoordinateVersion = CurrentVersion;
        }

        /// <summary>So sah der Monitor für eine System-DPI-App aus: Größe auf System-DPI umgerechnet, Ecke gleich.</summary>
        internal static System.Drawing.Rectangle LegacyBounds(Monitor m, double systemScale) => new(
            m.Bounds.X, m.Bounds.Y,
            (int)Math.Round(m.Bounds.Width * systemScale / m.Scale),
            (int)Math.Round(m.Bounds.Height * systemScale / m.Scale));

        internal static (double X, double Y) ToPhysical(double x, double y, IReadOnlyList<Monitor> monitors, double systemScale)
        {
            double px = x * systemScale, py = y * systemScale;
            foreach (var m in monitors)
            {
                var legacy = LegacyBounds(m, systemScale);
                if (px >= legacy.Left && px < legacy.Right && py >= legacy.Top && py < legacy.Bottom)
                {
                    double factor = m.Scale / systemScale;
                    return (Math.Round(m.Bounds.X + (px - m.Bounds.X) * factor), Math.Round(m.Bounds.Y + (py - m.Bounds.Y) * factor));
                }
            }
            return (px, py);
        }

        private static string ProfileKey(IEnumerable<System.Drawing.Rectangle> bounds) =>
            DisplayManagerService.ProfileKey(bounds);
    }
}
