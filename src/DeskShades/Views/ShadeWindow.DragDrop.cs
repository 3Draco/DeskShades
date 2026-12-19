using System.IO;
using System.Windows;
using System.Windows.Input;
using DeskShades.Models;
using DeskShades.Services;
using DeskShades.ViewModels;
using WpfDragEventArgs = System.Windows.DragEventArgs;
using WpfDataFormats = System.Windows.DataFormats;
using WpfDragDropEffects = System.Windows.DragDropEffects;
using WpfPoint = System.Windows.Point;
using WpfMouseEventArgs = System.Windows.Input.MouseEventArgs;

namespace DeskShades.Views
{
    public partial class ShadeWindow
    {
        // Eingerollter Shade wird für die Dauer eines Explorer-Drags ausgeklappt (MouseEnter feuert
        // während OLE-Drag nicht), damit er als Drop-Ziel taugt.
        private bool _expandedForDrag;

        private void ExpandForDrag()
        {
            if (!Shade.IsRolledUp || _expandedForDrag) return;
            _expandedForDrag = true;
            Height = Shade.ExpandedHeight > 40 ? Shade.ExpandedHeight : 200;
        }

        private void CollapseAfterDrag()
        {
            if (!_expandedForDrag) return;
            _expandedForDrag = false;
            if (Shade.IsRolledUp && !IsMouseOver) Height = 35;
        }

        /// <summary>Ein abgelegtes Element: Pfad bzw. Analysename und ob die Datei auf den Desktop geholt werden darf.</summary>
        private record DropEntry(string Path, bool Transfer);

        // Pro Drag einmal ermittelt (DragEnter), statt die Shell-Daten bei jedem DragOver neu auszulesen
        private List<DropEntry>? _dragEntries;

        // Liegt der Mauszeiger auf dem Papierkorb im Shade, entscheidet dessen echtes Shell-Drop-Ziel
        private ShellDropTarget? _shellDropTarget;

