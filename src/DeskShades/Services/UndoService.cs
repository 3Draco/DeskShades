namespace DeskShades.Services
{
    /// <summary>Eine rückgängig machbare Aktion. Undo/Redo liefern Hinweise auf Teile, die nicht gingen (leer = alles ok).</summary>
    public interface IUndoableAction
    {
        string Name { get; }
        Task<IReadOnlyList<string>> UndoAsync();
        Task<IReadOnlyList<string>> RedoAsync();
    }

    /// <summary>
    /// Verlauf für Strg+Z / Strg+Y über alle Shades. Gilt nur, solange DeskShades läuft.
    /// Eine neue Aktion verwirft, was wiederholt werden könnte (wie im Explorer).
    /// Während ein Rückgängig/Wiederholen läuft (große Ordner vom NAS), werden weitere ignoriert.
    /// </summary>
    public class UndoService
    {
        public const int MaxDepth = 50;

        private readonly LinkedList<IUndoableAction> _undo = new();
        private readonly Stack<IUndoableAction> _redo = new();

        public bool IsBusy { get; private set; }
        public bool CanUndo => !IsBusy && _undo.Count > 0;
        public bool CanRedo => !IsBusy && _redo.Count > 0;

        public void Record(IUndoableAction action)
        {
            _undo.AddLast(action);
            if (_undo.Count > MaxDepth) _undo.RemoveFirst();
            _redo.Clear();
        }

        /// <summary>Macht die letzte Aktion rückgängig; null, wenn es keine gibt oder gerade eine läuft.</summary>
        public async Task<IReadOnlyList<string>?> UndoAsync()
        {
            if (IsBusy || _undo.Last is not { } node) return null;
            _undo.RemoveLast();
            IsBusy = true;
            try
            {
                var problems = await node.Value.UndoAsync();
                _redo.Push(node.Value);
                return problems;
            }
            catch (Exception ex)
            {
                // Halb rückgängig gemachte Aktion lässt sich nicht sauber wiederholen - verwerfen
                return new[] { ex.Message };
            }
            finally
            {
                IsBusy = false;
            }
        }

        /// <summary>Wiederholt die zuletzt rückgängig gemachte Aktion; null, wenn es keine gibt oder gerade eine läuft.</summary>
        public async Task<IReadOnlyList<string>?> RedoAsync()
        {
            if (IsBusy || _redo.Count == 0) return null;
            var action = _redo.Pop();
            IsBusy = true;
            try
            {
                var problems = await action.RedoAsync();
                _undo.AddLast(action);
                return problems;
            }
            catch (Exception ex)
            {
                return new[] { ex.Message };
            }
            finally
            {
                IsBusy = false;
            }
        }
    }
}
