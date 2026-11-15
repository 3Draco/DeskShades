using Microsoft.Win32;
using DeskShades.Models;
using DeskShades.Views;

namespace DeskShades.Services
{
    public class DisplayManagerService : IDisposable
    {
        private readonly Func<IReadOnlyList<ShadeWindow>> _openWindowsProvider;
        private string _currentDisplayProfileKey;

        public event Action? DisplayProfileChanged;

        public DisplayManagerService(Func<IReadOnlyList<ShadeWindow>> openWindowsProvider)
        {
            _openWindowsProvider = openWindowsProvider;
            _currentDisplayProfileKey = GetCurrentDisplayProfileKey();
        }

        // Letzter stabiler Stand je Shade. Windows verschiebt Fenster beim Ab-/Andocken teils schon,
        // bevor DisplaySettingsChanged eintrifft - daher wird periodisch gesichert, solange die
        // Monitor-Anordnung unverändert ist, und beim Wechsel dieser Stand ins alte Profil geschrieben.
        private readonly Dictionary<ShadeModel, DisplayPositionModel> _stableSnapshot = new();
        private System.Windows.Threading.DispatcherTimer? _snapshotTimer;

        public void Start()
        {
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            TakeStableSnapshot();
            _snapshotTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _snapshotTimer.Tick += (s, e) => TakeStableSnapshot();
            _snapshotTimer.Start();
        }

        public void Stop()
        {
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            _snapshotTimer?.Stop();
            _snapshotTimer = null;
        }

        private void TakeStableSnapshot()
        {
            if (!string.Equals(GetCurrentDisplayProfileKey(), _currentDisplayProfileKey, StringComparison.OrdinalIgnoreCase))
                return; // Anordnung hat sich gerade geändert - Positionen sind nicht mehr "stabil"

            _stableSnapshot.Clear();
            foreach (var win in _openWindowsProvider())
            {
                var shade = win.Shade;
                _stableSnapshot[shade] = new DisplayPositionModel
                {
                    X = shade.X,
                    Y = shade.Y,
                    Width = shade.Width,
                    Height = shade.Height,
                    IsRolledUp = shade.IsRolledUp,
                    ExpandedHeight = shade.ExpandedHeight
                };
            }
        }

        public void Dispose()
        {
            Stop();
        }

        public static string GetCurrentDisplayProfileKey() => ProfileKey(Screen.AllScreens.Select(s => s.Bounds));

        /// <summary>Schlüssel einer Monitor-Anordnung aus den Monitor-Rechtecken (physische Pixel).</summary>
        internal static string ProfileKey(IEnumerable<System.Drawing.Rectangle> bounds) =>
            string.Join("|", bounds.OrderBy(b => b.X).ThenBy(b => b.Y).Select(b => $"{b.Width}x{b.Height}@{b.X},{b.Y}"));

        /// <summary>
        /// Schreibt den letzten stabilen Stand ins Profil der bisherigen Monitor-Anordnung.
        /// </summary>
        private void SaveStableSnapshotToProfile(string profileKey)
        {
            foreach (var (shade, position) in _stableSnapshot)
            {
                shade.DisplayProfiles[profileKey] = position;
            }
        }

        /// <summary>
        /// Liegt das Fenster auf keinem Monitor mehr sichtbar, wird es auf den Hauptmonitor geholt
        /// (alles in physischen Pixeln, Mindestgrößen im Maßstab des Fensters).
        /// </summary>
        private static void EnsureOnSomeScreen(ShadeWindow win)
        {
            var bounds = ScreenGeometry.GetPhysicalBounds(win);
            if (bounds.IsEmpty) return;
            double scale = ScreenGeometry.ScaleOf(win);
            foreach (var screen in Screen.AllScreens)
            {
                var visible = System.Drawing.Rectangle.Intersect(bounds, screen.WorkingArea);
                // Mindestens ein greifbares Stück (Titelleiste) muss sichtbar sein
                if (!visible.IsEmpty && visible.Width >= 50 * scale && visible.Height >= 30 * scale) return;
            }

            var primary = (Screen.PrimaryScreen ?? Screen.AllScreens[0]).WorkingArea;
            int margin = (int)(20 * scale);
            int x = Math.Max(primary.Left + margin, Math.Min(bounds.Left, primary.Right - bounds.Width - margin));
            int y = Math.Max(primary.Top + margin, Math.Min(bounds.Top, primary.Bottom - bounds.Height - margin));
            ScreenGeometry.MovePhysical(win, x, y);
        }

        public void ApplyPositionsForCurrentDisplayProfile()
        {
            var newKey = GetCurrentDisplayProfileKey();
            var openWindows = _openWindowsProvider();

            foreach (var win in openWindows)
            {
                var shade = win.Shade;
                if (shade.DisplayProfiles.TryGetValue(newKey, out var savedPos))
                {
                    ScreenGeometry.MovePhysical(win, (int)savedPos.X, (int)savedPos.Y);
                    win.Width = savedPos.Width;
                    win.Height = savedPos.IsRolledUp ? 35 : savedPos.Height;
                    shade.IsRolledUp = savedPos.IsRolledUp;
                    shade.ExpandedHeight = savedPos.ExpandedHeight;
                }
                else
                {
                    // Kein gespeichertes Profil für diese Anordnung: vom Modell ausgehen und nur dann
                    // einpassen, wenn der Shade auf keinem Monitor mehr sichtbar wäre.
                    if (_stableSnapshot.TryGetValue(shade, out var before))
                    {
                        ScreenGeometry.MovePhysical(win, (int)before.X, (int)before.Y);
                    }
                }

                EnsureOnSomeScreen(win);

                var placed = ScreenGeometry.GetPhysicalBounds(win);
                shade.X = placed.Left;
                shade.Y = placed.Top;
                shade.Width = win.Width;
                shade.Height = win.Height;
            }

            _currentDisplayProfileKey = newKey;
            DisplayProfileChanged?.Invoke();
        }

        private void OnDisplaySettingsChanged(object? sender, EventArgs e)
        {
            var newKey = GetCurrentDisplayProfileKey();
            if (string.Equals(newKey, _currentDisplayProfileKey, StringComparison.OrdinalIgnoreCase))
                return;

            // Layout der bisherigen Anordnung sichern, damit es beim Zurückwechseln
            // (z.B. Laptop wieder angedockt) wiederhergestellt werden kann.
            SaveStableSnapshotToProfile(_currentDisplayProfileKey);
            ApplyPositionsForCurrentDisplayProfile();
            TakeStableSnapshot();
        }
    }
}
