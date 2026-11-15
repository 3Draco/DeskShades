using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Canvas = System.Windows.Controls.Canvas;
using WpfPoint = System.Windows.Point;
using DeskShades.ViewModels;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace DeskShades.Views
{
    /// <summary>
    /// Umbenennen direkt am Icon wie auf dem Desktop: F2, „Umbenennen“ im Kontextmenü oder ein zweiter
    /// einzelner Klick auf den Namen eines bereits markierten Icons. Enter oder Klick daneben übernimmt, Esc bricht ab.
    /// </summary>
    public partial class ShadeWindow
    {
        private ShadeItemViewModel? _renameTarget;
        private bool _renameHideExt;
        private string _renameOriginalText = string.Empty;

        // Zweiter Klick auf den Namen: Umbenennen erst nach der Doppelklickzeit, damit ein Doppelklick öffnet
        private ShadeItemViewModel? _renameCandidate;
        private DispatcherTimer? _renameClickTimer;

        private bool IsRenaming => _renameTarget != null;

        private void BeginInlineRename(ShadeItemViewModel vm)
        {
            CancelPendingRenameClick();
            if (IsRenaming) CommitRename();
            if (!ItemViewModels.Contains(vm) || string.IsNullOrEmpty(Path.GetDirectoryName(vm.Model.TargetPath))) return;

            _renameTarget = vm;
            vm.IsEditing = true;
            _renameHideExt = IsExtensionHidden(vm);
            var path = vm.Model.TargetPath;
            _renameOriginalText = _renameHideExt ? Path.GetFileNameWithoutExtension(path) : Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar));

            // Unter dem Symbol, so breit wie das Item (Rand 1 + Innenabstand 3 wie im Item-Template)
            Canvas.SetLeft(RenameBox, vm.X);
            Canvas.SetTop(RenameBox, vm.Y + 4 + ActiveIconSize);
            RenameBox.Width = ActiveItemWidth;
            RenameBox.FontFamily = ActiveItemFontFamily;
            RenameBox.FontSize = ActiveFontSize;
            RenameBox.Text = _renameOriginalText;
            RenameBox.Visibility = Visibility.Visible;
            RenameBox.UpdateLayout();
            RenameBox.Focus();
            Keyboard.Focus(RenameBox);

            // Wie im Explorer: sichtbare Endung bleibt unmarkiert
            var ext = _renameHideExt || Directory.Exists(path) ? string.Empty : Path.GetExtension(path);
            RenameBox.Select(0, ext.Length > 0 && ext.Length < _renameOriginalText.Length ? _renameOriginalText.Length - ext.Length : _renameOriginalText.Length);
        }

        private void CommitRename()
        {
            var vm = _renameTarget;
            if (vm == null) return;
            var text = RenameBox.Text;
            EndRenameUi();
            if (text != _renameOriginalText) ApplyRename(vm, text, _renameHideExt);
        }

        private void CancelRename()
        {
            if (IsRenaming) EndRenameUi();
        }

        private void EndRenameUi()
        {
            // Zuerst zurücksetzen: Ausblenden nimmt den Fokus und löst LostKeyboardFocus erneut aus
            if (_renameTarget != null) _renameTarget.IsEditing = false;
            _renameTarget = null;
            RenameBox.Visibility = Visibility.Collapsed;
            Keyboard.Focus(this);
        }

        private void RenameBox_PreviewKeyDown(object sender, WpfKeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                CommitRename();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                CancelRename();
                e.Handled = true;
            }
        }

        private void RenameBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            // Klick daneben oder in ein anderes Fenster übernimmt den Namen (wie im Explorer)
            if (IsRenaming) CommitRename();
        }

        /// <summary>Beim Maus-Down: merkt sich, ob ein schon allein markiertes Icon auf dem Namen angeklickt wurde.</summary>
        private void NoteRenameClickCandidate(ShadeItemViewModel vm, bool wasOnlySelection, WpfPoint posInItem)
        {
            CancelPendingRenameClick();
            bool onLabel = posInItem.Y > 4 + ActiveIconSize;
            bool modifiers = (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift | ModifierKeys.Alt)) != 0;
            _renameCandidate = wasOnlySelection && onLabel && !modifiers && !Shade.SingleClickLaunch ? vm : null;
        }

        /// <summary>Beim Maus-Up ohne Ziehen: Umbenennen nach der Doppelklickzeit starten, falls kein Doppelklick folgt.</summary>
        private void StartPendingRenameClick(ShadeItemViewModel vm)
        {
            if (_renameCandidate != vm) return;
            _renameCandidate = null;
            _renameClickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(System.Windows.Forms.SystemInformation.DoubleClickTime) };
            _renameClickTimer.Tick += (_, _) =>
            {
                CancelPendingRenameClick();
                if (vm.IsSelected && _draggingItem == null) BeginInlineRename(vm);
            };
            _renameClickTimer.Start();
        }

        private void CancelPendingRenameClick()
        {
            _renameClickTimer?.Stop();
            _renameClickTimer = null;
        }
    }
}
