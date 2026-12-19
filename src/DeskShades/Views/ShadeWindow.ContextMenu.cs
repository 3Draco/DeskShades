using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DeskShades.Models;
using DeskShades.Services;
using DeskShades.ViewModels;

namespace DeskShades.Views
{
    public partial class ShadeWindow
    {
        private void SnapDesktopIcons_Click(object sender, RoutedEventArgs e)
        {
            ReorderItemsByVisualPosition();
            ArrangeItems();
        }

        private void SortByNameAsc_Click(object sender, RoutedEventArgs e)
        {
            var sorted = ItemViewModels.OrderBy(vm => vm.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
            ApplySortedList(sorted);
        }

        private void SortByNameDesc_Click(object sender, RoutedEventArgs e)
        {
            var sorted = ItemViewModels.OrderByDescending(vm => vm.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
            ApplySortedList(sorted);
        }

        private void SortByType_Click(object sender, RoutedEventArgs e)
        {
            var sorted = ItemViewModels.OrderBy(vm => vm.Model.IsDirectory ? 0 : 1)
                                       .ThenBy(vm => Path.GetExtension(vm.Model.TargetPath), StringComparer.CurrentCultureIgnoreCase)
                                       .ThenBy(vm => vm.Title, StringComparer.CurrentCultureIgnoreCase)
                                       .ToList();
            ApplySortedList(sorted);
        }

        private void CaptureDesktopIcons_Click(object sender, RoutedEventArgs e)
        {
            var before = Shade.ActiveTab.Items.Count;
            CaptureDesktopIconsInsideBounds();
            var added = Shade.ActiveTab.Items.Count - before;
            MessageDialog.Show(this, LocalizationService.Instance.Format("Msg_CaptureResult", added, Shade.ActiveTab.Items.Count), "DeskShades", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        // Eigene Menü-IDs liegen oberhalb des Shell-Bereichs (1..0x4FFF)
        private const int CMD_ICON_REMOVE = 0x5001;
        private const int CMD_ICON_OPEN_LOCATION = 0x5002;
        private const int CMD_ICON_MOVE_TO_BASE = 0x5100; // 0x5100..0x51FF: Ziel-Shades

        private void IconItem_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (ConsumeRightDragRelease(sender))
            {
                e.Handled = true;
                return;
            }
            var vm = GetItemFromEventSource(sender);
            if (vm == null) return;

            e.Handled = true;
            ShowItemContextMenu(vm, PointToScreen(e.GetPosition(this)));
        }

        /// <param name="screenPos">Position des Menüs in physischen Bildschirmpixeln.</param>
        private void ShowItemContextMenu(ShadeItemViewModel vm, System.Windows.Point screenPos)
        {
            // Rechtsklick auf ein markiertes Icon wirkt auf die ganze Auswahl, sonst nur auf dieses Icon.
            // Das Menü gilt nur für diesen Shade - Auswahl in anderen Shades aufheben, sonst bliebe sie stehen.
            ClearSelectionInAllShades(keep: this);
            if (!vm.IsSelected)
            {
                foreach (var item in ItemViewModels) item.IsSelected = false;
                vm.IsSelected = true;
            }
            var targets = ItemViewModels.Where(i => i.IsSelected).ToList();

            var drawingPoint = new System.Drawing.Point((int)Math.Round(screenPos.X), (int)Math.Round(screenPos.Y));

            var app = (App)System.Windows.Application.Current;
            var otherShades = app.Settings.Shades.Where(s => s.Id != Shade.Id).Take(0x100).ToList();
            var loc = LocalizationService.Instance;

            var extraActions = new List<ShellContextMenuService.CustomAction>
            {
                new(CMD_ICON_REMOVE, loc.Get("IconMenu_Remove")),
                new(CMD_ICON_OPEN_LOCATION, loc.Get("IconMenu_OpenLocation")),
                new(0, loc.Get("IconMenu_MoveTo"), otherShades
                    .Select((s, i) => new ShellContextMenuService.CustomAction(
                        CMD_ICON_MOVE_TO_BASE + i,
                        string.IsNullOrWhiteSpace(s.Title) ? "Shade" : s.Title))
                    .ToList())
            };

            int chosen = ShellContextMenuService.ShowContextMenu(this, targets.Select(t => t.Model.TargetPath).ToList(), drawingPoint, extraActions);

            if (chosen == ShellContextMenuService.RESULT_NONE)
            {
                // Evtl. wurde per Shell gelöscht/verschoben - der Watcher sieht nur den Desktop
                SchedulePruneMissingItems(targets.Select(t => t.Model.TargetPath).ToList());
            }
            else if (chosen == ShellContextMenuService.RESULT_RENAME)
            {
                RenameItemFile(vm);
            }
            else if (chosen == ShellContextMenuService.RESULT_DELETE)
            {
                // Wie Entf: nur Desktop-Dateien in den Papierkorb, Verknüpftes nur aus dem Shade nehmen
                DeleteSelectedItems(permanent: (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
            }
            else if (chosen == ShellContextMenuService.RESULT_CUT)
            {
                CopySelectionToClipboard(cut: true);
            }
            else if (chosen == CMD_ICON_REMOVE)
            {
                var undo = ShadeUndoAction.Begin("Remove", targets.Select(t => t.Model.TargetPath));
                foreach (var t in targets) RemoveItemFromShade(t);
                undo.Commit();
            }
            else if (chosen == CMD_ICON_OPEN_LOCATION)
            {
                ShellContextMenuService.OpenFolderAndSelectItem(vm.Model.TargetPath);
            }
            else if (chosen >= CMD_ICON_MOVE_TO_BASE && chosen - CMD_ICON_MOVE_TO_BASE < otherShades.Count)
            {
                var targetShade = otherShades[chosen - CMD_ICON_MOVE_TO_BASE];
                var undo = ShadeUndoAction.Begin("MoveToShade", targets.Select(t => t.Model.TargetPath));
                foreach (var t in targets) MoveItemToShade(t, targetShade);
                undo.Commit();
            }
        }

        /// <summary>
        /// Entfernt Einträge, deren Datei nach einem Shell-Befehl nicht mehr existiert.
        /// Mehrfach geprüft, weil Löschen/Verschieben der Shell teils verzögert abläuft.
        /// </summary>
        private void SchedulePruneMissingItems(List<string> paths)
        {
            var delays = new Queue<TimeSpan>(new[] { TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(10) });
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.Zero };
            timer.Tick += (_, _) =>
            {
                paths.RemoveAll(PruneIfMissing);
                if (paths.Count == 0 || delays.Count == 0) timer.Stop();
                else timer.Interval = delays.Dequeue();
            };
            timer.Start();
        }

        private static bool PruneIfMissing(string path)
        {
            if (VirtualShellItems.IsVirtual(path) || File.Exists(path) || Directory.Exists(path)) return false;

            // Fehlt schon der Ordner (Netzlaufwerk offline, USB-Stick ab), nichts entfernen
            var parent = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent)) return false;

            var app = (App)System.Windows.Application.Current;
            foreach (var win in app.OpenWindows.ToList()) win.RemoveItemByPath(path);
            return true;
        }

        /// <summary>"Umbenennen" (Shell-Menü, F2): Eingabefeld direkt am Icon, wie auf dem Desktop.</summary>
        private void RenameItemFile(ShadeItemViewModel vm) => BeginInlineRename(vm);

        /// <summary>
        /// Ist die Endung im angezeigten Namen ausgeblendet (Verknüpfungen immer, sonst je nach Explorer-Einstellung
        /// und Dateityp), wird nur der Name ohne Endung bearbeitet und die Endung bleibt erhalten - wie im Explorer.
        /// </summary>
        private static bool IsExtensionHidden(ShadeItemViewModel vm)
        {
            var path = vm.Model.TargetPath;
            if (Directory.Exists(path)) return false;
            var ext = Path.GetExtension(path);
            if (ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase) || ext.Equals(".url", StringComparison.OrdinalIgnoreCase)) return true;
            return ext.Length > 0
                && string.Equals(vm.Title, Path.GetFileNameWithoutExtension(path), StringComparison.CurrentCultureIgnoreCase);
        }

        /// <summary>Benennt die echte Datei/den Ordner um; <paramref name="input"/> ist der eingegebene Name.</summary>
        private void ApplyRename(ShadeItemViewModel vm, string input, bool hideExt)
        {
            var oldPath = vm.Model.TargetPath;
            var dir = Path.GetDirectoryName(oldPath);
            if (string.IsNullOrEmpty(dir)) return;

            bool isDir = Directory.Exists(oldPath);
            var ext = isDir ? string.Empty : Path.GetExtension(oldPath);
            var currentName = hideExt ? Path.GetFileNameWithoutExtension(oldPath) : Path.GetFileName(oldPath);

            var loc = LocalizationService.Instance;
            if (string.IsNullOrWhiteSpace(input)) return;
            if (!FileTransferService.TryNormalizeFileName(input, out var newName))
            {
                MessageDialog.Show(this, loc.Get("Msg_RenameInvalidName"), "DeskShades", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (newName == currentName) return;

            var newPath = Path.Combine(dir, hideExt ? newName + ext : newName);
            var undo = ShadeUndoAction.Begin("Rename", new[] { oldPath });
            try
            {
                if (isDir) Directory.Move(oldPath, newPath);
                else File.Move(oldPath, newPath);
            }
            catch (Exception ex)
            {
                MessageDialog.Show(this, loc.Format("Msg_RenameFailed", ex.Message), "DeskShades", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // Der Desktop-Watcher meldet nur Desktop-Dateien - Ziele außerhalb hier direkt nachziehen
            RenameItemPath(oldPath, newPath);
            undo.Moved(oldPath, newPath);
            undo.Commit();
        }

        /// <summary>
        /// Entf: markierte Icons (in allen Shades - es gibt nur eine Auswahl) in den Papierkorb, Umschalt+Entf
        /// endgültig löschen. Nur Dateien, die direkt auf dem Desktop liegen, werden gelöscht; Laufwerke,
        /// virtuelle Objekte und Ziele außerhalb des Desktops (z.B. „Benutzerdateien“ = ganzes Profil)
        /// werden nur aus dem Shade entfernt - wie Entf auf dem Explorer-Desktop.
        /// </summary>
        private void DeleteSelectedItems(bool permanent)
        {
            var selected = GetSelectionInAllShades();
            if (selected.Count == 0) return;

            static bool IsDesktopFile(string path) =>
                IsOnDesktop(path) && (File.Exists(path) || Directory.Exists(path));

            // Endgültig Gelöschtes lässt sich nicht zurückholen - nur das bloße Entfernen aus dem Shade
            var undo = ShadeUndoAction.Begin("Delete", selected
                .Select(s => s.Item.Model.TargetPath)
                .Where(p => !permanent || !IsDesktopFile(p)));

            foreach (var (window, item) in selected.Where(s => !IsDesktopFile(s.Item.Model.TargetPath)))
            {
                window.RemoveItemFromShade(item);
            }

            var paths = selected.Select(s => s.Item.Model.TargetPath).Where(IsDesktopFile)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (paths.Count > 0)
            {
                var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                var deletedAt = DateTime.UtcNow;
                bool done = permanent ? VirtualShellItems.DeletePermanently(paths, hwnd) : VirtualShellItems.MoveToRecycleBin(paths, hwnd);
                DragDropLogger.Log($"[{Shade.Title}] Entf: {paths.Count} Element(e) {(permanent ? "endgültig gelöscht" : "in den Papierkorb")} – {(done ? "ok" : "abgebrochen/Fehler")}");
                if (!permanent)
                {
                    foreach (var path in paths.Where(p => !File.Exists(p) && !Directory.Exists(p))) undo.Recycled(path, deletedAt);
                }
                SchedulePruneMissingItems(paths);
            }
            undo.Commit();
        }

        private void RemoveItemFromShade(ShadeItemViewModel vm)
        {
            Shade.ActiveTab.Items.Remove(vm.Model);
            RemoveItem(vm);

            ((App)System.Windows.Application.Current).ReleaseOrphanedDesktopIcons(new[] { vm.Model });

            if (Shade.AutoArrangeIcons)
            {
                ArrangeItems();
            }
            else
            {
                SettingsChanged?.Invoke();
            }
        }

        private void MoveItemToShade(ShadeItemViewModel vm, ShadeModel targetShade)
        {
            var model = vm.Model;
            Shade.ActiveTab.Items.Remove(model);
            RemoveItem(vm);

            if (Shade.AutoArrangeIcons) ArrangeItems();
            else SettingsChanged?.Invoke();

            // Zum Ziel-Shade hinzufügen
            targetShade.ActiveTab.Items.Add(model);

            var app = (App)System.Windows.Application.Current;
            var targetWin = app.OpenWindows.FirstOrDefault(w => w.Shade.Id == targetShade.Id);
            if (targetWin != null)
            {
                targetWin.AddItem(new ShadeItemViewModel(model, targetShade.HideShortcutArrows));
                if (targetShade.AutoArrangeIcons) targetWin.ArrangeItems();
                else app.SaveCurrentState();
            }
            else
            {
                app.SaveCurrentState();
            }
        }

        private void RenameShade_Click(object sender, RoutedEventArgs e)
        {
            var currentTitle = Shade.Title;
            var dialog = new InputDialog(LocalizationService.Instance.Get("Shade_RenameTitle"), LocalizationService.Instance.Get("Shade_RenamePrompt"), currentTitle) { Owner = this };
            if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.Answer))
            {
                Shade.Title = dialog.Answer.Trim();
                Title = Shade.Title;
                SettingsChanged?.Invoke();
            }
        }

        /// <summary>
        /// Die Menütexte sind per {loc:Loc ...} gebunden - hier nur die Häkchen auf den aktuellen Stand bringen.
        /// </summary>
        private void ShadeContextMenu_Opened(object sender, RoutedEventArgs e)
        {
            if (sender is not ContextMenu cm) return;
            UpdateDesktopMenuItems(cm);

            bool hasCopy = ((App)System.Windows.Application.Current).CopiedAppearance != null;
            foreach (var mi in AllMenuItems(cm))
            {
                if (mi.Tag is not string tag) continue;

                switch (tag)
                {
                    case "AutoArrange": mi.IsChecked = Shade.AutoArrangeIcons; break;
                    case "SingleClick": mi.IsChecked = Shade.SingleClickLaunch; break;
                    case "ItemLabels": mi.IsChecked = Shade.ShowItemLabels; break;
                    case "CenterHorizontally": mi.IsChecked = Shade.CenterHorizontally; break;
                    case "CenterVertically": mi.IsChecked = Shade.CenterVertically; break;
                    case "AlwaysOnTop": mi.IsChecked = Shade.IsAlwaysOnTop; break;
                    case "AutoOrg": mi.IsChecked = FileRoutingService.GetMainInbox(((App)System.Windows.Application.Current).Settings.Shades) == Shade; break;
                    case "ExcludeQuickHide": mi.IsChecked = Shade.ExcludeFromQuickHide; break;
                    case "PasteAppearance":
                    case "PasteAppearanceAll": mi.IsEnabled = hasCopy; break;
                    default:
                        // Symbolgröße: Tag ist der Faktor ("0.5" … "3.0")
                        if (double.TryParse(tag, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var s))
                            mi.IsChecked = Math.Abs(Shade.IconScale - s) < 0.01;
                        break;
                }
            }
        }

        /// <summary>Alle Menüeinträge inkl. Untermenüs (Separatoren und dynamische Einträge ohne Tag-String werden übergangen).</summary>
        private static IEnumerable<MenuItem> AllMenuItems(ItemsControl parent)
        {
            foreach (var item in parent.Items.OfType<MenuItem>())
            {
                yield return item;
                foreach (var child in AllMenuItems(item)) yield return child;
            }
        }

        private void ToggleAlwaysOnTop_Click(object sender, RoutedEventArgs e)
        {
            Shade.IsAlwaysOnTop = (sender as MenuItem)?.IsChecked ?? !Shade.IsAlwaysOnTop;
            ApplyWindowPlacementLevel();
            SettingsChanged?.Invoke();
        }

        /// <summary>Diesen Shade zur Haupt-Inbox machen (es gibt nur eine) bzw. die Markierung entfernen.</summary>
        private void ToggleAutoOrganizer_Click(object sender, RoutedEventArgs e)
        {
            var app = (App)System.Windows.Application.Current;
            bool makeInbox = (sender as MenuItem)?.IsChecked ?? true;
            FileRoutingService.SetMainInbox(app.Settings.Shades, makeInbox ? Shade : null);
            foreach (var win in app.OpenWindows) win.RebuildTabViewModels();
            SettingsChanged?.Invoke();
        }

        private void ToggleExcludeQuickHide_Click(object sender, RoutedEventArgs e)
        {
            Shade.ExcludeFromQuickHide = (sender as MenuItem)?.IsChecked ?? !Shade.ExcludeFromQuickHide;
            SettingsChanged?.Invoke();
        }

        private void ToggleAutoArrange_Click(object sender, RoutedEventArgs e)
        {
            Shade.AutoArrangeIcons = (sender as MenuItem)?.IsChecked ?? !Shade.AutoArrangeIcons;
            if (Shade.AutoArrangeIcons)
            {
                ArrangeItems();
            }
            else
            {
                SettingsChanged?.Invoke();
            }
        }

        public void SetIconScale(double scale)
        {
            scale = Math.Clamp(Math.Round(scale, 2), 0.5, 3.0);
            if (Math.Abs(Shade.IconScale - scale) < 0.01) return;

            double previousScale = Shade.IconScale > 0 ? Shade.IconScale : 1.0;
            Shade.IconScale = scale;

            OnPropertyChangedRaise(nameof(ActiveIconScale));
            OnPropertyChangedRaise(nameof(ActiveIconSize));
            OnPropertyChangedRaise(nameof(ActiveItemWidth));
            OnPropertyChangedRaise(nameof(ActiveItemHeight));
            OnPropertyChangedRaise(nameof(ActiveCellWidth));
            OnPropertyChangedRaise(nameof(ActiveCellHeight));
            OnPropertyChangedRaise(nameof(ActiveFontSize));
            OnPropertyChangedRaise(nameof(ActiveTextMaxWidth));
            OnPropertyChangedRaise(nameof(ActiveTextMaxHeight));

            if (Shade.AutoArrangeIcons)
            {
                ArrangeItems();
            }
            else
            {
                double factor = scale / previousScale;
                foreach (var vm in ItemViewModels)
                {
                    vm.X = Math.Max(4, Math.Round(vm.X * factor));
                    vm.Y = Math.Max(4, Math.Round(vm.Y * factor));
                }
                OnPropertyChangedRaise(nameof(ContentHeight));
                SettingsChanged?.Invoke();
            }
        }

        private void IconAreaGrid_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (Keyboard.IsKeyDown(Key.LeftCtrl) || Keyboard.IsKeyDown(Key.RightCtrl))
            {
                e.Handled = true;
                double step = e.Delta > 0 ? 0.1 : -0.1;
                SetIconScale(Shade.IconScale + step);
            }
        }

        private void SetIconScale_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem mi && mi.Tag is string tagStr && double.TryParse(tagStr, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var scale))
            {
                SetIconScale(scale);
            }
        }

