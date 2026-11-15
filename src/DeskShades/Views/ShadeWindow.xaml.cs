using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using DeskShades.Models;
using DeskShades.Services;
using DeskShades.ViewModels;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;
using WpfColors = System.Windows.Media.Colors;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfPoint = System.Windows.Point;
using WpfMouseEventArgs = System.Windows.Input.MouseEventArgs;

namespace DeskShades.Views
{
    public partial class ShadeWindow : Window, System.ComponentModel.INotifyPropertyChanged
    {
        public ShadeModel Shade { get; }

        public ObservableCollection<ShadeItemViewModel> ItemViewModels { get; } = new();
        public ObservableCollection<ShadeTabViewModel> TabViewModels { get; } = new();

        private System.Windows.Threading.DispatcherTimer? _tabHoverTimer;
        private ShadeTabViewModel? _hoveredTabVm;

        public double ActiveIconScale => Shade.IconScale > 0 ? Shade.IconScale : 1.0;
        public double ActiveIconSize => Math.Round(32 * ActiveIconScale);
        // Links und rechts vom Icon je etwa eine halbe Icon-Breite Luft mehr, damit
        // die Beschriftung breiter laufen kann und seltener umbricht.
        // Ohne Namen nur Platz für das Icon – die Icons rücken enger zusammen.
        public double ActiveItemWidth => Math.Round((Shade.ShowItemLabels ? 106 : 44) * ActiveIconScale);
        public double ActiveItemHeight => Math.Round((Shade.ShowItemLabels ? 68 : 40) * ActiveIconScale);
        // Rasterzelle = Icon + Grundabstand + eingestellter Abstand (wächst mit der Symbolgröße, nie kleiner als das Icon)
        public double ActiveCellWidth => Math.Max(ActiveItemWidth, Math.Round(((Shade.ShowItemLabels ? 110 : 48) + Shade.IconSpacing) * ActiveIconScale));
        public double ActiveCellHeight => Math.Max(ActiveItemHeight, Math.Round(((Shade.ShowItemLabels ? 78 : 46) + Shade.IconSpacing) * ActiveIconScale));
        public Visibility ActiveLabelVisibility => Shade.ShowItemLabels ? Visibility.Visible : Visibility.Collapsed;
        // Eingestellte Schriftgröße gilt bei 100 % Symbolgröße und wächst/schrumpft mit den Icons
        public double ActiveFontSize => Math.Max(6, Math.Round((Shade.ItemFontSize > 0 ? Shade.ItemFontSize : 10) * ActiveIconScale * 2) / 2);
        public double ActiveTitleFontSize => Shade.TitleFontSize > 0 ? Shade.TitleFontSize : 11.0;
        public double ActiveTextMaxWidth => Math.Round(102 * ActiveIconScale);
        public double ActiveTextMaxHeight => Math.Round(28 * Math.Max(1.0, ActiveIconScale));
        public System.Windows.Input.Cursor ActiveItemCursor => Shade.SingleClickLaunch ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.Arrow;

        public System.Windows.Media.FontFamily ActiveTitleFontFamily => !string.IsNullOrWhiteSpace(Shade.TitleFontFamilyName)
            ? new System.Windows.Media.FontFamily(Shade.TitleFontFamilyName)
            : (!string.IsNullOrWhiteSpace(Shade.FontFamilyName)
                ? new System.Windows.Media.FontFamily(Shade.FontFamilyName)
                : System.Windows.SystemFonts.MessageFontFamily);

        public System.Windows.Media.FontFamily ActiveItemFontFamily => !string.IsNullOrWhiteSpace(Shade.ItemFontFamilyName)
            ? new System.Windows.Media.FontFamily(Shade.ItemFontFamilyName)
            : (!string.IsNullOrWhiteSpace(Shade.FontFamilyName)
                ? new System.Windows.Media.FontFamily(Shade.FontFamilyName)
                : System.Windows.SystemFonts.MessageFontFamily);


        public double ActiveIconOpacity => Math.Clamp(Shade.IconOpacity > 0 ? Shade.IconOpacity : 1.0, 0.1, 1.0);

        public System.Windows.Media.Effects.Effect? ActiveIconEffect
        {
            get
            {
                if (string.IsNullOrWhiteSpace(Shade.IconTintColorHex)) return null;
                // Ungültige Farbe: keine Tönung (transparent als Erkennungswert)
                var color = ColorHelper.HexToColor(Shade.IconTintColorHex, WpfColors.Transparent);
                if (color == WpfColors.Transparent) return null;
                return new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = color,
                    ShadowDepth = 0,
                    BlurRadius = 8,
                    Opacity = 0.85
                };
            }
        }

