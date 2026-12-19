using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using DeskShades.Services;
using WpfClipboard = System.Windows.Clipboard;
using WpfPoint = System.Windows.Point;

namespace DeskShades.Views
{
    /// <summary>
    /// Desktop-Befehle im Kontextmenü der freien Shade-Fläche: Einfügen, Verknüpfung einfügen,
    /// Rückgängig/Wiederholen und „Neu ▸“ (Ordner, Verknüpfung, Dokumente wie im Explorer).
    /// Neue Elemente landen auf dem Desktop, in diesem Shade an der Stelle des Rechtsklicks.
    /// </summary>
    public partial class ShadeWindow
    {
        // Stelle des Rechtsklicks im Icon-Canvas (beim Klick auf einen Menüeintrag steht die Maus schon woanders)
        private WpfPoint? _contextMenuPoint;

        /// <summary>Beim Öffnen des Shade-Menüs: Desktop-Befehle aktualisieren und „Neu ▸“ füllen.</summary>
        private void UpdateDesktopMenuItems(ContextMenu cm)
        {
            _contextMenuPoint = GetMousePointInCanvas();
            var history = ((App)System.Windows.Application.Current).UndoHistory;
            bool canPaste;
            try { canPaste = WpfClipboard.ContainsFileDropList(); }
            catch { canPaste = false; }

            foreach (var item in cm.Items.OfType<MenuItem>())
            {
                switch (item.Tag as string)
                {
                    case "Paste":
                    case "PasteShortcut":
                        item.IsEnabled = canPaste;
                        break;
                    case "Undo":
                        item.IsEnabled = history.CanUndo;
                        break;
                    case "Redo":
                        item.IsEnabled = history.CanRedo;
                        item.Visibility = history.CanRedo ? Visibility.Visible : Visibility.Collapsed;
                        break;
                    case "NewItem":
                        FillNewMenu(item);
                        break;
                }
            }
        }

        private void FillNewMenu(MenuItem parent)
        {
            parent.Items.Clear();
            var entries = ShellNewService.GetEntries();
            for (int i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                var mi = new MenuItem { Header = entry.MenuText, Tag = entry };
                mi.Click += (_, _) => CreateNewItem(entry, _contextMenuPoint);
                parent.Items.Add(mi);
                // Wie im Explorer: Trennlinie nach Ordner und Verknüpfung
                bool basicDone = entry.Kind is ShellNewKind.Folder or ShellNewKind.Shortcut
                    && (i + 1 >= entries.Count || entries[i + 1].Kind is not (ShellNewKind.Folder or ShellNewKind.Shortcut));
                if (basicDone && i + 1 < entries.Count) parent.Items.Add(new Separator());
            }
        }

        private void MenuPaste_Click(object sender, RoutedEventArgs e) => PasteFromClipboard(_contextMenuPoint);
        private void MenuPasteShortcut_Click(object sender, RoutedEventArgs e) => PasteShortcuts(_contextMenuPoint);
        private void MenuUndo_Click(object sender, RoutedEventArgs e) => UndoLast();
        private void MenuRedo_Click(object sender, RoutedEventArgs e) => RedoLast();