        private static bool IsDriveRoot(string path)
        {
            var root = Path.GetPathRoot(path);
            return !string.IsNullOrEmpty(root) && string.Equals(root.TrimEnd('\\'), path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Liegt direkt auf dem Desktop (Benutzer oder öffentlich). Nur solche Dateien darf DeskShades verschieben
        /// oder löschen; alles andere (z.B. „Benutzerdateien“ = ganzes Profil, verlinkte Ordner) ist nur verknüpft.
        /// </summary>
        internal static bool IsOnDesktop(string path)
        {
            if (VirtualShellItems.IsVirtual(path)) return false;
            // Normalisieren: „Desktop\..“ (= Benutzerprofil) bzw. „Desktop\.“ (= Desktop selbst) aus Zwischenablage
            // oder Drag-Daten galten sonst als Datei auf dem Desktop und wären löschbar gewesen
            // Relative Pfade nie (würden gegen das zufällige Arbeitsverzeichnis aufgelöst)
            if (!Path.IsPathFullyQualified(path)) return false;
            string full;
            try { full = Path.GetFullPath(path); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
            var dir = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(full));
            return string.Equals(dir, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), StringComparison.OrdinalIgnoreCase)
                || string.Equals(dir, Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Kennzeichnet Drags, die aus einem Shade kommen (Datenformat im eigenen DataObject).</summary>
        private const string InternalDragFormat = "DeskShades.InternalDrag";

        /// <summary>
        /// Erlaubte Effekte beim Ziehen aus einem Shade nach außen: Verschieben nur, wenn alles direkt auf dem
        /// Desktop liegt – Ziele außerhalb werden nur kopiert oder verknüpft, nie vom Original weg verschoben.
        /// </summary>
        private static WpfDragDropEffects AllowedEffectsForOutgoingDrag(IEnumerable<string> paths) =>
            paths.All(IsOnDesktop)
                ? WpfDragDropEffects.Copy | WpfDragDropEffects.Move | WpfDragDropEffects.Link
                : WpfDragDropEffects.Copy | WpfDragDropEffects.Link;

        /// <summary>DataObject für Drags aus einem Shade: Dateien + Kennzeichnung als eigener Drag.</summary>
        private static System.Windows.DataObject CreateOutgoingDragData(string[] paths)
        {
            var data = new System.Windows.DataObject(WpfDataFormats.FileDrop, paths);
            data.SetData(InternalDragFormat, "1");
            return data;
        }

        /// <summary>
        /// Ermittelt, was abgelegt werden soll: Dateien (FileDrop) und virtuelle Objekte wie Papierkorb oder Dieser PC
        /// (nur im Format "Shell IDList Array"). Nie auf den Desktop verschoben/kopiert werden Laufwerke und Elemente,
        /// die direkt vom Desktop kommen (z.B. „Benutzerdateien“ – das ist das ganze Benutzerprofil).
        /// </summary>
        private static List<DropEntry> GetDropEntries(System.Windows.IDataObject data)
        {
            var entries = new List<DropEntry>();
            var shellItems = VirtualShellItems.ReadDroppedItems(data);
            bool fromDesktop = shellItems?.Any(i => i.FromDesktop) ?? false;
            // Aus einem anderen Shade gezogen: Ziele außerhalb des Desktops nur neu zuordnen, nie übertragen
            bool internalDrag = data.GetDataPresent(InternalDragFormat);

            var fileDrop = data.GetDataPresent(WpfDataFormats.FileDrop) ? data.GetData(WpfDataFormats.FileDrop) as string[] : null;
            IEnumerable<string> filePaths = fileDrop
                ?? shellItems?.Where(i => i.IsFileSystem).Select(i => i.Path)
                ?? Enumerable.Empty<string>();
            foreach (var path in filePaths)
            {
                bool transfer = !fromDesktop && !IsDriveRoot(path) && (!internalDrag || IsOnDesktop(path));
                entries.Add(new DropEntry(path, transfer));
            }

            if (shellItems != null)
            {
                foreach (var item in shellItems)
                {
                    if (!item.IsFileSystem && VirtualShellItems.IsVirtual(item.Path)) entries.Add(new DropEntry(item.Path, false));
                }
            }
            return entries;
        }

        /// <summary>Oberstes Item an einer Position im Icon-Canvas (ohne die ausgenommenen, z.B. gerade gezogenen).</summary>
        private ShadeItemViewModel? GetItemAtCanvasPoint(WpfPoint point, ICollection<ShadeItemViewModel>? exclude = null)
        {
            return ItemViewModels.LastOrDefault(vm =>
                (exclude == null || !exclude.Contains(vm))
                && point.X >= vm.X && point.X <= vm.X + ActiveItemWidth
                && point.Y >= vm.Y && point.Y <= vm.Y + ActiveItemHeight);
        }

        private void ShadeWindow_DragEnter(object sender, WpfDragEventArgs e)
        {
            _dragEntries = GetDropEntries(e.Data);
            _rightButtonDrop = (e.KeyStates & System.Windows.DragDropKeyStates.RightMouseButton) != 0;
            e.Effects = ChooseDropEffectOrForward(e);
            if (e.Effects != WpfDragDropEffects.None)
            {
                ExpandForDrag();
                var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                var screenPt = PointToScreen(e.GetPosition(this));
                DropTargetHelperService.DragEnter(hwnd, e.Data, screenPt, e.Effects);
            }
            e.Handled = true;
        }

        private void ShadeWindow_DragOver(object sender, WpfDragEventArgs e)
        {
            _dragEntries ??= GetDropEntries(e.Data);
            e.Effects = ChooseDropEffectOrForward(e);
            if (e.Effects != WpfDragDropEffects.None)
            {
                var screenPt = PointToScreen(e.GetPosition(this));
                DropTargetHelperService.DragOver(e.Data, screenPt, e.Effects);
            }
            e.Handled = true;
        }

        private static string UserDesktopPath => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

        private bool IsForwardingToDesktop =>
            _shellDropTarget != null && string.Equals(_shellDropTarget.Path, UserDesktopPath, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Browser &amp; Co. liefern keine Dateien, sondern Dateiinhalte (Bild aus dem Browser) oder Links. Das übernimmt
        /// das echte Drop-Ziel des Desktop-Ordners: Es legt wie beim Ablegen auf dem Desktop die Datei bzw. eine
        /// Internetverknüpfung an und bestimmt den Effekt. Lehnt der Desktop ab, lehnt auch der Shade ab.
        /// </summary>
        private WpfDragDropEffects ForwardToDesktop(WpfDragEventArgs e)
        {
            if (_shellDropTarget != null && !IsForwardingToDesktop) ReleaseShellDropTarget();
            var comData = DropTargetHelperService.GetComDataObject(e.Data);
            if (comData == null) return WpfDragDropEffects.None;

            _shellDropTarget ??= ShellDropTarget.Create(UserDesktopPath, new System.Windows.Interop.WindowInteropHelper(this).Handle);
            if (_shellDropTarget == null) return WpfDragDropEffects.None;
            var device = PointToScreen(e.GetPosition(this));
            return (WpfDragDropEffects)_shellDropTarget.DragOver(comData, (int)e.KeyStates, (int)device.X, (int)device.Y, (int)e.AllowedEffects);
        }

        /// <summary>
        /// Nach einem an den Desktop weitergereichten Drop: die neu entstandenen Desktop-Dateien in diesen Shade
        /// aufnehmen. Meist legt der Desktop sie schon während des Drops an, manche Quellen liefern verzögert.
        /// </summary>
        /// <param name="expectedNames">Von der Quelle angekündigte Dateinamen (FileGroupDescriptor); null = unbekannt (z.B. Link).</param>
        private async Task AdoptNewDesktopFilesAsync(HashSet<string> before, WpfPoint dropPoint, IReadOnlyCollection<string>? expectedNames)
        {
            var app = (App)System.Windows.Application.Current;
            // Der Desktop hängt bei Namensgleichheit " (2)" an: verglichen wird ohne diesen Zusatz
            static string Stem(string name) => System.Text.RegularExpressions.Regex.Replace(
                Path.GetFileNameWithoutExtension(name), @" \(\d+\)$", "") + Path.GetExtension(name);
            var expected = expectedNames?.Select(Stem).ToHashSet(StringComparer.OrdinalIgnoreCase);
            for (int attempt = 0; attempt < 15; attempt++)
            {
                // Nur Angekündigtes übernehmen - sonst landete z.B. ein gleichzeitig fertiger Download mit im Shade
                var created = Directory.EnumerateFileSystemEntries(UserDesktopPath)
                    .Where(p => !before.Contains(p) && !Path.GetFileName(p).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
                    .Where(p => expected == null || expected.Contains(Stem(Path.GetFileName(p))))
                    .ToList();
                if (created.Count > 0)
                {
                    // Nicht zusätzlich von der Inbox einsortieren lassen
                    foreach (var path in created) app.RegisterManualDrop(Path.GetFileName(path));
                    var undo = ShadeUndoAction.Begin("Import", created);
                    foreach (var path in created.Where(File.Exists)) undo.FileCreated(path);
                    DragDropLogger.Log($"[{Shade.Title}] Vom Desktop-Ziel angelegt: {string.Join(", ", created.Select(Path.GetFileName))}");
                    await ImportPathsAsync(created, new HashSet<string>(), move: false, dropPoint, undo: undo);
                    undo.Commit();
                    return;
                }
                await Task.Delay(200);
            }
            DragDropLogger.Log($"[{Shade.Title}] Weitergereichter Drop: keine neue Datei auf dem Desktop gefunden.");
        }

        /// <summary>
        /// Oberste Dateinamen aus "FileGroupDescriptorW" (Dateiinhalte aus Browser, Mailprogramm …); null, wenn das
        /// Format fehlt oder nicht lesbar ist. Aufbau: UINT Anzahl, dann je FILEDESCRIPTORW (592 Byte, Name ab 72).
        /// </summary>
        private static List<string>? ReadFileGroupDescriptorNames(System.Windows.IDataObject data)
        {
            const int DescriptorSize = 592, NameOffset = 72, NameChars = 260;
            try
            {
                if (!data.GetDataPresent("FileGroupDescriptorW") || data.GetData("FileGroupDescriptorW") is not MemoryStream stream) return null;
                var bytes = stream.ToArray();
                if (bytes.Length < 4) return null;
                long count = BitConverter.ToUInt32(bytes, 0);
                if (count == 0 || count > 10000 || 4 + count * DescriptorSize > bytes.Length) return null;

                var names = new List<string>();
                for (int i = 0; i < count; i++)
                {
                    var name = System.Text.Encoding.Unicode.GetString(bytes, 4 + i * DescriptorSize + NameOffset, NameChars * 2);
                    int end = name.IndexOf('\0');
                    if (end >= 0) name = name[..end];
                    // Unterordner-Einträge ("Ordner\Datei") gehören zum obersten Ordner
                    var top = name.Split('\\', '/')[0];
                    if (top.Length > 0) names.Add(top);
                }
                return names.Count > 0 ? names : null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Über dem Papierkorb-Icon gibt der echte Papierkorb den Effekt vor (Dateien landen dort), sonst
        /// <see cref="ChooseDropEffect"/>. Wird nichts kopiert oder verschoben (virtuelle Objekte, Laufwerke,
        /// Elemente vom Desktop), meldet der Shade "Verknüpfen", damit die Quelle sicher nichts löscht.
        /// Ohne Dateien (Browser-Bild, Link) entscheidet der Desktop-Ordner (<see cref="ForwardToDesktop"/>).
        /// </summary>
        private WpfDragDropEffects ChooseDropEffectOrForward(WpfDragEventArgs e)
        {
            var entries = _dragEntries ?? new List<DropEntry>();
            if (entries.Count == 0) return ForwardToDesktop(e);
            var hit = GetItemAtCanvasPoint(e.GetPosition(IconsItemsControl));
            bool overRecycleBin = hit != null && VirtualShellItems.IsRecycleBin(hit.Model.TargetPath)
                && entries.Any(d => !VirtualShellItems.IsVirtual(d.Path));
            if (overRecycleBin)
            {
                var comData = DropTargetHelperService.GetComDataObject(e.Data);
                if (comData != null)
                {
                    _shellDropTarget ??= ShellDropTarget.Create(hit!.Model.TargetPath, new System.Windows.Interop.WindowInteropHelper(this).Handle);
                    if (_shellDropTarget != null)
                    {
                        var device = PointToScreen(e.GetPosition(this));
                        return (WpfDragDropEffects)_shellDropTarget.DragOver(comData, (int)e.KeyStates, (int)device.X, (int)device.Y, (int)e.AllowedEffects);
                    }
                }
            }
            ReleaseShellDropTarget();

            if (entries.Any(d => d.Transfer)) return ChooseDropEffect(e);

            if ((e.AllowedEffects & WpfDragDropEffects.Link) != 0) return WpfDragDropEffects.Link;
            if ((e.AllowedEffects & WpfDragDropEffects.Copy) != 0) return WpfDragDropEffects.Copy;
            if ((e.AllowedEffects & WpfDragDropEffects.Move) != 0) return WpfDragDropEffects.Move;
            return WpfDragDropEffects.None;
        }

        private void ReleaseShellDropTarget()
        {
            _shellDropTarget?.Dispose();
            _shellDropTarget = null;
        }

        /// <summary>
        /// Verhalten wie im Explorer: Strg = Kopieren, Umschalt = Verschieben, sonst Verschieben innerhalb
        /// desselben Laufwerks und Kopieren von anderen Laufwerken (USB-Stick, Netzlaufwerk).
        /// Dateien, die schon auf dem Desktop liegen, werden gar nicht angefasst. Berücksichtigt, was die
        /// Quelle erlaubt (z.B. nur Kopieren aus ZIP-Archiven).
        /// </summary>
        private static WpfDragDropEffects ChooseDropEffect(WpfDragEventArgs e)
        {
            WpfDragDropEffects wanted;
            if ((e.KeyStates & System.Windows.DragDropKeyStates.ControlKey) != 0)
            {
                wanted = WpfDragDropEffects.Copy;
            }
            else if ((e.KeyStates & System.Windows.DragDropKeyStates.ShiftKey) != 0)
            {
                wanted = WpfDragDropEffects.Move;
            }
            else
            {
                var paths = e.Data.GetData(WpfDataFormats.FileDrop) as string[];
                var desktopRoot = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
                bool allSameVolume = paths != null && paths.All(p =>
                    string.Equals(Path.GetPathRoot(p), desktopRoot, StringComparison.OrdinalIgnoreCase));
                wanted = allSameVolume ? WpfDragDropEffects.Move : WpfDragDropEffects.Copy;
            }

            if ((e.AllowedEffects & wanted) != 0) return wanted;
            if ((e.AllowedEffects & WpfDragDropEffects.Copy) != 0) return WpfDragDropEffects.Copy;
            if ((e.AllowedEffects & WpfDragDropEffects.Move) != 0) return WpfDragDropEffects.Move;
            return WpfDragDropEffects.None;
        }

        private void ShadeWindow_DragLeave(object sender, WpfDragEventArgs e)
        {
            DropTargetHelperService.DragLeave();
            ReleaseShellDropTarget();
            _dragEntries = null;

            // DragLeave feuert auch bei Wechseln zwischen Kind-Elementen - nur einklappen, wenn die
            // Maus das Fenster wirklich verlassen hat.
            var pos = e.GetPosition(this);
            if (pos.X < 0 || pos.Y < 0 || pos.X > ActualWidth || pos.Y > ActualHeight)
            {
                CollapseAfterDrag();
            }
            e.Handled = true;
        }

        // async: Kopieren großer Ordner (z.B. vom USB-Stick) läuft im Hintergrund, die Oberfläche bleibt bedienbar.
        // Alle Daten aus e werden vor dem ersten await gelesen.
        private async void ShadeWindow_Drop(object sender, WpfDragEventArgs e)
        {
            // Verhindert, dass ein Drop auf einen Tab-Kopf zusätzlich zum Fenster hochblubbert und doppelt verarbeitet wird
            e.Handled = true;
            // Eingerollter Shade klappt nach dem Ablegen wieder ein, sobald die Maus ihn verlässt.
            // MouseLeave ist nach einem OLE-Drag unzuverlässig, daher per Timer prüfen.
            if (_expandedForDrag)
            {
                _expandedForDrag = false;
                var collapseTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
                collapseTimer.Tick += (s, args) =>
                {
                    var cursor = System.Windows.Forms.Cursor.Position;
                    var bounds = ScreenGeometry.GetPhysicalBounds(this);
                    if (!Shade.IsRolledUp) { collapseTimer.Stop(); return; }
                    if (!bounds.Contains(cursor))
                    {
                        collapseTimer.Stop();
                        Height = 35;
                    }
                };
                collapseTimer.Start();
            }

            var screenPt = PointToScreen(e.GetPosition(this));
            var entries = _dragEntries ?? GetDropEntries(e.Data);
            _dragEntries = entries;
            var effect = ChooseDropEffectOrForward(e);
            _dragEntries = null;
            // Verschoben wird hier selbst (und erst verzögert): der Quelle nie „Move“ melden, sonst löscht sie
            // ihr Original evtl. selbst, bevor die Kopie fertig ist
            e.Effects = effect == WpfDragDropEffects.Move ? WpfDragDropEffects.None : effect;
            DropTargetHelperService.Drop(e.Data, screenPt, effect);

            // Bild/Link aus dem Browser o. ä.: der Desktop legt die Datei an, der Shade übernimmt sie
            if (IsForwardingToDesktop)
            {
                var comData = DropTargetHelperService.GetComDataObject(e.Data);
                var device = PointToScreen(e.GetPosition(this));
                var adoptPoint = e.GetPosition(IconsItemsControl);
                var expectedNames = ReadFileGroupDescriptorNames(e.Data);
                var before = new HashSet<string>(Directory.EnumerateFileSystemEntries(UserDesktopPath), StringComparer.OrdinalIgnoreCase);
                e.Effects = comData != null && effect != WpfDragDropEffects.None
                    ? (WpfDragDropEffects)_shellDropTarget!.Drop(comData, (int)e.KeyStates, (int)device.X, (int)device.Y, (int)e.AllowedEffects)
                    : WpfDragDropEffects.None;
                ReleaseShellDropTarget();
                _rightButtonDrop = false;
                DragDropLogger.Log($"[{Shade.Title}] Drop an den Desktop weitergereicht: Effekt={e.Effects}");
                if (e.Effects != WpfDragDropEffects.None) await AdoptNewDesktopFilesAsync(before, adoptPoint, expectedNames);
                return;
            }

            // Abgelegt auf dem Papierkorb-Icon: der echte Papierkorb erledigt das Löschen (mit Rückgängig)
            if (_shellDropTarget != null)
            {
                var comData = DropTargetHelperService.GetComDataObject(e.Data);
                var device = PointToScreen(e.GetPosition(this));
                e.Effects = comData != null
                    ? (WpfDragDropEffects)_shellDropTarget.Drop(comData, (int)e.KeyStates, (int)device.X, (int)device.Y, (int)e.AllowedEffects)
                    : WpfDragDropEffects.None;
                ReleaseShellDropTarget();
                var recycled = entries.Where(d => !VirtualShellItems.IsVirtual(d.Path)).Select(d => d.Path).ToList();
                DragDropLogger.Log($"[{Shade.Title}] {recycled.Count} Element(e) an den Papierkorb übergeben.");
                SchedulePruneMissingItems(recycled);
                return;
            }

            // Mit rechter Taste gezogen: wie auf dem Desktop erst fragen (Verschieben/Kopieren/Verknüpfung)
            if (_rightButtonDrop && entries.Count > 0)
            {
                _rightButtonDrop = false;
                var rdPaths = entries.Select(d => d.Path).ToList();
                var rdTransfer = entries.Where(d => d.Transfer).Select(d => d.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var rdPoint = e.GetPosition(IconsItemsControl);
                // Die Quelle löscht nichts - verschoben wird ggf. hier selbst
                e.Effects = WpfDragDropEffects.None;
                await HandleRightButtonDropAsync(rdPaths, rdTransfer, rdPoint);
                return;
            }

            if (effect == WpfDragDropEffects.None)
            {
                DragDropLogger.Log($"[{Shade.Title}] Drop ignoriert: keine verwertbaren Daten oder Quelle erlaubt keinen Effekt.");
                return;
            }
            var paths = entries.Select(d => d.Path).ToArray();
            var transferAllowed = entries.Where(d => d.Transfer).Select(d => d.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);

            // Relativ zum Icon-Canvas (nicht zum Fenster) berechnet, damit der Drop-Punkt auch bei
            // gescrolltem Inhalt und trotz Titelleiste/Rahmen exakt unter dem Mauszeiger landet.
            var dropPoint = e.GetPosition(IconsItemsControl);
            DragDropLogger.Log($"[{Shade.Title}] Drop gestartet: {paths.Length} Datei(en), Punkt=({dropPoint.X:F0},{dropPoint.Y:F0})");
            await ImportPathsAsync(paths, transferAllowed, effect == WpfDragDropEffects.Move, dropPoint);
        }

        /// <summary>
        /// Nimmt Dateien in den aktiven Tab auf (Drop oder Einfügen). Dateien von außerhalb, die übertragen werden
        /// dürfen, werden auf den Desktop kopiert bzw. verschoben; Desktop-Dateien werden nur zugeordnet (aus einem
        /// anderen Shade hierher verschoben) - außer <paramref name="duplicateDesktopFiles"/> (Einfügen nach
        /// Kopieren: wie Strg+V auf dem Desktop entsteht eine Kopie).
        /// </summary>
        /// <param name="dropPoint">Ablageposition im Icon-Canvas; null = Raster oben links.</param>
        /// <param name="undo">Laufende Aktion des Aufrufers (der sie dann selbst abschließt); null = eigene Aktion.</param>
        private async Task ImportPathsAsync(IReadOnlyList<string> paths, ISet<string> transferAllowed, bool move,
            WpfPoint? dropPoint, bool duplicateDesktopFiles = false, ShadeUndoAction? undo = null)
        {
            var action = undo ?? ShadeUndoAction.Begin("Import", paths);
            var userDesktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

            var alreadyAssigned = new HashSet<string>(
                Shade.AllItems.Select(i => i.TargetPath), StringComparer.OrdinalIgnoreCase);

            int col = 0, row = 0;
            int columns = Math.Max(1, ((int)Width - 16) / (int)ActiveCellWidth);
            var failed = new List<string>();

            foreach (var sourcePath in paths)
            {
                try
                {
                    var fileName = Path.GetFileName(sourcePath.TrimEnd(Path.DirectorySeparatorChar));
                    bool alreadyOnDesktop = IsOnDesktop(sourcePath);

                    var finalPath = sourcePath;
                    if (transferAllowed.Contains(sourcePath) && (!alreadyOnDesktop || duplicateDesktopFiles))
                    {
                        if (!File.Exists(sourcePath) && !Directory.Exists(sourcePath))
                        {
                            DragDropLogger.Log($"[{Shade.Title}] Quelle nicht gefunden, übersprungen: '{sourcePath}'");
                            continue;
                        }

                        var targetPath = FileTransferService.GetUniqueTargetPath(userDesktop, fileName, Directory.Exists(sourcePath));
                        var targetName = Path.GetFileName(targetPath);
                        var app = (App)System.Windows.Application.Current;

                        // Vor der Dateioperation anmelden, damit der Auto-Organizer die neue Datei nicht "stiehlt"
                        app.RegisterManualDrop(targetName);
                        bool moved;
                        try
                        {
                            // Über Laufwerksgrenzen bleibt es eine Kopie, wenn nicht alles kopiert oder gelöscht werden konnte
                            moved = await Task.Run(() => FileTransferService.TransferToDesktop(sourcePath, targetPath, move));
                        }
                        catch
                        {
                            app.UnregisterManualDrop(targetName);
                            throw;
                        }
                        DragDropLogger.Log($"[{Shade.Title}] Datei {(moved ? "verschoben" : "kopiert")}: '{sourcePath}' -> '{targetPath}'");
                        if (moved) action.Moved(sourcePath, targetPath);
                        else action.Copied(sourcePath, targetPath);
                        finalPath = targetPath;
                    }

                    if (alreadyAssigned.Contains(finalPath)) continue;

                    // Liegt die Datei schon in einem anderen Shade, wird sie dorthin verschoben statt dupliziert.
                    // Die Originalposition des (bereits geparkten) Desktop-Icons wird mitgenommen.
                    ShadeItemModel? previous = null;
                    foreach (var other in ((App)System.Windows.Application.Current).OpenWindows)
                    {
                        if (other == this) continue;
                        previous = other.Shade.AllItems.FirstOrDefault(i => string.Equals(i.TargetPath, finalPath, StringComparison.OrdinalIgnoreCase));
                        if (previous != null)
                        {
                            other.RemoveItemByPath(finalPath);
                            break;
                        }
                    }

                    var displayName = DesktopIconManager.GetShellDisplayName(finalPath);

                    double relX, relY;
                    if (paths.Count == 1 && dropPoint is WpfPoint point)
                    {
                        relX = point.X - ActiveCellWidth / 2;
                        relY = point.Y - ActiveCellHeight / 2;
                    }
                    else
                    {
                        relX = 8 + col * ActiveCellWidth;
                        relY = 8 + row * ActiveCellHeight; // Canvas liegt schon unter der Titelzeile
                        col++;
                        if (col >= columns) { col = 0; row++; }
                    }

                    var model = CreateItemModel(finalPath, displayName, Math.Max(0, relX), Math.Max(0, relY));
                    // Ursprüngliche Desktop-Position übernehmen, damit das Icon beim Beenden dorthin zurückkehrt
                    model.OriginalDesktopX = previous?.OriginalDesktopX;
                    model.OriginalDesktopY = previous?.OriginalDesktopY;
                    AddItemToActiveTab(model);
                    action.Track(finalPath);

                    // Explorer braucht nach einem Verschieben/Erstellen ggf. einen Moment, bis das neue
                    // Icon in der Desktop-Ansicht auftaucht - erst dann lässt es sich "parken".
                    // Kam das Item aus einem anderen Shade, ist das Icon bereits geparkt.
                    if (previous == null) _ = ParkRealIconWithRetryAsync(model, displayName);
                }
                catch (Exception ex)
                {
                    DragDropLogger.Log($"[{Shade.Title}] FEHLER beim Verarbeiten von '{sourcePath}': {ex}");
                    failed.Add($"{Path.GetFileName(sourcePath)}: {ex.Message}");
                }
            }

            if (Shade.AutoArrangeIcons)
            {
                ArrangeItems();
            }
            else
            {
                SettingsChanged?.Invoke();
            }
            if (undo == null) action.Commit();

            if (failed.Count > 0)
            {
                MessageDialog.Show(this, LocalizationService.Instance.Format("Msg_DropFailed", string.Join("\n", failed)),
                    "DeskShades", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        public void AddDroppedFile(string filePath)
        {
            var displayName = DesktopIconManager.GetShellDisplayName(filePath);
            var model = CreateItemModel(filePath, displayName);
            AddItemToActiveTab(model);

            if (Shade.AutoArrangeIcons)
            {
                ArrangeItems();
            }
            else
            {
                SettingsChanged?.Invoke();
            }

            _ = ParkRealIconWithRetryAsync(model, displayName);
        }

        private async Task ParkRealIconWithRetryAsync(ShadeItemModel model, string displayName)
        {
            for (int attempt = 0; attempt < 8; attempt++)
            {
                var parked = DesktopIconManager.ParkIconByDisplayName(displayName);
                if (parked != null)
                {
                    model.OriginalDesktopX = parked.Value.X;
                    model.OriginalDesktopY = parked.Value.Y;
                    SettingsChanged?.Invoke();
                    return;
                }
                await Task.Delay(200);
            }
            DragDropLogger.Log($"[{Shade.Title}] Konnte echtes Desktop-Icon '{displayName}' nicht zum Parken finden.");
        }

        private void IconItem_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            var vm = GetItemFromEventSource(sender);
            if (vm == null) return;

            // Tastaturfokus für Entf (ShadeWindow_KeyDown); Items sind selbst nicht fokussierbar.
            // Läuft gerade ein Umbenennen, übernimmt das den Namen (wie Klick daneben im Explorer).
            Keyboard.Focus(this);

            if (e.ClickCount >= 2)
            {
                CancelPendingRenameClick();
                // Bei Ein-Klick-Start hat bereits der erste Klick gestartet
                if (!Shade.SingleClickLaunch) LaunchItem(vm);
                e.Handled = true;
                return;
            }

            // Zweiter Klick auf den Namen eines allein markierten Icons startet (verzögert) das Umbenennen
            NoteRenameClickCandidate(vm, vm.IsSelected && GetSelectionInAllShades().Count == 1,
                sender is IInputElement clicked ? e.GetPosition(clicked) : new WpfPoint());

            // Wie im Explorer: Umschalt markiert den Bereich ab dem Anker (mit Strg zusätzlich), Strg-Klick
            // toggelt (auch über mehrere Shades), sonst wird dieses Item ausgewählt. Eine Auswahl in anderen
            // Shades verschwindet dabei - wie auf dem Explorer-Desktop gibt es nur eine.
            bool ctrl = Keyboard.IsKeyDown(Key.LeftCtrl) || Keyboard.IsKeyDown(Key.RightCtrl);
            bool shift = Keyboard.IsKeyDown(Key.LeftShift) || Keyboard.IsKeyDown(Key.RightShift);
            if (shift && _selectionAnchor != null && OwnerOf(_selectionAnchor) != null)
            {
                if (!ctrl) ClearSelectionInAllShades();
                SelectRange(_selectionAnchor, vm);
            }
            else if (ctrl)
            {
                vm.IsSelected = !vm.IsSelected;
                _selectionAnchor = vm;
            }
            else
            {
                ClearSelectionInAllShades(keep: this);
                if (!vm.IsSelected)
                {
                    ClearSelection();
                    vm.IsSelected = true;
                }
                _selectionAnchor = vm;
            }
            SetFocusItem(vm, showCue: false);

            _draggingItem = vm;
            _dragMoved = false;
            _dragStartMouse = e.GetPosition(this);
            // Anfasspunkt innerhalb des Items: Ghost und Ablageposition behalten ihn unter der Maus
            _dragGrabOffset = sender is IInputElement grabbed ? e.GetPosition(grabbed) : new WpfPoint(ActiveCellWidth / 2, ActiveCellHeight / 2);
            _dragStartItemPos = new WpfPoint(vm.X, vm.Y);

            _draggedSelectedItems.Clear();
            _selectedItemsStartPos.Clear();
            var selectedList = ItemViewModels.Where(i => i.IsSelected).ToList();
            if (selectedList.Contains(vm) && selectedList.Count > 1)
            {
                _draggedSelectedItems.AddRange(selectedList);
                foreach (var sel in selectedList)
                {
                    _selectedItemsStartPos.Add(new WpfPoint(sel.X, sel.Y));
                }
            }

            (sender as UIElement)?.CaptureMouse();
            e.Handled = true;
        }

        private void IconItem_MouseMove(object sender, WpfMouseEventArgs e)
        {
            if (TryStartRightButtonDrag(sender, e)) return;
            if (_draggingItem == null || e.LeftButton != MouseButtonState.Pressed) return;

            var current = e.GetPosition(this);
            var deltaX = current.X - _dragStartMouse.X;
            var deltaY = current.Y - _dragStartMouse.Y;

            if (!_dragMoved && Math.Abs(deltaX) < 3 && Math.Abs(deltaY) < 3) return;
            _dragMoved = true;

            // Wunschposition des angefassten Items (ohne Begrenzung). Würde es den sichtbaren Icon-Bereich
            // verlassen, übernimmt sofort das Ghost-Fenster an genau dieser Stelle. Früher wurde das Item bis
            // zum Verlassen des Fensters am Rand festgeklemmt und sprang dann zur Maus.
            var desired = new WpfPoint(_dragStartItemPos.X + deltaX, _dragStartItemPos.Y + deltaY);

            if (IsItemRectVisible(desired))
            {
                if (_crossDragActive) EndCrossDragVisuals();

                if (_draggedSelectedItems.Count > 1)
                {
                    for (int i = 0; i < _draggedSelectedItems.Count; i++)
                    {
                        var item = _draggedSelectedItems[i];
                        var startPos = _selectedItemsStartPos[i];
                        item.X = Math.Max(0, startPos.X + deltaX);
                        item.Y = Math.Max(0, startPos.Y + deltaY);
                    }
                }
                else
                {
                    _draggingItem.X = Math.Max(0, desired.X);
                    _draggingItem.Y = Math.Max(0, desired.Y);
                }
            }
            else
            {
                // Ghost-Bild in physischen Pixeln; der Anfasspunkt ist in DIPs dieses Shades
                var devicePoint = PointToScreen(current);
                double scale = ScreenGeometry.ScaleOf(this);
                var ghostTopLeft = new WpfPoint(devicePoint.X - _dragGrabOffset.X * scale, devicePoint.Y - _dragGrabOffset.Y * scale);

                if (!_crossDragActive) BeginCrossDragVisuals(ghostTopLeft);
                else _ghostWindow?.MoveTo(ghostTopLeft);

                // Über einem fremden Fenster (Explorer, Laufwerk, Netzlaufwerk …) übernimmt echtes Shell-Drag&Drop
                if (IsOverForeignWindow(PointToScreen(current))) StartExternalDrag(sender as UIElement);
            }
        }

        // Läuft gerade ein OLE-Drag aus diesem Shade heraus (DoDragDrop ist modal)?
        private bool _externalDragActive;
        // Beim Loslassen lag die Maus über einem Shade oder dem Desktop: dort gilt das interne Ziehen
        private bool _finishExternalDragInternally;

        /// <summary>Liegt unter dem Punkt (physische Pixel) ein Fenster, das weder ein Shade noch der Desktop ist?</summary>
        private static bool IsOverForeignWindow(WpfPoint devicePoint)
        {
            var hwnd = WindowFromPoint(new System.Drawing.Point((int)devicePoint.X, (int)devicePoint.Y));
            if (hwnd == IntPtr.Zero) return false;
            var root = GetAncestor(hwnd, 2 /* GA_ROOT */);
            var app = (App)System.Windows.Application.Current;
            if (app.OpenWindows.Any(w => new System.Windows.Interop.WindowInteropHelper(w).Handle == root)) return false;

            var className = new System.Text.StringBuilder(64);
            GetClassName(root, className, className.Capacity);
            var name = className.ToString();
            return name != "Progman" && name != "WorkerW";
        }

        /// <summary>
        /// Startet echtes Drag&amp;Drop mit den gezogenen Dateien: das Ziel (Explorer) kopiert oder verschiebt
        /// wie gewohnt (anderes Laufwerk = Kopieren, Strg/Umschalt). Wird über einem Shade oder dem Desktop
        /// losgelassen, wird abgebrochen und wie beim internen Ziehen abgeschlossen. Virtuelle Objekte und
        /// Laufwerke werden nicht mitgegeben; Elemente außerhalb des Desktops nur kopiert/verknüpft, nie verschoben.
        /// </summary>
        private void StartExternalDrag(UIElement? source)
        {
            if (_externalDragActive || _draggingItem == null || source == null) return;

            var paths = GetDraggedItems().Select(d => d.Model.TargetPath)
                .Where(p => !VirtualShellItems.IsVirtual(p) && !IsDriveRoot(p) && (File.Exists(p) || Directory.Exists(p)))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (paths.Count == 0) return;

            var allowed = AllowedEffectsForOutgoingDrag(paths);
            var data = CreateOutgoingDragData(paths.ToArray());
            _externalDragActive = true;
            _finishExternalDragInternally = false;
            WpfDragDropEffects result;
            source.QueryContinueDrag += ExternalDrag_QueryContinueDrag;
            try
            {
                DragDropLogger.Log($"[{Shade.Title}] Externes Ziehen gestartet: {paths.Count} Element(e), erlaubt={allowed}");
                result = DragDrop.DoDragDrop(source, data, allowed);
            }
            catch (Exception ex)
            {
                DragDropLogger.Log($"[{Shade.Title}] FEHLER beim externen Ziehen: {ex}");
                result = WpfDragDropEffects.None;
            }
            finally
            {
                source.QueryContinueDrag -= ExternalDrag_QueryContinueDrag;
                _externalDragActive = false;
            }

            if (_finishExternalDragInternally && _draggingItem != null)
            {
                var cursor = System.Windows.Forms.Cursor.Position;
                FinishItemDrag(PointFromScreen(new WpfPoint(cursor.X, cursor.Y)));
            }
            else
            {
                DragDropLogger.Log($"[{Shade.Title}] Externes Ziehen beendet: Effekt={result}");
                RestoreDraggedItemPositions();
                EndCrossDragVisuals();
                _draggingItem = null;
                _dragMoved = false;
                // Verschobene Dateien verschwinden aus dem Shade, kopierte bleiben
                if (result != WpfDragDropEffects.None) SchedulePruneMissingItems(paths);
            }
            source.ReleaseMouseCapture();
        }

        /// <summary>
        /// Gezogene Items zurück an ihre Startposition: beim Ziehen innerhalb des Shades sind sie der Maus
        /// schon ein Stück gefolgt, bevor das Ziehen nach außen übernommen hat.
        /// </summary>
        private void RestoreDraggedItemPositions()
        {
            if (_draggingItem == null) return;
            if (_draggedSelectedItems.Count > 1)
            {
                for (int i = 0; i < _draggedSelectedItems.Count && i < _selectedItemsStartPos.Count; i++)
                {
                    _draggedSelectedItems[i].X = _selectedItemsStartPos[i].X;
                    _draggedSelectedItems[i].Y = _selectedItemsStartPos[i].Y;
                }
            }
            else
            {
                _draggingItem.X = _dragStartItemPos.X;
                _draggingItem.Y = _dragStartItemPos.Y;
            }
        }

        private void ExternalDrag_QueryContinueDrag(object sender, System.Windows.QueryContinueDragEventArgs e)
        {
            var cursor = System.Windows.Forms.Cursor.Position;
            var device = new WpfPoint(cursor.X, cursor.Y);
            double scale = ScreenGeometry.ScaleOf(this);
            _ghostWindow?.MoveTo(new WpfPoint(cursor.X - _dragGrabOffset.X * scale, cursor.Y - _dragGrabOffset.Y * scale));

            if (e.EscapePressed || (e.KeyStates & System.Windows.DragDropKeyStates.LeftMouseButton) != 0) return;

            // Losgelassen: über Shade oder Desktop nicht der Shell überlassen, sondern intern abschließen
            if (!IsOverForeignWindow(device))
            {
                _finishExternalDragInternally = true;
                e.Action = System.Windows.DragAction.Cancel;
                e.Handled = true;
            }
        }

        /// <summary>Alle Items, die gerade gezogen werden (Mehrfachauswahl oder nur das angeklickte).</summary>
        private List<ShadeItemViewModel> GetDraggedItems()
        {
            if (_draggingItem == null) return new List<ShadeItemViewModel>();
            return _draggedSelectedItems.Count > 1 && _draggedSelectedItems.Contains(_draggingItem)
                ? new List<ShadeItemViewModel>(_draggedSelectedItems)
                : new List<ShadeItemViewModel> { _draggingItem };
        }

        /// <summary>
        /// Liegt ein Item an der Canvas-Position komplett im sichtbaren Icon-Bereich (ScrollViewer-Viewport)?
        /// Nach unten darf der Inhalt wachsen (Scrollen), solange die Maus noch im Fenster ist.
        /// </summary>
        private bool IsItemRectVisible(WpfPoint canvasPos)
        {
            const double tolerance = 2;
            var topLeft = IconsItemsControl.TranslatePoint(canvasPos, IconsScrollViewer);
            double right = topLeft.X + ActiveItemWidth;
            double bottom = topLeft.Y + ActiveItemHeight;

            bool horizontallyInside = topLeft.X >= -tolerance && right <= IconsScrollViewer.ActualWidth + tolerance;
            bool verticallyInside = topLeft.Y >= -tolerance
                && (bottom <= IconsScrollViewer.ActualHeight + tolerance || Mouse.GetPosition(this).Y <= ActualHeight);
            return horizontallyInside && verticallyInside;
        }

        /// <param name="ghostTopLeft">Bildschirmposition (physische Pixel), an der das Ghost-Fenster erscheinen soll.</param>
        private void BeginCrossDragVisuals(WpfPoint ghostTopLeft)
        {
            _crossDragActive = true;
            if (_draggingItem == null) return;

            var dragged = GetDraggedItems();

            // Abbild des echten Item-Elements VOR dem Ausblenden aufnehmen - identische Darstellung
            System.Windows.Media.ImageSource? snapshot = null;
            double width = ActiveItemWidth, height = ActiveItemHeight;
            if (IconsItemsControl.ItemContainerGenerator.ContainerFromItem(_draggingItem) is FrameworkElement container
                && container.ActualWidth > 0 && container.ActualHeight > 0)
            {
                width = container.ActualWidth;
                height = container.ActualHeight;
                var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this);
                var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(
                    (int)System.Math.Ceiling(width * dpi.DpiScaleX), (int)System.Math.Ceiling(height * dpi.DpiScaleY),
                    dpi.PixelsPerInchX, dpi.PixelsPerInchY, System.Windows.Media.PixelFormats.Pbgra32);
                var visual = new System.Windows.Media.DrawingVisual();
                using (var dc = visual.RenderOpen())
                {
                    dc.DrawRectangle(new System.Windows.Media.VisualBrush(container), null, new Rect(0, 0, width, height));
                }
                rtb.Render(visual);
                rtb.Freeze();
                snapshot = rtb;
            }

            foreach (var item in dragged) item.IsGhosted = true;

            _ghostWindow = new DragGhostWindow(snapshot, width, height, dragged.Count - 1);
            // Position VOR dem Anzeigen setzen, sonst blitzt das Fenster kurz an der Standardposition auf
            _ghostWindow.MoveTo(ghostTopLeft);
            _ghostWindow.Show();
        }

        private void EndCrossDragVisuals()
        {
            _crossDragActive = false;
            foreach (var item in GetDraggedItems()) item.IsGhosted = false;
            _ghostWindow?.Close();
            _ghostWindow = null;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(System.Drawing.Point point);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder lpClassName, int nMaxCount);

        /// <summary>
        /// Findet den obersten sichtbaren Shade unter dem Punkt (Z-Order über WindowFromPoint; das
        /// Ghost-Fenster ist klickdurchlässig und wird dabei übersprungen). Fallback: erstes passendes Rechteck.
        /// </summary>
        /// <param name="devicePoint">Mausposition in physischen Bildschirmpixeln</param>
        private static ShadeWindow? FindShadeAt(WpfPoint devicePoint)
        {
            var app = (App)System.Windows.Application.Current;
            var hwnd = WindowFromPoint(new System.Drawing.Point((int)devicePoint.X, (int)devicePoint.Y));
            if (hwnd != IntPtr.Zero)
            {
                var root = GetAncestor(hwnd, 2 /* GA_ROOT */);
                var hit = app.OpenWindows.FirstOrDefault(w => new System.Windows.Interop.WindowInteropHelper(w).Handle == root);
                if (hit != null && hit.IsVisible) return hit;
            }

            return app.OpenWindows.FirstOrDefault(w =>
                w.IsVisible && ScreenGeometry.GetPhysicalBounds(w).Contains((int)devicePoint.X, (int)devicePoint.Y));
        }

        private void IconItem_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_draggingItem == null) return;

            FinishItemDrag(e.GetPosition(this));
            // Erst am Ende freigeben: LostMouseCapture würde sonst den laufenden Drag vorzeitig abbrechen
            (sender as UIElement)?.ReleaseMouseCapture();
            e.Handled = true;
        }

        /// <summary>Schließt das interne Ziehen eines Icons an der Position (relativ zum Fenster) ab.</summary>
        private void FinishItemDrag(WpfPoint pos)
        {
            if (_draggingItem == null) return;
            var devicePoint = PointToScreen(pos);

            if (_dragMoved && TryRecycleDraggedItems(devicePoint))
            {
                _draggingItem = null;
                _dragMoved = false;
                return;
            }

            if (_crossDragActive)
            {
                CompleteCrossShadeDrag(_draggingItem, devicePoint);
            }
            else if (_dragMoved)
            {
                ReorderItemsByVisualPosition();
                if (Shade.AutoArrangeIcons)
                {
                    ArrangeItems();
                }
                else
                {
                    SettingsChanged?.Invoke();
                }
            }
            else
            {
                // Kein Drag, sondern nur ein Klick
                StartPendingRenameClick(_draggingItem);
                bool modifiers = Keyboard.IsKeyDown(Key.LeftCtrl) || Keyboard.IsKeyDown(Key.RightCtrl)
                    || Keyboard.IsKeyDown(Key.LeftShift) || Keyboard.IsKeyDown(Key.RightShift);
                // Klick ohne Ziehen auf ein Icon einer Mehrfachauswahl: nur dieses bleibt markiert (wie im Explorer)
                if (!modifiers)
                {
                    foreach (var other in ItemViewModels) if (other != _draggingItem) other.IsSelected = false;
                }
                if (Shade.SingleClickLaunch && !modifiers)
                {
                    LaunchItem(_draggingItem);
                }
            }

            EndCrossDragVisuals();
            _draggingItem = null;
            _dragMoved = false;
        }

        /// <param name="devicePoint">Mausposition in physischen Bildschirmpixeln</param>
        private void CompleteCrossShadeDrag(ShadeItemViewModel vm, WpfPoint devicePoint)
        {
            var targetWindow = FindShadeAt(devicePoint);

            if (targetWindow == this)
            {
                ReorderItemsByVisualPosition();
                if (Shade.AutoArrangeIcons) ArrangeItems();
                else SettingsChanged?.Invoke();
                return;
            }

            // Bei Mehrfachauswahl alle Items mitnehmen; relative Anordnung zum angefassten Item bleibt erhalten
            var dragged = GetDraggedItems();

            // Wie im Explorer: Strg kopiert, Alt (oder Strg+Umschalt) erstellt Verknüpfungen - die Originale bleiben
            bool ctrlHeld = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            bool shiftHeld = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            bool altHeld = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
            if (targetWindow != null && (ctrlHeld || altHeld))
            {
                // Originale bleiben - zurück an ihren Platz (sie sind der Maus bis zum Rand gefolgt)
                RestoreDraggedItemPositions();
                foreach (var item in dragged) item.IsGhosted = false;
                var sources = dragged.Select(d => d.Model.TargetPath)
                    .Where(p => !VirtualShellItems.IsVirtual(p) && (File.Exists(p) || Directory.Exists(p))).ToList();
                var at = targetWindow.IconsItemsControl.PointFromScreen(devicePoint);
                if (altHeld || shiftHeld) targetWindow.CreateShortcutsInShade(sources, at);
                // Kopiert werden nur Desktop-Dateien; verlinkte Ziele (z.B. ganze Ordner auf D:) nur zuordnen
                else _ = targetWindow.ImportPathsAsync(sources, sources.Where(p => !IsDriveRoot(p) && IsOnDesktop(p)).ToHashSet(StringComparer.OrdinalIgnoreCase),
                    move: false, at, duplicateDesktopFiles: true);
                return;
            }

            var undo = ShadeUndoAction.Begin("CrossShadeDrag", dragged.Select(d => d.Model.TargetPath));
            var offsets = dragged.Select(item => new WpfPoint(item.X - vm.X, item.Y - vm.Y)).ToList();

            foreach (var item in dragged)
            {
                item.IsGhosted = false;
                item.IsSelected = false;
                Shade.ActiveTab.Items.Remove(item.Model);
                RemoveItem(item);
            }
            _draggedSelectedItems.Clear();
            if (Shade.AutoArrangeIcons) ArrangeItems();

            if (targetWindow != null)
            {
                // Relativ zum Icon-Canvas des Ziels (Titelleiste, Rahmen und Scroll-Position berücksichtigt)
                var local = targetWindow.IconsItemsControl.PointFromScreen(devicePoint);
                // Anfasspunkt auf die Icon-Größe des Ziels umrechnen, damit das Icon dort landet, wo es losgelassen wurde
                double scaleRatio = targetWindow.ActiveIconScale / ActiveIconScale;
                double baseX = local.X - _dragGrabOffset.X * scaleRatio;
                double baseY = local.Y - _dragGrabOffset.Y * scaleRatio;

                for (int i = 0; i < dragged.Count; i++)
                {
                    var item = dragged[i];
                    item.X = Math.Max(4, Math.Min(targetWindow.Width - targetWindow.ActiveCellWidth, baseX + offsets[i].X));
                    item.Y = Math.Max(4, baseY + offsets[i].Y);
                    targetWindow.Shade.ActiveTab.Items.Add(item.Model);
                    targetWindow.AddItem(item);
                }
                if (targetWindow.Shade.AutoArrangeIcons) targetWindow.ArrangeItems();
                DragDropLogger.Log($"[{Shade.Title}] {dragged.Count} Icon(s) zu Shade '{targetWindow.Shade.Title}' verschoben.");
            }
            else
            {
                // LVM_SETITEMPOSITION erwartet ListView-Client-Pixel; Icons grob unter dem Mauszeiger ablegen
                // Abstände in DIPs auf die Skalierung des Monitors unter dem Mauszeiger umrechnen
                double scale = ScreenGeometry.ScaleAt((int)devicePoint.X, (int)devicePoint.Y);
                var halfCell = new WpfPoint(_dragGrabOffset.X * scale, _dragGrabOffset.Y * scale);
                for (int i = 0; i < dragged.Count; i++)
                {
                    var offset = new WpfPoint(offsets[i].X * scale, offsets[i].Y * scale);
                    var displayName = DesktopIconManager.GetShellDisplayName(dragged[i].Model.TargetPath);
                    var target = DesktopIconManager.ScreenToListViewClient(
                        (int)(devicePoint.X - halfCell.X + offset.X), (int)(devicePoint.Y - halfCell.Y + offset.Y));
                    DesktopIconManager.RestoreIcon(displayName, target.X, target.Y);
                }
                DragDropLogger.Log($"[{Shade.Title}] {dragged.Count} Icon(s) zurück auf freien Desktop entlassen bei ({devicePoint.X:F0},{devicePoint.Y:F0}).");
            }

            SettingsChanged?.Invoke();
            undo.Commit();
        }

        /// <summary>
        /// Shade-Icons auf den Papierkorb (in diesem oder einem anderen Shade) gezogen: Dateien in den Papierkorb
        /// verschieben, wie beim Ziehen auf den Desktop-Papierkorb. false, wenn nicht dort abgelegt.
        /// </summary>
        private bool TryRecycleDraggedItems(WpfPoint devicePoint)
        {
            var target = FindShadeAt(devicePoint);
            if (target == null) return false;

            var dragged = GetDraggedItems();
            var local = target.IconsItemsControl.PointFromScreen(devicePoint);
            var hit = target.GetItemAtCanvasPoint(local, dragged);
            if (hit == null || !VirtualShellItems.IsRecycleBin(hit.Model.TargetPath)) return false;

            // Wie Entf: nur Dateien direkt auf dem Desktop löschen. Alles andere (z.B. „Benutzerdateien“ = ganzes
            // Profil, verlinkte Ordner, Laufwerke) nur aus dem Shade nehmen.
            bool Exists(string p) => File.Exists(p) || Directory.Exists(p);
            var paths = dragged.Select(d => d.Model.TargetPath)
                .Where(p => IsOnDesktop(p) && !IsDriveRoot(p) && Exists(p))
                .ToList();
            var onlyLinked = dragged.Where(d => !paths.Contains(d.Model.TargetPath, StringComparer.OrdinalIgnoreCase)).ToList();
            if (paths.Count == 0 && onlyLinked.Count == 0) return false;

            EndCrossDragVisuals();
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            var undo = ShadeUndoAction.Begin("Recycle", dragged.Select(d => d.Model.TargetPath));
            foreach (var item in onlyLinked) RemoveItemFromShade(item);
            var deletedAt = DateTime.UtcNow;
            if (paths.Count > 0 && VirtualShellItems.MoveToRecycleBin(paths, hwnd))
            {
                DragDropLogger.Log($"[{Shade.Title}] {paths.Count} Element(e) in den Papierkorb verschoben.");
            }
            foreach (var path in paths.Where(p => !File.Exists(p) && !Directory.Exists(p))) undo.Recycled(path, deletedAt);
            undo.Commit();
            // Auch bei Abbruch: die Items wurden verschoben - Raster/Position wie nach normalem Ziehen
            ReorderItemsByVisualPosition();
            if (Shade.AutoArrangeIcons) ArrangeItems();
            else SettingsChanged?.Invoke();
            SchedulePruneMissingItems(paths);
            return true;
        }

        private void LaunchItem(ShadeItemViewModel vm)
        {
            try
            {
                if (VirtualShellItems.IsVirtual(vm.Model.TargetPath))
                {
                    // Papierkorb, Dieser PC …: über den Explorer öffnen ("shell:::{GUID}")
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", VirtualShellItems.GetLaunchTarget(vm.Model.TargetPath)) { UseShellExecute = true });
                    return;
                }
                var psi = new System.Diagnostics.ProcessStartInfo(vm.Model.TargetPath) { UseShellExecute = true };
                // Bei URIs (z.B. "steam://...") liefert GetDirectoryName keinen echten Ordner
                var dir = Path.GetDirectoryName(vm.Model.TargetPath);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) psi.WorkingDirectory = dir;
                System.Diagnostics.Process.Start(psi);
            }
            catch (Exception ex)
            {
                MessageDialog.Show(this, LocalizationService.Instance.Format("Msg_OpenFailed", ex.Message), "DeskShades", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