        private void ToggleSingleClickLaunch_Click(object sender, RoutedEventArgs e)
        {
            Shade.SingleClickLaunch = (sender as MenuItem)?.IsChecked ?? !Shade.SingleClickLaunch;
            OnPropertyChangedRaise(nameof(ActiveItemCursor));
            SettingsChanged?.Invoke();
        }

        private void ToggleCenterHorizontally_Click(object sender, RoutedEventArgs e)
        {
            Shade.CenterHorizontally = (sender as MenuItem)?.IsChecked ?? !Shade.CenterHorizontally;
            // Zentrieren setzt automatisches Anordnen voraus
            if (Shade.CenterHorizontally) Shade.AutoArrangeIcons = true;
            ArrangeItems();
        }

        private void ToggleCenterVertically_Click(object sender, RoutedEventArgs e)
        {
            Shade.CenterVertically = (sender as MenuItem)?.IsChecked ?? !Shade.CenterVertically;
            if (Shade.CenterVertically) Shade.AutoArrangeIcons = true;
            ArrangeItems();
        }

        private void ToggleItemLabels_Click(object sender, RoutedEventArgs e)
        {
            Shade.ShowItemLabels = (sender as MenuItem)?.IsChecked ?? !Shade.ShowItemLabels;
            ApplyVisualChanges();
            if (Shade.AutoArrangeIcons) ArrangeItems();
        }

