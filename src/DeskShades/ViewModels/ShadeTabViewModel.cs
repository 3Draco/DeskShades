using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using DeskShades.Models;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;

namespace DeskShades.ViewModels
{
    public class ShadeTabViewModel : INotifyPropertyChanged
    {
        public ShadeTabModel Model { get; }
        public int Index { get; set; }

        private bool _isActive;
        public bool IsActive
        {
            get => _isActive;
            set
            {
                if (_isActive != value)
                {
                    _isActive = value;
                    OnPropertyChanged(nameof(IsActive));
                    OnPropertyChanged(nameof(BackgroundBrush));
                    OnPropertyChanged(nameof(BorderBrush));
                    OnPropertyChanged(nameof(BorderThickness));
                    OnPropertyChanged(nameof(ForegroundBrush));
                    OnPropertyChanged(nameof(FontWeight));
                }
            }
        }

        public string Title => string.IsNullOrWhiteSpace(Model.Title) ? DeskShades.Services.LocalizationService.Instance.Format("Tab_DefaultTitle", Index + 1) : Model.Title;

        public bool IsAutoOrganizer => Model.IsAutoOrganizer || !string.IsNullOrWhiteSpace(Model.AutoOrganizeRules);

        public Visibility BadgeVisibility => IsAutoOrganizer ? Visibility.Visible : Visibility.Collapsed;

        public WpfBrush BackgroundBrush => IsActive
            ? new SolidColorBrush(WpfColor.FromArgb(200, 22, 24, 29))
            : new SolidColorBrush(WpfColor.FromArgb(90, 11, 12, 16));

        public WpfBrush BorderBrush => IsActive
            ? new SolidColorBrush(WpfColor.FromArgb(220, 230, 0, 0))
            : new SolidColorBrush(WpfColor.FromArgb(80, 46, 52, 64));

        public Thickness BorderThickness => IsActive
            ? new Thickness(1, 2, 1, 0)
            : new Thickness(1, 1, 1, 0);

        public WpfBrush ForegroundBrush => IsActive
            ? new SolidColorBrush(WpfColor.FromArgb(255, 255, 255, 255))
            : new SolidColorBrush(WpfColor.FromArgb(180, 160, 170, 185));

        public FontWeight FontWeight => IsActive ? FontWeights.Bold : FontWeights.Normal;

        public string ToolTip
        {
            get
            {
                var tip = Title;
                if (!string.IsNullOrWhiteSpace(Model.AutoOrganizeRules))
                {
                    tip += "\n" + DeskShades.Services.LocalizationService.Instance.Format("Tab_TipAutoRouting", Model.AutoOrganizeRules);
                }
                else if (Model.IsAutoOrganizer)
                {
                    tip += "\n" + DeskShades.Services.LocalizationService.Instance.Get("Tab_TipAutoInbox");
                }
                return tip;
            }
        }

        public ShadeTabViewModel(ShadeTabModel model, int index, bool isActive)
        {
            Model = model;
            Index = index;
            _isActive = isActive;
        }

        public void Refresh()
        {
            OnPropertyChanged(nameof(Title));
            OnPropertyChanged(nameof(IsAutoOrganizer));
            OnPropertyChanged(nameof(BadgeVisibility));
            OnPropertyChanged(nameof(ToolTip));
            OnPropertyChanged(nameof(BackgroundBrush));
            OnPropertyChanged(nameof(BorderBrush));
            OnPropertyChanged(nameof(BorderThickness));
            OnPropertyChanged(nameof(ForegroundBrush));
            OnPropertyChanged(nameof(FontWeight));
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