        // Chamäleon-Farben gelten nur zur Laufzeit und überschreiben nie die Farben im Modell -
        // nach dem Ausschalten des Modus sind so die eigenen Farben wieder da.
        private (string background, string border, string titleText, string itemText)? _chameleonColors;
        private System.Windows.Threading.DispatcherTimer? _chameleonTimer;

        private string EffectiveBackgroundHex => Shade.EnableChameleonMode && _chameleonColors is { } c ? c.background : Shade.BackgroundColorHex;
        private string EffectiveBorderHex => Shade.EnableChameleonMode && _chameleonColors is { } c ? c.border : Shade.BorderColorHex;
        private string? EffectiveTitleTextHex => Shade.EnableChameleonMode && _chameleonColors is { } c ? c.titleText : Shade.TitleTextColorHex;
        private string? EffectiveItemTextHex => Shade.EnableChameleonMode && _chameleonColors is { } c ? c.itemText : Shade.ItemTextColorHex;

        /// <summary>Pinsel aus einer gespeicherten Farbe; fehlt sie oder ist sie ungültig, gilt <paramref name="fallback"/>.</summary>
        private static WpfBrush SolidBrush(string? hex, WpfColor fallback) => new SolidColorBrush(ColorHelper.HexToColor(hex ?? string.Empty, fallback));

        public WpfBrush ActiveTitleTextColorBrush => SolidBrush(EffectiveTitleTextHex, WpfColor.FromRgb(0xE0, 0xE0, 0xE0));

        public WpfBrush ActiveItemTextColorBrush => SolidBrush(EffectiveItemTextHex, WpfColor.FromRgb(0xF0, 0xF0, 0xF0));

        public double ContentHeight => ItemViewModels.Count == 0 ? 0 : ItemViewModels.Max(vm => vm.Y) + ActiveCellHeight + 8;

        public WpfBrush BackgroundBrush => SolidBrush(EffectiveBackgroundHex, WpfColor.FromArgb(140, 50, 10, 10));

        public WpfBrush ShadeBorderBrush => SolidBrush(EffectiveBorderHex, WpfColor.FromArgb(70, 255, 70, 70));

        private bool _isMouseOverShade;

        public Visibility TitleBarVisibility
        {
            get
            {
                if (Shade.TitleBarMode == 0) return Visibility.Collapsed;
                if (Shade.TitleBarMode == 1) return _isMouseOverShade ? Visibility.Visible : Visibility.Collapsed;
                return Shade.ShowTitleBar ? Visibility.Visible : Visibility.Collapsed;
            }
        }
        public Visibility ResizeGripVisibility => Shade.ShowResizeGrip ? Visibility.Visible : Visibility.Collapsed;

        private double EffectiveCornerSize => Shade.CornerRadius > 0 ? Shade.CornerRadius : 8;

        /// <summary>Abgeschrägte statt abgerundete Ecken – nur ohne eigene Form (die bringt ihre Kontur mit).</summary>
        private bool IsChamferActive => Shade.ShowRoundedCorners && Shade.ChamferedCorners
            && ShapeService.GetShapeGeometry(Shade.CustomShapePath) == null;

        public CornerRadius ActiveCornerRadius => new CornerRadius(Shade.ShowRoundedCorners && !IsChamferActive ? EffectiveCornerSize : 0);
        public Thickness ActiveBorderThickness => new Thickness(Shade.ShowBorder ? (Shade.BorderThickness > 0 ? Shade.BorderThickness : 1.0) : 0);
        public double ActiveBorderThicknessDouble => Shade.ShowBorder ? (Shade.BorderThickness > 0 ? Shade.BorderThickness : 1.0) : 0.0;

        /// <summary>Eine Kontur (eigene Form oder abgeschrägte Ecken) ersetzt Hintergrund und Rahmen des Rechtecks.</summary>
        public bool IsCustomShapeActive => ActiveShapeGeometry != null;
        public Visibility ShapePathVisibility => IsCustomShapeActive ? Visibility.Visible : Visibility.Collapsed;

        public Geometry? ActiveShapeGeometry =>
            ShapeService.GetShapeGeometry(Shade.CustomShapePath)
            ?? (IsChamferActive ? CreateChamferForCurrentSize() : null);

        /// <summary>Schräge in der echten Größe des Shade-Inhalts (ohne den 4-px-Rand für den Schatten).</summary>
        private Geometry CreateChamferForCurrentSize()
        {
            double w = MainBorder?.ActualWidth > 0 ? MainBorder.ActualWidth : Math.Max(1, Width - 8);
            double h = MainBorder?.ActualHeight > 0 ? MainBorder.ActualHeight : Math.Max(1, Height - 8);
            return ShapeService.CreateChamferGeometry(w, h, EffectiveCornerSize);
        }

