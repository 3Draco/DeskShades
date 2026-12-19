using System.Windows;
using DeskShades.Services;
using WpfPoint = System.Windows.Point;

namespace DeskShades.Views
{
    /// <summary>
    /// Auswahlrahmen, der auf dem freien Desktop beginnt: Explorer zeichnet ihn nur für seine eigenen Icons und
    /// unter den Shades. Der Maus-Hook meldet Drücken/Bewegen/Loslassen, DeskShades zeichnet den Rahmen über alles
    /// und markiert die Shade-Icons darin – wie beim Rahmen, der in einem Shade beginnt.
    /// </summary>
    public partial class ShadeWindow
    {
        private static WpfPoint? _desktopSelectionStart;
        private static SelectionOverlayWindow? _desktopSelectionOverlay;

        /// <summary>Linke Taste auf dem Desktop gedrückt (physische Bildschirmpixel).</summary>
        internal static void BeginDesktopSelection(int screenX, int screenY)
        {
            EndDesktopSelection();
            // Auf einem Desktop-Icon gedrückt: Explorer verschiebt das Icon, das ist kein Auswahlrahmen
            if (!DesktopIconManager.AreIconsHiddenByWindows() && DesktopIconManager.IsIconAtScreenPoint(screenX, screenY)) return;
            _desktopSelectionStart = new WpfPoint(screenX, screenY);
        }

        internal static void UpdateDesktopSelection(int screenX, int screenY)
        {
            if (_desktopSelectionStart is not WpfPoint start) return;
            if (System.Windows.Application.Current is not App app) return;

            if (_desktopSelectionOverlay == null)
            {
                // Erst ab der Ziehschwelle, sonst flackert bei jedem Klick ein Overlay auf
                var dragSize = System.Windows.Forms.SystemInformation.DragSize;
                if (Math.Abs(screenX - start.X) < dragSize.Width && Math.Abs(screenY - start.Y) < dragSize.Height) return;
                _desktopSelectionOverlay = new SelectionOverlayWindow();
                _desktopSelectionOverlay.Show();
            }

            var rect = new Rect(start, new WpfPoint(screenX, screenY));
            _desktopSelectionOverlay.UpdateSelectionRect(rect);
            foreach (var win in app.OpenWindows) win.UpdateSelectionFromScreenRect(rect);
        }

        internal static void EndDesktopSelection()
        {
            bool wasSelecting = _desktopSelectionOverlay != null;
            _desktopSelectionStart = null;
            _desktopSelectionOverlay?.Close();
            _desktopSelectionOverlay = null;

            // Tastatur an einen Shade mit Auswahl, sonst gingen Strg+C, Entf … an den Explorer-Desktop.
            // Die Tastenbefehle wirken auf die Auswahl in allen Shades.
            if (!wasSelecting || System.Windows.Application.Current is not App app) return;
            var owner = app.OpenWindows.FirstOrDefault(w => w.IsVisible && w.ItemViewModels.Any(i => i.IsSelected));
            if (owner == null) return;
            WindowPlacementService.ForceForeground(owner);
            if (!owner.Shade.IsAlwaysOnTop) WindowPlacementService.SendToBottom(owner);
            System.Windows.Input.Keyboard.Focus(owner);
        }
    }
}