        /// <summary>Legt ein neues Element auf dem Desktop an, nimmt es in den Shade auf und startet das Umbenennen.</summary>
        private async void CreateNewItem(ShellNewEntry entry, WpfPoint? at)
        {
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            bool isFolder = entry.Kind == ShellNewKind.Folder;
            // Name kommt aus der Registry: kein „\“, „..“ o. ä. – sonst läge die Datei außerhalb des Desktops
            var baseName = FileTransferService.SanitizeFileName(entry.BaseName, "Neu");
            var path = FileTransferService.GetUniqueTargetPath(desktop, baseName + entry.Extension, isFolder);
            var app = (App)System.Windows.Application.Current;

            if (entry.Kind == ShellNewKind.Command)
            {
                // Fremdes Programm legt die Datei selbst an (z.B. Google Docs) - nur starten
                RunShellNewCommand(entry.Command!, path);
                return;
            }

            // Vorher anmelden, damit die Inbox das neue Element nicht in einen anderen Shade einsortiert
            app.RegisterManualDrop(Path.GetFileName(path));
            var undo = ShadeUndoAction.Begin("New", Array.Empty<string>());
            try
            {
                switch (entry.Kind)
                {
                    case ShellNewKind.Folder:
                        Directory.CreateDirectory(path);
                        undo.FolderCreated(path);
                        break;
                    case ShellNewKind.Template:
                        File.Copy(entry.TemplatePath!, path);
                        break;
                    case ShellNewKind.Data:
                        File.WriteAllBytes(path, entry.Data ?? Array.Empty<byte>());
                        break;
                    default: // leere Datei, auch als Platzhalter für den Verknüpfungs-Assistenten
                        File.WriteAllBytes(path, Array.Empty<byte>());
                        break;
                }
                if (!isFolder) undo.FileCreated(path);
            }
            catch (Exception ex)
            {
                app.UnregisterManualDrop(Path.GetFileName(path));
                MessageDialog.Show(this, LocalizationService.Instance.Format("Msg_DropFailed", ex.Message), "DeskShades",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            await ImportPathsAsync(new[] { path }, new HashSet<string>(), move: false, at, undo: undo);
            undo.Commit();

            if (entry.Kind == ShellNewKind.Shortcut)
            {
                // Explorer-Assistent „Verknüpfung erstellen“ füllt die Datei und benennt sie passend um
                // (Abbrechen löscht sie wieder - der Desktop-Watcher räumt den Eintrag dann weg).
                // NewLinkHere nimmt den Rest der Zeile als Pfad (ohne Anführungszeichen, wie Explorer selbst);
                // rundll32 mit vollem Pfad, sonst würde zuerst im Arbeitsverzeichnis gesucht.
                StartProcess(Path.Combine(Environment.SystemDirectory, "rundll32.exe"), $"appwiz.cpl,NewLinkHere {path}");
                return;
            }

            var vm = ItemViewModels.FirstOrDefault(i => string.Equals(i.Model.TargetPath, path, StringComparison.OrdinalIgnoreCase));
            if (vm == null) return;
            ClearSelectionInAllShades();
            vm.IsSelected = true;
            _selectionAnchor = vm;
            SetFocusItem(vm, showCue: false);
            BeginInlineRename(vm);
        }

        /// <summary>„Command“-Eintrag aus ShellNew ausführen; %1 = Pfad der neuen Datei.</summary>
        private void RunShellNewCommand(string command, string path)
        {
            if (!ShellNewService.TrySplitCommand(command, path, out var exe, out var args))
            {
                ShowNewCommandError(command, LocalizationService.Instance.Get("Msg_NewCommandInvalid"));
                return;
            }
            StartProcess(exe, args);
        }

        private void StartProcess(string exe, string args)
        {
            try
            {
                Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false })?.Dispose();
            }
            catch (Exception ex)
            {
                ShowNewCommandError($"{exe} {args}", ex.Message);
            }
        }

        private void ShowNewCommandError(string command, string reason)
        {
            DragDropLogger.Log($"Neu-Befehl fehlgeschlagen '{command}': {reason}");
            MessageDialog.Show(this, LocalizationService.Instance.Format("Msg_NewCommandFailed", reason), "DeskShades",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        /// <summary>„Verknüpfung einfügen“: für jede Datei der Zwischenablage eine .lnk auf dem Desktop, in diesem Shade.</summary>
        private void PasteShortcuts(WpfPoint? at)
        {
            string[] sources;
            try { sources = WpfClipboard.ContainsFileDropList() ? WpfClipboard.GetFileDropList().Cast<string>().ToArray() : Array.Empty<string>(); }
            catch { return; }
            CreateShortcutsInShade(sources, at);
        }

        /// <summary>Verknüpfungen zu <paramref name="sources"/> auf dem Desktop anlegen und in diesen Shade aufnehmen.</summary>
        private async void CreateShortcutsInShade(IReadOnlyList<string> sources, WpfPoint? at)
        {
            if (sources.Count == 0) return;

            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            var app = (App)System.Windows.Application.Current;
            var undo = ShadeUndoAction.Begin("PasteShortcut", Array.Empty<string>());
            var created = new List<string>();
            foreach (var source in sources)
            {
                // Anzeigenamen wie „Daten (D:)“ oder Netzlaufwerke mit „\“ sind keine gültigen Dateinamen
                // („:“ legte sonst einen alternativen Datenstrom an)
                var name = FileTransferService.SanitizeFileName(
                    LocalizationService.Instance.Format("Shortcut_Name", DesktopIconManager.GetShellDisplayName(source)), "Shortcut") + ".lnk";
                var path = FileTransferService.GetUniqueTargetPath(desktop, name, isDirectory: false);
                app.RegisterManualDrop(Path.GetFileName(path));
                try
                {
                    CreateShortcutFile(path, source);
                    undo.FileCreated(path);
                    created.Add(path);
                }
                catch (Exception ex)
                {
                    app.UnregisterManualDrop(Path.GetFileName(path));
                    DragDropLogger.Log($"[{Shade.Title}] Verknüpfung fehlgeschlagen für '{source}': {ex.Message}");
                }
            }
            if (created.Count == 0) return;
            await ImportPathsAsync(created, new HashSet<string>(), move: false, at, undo: undo);
            undo.Commit();
        }

        /// <summary>Schreibt eine Windows-Verknüpfung (.lnk) über das Shell-Objekt WScript.Shell.</summary>
        private static void CreateShortcutFile(string linkPath, string target)
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("WScript.Shell fehlt");
            dynamic shell = Activator.CreateInstance(shellType)!;
            try
            {
                dynamic link = shell.CreateShortcut(linkPath);
                link.TargetPath = target;
                var dir = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(dir)) link.WorkingDirectory = dir;
                link.Save();
                Marshal.FinalReleaseComObject(link);
            }
            finally
            {
                Marshal.FinalReleaseComObject(shell);
            }
        }
    }
}