        private void MainBorder_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateChamferForSize();

        /// <summary>Nach Größenänderung: abgeschrägte Kontur und Maske neu an die Größe anpassen.</summary>
        private void UpdateChamferForSize()
        {
            if (!IsChamferActive || MainBorder == null) return;
            // ActiveShapeGeometry rechnet die Schräge in der aktuellen Größe, die Maske leitet sich davon ab
            OnPropertyChangedRaise(nameof(ActiveShapeGeometry));
            OnPropertyChangedRaise(nameof(ActiveOpacityMask));
        }

        public WpfBrush MainBorderBackgroundBrush => IsCustomShapeActive ? WpfBrushes.Transparent : BackgroundBrush;
        public WpfBrush MainBorderBorderBrush => IsCustomShapeActive ? WpfBrushes.Transparent : ShadeBorderBrush;
        public Thickness MainBorderThickness => IsCustomShapeActive ? new Thickness(0) : ActiveBorderThickness;
        public System.Windows.Media.Effects.Effect? MainBorderDropShadow => IsCustomShapeActive ? null : ActiveDropShadow;

        public WpfBrush? ActiveOpacityMask
        {
            get
            {
                if (!IsCustomShapeActive) return null;
                var geom = ActiveShapeGeometry;
                if (geom != null)
                {
                    var drawing = new GeometryDrawing(WpfBrushes.White, null, geom);
                    return new DrawingBrush(drawing)
                    {
                        Stretch = Stretch.Fill
                    };
                }
                return null;
            }
        }

        public System.Windows.Media.Effects.Effect? ActiveDropShadow
        {
            get
            {
                if (!Shade.EnableShadow) return null;
                try
                {
                    var shadowColor = ColorHelper.HexToColor(Shade.ShadowColorHex, WpfColors.Black);
                    return new System.Windows.Media.Effects.DropShadowEffect
                    {
                        Color = shadowColor,
                        BlurRadius = Math.Max(0, Shade.ShadowBlurRadius),
                        ShadowDepth = Math.Max(0, Shade.ShadowDepth),
                        Opacity = Math.Clamp(Shade.ShadowOpacity, 0.0, 1.0),
                        Direction = Shade.ShadowDirection,
                        RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance
                    };
                }
                catch
                {
                    return new System.Windows.Media.Effects.DropShadowEffect
                    {
                        Color = WpfColors.Black,
                        BlurRadius = 14,
                        ShadowDepth = 5,
                        Opacity = 0.55,
                        Direction = 315
                    };
                }
            }
        }

        public event Action? SettingsChanged;
        public event Action<ShadeWindow>? DeleteRequested;
        public event Action? NewShadeRequested;


        private ShadeItemViewModel? _draggingItem;
        private WpfPoint _dragStartMouse;
        private WpfPoint _dragStartItemPos;
        private WpfPoint _dragGrabOffset;
        private bool _dragMoved;
        private bool _crossDragActive;
        private DragGhostWindow? _ghostWindow;

        private SelectionOverlayWindow? _selectionOverlay;

        private bool _isSelecting;
        private WpfPoint _selectionStartPoint;
        private readonly List<WpfPoint> _selectedItemsStartPos = new();
        private readonly List<ShadeItemViewModel> _draggedSelectedItems = new();

