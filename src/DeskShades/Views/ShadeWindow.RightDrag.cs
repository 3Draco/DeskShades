using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DeskShades.Services;
using DeskShades.ViewModels;
using WpfDragDropEffects = System.Windows.DragDropEffects;
using WpfPoint = System.Windows.Point;

namespace DeskShades.Views
{
    /// <summary>
    /// Ziehen mit der rechten Maustaste wie auf dem Desktop: läuft immer als echtes Drag&amp;Drop. Explorer zeigt
    /// beim Ablegen sein eigenes Menü; landet es in einem Shade, fragt DeskShades „Hierher verschieben /
    /// kopieren / Verknüpfungen hier erstellen / Abbrechen“ - auch für Drags mit rechter Taste aus dem Explorer.
    /// </summary>
    public partial class ShadeWindow
    {
        private ShadeItemViewModel? _rightDragCandidate;
        private WpfPoint _rightDragStart;
        private bool _rightDragHappened;
        // Wurde der laufende Drag mit der rechten Taste begonnen (gemerkt beim Betreten des Shades)?
        private bool _rightButtonDrop;

        private enum DropChoice { Move, Copy, Link }

        private void IconItem_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            var vm = GetItemFromEventSource(sender);
            if (vm == null || IsRenaming) return;
            Keyboard.Focus(this);
            _rightDragHappened = false;
            _rightDragCandidate = vm;
            _rightDragStart = e.GetPosition(this);
            (sender as UIElement)?.CaptureMouse();
        }

