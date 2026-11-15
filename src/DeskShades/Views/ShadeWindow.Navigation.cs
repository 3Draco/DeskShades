using System.Windows;
using System.Windows.Input;
using DeskShades.Services;
using DeskShades.ViewModels;
using WpfPoint = System.Windows.Point;

namespace DeskShades.Views
{
    /// <summary>
    /// Auswahl und Tastatur-Navigation über alle Shades hinweg - auf dem Explorer-Desktop sind alle Icons
    /// eine Fläche. Fokus und Bereichsanker sind deshalb gemeinsam; Pfeiltasten rechnen in Bildschirmkoordinaten
    /// und springen auch in den Nachbar-Shade; Pos1/Ende, Bereichsauswahl und Buchstaben-Sprung nutzen die
    /// Lesereihenfolge aller sichtbaren Icons.
    /// </summary>
    public partial class ShadeWindow
    {
        // Fokus-Icon (Ausgangspunkt für Pfeiltasten, Leertaste, F2, Kontextmenü-Taste) - für alle Shades gemeinsam
        private static ShadeItemViewModel? _keyboardAnchor;
        // Anker für Bereichsauswahl (Umschalt+Klick / Umschalt+Pfeil)
        private static ShadeItemViewModel? _selectionAnchor;

        /// <summary>Ein sichtbares Icon mit seiner Lage auf dem Bildschirm (physische Pixel, linke obere Ecke).</summary>
        private sealed record PlacedItem(ShadeWindow Window, ShadeItemViewModel Item, double X, double Y, double RowHeight);

        private static IEnumerable<ShadeWindow> AllShadeWindows() => ((App)System.Windows.Application.Current).OpenWindows;

        /// <summary>Der Shade, in dem das Icon gerade angezeigt wird (null = nicht mehr vorhanden).</summary>
        private static ShadeWindow? OwnerOf(ShadeItemViewModel vm) => AllShadeWindows().FirstOrDefault(w => w.ItemViewModels.Contains(vm));

        /// <summary>Fokus-Icon, wenn markiert, sonst das erste markierte Icon irgendeines Shades.</summary>
        private static ShadeItemViewModel? GetFocusOrSelected()
            => _keyboardAnchor != null && _keyboardAnchor.IsSelected && OwnerOf(_keyboardAnchor) != null
                ? _keyboardAnchor
                : GetSelectionInAllShades().Select(s => s.Item).FirstOrDefault();

        /// <summary>Alle Icons sichtbarer Shades mit Bildschirmposition.</summary>
        private static List<PlacedItem> GetAllPlacedItems()
        {
            var result = new List<PlacedItem>();
            foreach (var win in AllShadeWindows())
            {
                if (!win.IsVisible || !win.IconsItemsControl.IsVisible) continue;
                double rowHeight;
                try { rowHeight = win.IconsItemsControl.PointToScreen(new WpfPoint(0, win.ActiveCellHeight)).Y - win.IconsItemsControl.PointToScreen(new WpfPoint(0, 0)).Y; }
                catch { continue; } // Fenster noch nicht dargestellt
                foreach (var vm in win.ItemViewModels)
                {
                    var p = win.IconsItemsControl.PointToScreen(new WpfPoint(vm.X, vm.Y));
                    result.Add(new PlacedItem(win, vm, p.X, p.Y, Math.Max(1, rowHeight)));
                }
            }
            return result;
        }

        /// <summary>Lesereihenfolge aller sichtbaren Icons: zeilenweise von oben links über den ganzen Bildschirm.</summary>
        private static List<PlacedItem> GetReadingOrder()
        {
            var items = GetAllPlacedItems();
            if (items.Count == 0) return items;
            // Zeilenhöhe des größten Rasters, damit leicht versetzte Shades in dieselbe Zeile fallen
            double row = items.Max(i => i.RowHeight);
            return items.OrderBy(i => Math.Round(i.Y / row)).ThenBy(i => i.X).ToList();
        }

        /// <summary>
        /// Setzt das Fokus-Icon. <paramref name="showCue"/>: gestrichelter Rahmen, solange es nicht markiert ist
        /// (Strg+Pfeil bewegt nur den Fokus). Liegt es im sichtbaren Bereich seines Shades nicht, wird gescrollt.
        /// </summary>
        private static void SetFocusItem(ShadeItemViewModel? vm, bool showCue)
        {
            if (_keyboardAnchor != null)
            {
                _keyboardAnchor.IsFocusItem = false;
                _keyboardAnchor.ShowFocusCue = false;
            }
            _keyboardAnchor = vm;
            if (vm == null) return;
            vm.IsFocusItem = true;
            vm.ShowFocusCue = showCue;
            if (OwnerOf(vm)?.IconsItemsControl.ItemContainerGenerator.ContainerFromItem(vm) is FrameworkElement container)
            {
                container.BringIntoView();
            }
        }

        /// <summary>Markiert alle Icons zwischen zwei Icons (Lesereihenfolge über alle Shades), beide eingeschlossen.</summary>
        private static void SelectRange(ShadeItemViewModel from, ShadeItemViewModel to)
        {
            var ordered = GetReadingOrder().Select(p => p.Item).ToList();
            int a = ordered.IndexOf(from), b = ordered.IndexOf(to);
            if (a < 0 || b < 0) { to.IsSelected = true; return; }
            for (int i = Math.Min(a, b); i <= Math.Max(a, b); i++) ordered[i].IsSelected = true;
        }