        public ShadeWindow(ShadeModel shade)
        {
            Shade = shade;
            DataContext = this;
            InitializeComponent();

            MouseEnter += (s, e) =>
            {
                _isMouseOverShade = true;
                ApplyFadeOnHover();
                if (Shade.IsRolledUp)
                {
                    Height = Shade.ExpandedHeight > 40 ? Shade.ExpandedHeight : 200;
                }
                if (Shade.TitleBarMode == 1)
                {
                    OnPropertyChangedRaise(nameof(TitleBarVisibility));
                }
            };
            MouseLeave += (s, e) =>
            {
                _isMouseOverShade = false;
                ApplyFadeOnHover();
                if (Shade.IsRolledUp)
                {
                    Height = 35;
                }
                if (Shade.TitleBarMode == 1)
                {
                    OnPropertyChangedRaise(nameof(TitleBarVisibility));
                }
            };

            // X/Y sind physische Pixel: grob vorplatzieren (DIPs im Maßstab des Zielmonitors), genau setzen,
            // sobald das Fenster ein Handle hat – noch vor dem ersten Anzeigen, also ohne Springen
            double startScale = ScreenGeometry.ScaleAt((int)shade.X, (int)shade.Y);
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = shade.X / startScale;
            Top = shade.Y / startScale;
            SourceInitialized += (_, _) => ScreenGeometry.MovePhysical(this, (int)Shade.X, (int)Shade.Y);
            Width = shade.Width;
            Height = shade.IsRolledUp ? 35 : shade.Height;


            Shade.EnsureTabs();
            RebuildTabViewModels();
            LoadActiveTabItems();

            ItemViewModels.CollectionChanged += (s, e) => OnPropertyChangedRaise(nameof(ContentHeight));
            KeyDown += ShadeWindow_KeyDown;
            TextInput += ShadeWindow_TextInput;

            // Alt+Tab, Win-Taste oder ein Popup während Rubber-Band/Icon-Drag nehmen die Maus weg,
            // ohne dass MouseUp kommt - sonst blieben Overlay/Ghost-Fenster offen stehen.
            AddHandler(Mouse.LostMouseCaptureEvent, new System.Windows.Input.MouseEventHandler((s, e) =>
            {
                // Beim echten Drag&Drop übernimmt OLE die Maus - das ist kein Abbruch
                if (Mouse.Captured != null || _externalDragActive) return;
                CancelPointerInteractions();
            }));

            Closed += (s, e) =>
            {
                CancelPointerInteractions();
                _tabHoverTimer?.Stop();
                _chameleonTimer?.Stop();
            };
        }

