using System.Collections.Specialized;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Input;
using DeskShades.Services;
using DeskShades.ViewModels;
using WpfClipboard = System.Windows.Clipboard;
using WpfDataObject = System.Windows.DataObject;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;
using WpfPoint = System.Windows.Point;

namespace DeskShades.Views
{
    /// <summary>
    /// Tastenkürzel im Shade wie auf dem Explorer-Desktop: Entf, Strg+C/X/V/A, F2, Enter, Alt+Enter,
    /// Strg+Umschalt+N, Esc, F5 und Pfeiltasten. Kopieren/Ausschneiden legt die Dateien so in die
    /// Zwischenablage, dass Explorer sie einfügen kann (FileDrop + "Preferred DropEffect"); Einfügen nimmt
    /// Dateien aus Explorer oder einem anderen Shade auf.
    /// </summary>
    public partial class ShadeWindow
    {
        private const string PreferredDropEffectFormat = "Preferred DropEffect";
        private const int DropEffectCopy = 1;
        private const int DropEffectMove = 2;

        private void ShadeWindow_KeyDown(object sender, WpfKeyEventArgs e)
        {
            // Während des Umbenennens gehören alle Tasten dem Textfeld
            if (_draggingItem != null || IsRenaming) return;
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            // Mit Alt meldet WPF die eigentliche Taste in SystemKey
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            bool alt = e.Key == Key.System || (Keyboard.Modifiers & ModifierKeys.Alt) != 0;

            switch (key)
            {
                case Key.Delete when !ctrl && !alt:
                    DeleteSelectedItems(permanent: shift);
                    break;
                case Key.C when ctrl:
                    CopySelectionToClipboard(cut: false);
                    break;
                case Key.X when ctrl:
                    CopySelectionToClipboard(cut: true);
                    break;
                case Key.V when ctrl:
                    PasteFromClipboard();
                    break;
                case Key.Z when ctrl && shift:
                case Key.Y when ctrl:
                    RedoLast();
                    break;
                case Key.Z when ctrl:
                    UndoLast();
                    break;
                case Key.A when ctrl:
                    // Wie auf dem Desktop: alle Icons, über alle Shades
                    foreach (var win in AllShadeWindows()) foreach (var item in win.ItemViewModels) item.IsSelected = true;
                    break;
                case Key.N when ctrl && shift:
                    // Strg+Umschalt+N: neuer Ordner (erster Eintrag von „Neu ▸“)
                    CreateNewItem(ShellNewService.GetEntries()[0], GetMousePointInCanvas());
                    break;
                case Key.F2:
                    if (GetFocusOrSelected() is { } toRename && OwnerOf(toRename) is { } renameOwner)
                    {
                        if (renameOwner != this) ActivateShade(renameOwner);
                        renameOwner.RenameItemFile(toRename);
                    }
                    break;
                case Key.Enter when alt:
                    ShowProperties();
                    break;
                case Key.Enter:
                    foreach (var (win, item) in GetSelectionInAllShades()) win.LaunchItem(item);
                    break;
                case Key.Apps:
                case Key.F10 when shift:
                    ShowContextMenuForSelection();
                    break;
                case Key.Escape:
                    ClearSelectionInAllShades();
                    break;
                case Key.F5:
                    SchedulePruneMissingItems(AllShadeWindows().SelectMany(w => w.ItemViewModels).Select(i => i.Model.TargetPath).ToList());
                    break;
                case Key.Left:
                    MoveFocus(-1, 0, shift, ctrl);
                    break;
                case Key.Right:
                    MoveFocus(1, 0, shift, ctrl);
                    break;
                case Key.Up:
                    MoveFocus(0, -1, shift, ctrl);
                    break;
                case Key.Down:
                    MoveFocus(0, 1, shift, ctrl);
                    break;
                case Key.Home:
                    JumpFocus(GetReadingOrder().FirstOrDefault()?.Item, shift, ctrl);
                    break;
                case Key.End:
                    JumpFocus(GetReadingOrder().LastOrDefault()?.Item, shift, ctrl);
                    break;
                case Key.Space when ctrl:
                    // Strg+Leertaste: Fokus-Icon zur Auswahl hinzufügen bzw. herausnehmen
                    if (_keyboardAnchor != null && OwnerOf(_keyboardAnchor) != null)
                    {
                        _keyboardAnchor.IsSelected = !_keyboardAnchor.IsSelected;
                        _selectionAnchor = _keyboardAnchor;
                    }
                    break;
                case Key.Space:
                    if (_keyboardAnchor != null && OwnerOf(_keyboardAnchor) != null && !_keyboardAnchor.IsSelected)
                    {
                        ClearSelectionInAllShades();
                        _keyboardAnchor.IsSelected = true;
                        _selectionAnchor = _keyboardAnchor;
                    }
                    break;
                // Strg+Umschalt+1-4 wie auf dem Desktop: sehr große, große, mittlere, kleine Symbole
                case Key.D1 when ctrl && shift:
                case Key.NumPad1 when ctrl && shift:
                    SetIconScale(3.0);
                    break;
                case Key.D2 when ctrl && shift:
                case Key.NumPad2 when ctrl && shift:
                    SetIconScale(2.0);
                    break;
                case Key.D3 when ctrl && shift:
                case Key.NumPad3 when ctrl && shift:
                    SetIconScale(1.5);
                    break;
                case Key.D4 when ctrl && shift:
                case Key.NumPad4 when ctrl && shift:
                    SetIconScale(1.0);
                    break;
                default:
                    return;
            }
            e.Handled = true;
        }