        private void OpenSettings_Click(object sender, RoutedEventArgs e)
        {
            var app = (App)System.Windows.Application.Current;
            var dialog = new ShadeSettingsDialog(Shade, app?.Settings);
            void Refresh()
            {
                ApplyVisualChanges();
                ArrangeItems();
                // Haupt-Inbox kann von einem anderen Shade hierher gewechselt sein (Tab-Markierungen)
                if (app != null) foreach (var win in app.OpenWindows) win.RebuildTabViewModels();
            }
            dialog.Applied += Refresh;
            dialog.ShowDialog();
            // Auch nach "Abbrechen": Stand nach dem letzten "Anwenden" bzw. vom Öffnen neu zeichnen
            Refresh();
        }

        private void OpenGlobalSettings_Click(object sender, RoutedEventArgs e)
        {
            ((App)System.Windows.Application.Current)?.OpenGlobalSettings();
        }

        private void NewShade_Click(object sender, RoutedEventArgs e)
        {
            NewShadeRequested?.Invoke();
        }

        private void DuplicateShade_Click(object sender, RoutedEventArgs e)
        {
            ((App)System.Windows.Application.Current).DuplicateShade(Shade);
        }

        private void CopyAppearance_Click(object sender, RoutedEventArgs e)
        {
            ((App)System.Windows.Application.Current).CopiedAppearance = ShadeAppearance.From(Shade);
        }