        /// <summary>
        /// Pfeiltasten wie im Explorer: ohne Taste Fokus und Auswahl auf das nächste Icon, Umschalt markiert den
        /// Bereich ab dem Anker, Strg bewegt nur den Fokus. Bewertet wird der Abstand in Pfeilrichtung auf dem
        /// Bildschirm, seitliche Abweichung zählt doppelt - so geht es auch in den Nachbar-Shade.
        /// </summary>
        private void MoveFocus(int dx, int dy, bool shift, bool ctrl)
        {
            var placed = GetAllPlacedItems();
            if (placed.Count == 0) return;
            var fromVm = _keyboardAnchor != null && OwnerOf(_keyboardAnchor) != null
                ? _keyboardAnchor
                : GetSelectionInAllShades().Select(s => s.Item).LastOrDefault();
            var from = fromVm != null ? placed.FirstOrDefault(p => p.Item == fromVm) : null;

            ShadeItemViewModel? next;
            if (from == null)
            {
                // Noch kein Fokus: im eigenen Shade anfangen, sonst oben links
                next = GetReadingOrder().Select(p => p.Item).FirstOrDefault(i => ItemViewModels.Contains(i))
                    ?? GetReadingOrder().First().Item;
            }
            else
            {
                next = placed
                    .Where(p => p.Item != from.Item)
                    .Select(p => (p.Item, Along: (p.X - from.X) * dx + (p.Y - from.Y) * dy,
                                  Across: Math.Abs((p.X - from.X) * dy) + Math.Abs((p.Y - from.Y) * dx)))
                    .Where(c => c.Along > 1)
                    .OrderBy(c => c.Along + 2 * c.Across)
                    .Select(c => c.Item)
                    .FirstOrDefault();
                if (next == null) return;
            }
            JumpFocus(next, shift, ctrl);
        }

        /// <summary>Fokus auf ein Icon setzen und die Auswahl wie bei Pfeiltasten anpassen.</summary>
        private static void JumpFocus(ShadeItemViewModel? next, bool shift, bool ctrl)
        {
            if (next == null) return;
            if (shift)
            {
                var anchor = _selectionAnchor != null && OwnerOf(_selectionAnchor) != null ? _selectionAnchor : next;
                if (!ctrl) ClearSelectionInAllShades();
                SelectRange(anchor, next);
                _selectionAnchor = anchor;
                SetFocusItem(next, showCue: false);
            }
            else if (ctrl)
            {
                SetFocusItem(next, showCue: true);
            }
            else
            {
                ClearSelectionInAllShades();
                next.IsSelected = true;
                _selectionAnchor = next;
                SetFocusItem(next, showCue: false);
            }
        }

        /// <summary>
        /// Holt die Tastatur in einen anderen Shade (z.B. für F2 dort), ohne ihn über andere Fenster zu heben:
        /// aktivieren und gleich wieder nach unten legen - wie bei einem Klick auf den Shade.
        /// </summary>
        private static void ActivateShade(ShadeWindow win)
        {
            win.Activate();
            if (!win.Shade.IsAlwaysOnTop) WindowPlacementService.SendToBottom(win);
            Keyboard.Focus(win);
        }

        /// <summary>Kontextmenü-Taste / Umschalt+F10: Explorer-Menü der Auswahl, mittig auf dem Fokus-Icon.</summary>
        private void ShowContextMenuForSelection()
        {
            var vm = GetFocusOrSelected();
            if (vm == null || OwnerOf(vm) is not { } owner) return;
            var screen = owner.IconsItemsControl.PointToScreen(new WpfPoint(vm.X + owner.ActiveItemWidth / 2, vm.Y + owner.ActiveItemHeight / 2));
            owner.ShowItemContextMenu(vm, screen);
        }

        // Buchstaben-Sprung: getippte Zeichen innerhalb einer Sekunde ergeben ein Suchwort (wie im Explorer)
        private static string _typeAhead = string.Empty;
        private static DateTime _typeAheadAt;

        private void ShadeWindow_TextInput(object sender, TextCompositionEventArgs e)
        {
            if (_draggingItem != null || IsRenaming || string.IsNullOrEmpty(e.Text) || char.IsControl(e.Text[0])) return;
            if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) != 0) return;

            var ordered = GetReadingOrder().Select(p => p.Item).ToList();
            if (ordered.Count == 0) return;

            var now = DateTime.UtcNow;
            _typeAhead = (now - _typeAheadAt).TotalMilliseconds > 1000 ? e.Text : _typeAhead + e.Text;
            _typeAheadAt = now;

            // Derselbe Buchstabe mehrfach getippt: zum nächsten Treffer weiterschalten
            bool cycle = _typeAhead.Length > 1 && _typeAhead.All(c => char.ToUpperInvariant(c) == char.ToUpperInvariant(_typeAhead[0]));
            var prefix = cycle ? _typeAhead.Substring(0, 1) : _typeAhead;

            var current = GetFocusOrSelected();
            int start = current != null ? ordered.IndexOf(current) : -1;
            // Neues Suchwort oder Weiterschalten beginnt nach dem aktuellen Item; ein längeres Suchwort darf es behalten
            int offset = _typeAhead.Length == 1 || cycle ? 1 : 0;

            for (int k = 0; k < ordered.Count; k++)
            {
                var candidate = ordered[((start + offset + k) % ordered.Count + ordered.Count) % ordered.Count];
                if (!candidate.Title.StartsWith(prefix, StringComparison.CurrentCultureIgnoreCase)) continue;
                ClearSelectionInAllShades();
                candidate.IsSelected = true;
                _selectionAnchor = candidate;
                SetFocusItem(candidate, showCue: false);
                break;
            }
            e.Handled = true;
        }
    }
}