        private List<ShadeItemViewModel> GetSelectedHere() => ItemViewModels.Where(i => i.IsSelected).ToList();

        /// <summary>Markierte Items aller Shades (es gibt nur eine Auswahl, wie auf dem Desktop).</summary>
        private static List<(ShadeWindow Window, ShadeItemViewModel Item)> GetSelectionInAllShades()
        {
            var app = (App)System.Windows.Application.Current;
            return app.OpenWindows.ToList()
                .SelectMany(w => w.ItemViewModels.Where(i => i.IsSelected).Select(i => (Window: w, Item: i)))
                .ToList();
        }

        private void CopySelectionToClipboard(bool cut)
        {
            var paths = GetSelectionInAllShades().Select(s => s.Item.Model.TargetPath)
                .Where(p => !VirtualShellItems.IsVirtual(p) && (File.Exists(p) || Directory.Exists(p)))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (paths.Count == 0) return;
            // Wie beim Herausziehen: verschieben nur Dateien direkt auf dem Desktop. Verknüpfte Ziele (z.B. ein
            // Ordner auf D:) würde der Explorer beim Einfügen sonst vom Original weg verschieben.
            if (cut && !paths.All(IsOnDesktop)) cut = false;

            var files = new StringCollection();
            files.AddRange(paths.ToArray());
            var data = new WpfDataObject();
            data.SetFileDropList(files);
            data.SetData(PreferredDropEffectFormat, new MemoryStream(BitConverter.GetBytes(cut ? DropEffectMove : DropEffectCopy)));
            data.SetData(InternalDragFormat, "1");
            try
            {
                WpfClipboard.SetDataObject(data, copy: true);
                MarkCutItems(cut ? paths : null);
                DragDropLogger.Log($"[{Shade.Title}] {(cut ? "Ausgeschnitten" : "Kopiert")}: {paths.Count} Element(e)");
            }
            catch (Exception ex)
            {
                // Zwischenablage gerade von einem anderen Programm gesperrt
                DragDropLogger.Log($"[{Shade.Title}] Zwischenablage nicht beschreibbar: {ex.Message}");
            }
        }

        // Ausgeschnittene Pfade (halbtransparent dargestellt) und Stand der Zwischenablage direkt danach
        private static readonly HashSet<string> CutPaths = new(StringComparer.OrdinalIgnoreCase);
        private static uint _cutClipboardSequence;
        private static System.Windows.Threading.DispatcherTimer? _cutWatchTimer;

        // Zählt jede Änderung der Zwischenablage. Clipboard.IsCurrent taugt nicht: SetDataObject(copy: true)
        // legt eine Kopie ab, das eigene Objekt ist danach nie mehr "aktuell".
        [DllImport("user32.dll")]
        private static extern uint GetClipboardSequenceNumber();