        private void PasteAppearance_Click(object sender, RoutedEventArgs e)
        {
            var copied = ((App)System.Windows.Application.Current).CopiedAppearance;
            if (copied != null) ApplyAppearance(copied);
        }

        private void PasteAppearanceAll_Click(object sender, RoutedEventArgs e)
        {
            var app = (App)System.Windows.Application.Current;
            if (app.CopiedAppearance == null) return;

            var loc = LocalizationService.Instance;
            var res = MessageDialog.Show(this, loc.Get("Msg_PasteAppearanceAllConfirm"), loc.Get("Menu_Appearance"), MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (res == MessageBoxResult.Yes)
            {
                app.ApplyAppearanceToAll(app.CopiedAppearance);
            }
        }

        /// <summary>
        /// Übernimmt ein kopiertes Aussehen. Die Icon-Größe läuft über SetIconScale,
        /// damit frei platzierte Icons mitskaliert werden.
        /// </summary>
        public void ApplyAppearance(ShadeAppearance appearance)
        {
            double oldScale = Shade.IconScale;
            bool oldArrows = Shade.HideShortcutArrows;

            appearance.ApplyTo(Shade);
            Shade.IconScale = oldScale;

            if (Shade.HideShortcutArrows != oldArrows)
            {
                foreach (var vm in ItemViewModels) vm.RefreshIcon(Shade.HideShortcutArrows);
            }

            ApplyVisualChanges();
            SetIconScale(appearance.IconScale);
            if (Shade.AutoArrangeIcons) ArrangeItems();
        }

        private void DeleteShade_Click(object sender, RoutedEventArgs e)
        {
            var res = MessageDialog.Show(this, LocalizationService.Instance.Format("Shade_ConfirmDelete", Shade.Title), LocalizationService.Instance.Get("Shade_DeleteTitle"), MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (res == MessageBoxResult.Yes)
            {
                DeleteRequested?.Invoke(this);
            }
        }
    }
}