        private void CancelPointerInteractions()
        {
            if (_isSelecting)
            {
                _isSelecting = false;
                _selectionOverlay?.Close();
                _selectionOverlay = null;
            }

            if (_draggingItem != null)
            {
                EndCrossDragVisuals();
                _draggingItem = null;
                _dragMoved = false;
            }
        }

        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChangedRaise(string name) => PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(name));

        /// <summary>Neuer Eintrag für eine Datei/einen Ordner/ein virtuelles Objekt (Papierkorb usw.).</summary>
        private static ShadeItemModel CreateItemModel(string path, string displayName, double x = 0, double y = 0, System.Drawing.Point? originalDesktopPosition = null) => new()
        {
            Title = displayName,
            TargetPath = path,
            IsDirectory = !VirtualShellItems.IsVirtual(path) && System.IO.Directory.Exists(path),
            X = x,
            Y = y,
            OriginalDesktopX = originalDesktopPosition?.X,
            OriginalDesktopY = originalDesktopPosition?.Y
        };

        /// <summary>Hängt den Eintrag an den aktiven Tab und zeigt ihn an.</summary>
        private void AddItemToActiveTab(ShadeItemModel model)
        {
            Shade.ActiveTab.Items.Add(model);
            AddItem(new ShadeItemViewModel(model, Shade.HideShortcutArrows));
        }

        private void AddItem(ShadeItemViewModel vm)
        {
            vm.PropertyChanged += ItemViewModel_PropertyChanged;
            ItemViewModels.Add(vm);
        }

        private void RemoveItem(ShadeItemViewModel vm)
        {
            vm.PropertyChanged -= ItemViewModel_PropertyChanged;
            ItemViewModels.Remove(vm);
        }

        private void ItemViewModel_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ShadeItemViewModel.Y))
            {
                OnPropertyChangedRaise(nameof(ContentHeight));
            }
        }

        /// <summary>
        /// Übernimmt die aktuelle Reihenfolge der ViewModels in den aktiven Tab.
        /// </summary>
        public void SyncTabItems()
        {
            var activeTab = Shade.ActiveTab;
            activeTab.Items.Clear();
            foreach (var vm in ItemViewModels)
            {
                activeTab.Items.Add(vm.Model);
            }
        }

        public void RebuildTabViewModels()
        {
            Shade.EnsureTabs();
            TabViewModels.Clear();
            for (int i = 0; i < Shade.Tabs.Count; i++)
            {
                TabViewModels.Add(new ShadeTabViewModel(Shade.Tabs[i], i, i == Shade.ActiveTabIndex));
            }
        }

        public bool ValidateAndPurgeMissingItems()
        {
            Shade.EnsureTabs();
            bool anyRemoved = false;

            foreach (var tab in Shade.Tabs)
            {
                var missing = new List<ShadeItemModel>();
                foreach (var item in tab.Items)
                {
                    if (string.IsNullOrWhiteSpace(item.TargetPath))
                    {
                        missing.Add(item);
                        continue;
                    }

                    if (item.TargetPath.Contains("://", StringComparison.OrdinalIgnoreCase) || VirtualShellItems.IsVirtual(item.TargetPath))
                    {
                        continue;
                    }

                    if (!File.Exists(item.TargetPath) && !Directory.Exists(item.TargetPath))
                    {
                        // Ist schon der übergeordnete Ordner nicht erreichbar (Laufwerk/Netz/OneDrive beim
                        // Start noch nicht verbunden), nicht endgültig löschen - nur wirklich fehlende Dateien.
                        var parent = Path.GetDirectoryName(item.TargetPath);
                        if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent)) continue;

                        missing.Add(item);
                    }
                }

                if (missing.Count > 0)
                {
                    foreach (var m in missing)
                    {
                        tab.Items.Remove(m);
                    }
                    anyRemoved = true;
                }
            }

            if (anyRemoved)
            {
                LoadActiveTabItems();
                if (Shade.AutoArrangeIcons)
                {
                    ArrangeItems();
                }
                else
                {
                    SettingsChanged?.Invoke();
                }
            }

            return anyRemoved;
        }

        public bool RemoveItemByPath(string filePath)
        {
            Shade.EnsureTabs();
            bool removedAny = false;

            foreach (var tab in Shade.Tabs)
            {
                var match = tab.Items.FirstOrDefault(i => string.Equals(i.TargetPath, filePath, StringComparison.OrdinalIgnoreCase));
                if (match != null)
                {
                    tab.Items.Remove(match);
                    removedAny = true;
                }
            }

            var vmMatch = ItemViewModels.FirstOrDefault(vm => string.Equals(vm.Model.TargetPath, filePath, StringComparison.OrdinalIgnoreCase));
            if (vmMatch != null)
            {
                RemoveItem(vmMatch);
                removedAny = true;
            }

            if (removedAny)
            {
                if (Shade.AutoArrangeIcons)
                {
                    ArrangeItems();
                }
                else
                {
                    SettingsChanged?.Invoke();
                }
            }

            return removedAny;
        }

        public bool RenameItemPath(string oldPath, string newPath)
        {
            Shade.EnsureTabs();
            bool updatedAny = false;

            // Angezeigtes Icon VOR dem Ändern suchen: es teilt sich das Model mit dem Tab-Eintrag und wäre
            // danach unter dem alten Pfad nicht mehr zu finden (Name erschien sonst erst nach einem Neustart)
            var vmMatch = ItemViewModels.FirstOrDefault(vm => string.Equals(vm.Model.TargetPath, oldPath, StringComparison.OrdinalIgnoreCase));

            foreach (var tab in Shade.Tabs)
            {
                var match = tab.Items.FirstOrDefault(i => string.Equals(i.TargetPath, oldPath, StringComparison.OrdinalIgnoreCase));
                if (match != null)
                {
                    match.TargetPath = newPath;
                    match.Title = DesktopIconManager.GetShellDisplayName(newPath);
                    match.IsDirectory = Directory.Exists(newPath);
                    updatedAny = true;
                }
            }

            if (vmMatch != null)
            {
                vmMatch.Model.TargetPath = newPath;
                vmMatch.Model.Title = DesktopIconManager.GetShellDisplayName(newPath);
                vmMatch.Model.IsDirectory = Directory.Exists(newPath);
                vmMatch.RefreshIcon(Shade.HideShortcutArrows);
                updatedAny = true;
            }

            if (updatedAny)
            {
                SettingsChanged?.Invoke();
            }

            return updatedAny;
        }

        public void LoadActiveTabItems()
        {
            Shade.EnsureTabs();
            foreach (var vm in ItemViewModels)
            {
                vm.PropertyChanged -= ItemViewModel_PropertyChanged;
            }
            ItemViewModels.Clear();
            foreach (var item in Shade.ActiveTab.Items)
            {
                AddItem(new ShadeItemViewModel(item, Shade.HideShortcutArrows));
            }
            OnPropertyChangedRaise(nameof(ContentHeight));
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            ApplyFadeOnHover();
            ApplyWindowPlacementLevel();
            ValidateAndPurgeMissingItems();
        }

        // Deckkraft eines Shades mit "Bei Mouse-Over einblenden", solange die Maus nicht darüber ist
        private const double FadedOpacity = 0.3;

        /// <summary>
        /// FadeOnHover: Shade ist dezent ausgeblendet und erscheint erst voll, wenn die Maus darüber ist.
        /// </summary>
        private void ApplyFadeOnHover()
        {
            Opacity = Shade.FadeOnHover && !_isMouseOverShade ? FadedOpacity : 1.0;
        }

        public void ApplyWindowPlacementLevel()
        {
            // Die Placement-Aufrufe nutzen SWP_SHOWWINDOW und würden per Quick-Hide versteckte Shades
            // nativ wieder einblenden, während WPF sie weiter für unsichtbar hält.
            if (!IsVisible) return;

            if (Shade.IsAlwaysOnTop)
            {
                WindowPlacementService.SetTopmostLevel(this);
            }
            else
            {
                WindowPlacementService.SetDesktopBottomLevel(this);
            }
        }

        private void Window_LocationChanged(object sender, EventArgs e)
        {
            if (IsLoaded && WindowState == WindowState.Normal)
            {
                // Left/Top sind DIPs des aktuellen Monitors – gespeichert wird in physischen Pixeln
                var bounds = ScreenGeometry.GetPhysicalBounds(this);
                if (bounds.IsEmpty) return;
                Shade.X = bounds.Left;
                Shade.Y = bounds.Top;
                SettingsChanged?.Invoke();

                if (Shade.EnableChameleonMode)
                {
                    UpdateChameleonColors();
                }

            }
        }

        private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            // Eingerollter Shade, der per Hover/Drag ausgeklappt ist: Größenänderung als ausgeklappte Größe merken
            if (IsLoaded && WindowState == WindowState.Normal && Shade.IsRolledUp)
            {
                Shade.Width = Width;
                if (Height > 40)
                {
                    Shade.ExpandedHeight = Height;
                    Shade.Height = Height;
                }
                SettingsChanged?.Invoke();
                return;
            }

            if (IsLoaded && WindowState == WindowState.Normal && !Shade.IsRolledUp)
            {
                Shade.Width = Width;
                Shade.Height = Height;
                Shade.ExpandedHeight = Height;

                if (Shade.EnableChameleonMode)
                {
                    UpdateChameleonColors();
                }

                if (Shade.AutoArrangeIcons)
                {
                    ArrangeItems();
                }
                else
                {
                    SettingsChanged?.Invoke();
                }
            }
        }

        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                DragMove();
                SnapDockService.SnapShadePosition(this, ((App)System.Windows.Application.Current).OpenWindows, ((App)System.Windows.Application.Current).Settings);
            }
        }

        private void MainBorder_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            // Maßgeblich ist, ob die Titelleiste gerade sichtbar ist (hängt an TitleBarMode, nicht an ShowTitleBar)
            if (TitleBorder.Visibility != Visibility.Visible && e.LeftButton == MouseButtonState.Pressed && e.OriginalSource == MainBorder)
            {
                DragMove();
                SnapDockService.SnapShadePosition(this, ((App)System.Windows.Application.Current).OpenWindows, ((App)System.Windows.Application.Current).Settings);
            }
        }

        private void ResizeGrip_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                ResizeWithSnap(WindowPlacementService.ResizeDirection.BottomRight);
            }
        }

        private void ResizeHandle_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed) return;
            if (sender is not FrameworkElement fe || fe.Tag is not string tag) return;
            if (!Enum.TryParse<WindowPlacementService.ResizeDirection>(tag, out var direction)) return;

            ResizeWithSnap(direction);
        }

        private void ResizeWithSnap(WindowPlacementService.ResizeDirection direction)
        {
            WindowPlacementService.StartResize(this, direction);
            var app = (App)System.Windows.Application.Current;
            SnapDockService.SnapShadeSize(this, direction, app.OpenWindows, app.Settings);
        }

        private void RollUpButton_Click(object sender, RoutedEventArgs e)
        {
            Shade.IsRolledUp = !Shade.IsRolledUp;
            if (Shade.IsRolledUp)
            {
                Shade.ExpandedHeight = Height;
                Height = 35;
            }
            else
            {
                Height = Shade.ExpandedHeight > 40 ? Shade.ExpandedHeight : 200;
            }
            SettingsChanged?.Invoke();
        }

        private ShadeItemViewModel? GetItemFromEventSource(object sender)
        {
            return (sender as FrameworkElement)?.DataContext as ShadeItemViewModel;
        }

        private void IconAreaGrid_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is FrameworkElement fe && fe.DataContext is ShadeItemViewModel)
            {
                return;
            }
            // Klicks ins Umbenennen-Feld gehören dem Textfeld (Cursor setzen, markieren)
            if (IsRenaming && e.OriginalSource is DependencyObject src && (src == RenameBox || RenameBox.IsAncestorOf(src)))
            {
                return;
            }
            CancelPendingRenameClick();

            bool isTitleVisible = (TitleBorder.Visibility == Visibility.Visible);
            var clickPos = e.GetPosition(this);
            if (!isTitleVisible && clickPos.Y <= 36)
            {
                DragMove();
                SnapDockService.SnapShadePosition(this, ((App)System.Windows.Application.Current).OpenWindows, ((App)System.Windows.Application.Current).Settings);
                e.Handled = true;
                return;
            }

            // Tastaturkürzel (Strg+V, Strg+A …) wirken auch nach Klick auf freie Fläche
            Keyboard.Focus(this);
            _isSelecting = true;
            _selectionStartPoint = e.GetPosition(this);

            // Auswahlrahmen in physischen Bildschirmpixeln (über Monitore mit verschiedener Skalierung hinweg gültig)
            var screenStart = PointToScreen(_selectionStartPoint);

            if (!Keyboard.IsKeyDown(Key.LeftCtrl) && !Keyboard.IsKeyDown(Key.RightCtrl) &&
                !Keyboard.IsKeyDown(Key.LeftShift) && !Keyboard.IsKeyDown(Key.RightShift))
            {
                var app = (App)System.Windows.Application.Current;
                foreach (var win in app.OpenWindows)
                {
                    win.ClearSelection();
                }
            }

            if (_selectionOverlay == null)
            {
                _selectionOverlay = new SelectionOverlayWindow();
                _selectionOverlay.Show();
            }
            _selectionOverlay.UpdateSelectionRect(new Rect(screenStart, screenStart));

            IconAreaGrid.CaptureMouse();
            e.Handled = true;
        }

        private void IconAreaGrid_MouseMove(object sender, WpfMouseEventArgs e)
        {
            if (!_isSelecting || e.LeftButton != MouseButtonState.Pressed) return;

            var currentPoint = e.GetPosition(this);
            var screenCurrent = PointToScreen(currentPoint);
            var screenStart = PointToScreen(_selectionStartPoint);

            var sx = Math.Min(screenCurrent.X, screenStart.X);
            var sy = Math.Min(screenCurrent.Y, screenStart.Y);
            var sw = Math.Abs(screenCurrent.X - screenStart.X);
            var sh = Math.Abs(screenCurrent.Y - screenStart.Y);

            var screenSelectionRect = new Rect(sx, sy, sw, sh);

            _selectionOverlay?.UpdateSelectionRect(screenSelectionRect);

            var app = (App)System.Windows.Application.Current;
            foreach (var win in app.OpenWindows)
            {
                win.UpdateSelectionFromScreenRect(screenSelectionRect);
            }
        }

        private void IconAreaGrid_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_isSelecting)
            {
                _isSelecting = false;

                if (_selectionOverlay != null)
                {
                    _selectionOverlay.Close();
                    _selectionOverlay = null;
                }

                IconAreaGrid.ReleaseMouseCapture();
                e.Handled = true;
            }
        }

        public void UpdateSelectionFromScreenRect(Rect screenSelectionRect)
        {
            if (!IsVisible)
            {
                foreach (var item in ItemViewModels) item.IsSelected = false;
                return;
            }

            foreach (var item in ItemViewModels)
            {
                // Item-Koordinaten beziehen sich auf den Icon-Canvas (unterhalb von Titelleiste/Rahmen,
                // ggf. gescrollt) - daher über den Canvas in Fensterkoordinaten übersetzen.
                var topLeft = IconsItemsControl.PointToScreen(new WpfPoint(item.X, item.Y));
                var bottomRight = IconsItemsControl.PointToScreen(new WpfPoint(item.X + ActiveItemWidth, item.Y + ActiveItemHeight));
                var itemScreenRect = new Rect(topLeft, bottomRight);

                item.IsSelected = screenSelectionRect.IntersectsWith(itemScreenRect);
            }
        }

        public void ClearSelection()
        {
            foreach (var item in ItemViewModels)
            {
                item.IsSelected = false;
            }
        }

        /// <summary>
        /// Wie auf dem Explorer-Desktop gibt es nur eine Auswahl: hebt sie in allen Shades auf (außer in keep).
        /// </summary>
        public static void ClearSelectionInAllShades(ShadeWindow? keep = null)
        {
            if (System.Windows.Application.Current is not App app) return;
            foreach (var win in app.OpenWindows)
            {
                if (win != keep) win.ClearSelection();
            }
        }

        public void ApplyVisualChanges()
        {
            // Ohne Titelleiste gibt es keinen Ausroll-Button mehr - eingerollten Shade daher ausrollen
            if (Shade.TitleBarMode == 0 && Shade.IsRolledUp)
            {
                Shade.IsRolledUp = false;
                Height = Shade.ExpandedHeight > 40 ? Shade.ExpandedHeight : 200;
            }

            Title = Shade.Title;
            // Kontur, Farben, Rahmen, Schatten und Sichtbarkeiten sind im XAML gebunden – die
            // PropertyChanged-Meldungen unten aktualisieren sie. Nicht zusätzlich per Code setzen:
            // ein lokaler Wert ersetzt die Bindung, danach käme keine Änderung mehr an.
            ApplyFadeOnHover();
            ApplyWindowPlacementLevel();

            OnPropertyChangedRaise(nameof(BackgroundBrush));
            OnPropertyChangedRaise(nameof(ShadeBorderBrush));
            OnPropertyChangedRaise(nameof(ActiveCornerRadius));
            OnPropertyChangedRaise(nameof(ActiveBorderThickness));
            OnPropertyChangedRaise(nameof(ActiveBorderThicknessDouble));
            OnPropertyChangedRaise(nameof(ActiveShapeGeometry));
            OnPropertyChangedRaise(nameof(IsCustomShapeActive));
            OnPropertyChangedRaise(nameof(ShapePathVisibility));
            OnPropertyChangedRaise(nameof(MainBorderBackgroundBrush));
            OnPropertyChangedRaise(nameof(MainBorderBorderBrush));
            OnPropertyChangedRaise(nameof(MainBorderThickness));
            OnPropertyChangedRaise(nameof(MainBorderDropShadow));
            OnPropertyChangedRaise(nameof(ActiveOpacityMask));
            OnPropertyChangedRaise(nameof(ActiveDropShadow));
            OnPropertyChangedRaise(nameof(TitleBarVisibility));
            OnPropertyChangedRaise(nameof(ResizeGripVisibility));
            OnPropertyChangedRaise(nameof(ActiveIconScale));
            OnPropertyChangedRaise(nameof(ActiveIconSize));
            OnPropertyChangedRaise(nameof(ActiveItemWidth));
            OnPropertyChangedRaise(nameof(ActiveItemHeight));
            OnPropertyChangedRaise(nameof(ActiveCellWidth));
            OnPropertyChangedRaise(nameof(ActiveFontSize));
            OnPropertyChangedRaise(nameof(ActiveLabelVisibility));
            OnPropertyChangedRaise(nameof(ActiveTitleFontSize));
            OnPropertyChangedRaise(nameof(ActiveTitleFontFamily));
            OnPropertyChangedRaise(nameof(ActiveItemFontFamily));
            OnPropertyChangedRaise(nameof(ActiveIconOpacity));
            OnPropertyChangedRaise(nameof(ActiveIconEffect));
            OnPropertyChangedRaise(nameof(ActiveTitleTextColorBrush));
            OnPropertyChangedRaise(nameof(ActiveItemTextColorBrush));
            OnPropertyChangedRaise(nameof(ActiveTextMaxWidth));
            OnPropertyChangedRaise(nameof(ActiveTextMaxHeight));
            OnPropertyChangedRaise(nameof(ActiveItemCursor));
            OnPropertyChangedRaise(nameof(ContentHeight));

            // Misst bei aktivem Modus neu bzw. verwirft die Laufzeitfarben nach dem Ausschalten
            UpdateChameleonColors();

            SettingsChanged?.Invoke();
        }

        /// <summary>
        /// Plant eine Chamäleon-Messung. Beim Verschieben feuert LocationChanged pro Pixel -
        /// gemessen wird erst, wenn 200 ms lang keine weitere Anforderung kam.
        /// </summary>
        public void UpdateChameleonColors()
        {
            if (!Shade.EnableChameleonMode)
            {
                if (_chameleonColors != null)
                {
                    _chameleonColors = null;
                    RefreshColorBrushes();
                }
                return;
            }

            if (_chameleonTimer == null)
            {
                _chameleonTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
                _chameleonTimer.Tick += (s, e) =>
                {
                    _chameleonTimer.Stop();
                    SampleChameleonColorsNow();
                };
            }
            _chameleonTimer.Stop();
            _chameleonTimer.Start();
        }

        private void SampleChameleonColorsNow()
        {
            if (!Shade.EnableChameleonMode || !IsVisible) return;

            try
            {
                var bounds = ScreenGeometry.GetPhysicalBounds(this);
                var colors = ChameleonService.SampleAdaptiveColors(bounds.X, bounds.Y, bounds.Width, bounds.Height);
                _chameleonColors = (colors.backgroundHex, colors.borderHex, colors.titleTextHex, colors.itemTextHex);
                RefreshColorBrushes();
            }
            catch { }
        }

        private void RefreshColorBrushes()
        {
            OnPropertyChangedRaise(nameof(BackgroundBrush));
            OnPropertyChangedRaise(nameof(ShadeBorderBrush));
            OnPropertyChangedRaise(nameof(MainBorderBackgroundBrush));
            OnPropertyChangedRaise(nameof(MainBorderBorderBrush));
            OnPropertyChangedRaise(nameof(ActiveTitleTextColorBrush));
            OnPropertyChangedRaise(nameof(ActiveItemTextColorBrush));
        }
    }
}