        /// <summary>
        /// Markiert ausgeschnittene Icons (null = Markierung aufheben). Wie im Explorer verschwindet die Markierung,
        /// sobald die Zwischenablage etwas anderes enthält (eingefügt oder von einem anderen Programm ersetzt).
        /// </summary>
        private static void MarkCutItems(IEnumerable<string>? paths)
        {
            CutPaths.Clear();
            if (paths != null) foreach (var p in paths) CutPaths.Add(p);
            _cutClipboardSequence = GetClipboardSequenceNumber();
            RefreshCutMarks();

            if (CutPaths.Count == 0)
            {
                _cutWatchTimer?.Stop();
                return;
            }
            if (_cutWatchTimer == null)
            {
                _cutWatchTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                _cutWatchTimer.Tick += (_, _) =>
                {
                    // Eingefügt (Zwischenablage geleert) oder von einem anderen Programm ersetzt
                    if (GetClipboardSequenceNumber() != _cutClipboardSequence) MarkCutItems(null);
                };
            }
            _cutWatchTimer.Start();
        }

        private static void RefreshCutMarks()
        {
            var app = (App)System.Windows.Application.Current;
            foreach (var win in app.OpenWindows)
            {
                foreach (var item in win.ItemViewModels) item.IsCut = CutPaths.Contains(item.Model.TargetPath);
            }
        }

        /// <param name="at">Ablageposition im Icon-Canvas; null = Mausposition bzw. Raster.</param>
        private async void PasteFromClipboard(WpfPoint? at = null)
        {
            string[] paths;
            bool move;
            bool fromShade;
            try
            {
                if (!WpfClipboard.ContainsFileDropList()) return;
                paths = WpfClipboard.GetFileDropList().Cast<string>().ToArray();
                move = WpfClipboard.GetData(PreferredDropEffectFormat) is MemoryStream stream && stream.Length >= 4
                    && (BitConverter.ToInt32(stream.ToArray(), 0) & DropEffectMove) != 0;
                fromShade = WpfClipboard.ContainsData(InternalDragFormat);
            }
            catch (Exception ex)
            {
                DragDropLogger.Log($"[{Shade.Title}] Zwischenablage nicht lesbar: {ex.Message}");
                return;
            }
            if (paths.Length == 0) return;

            // Wie beim Ablegen: Laufwerke werden nie kopiert/verschoben, nur verknüpft. Aus einem Shade
            // ausgeschnittene Ziele außerhalb des Desktops (verlinkte Ordner) nur neu zuordnen, nie auf den Desktop holen.
            var transferAllowed = paths.Where(p => !IsDriveRoot(p) && (!fromShade || IsOnDesktop(p)))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            DragDropLogger.Log($"[{Shade.Title}] Einfügen: {paths.Length} Element(e), {(move ? "verschieben" : "kopieren")}");
            await ImportPathsAsync(paths, transferAllowed, move, at ?? GetMousePointInCanvas(), duplicateDesktopFiles: !move);

            // Nach Ausschneiden+Einfügen ist die Zwischenablage verbraucht (wie im Explorer)
            if (move)
            {
                try { WpfClipboard.Clear(); } catch { }
            }
        }

        /// <summary>Mausposition im Icon-Canvas, wenn sie über dem Shade liegt; sonst null (Raster).</summary>
        private WpfPoint? GetMousePointInCanvas()
        {
            var mouse = Mouse.GetPosition(IconsItemsControl);
            return mouse.X >= 0 && mouse.Y >= 0 && mouse.X <= IconsItemsControl.ActualWidth && mouse.Y <= IconsItemsControl.ActualHeight
                ? mouse : null;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern bool SHObjectProperties(IntPtr hwnd, uint shopObjectType, string pszObjectName, string? pszPropertyPage);

        private const uint SHOP_FILEPATH = 0x2;

        /// <summary>Alt+Enter: Eigenschaften-Dialog des (ersten) markierten Elements, wie im Explorer.</summary>
        private void ShowProperties()
        {
            var item = GetFocusOrSelected();
            if (item == null) return;
            var target = VirtualShellItems.IsVirtual(item.Model.TargetPath)
                ? VirtualShellItems.GetLaunchTarget(item.Model.TargetPath)
                : item.Model.TargetPath;
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (!SHObjectProperties(hwnd, SHOP_FILEPATH, target, null))
            {
                DragDropLogger.Log($"[{Shade.Title}] Eigenschaften nicht verfügbar für '{target}'");
            }
        }
    }
}