        /// <summary>Aus IconItem_MouseMove: rechte Taste gedrückt und bewegt → echtes Drag&amp;Drop starten.</summary>
        private bool TryStartRightButtonDrag(object sender, System.Windows.Input.MouseEventArgs e)
        {
            if (_rightDragCandidate == null) return false;
            if (e.RightButton != MouseButtonState.Pressed)
            {
                _rightDragCandidate = null;
                return false;
            }
            var pos = e.GetPosition(this);
            if (Math.Abs(pos.X - _rightDragStart.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(pos.Y - _rightDragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return true;

            var vm = _rightDragCandidate;
            _rightDragCandidate = null;
            // Wie im Explorer: Ziehen eines nicht markierten Icons markiert nur dieses
            if (!vm.IsSelected)
            {
                ClearSelectionInAllShades();
                vm.IsSelected = true;
            }
            var paths = GetSelectedHere().Select(i => i.Model.TargetPath)
                .Where(p => !VirtualShellItems.IsVirtual(p) && !IsDriveRoot(p) && (File.Exists(p) || Directory.Exists(p)))
                .ToArray();
            if (paths.Length == 0 || sender is not UIElement source) return true;

            _rightDragHappened = true;
            // Wie beim Ziehen mit links: Verschieben nur für Dateien direkt auf dem Desktop
            var data = CreateOutgoingDragData(paths);
            _externalDragActive = true;
            try
            {
                DragDropLogger.Log($"[{Shade.Title}] Ziehen mit rechter Taste: {paths.Length} Element(e)");
                var result = DragDrop.DoDragDrop(source, data, AllowedEffectsForOutgoingDrag(paths));
                // Hat Explorer verschoben, verschwinden die Einträge, sobald die Dateien weg sind
                if (result != WpfDragDropEffects.None) SchedulePruneMissingItems(paths.ToList());
            }
            catch (Exception ex)
            {
                DragDropLogger.Log($"[{Shade.Title}] FEHLER beim Ziehen mit rechter Taste: {ex.Message}");
            }
            finally
            {
                _externalDragActive = false;
                source.ReleaseMouseCapture();
            }
            return true;
        }

        /// <summary>Nach einem Ziehen mit rechter Taste kein Kontextmenü beim Loslassen.</summary>
        private bool ConsumeRightDragRelease(object sender)
        {
            _rightDragCandidate = null;
            (sender as UIElement)?.ReleaseMouseCapture();
            if (!_rightDragHappened) return false;
            _rightDragHappened = false;
            return true;
        }

        /// <summary>
        /// Ablegen nach Ziehen mit rechter Taste in diesem Shade: Menü zeigen und die Wahl ausführen.
        /// Alle Daten aus dem Drop werden vorher gelesen, das Menü erscheint erst nach dem Drop.
        /// </summary>
        private async Task HandleRightButtonDropAsync(IReadOnlyList<string> paths, ISet<string> transferAllowed, WpfPoint dropPoint)
        {
            var choice = await ShowDropMenuAsync(transferAllowed.Count > 0);
            if (choice == null) return;

            var transferable = paths.Where(transferAllowed.Contains).ToList();
            switch (choice)
            {
                case DropChoice.Move:
                    // Liegen die Dateien schon in diesem Shade, nur an die Ablagestelle rücken
                    if (paths.All(p => Shade.ActiveTab.Items.Any(i => string.Equals(i.TargetPath, p, StringComparison.OrdinalIgnoreCase))))
                    {
                        MoveItemsTo(paths, dropPoint);
                        return;
                    }
                    await ImportPathsAsync(paths, transferAllowed, move: true, dropPoint);
                    break;
                case DropChoice.Copy:
                    await ImportPathsAsync(transferable, transferAllowed, move: false, dropPoint, duplicateDesktopFiles: true);
                    break;
                case DropChoice.Link:
                    CreateShortcutsInShade(paths.Where(p => !VirtualShellItems.IsVirtual(p)).ToList(), dropPoint);
                    break;
            }
        }

        /// <summary>Verschiebt Icons dieses Shades an eine Stelle; das erste liegt unter dem Mauszeiger.</summary>
        private void MoveItemsTo(IReadOnlyList<string> paths, WpfPoint dropPoint)
        {
            var items = ItemViewModels.Where(i => paths.Contains(i.Model.TargetPath, StringComparer.OrdinalIgnoreCase)).ToList();
            if (items.Count == 0) return;
            var first = items[0];
            double dx = dropPoint.X - ActiveCellWidth / 2 - first.X, dy = dropPoint.Y - ActiveCellHeight / 2 - first.Y;
            foreach (var item in items)
            {
                item.X = Math.Max(0, item.X + dx);
                item.Y = Math.Max(0, item.Y + dy);
            }
            ReorderItemsByVisualPosition();
            if (Shade.AutoArrangeIcons) ArrangeItems();
            else SettingsChanged?.Invoke();
        }

        /// <summary>Menü an der Maus: Verschieben (fett, Standard), Kopieren, Verknüpfung, Abbrechen. null = abgebrochen.</summary>
        private Task<DropChoice?> ShowDropMenuAsync(bool canTransfer)
        {
            var tcs = new TaskCompletionSource<DropChoice?>();
            var loc = LocalizationService.Instance;
            var menu = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint, PlacementTarget = this };

            void Add(string key, DropChoice? choice, bool bold = false, bool enabled = true)
            {
                var mi = new MenuItem { Header = loc.Get(key), FontWeight = bold ? FontWeights.Bold : FontWeights.Normal, IsEnabled = enabled };
                mi.Click += (_, _) => tcs.TrySetResult(choice);
                menu.Items.Add(mi);
            }
            Add("DropMenu_Move", DropChoice.Move, bold: true);
            Add("DropMenu_Copy", DropChoice.Copy, enabled: canTransfer);
            Add("DropMenu_Link", DropChoice.Link);
            menu.Items.Add(new Separator());
            Add("DropMenu_Cancel", null);

            // Schließen ohne Auswahl (Esc, Klick daneben) = Abbrechen; Click kommt vor Closed
            menu.Closed += (_, _) => Dispatcher.BeginInvoke(() => tcs.TrySetResult(null));
            menu.IsOpen = true;
            return tcs.Task;
        }
    }
}
