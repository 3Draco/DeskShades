using System.IO;
using System.Text.Json;
using DeskShades.Models;
using DeskShades.Services;

namespace DeskShades.Views
{
    /// <summary>
    /// Eine Aktion in den Shades für Strg+Z/Strg+Y: Dateioperationen (Kopieren, Verschieben, Umbenennen, neuer
    /// Ordner, Papierkorb) plus die Zuordnung der betroffenen Pfade zu Shade/Tab/Position. Rückgängig macht die
    /// Dateioperationen rückwärts rückgängig und stellt die Zuordnung von vorher her; Wiederholen umgekehrt.
    /// Jede Dateioperation prüft vorher, ob sie noch sicher ist (nichts überschreiben, geänderte Kopien behalten).
    /// </summary>
    internal sealed class ShadeUndoAction : IUndoableAction
    {
        private enum FileOpKind { Copy, Move, CreateFolder, Recycle, CreateFile }

        private sealed class FileOp
        {
            public FileOpKind Kind;
            public string From = string.Empty; // Quelle (Copy/Move), sonst leer
            public string To = string.Empty;   // Ziel bzw. betroffener Pfad
            public DateTime? CopyWriteTimeUtc; // Copy: Stand der Kopie, um spätere Änderungen zu erkennen
            public Task<FolderFingerprint?>? CopiedFolder; // Copy eines Ordners: Inhalt direkt nach dem Kopieren
            public DateTime TimestampUtc;      // Recycle: wann gelöscht wurde
        }

