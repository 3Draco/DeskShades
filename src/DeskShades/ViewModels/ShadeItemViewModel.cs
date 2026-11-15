using System.ComponentModel;
using System.Windows.Media;
using DeskShades.Models;
using DeskShades.Services;

namespace DeskShades.ViewModels
{
    public class ShadeItemViewModel : INotifyPropertyChanged
    {
        public ShadeItemModel Model { get; }
        public string Title => Model.Title;
        public string TargetPath => Model.TargetPath;
        private ImageSource? _icon;
        public ImageSource? Icon
        {
            get => _icon;
            private set
            {
                _icon = value;
                OnPropertyChanged(nameof(Icon));
            }
        }

        public void RefreshIcon(bool hideShortcutArrows = false)
        {
            IconExtractorService.GetFileIconAsync(Model.TargetPath, hideShortcutArrows, icon => Icon = icon, forceReload: true);
            OnPropertyChanged(nameof(Title));
            OnPropertyChanged(nameof(TargetPath));
        }

        public double X
        {
            get => Model.X;
            set { Model.X = value; OnPropertyChanged(nameof(X)); }
        }

        public double Y
        {
            get => Model.Y;
            set { Model.Y = value; OnPropertyChanged(nameof(Y)); }
        }

        private bool _isGhosted;
        private bool _isSelected;
        private bool _isFocusItem;
        private bool _isCut;

        private bool _showFocusCue;
        private bool _isEditing;

        /// <summary>Wird gerade umbenannt: Name ausblenden, das Eingabefeld liegt an seiner Stelle.</summary>
        public bool IsEditing
        {
            get => _isEditing;
            set { if (_isEditing != value) { _isEditing = value; OnPropertyChanged(nameof(IsEditing)); } }
        }

        /// <summary>Fokus-Icon des Shades; markiert zeigt es (wie im Explorer) den vollen, nicht gekürzten Namen.</summary>
        public bool IsFocusItem
        {
            get => _isFocusItem;
            set { if (_isFocusItem != value) { _isFocusItem = value; OnPropertyChanged(nameof(IsFocusItem)); } }
        }

        /// <summary>Fokus per Strg+Pfeil ohne Auswahl: gestrichelter Rahmen.</summary>
        public bool ShowFocusCue
        {
            get => _showFocusCue;
            set { if (_showFocusCue != value) { _showFocusCue = value; OnPropertyChanged(nameof(ShowFocusCue)); } }
        }

        /// <summary>Ausgeschnitten (Strg+X), bis eingefügt oder die Zwischenablage ersetzt wird: halbtransparent.</summary>
        public bool IsCut
        {
            get => _isCut;
            set
            {
                if (_isCut == value) return;
                _isCut = value;
                OnPropertyChanged(nameof(IsCut));
                OnPropertyChanged(nameof(DisplayOpacity));
            }
        }

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected != value)
                {
                    _isSelected = value;
                    OnPropertyChanged(nameof(IsSelected));
                }
            }
        }

        /// <summary>
        /// True während das Item per Maus über den eigenen Shade hinausgezogen wird (Cross-Shade-Drag) -
        /// das schwebende Ghost-Fenster übernimmt dann die sichtbare Darstellung.
        /// </summary>
        public bool IsGhosted
        {
            get => _isGhosted;
            set
            {
                _isGhosted = value;
                OnPropertyChanged(nameof(IsGhosted));
                OnPropertyChanged(nameof(DisplayOpacity));
            }
        }

        public double DisplayOpacity => IsGhosted ? 0.0 : IsCut ? 0.5 : 1.0;

        public ShadeItemViewModel(ShadeItemModel model, bool hideShortcutArrows = false)
        {
            Model = model;
            // Asynchron: viele Items/Thumbnails würden sonst den Start einfrieren
            IconExtractorService.GetFileIconAsync(model.TargetPath, hideShortcutArrows, icon => Icon = icon);
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