        /// <summary>Grober Inhaltsstand eines Ordners: kommt eine Datei dazu oder ändert sich eine, weicht er ab.</summary>
        internal sealed record FolderFingerprint(int Files, long Bytes, DateTime NewestWriteUtc)
        {
            public static FolderFingerprint? Of(string folder)
            {
                try
                {
                    int files = 0;
                    long bytes = 0;
                    var newest = Directory.GetLastWriteTimeUtc(folder);
                    foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories))
                    {
                        files++;
                        bytes += file.Length;
                        if (file.LastWriteTimeUtc > newest) newest = file.LastWriteTimeUtc;
                    }
                    foreach (var dir in new DirectoryInfo(folder).EnumerateDirectories("*", SearchOption.AllDirectories))
                    {
                        // Neue/gelöschte Einträge ändern die Schreibzeit des Elternordners
                        if (dir.LastWriteTimeUtc > newest) newest = dir.LastWriteTimeUtc;
                    }
                    return new FolderFingerprint(files, bytes, newest);
                }
                catch
                {
                    return null;
                }
            }
        }

        private sealed record Placement(string ShadeId, string TabId, ShadeItemModel Model);

        private readonly List<FileOp> _ops = new();
        private readonly HashSet<string> _paths = new(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, Placement?> _before;
        private Dictionary<string, Placement?> _after = new(StringComparer.OrdinalIgnoreCase);

        public string Name { get; }

        private ShadeUndoAction(string name, IEnumerable<string> paths)
        {
            Name = name;
            foreach (var p in paths) _paths.Add(p);
            _before = Capture(_paths);
        }

        /// <summary>Vor der Aktion aufrufen: merkt sich, wo die betroffenen Pfade gerade liegen.</summary>
        public static ShadeUndoAction Begin(string name, IEnumerable<string> paths) => new(name, paths);

        public void Copied(string from, string to) => AddOp(new FileOp
        {
            Kind = FileOpKind.Copy, From = from, To = to,
            CopyWriteTimeUtc = File.Exists(to) ? File.GetLastWriteTimeUtc(to) : null,
            // Ordner im Hintergrund erfassen – ein großer Ordner würde sonst die Oberfläche anhalten
            CopiedFolder = Directory.Exists(to) ? Task.Run(() => FolderFingerprint.Of(to)) : null
        });

        public void Moved(string from, string to) => AddOp(new FileOp { Kind = FileOpKind.Move, From = from, To = to });

        public void FolderCreated(string path) => AddOp(new FileOp { Kind = FileOpKind.CreateFolder, To = path });

        /// <summary>Neue Datei (Neu ▸, Verknüpfung einfügen): Rückgängig wirft sie in den Papierkorb, solange unverändert.</summary>
        public void FileCreated(string path) => AddOp(new FileOp
        {
            Kind = FileOpKind.CreateFile, To = path,
            CopyWriteTimeUtc = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : null
        });

        public void Recycled(string path, DateTime deletedAtUtc) => AddOp(new FileOp { Kind = FileOpKind.Recycle, To = path, TimestampUtc = deletedAtUtc });

        /// <summary>Pfad, der durch die Aktion neu in einen Shade kam (vorher in keinem).</summary>
        public void Track(string path)
        {
            if (_paths.Add(path)) _before[path] = null;
        }

        private void AddOp(FileOp op)
        {
            _ops.Add(op);
            if (op.From.Length > 0) Track(op.From);
            Track(op.To);
        }

        /// <summary>Nach der Aktion: in den Verlauf aufnehmen, sofern sich etwas geändert hat.</summary>
        public void Commit()
        {
            if (_ops.Count == 0 && SamePlacements(_before, Capture(_paths))) return;
            ((App)System.Windows.Application.Current).UndoHistory.Record(this);
        }

        // Shade-Zuordnung im UI-Thread, Dateioperationen (Kopieren/Verschieben vom NAS) auf einem eigenen Thread
        public async Task<IReadOnlyList<string>> UndoAsync()
        {
            _after = Capture(_paths);
            var problems = await RunFileOpsAsync(Enumerable.Reverse(_ops).ToList(), undo: true);
            ApplyPlacements(_before);
            return problems;
        }

        public async Task<IReadOnlyList<string>> RedoAsync()
        {
            _before = Capture(_paths);
            var problems = await RunFileOpsAsync(_ops.ToList(), undo: false);
            ApplyPlacements(_after);
            return problems;
        }

        /// <summary>
        /// Eigener STA-Thread: SHFileOperation (Papierkorb) braucht STA, und der UI-Thread bleibt frei.
        /// Die Fortsetzung läuft wieder im Aufrufer-Kontext (UI-Thread).
        /// </summary>
        private static Task<IReadOnlyList<string>> RunFileOpsAsync(List<FileOp> ops, bool undo)
        {
            var done = new TaskCompletionSource<IReadOnlyList<string>>();
            var thread = new System.Threading.Thread(() =>
            {
                var problems = new List<string>();
                foreach (var op in ops) Run(problems, op, undo);
                done.SetResult(problems);
            })
            { IsBackground = true, Name = "DeskShades.Undo" };
            thread.SetApartmentState(System.Threading.ApartmentState.STA);
            thread.Start();
            return done.Task;
        }

        private static void Run(List<string> problems, FileOp op, bool undo)
        {
            try
            {
                var problem = undo ? UndoOp(op) : RedoOp(op);
                if (problem != null) problems.Add($"{Path.GetFileName(op.To)}: {problem}");
            }
            catch (Exception ex)
            {
                problems.Add($"{Path.GetFileName(op.To)}: {ex.Message}");
            }
        }

        private static string? UndoOp(FileOp op)
        {
            var loc = LocalizationService.Instance;
            switch (op.Kind)
            {
                case FileOpKind.Copy:
                    if (!Exists(op.To)) return null; // schon weg
                    if (op.CopyWriteTimeUtc is { } stamp && File.Exists(op.To) && File.GetLastWriteTimeUtc(op.To) != stamp)
                        return loc.Get("Undo_CopyChanged");
                    // Kopierter Ordner: seitdem Dateien dazugekommen oder geändert? Dann stehen lassen
                    if (Directory.Exists(op.To) && op.CopiedFolder?.GetAwaiter().GetResult() is { } copied
                        && FolderFingerprint.Of(op.To) != copied)
                        return loc.Get("Undo_CopyChanged");
                    if (!VirtualShellItems.MoveToRecycleBin(new[] { op.To }, IntPtr.Zero)) return loc.Get("Undo_Cancelled");
                    return null;

                case FileOpKind.Move:
                    return MoveBack(op.To, op.From);

                case FileOpKind.CreateFile:
                    if (!File.Exists(op.To)) return null;
                    if (op.CopyWriteTimeUtc is { } created && File.GetLastWriteTimeUtc(op.To) != created)
                        return loc.Get("Undo_CopyChanged");
                    op.TimestampUtc = DateTime.UtcNow;
                    return VirtualShellItems.MoveToRecycleBin(new[] { op.To }, IntPtr.Zero) ? null : loc.Get("Undo_Cancelled");

                case FileOpKind.CreateFolder:
                    if (!Directory.Exists(op.To)) return null;
                    if (Directory.EnumerateFileSystemEntries(op.To).Any()) return loc.Get("Undo_FolderNotEmpty");
                    Directory.Delete(op.To);
                    return null;

                case FileOpKind.Recycle:
                    if (Exists(op.To)) return null;
                    PreventInboxRouting(op.To);
                    return RecycleBinService.TryRestore(op.To, op.TimestampUtc) ? null : loc.Get("Undo_NotInRecycleBin");
            }
            return null;
        }

        private static string? RedoOp(FileOp op)
        {
            var loc = LocalizationService.Instance;
            switch (op.Kind)
            {
                case FileOpKind.Copy:
                    if (Exists(op.To)) return loc.Get("Undo_TargetExists");
                    if (!Exists(op.From)) return loc.Get("Undo_SourceMissing");
                    PreventInboxRouting(op.To);
                    FileTransferService.TransferToDesktop(op.From, op.To, move: false);
                    op.CopyWriteTimeUtc = File.Exists(op.To) ? File.GetLastWriteTimeUtc(op.To) : null;
                    op.CopiedFolder = Directory.Exists(op.To) ? Task.FromResult(FolderFingerprint.Of(op.To)) : null;
                    return null;

                case FileOpKind.Move:
                    return MoveBack(op.From, op.To);

                case FileOpKind.CreateFile:
                    // Rückgängig hat sie in den Papierkorb gelegt - von dort zurückholen
                    if (Exists(op.To)) return null;
                    PreventInboxRouting(op.To);
                    return RecycleBinService.TryRestore(op.To, op.TimestampUtc) ? null : loc.Get("Undo_NotInRecycleBin");

                case FileOpKind.CreateFolder:
                    if (Exists(op.To)) return loc.Get("Undo_TargetExists");
                    PreventInboxRouting(op.To);
                    Directory.CreateDirectory(op.To);
                    return null;

                case FileOpKind.Recycle:
                    if (!Exists(op.To)) return null;
                    op.TimestampUtc = DateTime.UtcNow;
                    return VirtualShellItems.MoveToRecycleBin(new[] { op.To }, IntPtr.Zero) ? null : loc.Get("Undo_Cancelled");
            }
            return null;
        }

        /// <summary>Verschiebt <paramref name="from"/> nach <paramref name="to"/>, ohne etwas zu überschreiben.</summary>
        private static string? MoveBack(string from, string to)
        {
            var loc = LocalizationService.Instance;
            if (!Exists(from)) return loc.Get("Undo_SourceMissing");
            // Nur Groß-/Kleinschreibung geändert (foo → Foo): „to“ ist dieselbe Datei, kein Konflikt
            if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
            {
                if (Directory.Exists(from)) Directory.Move(from, to);
                else File.Move(from, to);
                return null;
            }
            if (Exists(to)) return loc.Get("Undo_TargetExists");
            var dir = Path.GetDirectoryName(to);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return loc.Get("Undo_FolderMissing");
            PreventInboxRouting(to);
            return FileTransferService.TransferToDesktop(from, to, move: true) ? null : loc.Get("Undo_KeptCopy");
        }

        private static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

        /// <summary>Taucht der Pfad auf dem Desktop auf, soll ihn die Inbox nicht in einen anderen Shade ziehen.</summary>
        private static void PreventInboxRouting(string path)
        {
            ((App)System.Windows.Application.Current).RegisterManualDrop(Path.GetFileName(path));
        }

        /// <summary>Wo liegen die Pfade gerade (Shade, Tab, Eintrag mit Position)? null = in keinem Shade.</summary>
        private static Dictionary<string, Placement?> Capture(IEnumerable<string> paths)
        {
            var shades = ((App)System.Windows.Application.Current).Settings.Shades;
            var result = new Dictionary<string, Placement?>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in paths)
            {
                result[path] = shades
                    .SelectMany(s => s.Tabs.SelectMany(t => t.Items
                        .Where(i => string.Equals(i.TargetPath, path, StringComparison.OrdinalIgnoreCase))
                        .Select(i => new Placement(s.Id, t.Id, Clone(i)))))
                    .FirstOrDefault();
            }
            return result;
        }

        private static ShadeItemModel Clone(ShadeItemModel item)
            => JsonSerializer.Deserialize<ShadeItemModel>(JsonSerializer.Serialize(item))!;

        private static bool SamePlacements(Dictionary<string, Placement?> a, Dictionary<string, Placement?> b)
            => a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var other)
                && (kv.Value == null ? other == null
                    : other != null && other.ShadeId == kv.Value.ShadeId && other.TabId == kv.Value.TabId));

        /// <summary>
        /// Stellt die Zuordnung her: alle beteiligten Pfade aus den Shades nehmen, dann laut Ziel wieder einsetzen.
        /// Kommt ein Eintrag neu in einen Shade, wird sein Desktop-Icon geparkt; fällt er heraus, kommt es zurück.
        /// </summary>
        private void ApplyPlacements(Dictionary<string, Placement?> target)
        {
            var app = (App)System.Windows.Application.Current;
            var current = Capture(_paths);

            foreach (var path in _paths)
            {
                foreach (var win in app.OpenWindows) win.RemoveItemByPath(path);
            }

            foreach (var (path, placement) in target)
            {
                if (placement == null) continue;
                if (!Exists(path) && !VirtualShellItems.IsVirtual(path)) continue;
                var win = app.OpenWindows.FirstOrDefault(w => w.Shade.Id == placement.ShadeId);
                if (win == null) continue;
                var model = Clone(placement.Model);
                win.InsertItem(model, placement.TabId);
                if (current.GetValueOrDefault(path) == null) win.ParkIcon(model);
            }

            var released = current
                .Where(kv => kv.Value != null && target.GetValueOrDefault(kv.Key) == null)
                .Select(kv => kv.Value!.Model)
                .ToList();
            if (released.Count > 0) app.ReleaseOrphanedDesktopIcons(released);

            app.SaveCurrentState();
        }
    }
}
