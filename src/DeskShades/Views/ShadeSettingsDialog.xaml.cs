using System.Windows;
using System.Windows.Controls;
using DeskShades.Models;
using DeskShades.Services;
using WpfColor = System.Windows.Media.Color;
using WpfColors = System.Windows.Media.Colors;
using WpfColorConverter = System.Windows.Media.ColorConverter;
using WpfSolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace DeskShades.Views
{
    public partial class ShadeSettingsDialog : ThemedWindow
    {
        public ShadeModel Shade { get; }
        public double OpacityPercent { get; set; }
        public double BorderOpacityPercent { get; set; }
        public double IconScalePercent { get; set; }
        public double ShadowOpacityPercent { get; set; }

        private byte _baseR = 40;
        private byte _baseG = 6;
        private byte _baseB = 6;

        private byte _borderR = 255;
        private byte _borderG = 68;
        private byte _borderB = 68;
        private double _borderHue = 0;
        private double _borderSat = 80;
        private double _borderInt = 90;


        // Während des Aufbaus lösen die Slider-Initialisierungen ValueChanged aus; die Handler dürfen
        // dann nichts übernehmen, sonst landen XAML-Standardwerte in der Rahmenfarbe.
        private bool _isInitializing = true;
        private bool _borderColorChanged = false;

        // Viele Controls sind direkt (TwoWay) an das Modell gebunden. Damit "Abbrechen" wirklich
        // verwirft, wird der Ausgangszustand gesichert und beim Schließen ohne Speichern zurückgeschrieben.
        /// <summary>Eigenschaften, die nicht über Dialoge geändert werden (Position/Größe, Identität, Kompatibilität).</summary>
        public static readonly string[] NonDialogProperties =
        {
            nameof(ShadeModel.Id), nameof(ShadeModel.X), nameof(ShadeModel.Y), nameof(ShadeModel.Width), nameof(ShadeModel.Height),
            nameof(ShadeModel.IsRolledUp), nameof(ShadeModel.ExpandedHeight), nameof(ShadeModel.ActiveTabIndex),
            nameof(ShadeModel.FontFamilyName),
            // Wird per Fernsteuerung geändert, auch während ein Dialog offen ist – „Abbrechen“ darf es nicht zurücksetzen
            nameof(ShadeModel.HiddenOverride)
        };
        // Stand für "Abbrechen": beim Öffnen, nach "Anwenden" neu gesetzt
        private PropertySnapshot _originalValues;

        /// <summary>"Anwenden": Einstellungen sind ins Modell übernommen, das Fenster bleibt offen.</summary>
        public event Action? Applied;

        public AppSettings? Settings { get; }

        public ShadeSettingsDialog(ShadeModel shade, AppSettings? settings = null)
        {
            Shade = shade;
            Settings = settings;
            _originalValues = new PropertySnapshot(shade, NonDialogProperties);

            IconScalePercent = Math.Round((shade.IconScale > 0 ? shade.IconScale : 1.0) * 100);
            ShadowOpacityPercent = Math.Round(Math.Clamp(shade.ShadowOpacity, 0.0, 1.0) * 100);

            // Transparenz & Basisfarbe aus Hex extrahieren
            try
            {
                var color = (WpfColor)WpfColorConverter.ConvertFromString(shade.BackgroundColorHex);
                OpacityPercent = Math.Round((color.A / 255.0) * 100);
                _baseR = color.R;
                _baseG = color.G;
                _baseB = color.B;
            }
            catch
            {
                OpacityPercent = 55;
            }

            // Rahmenfarbe & Rahmen-Transparenz extrahieren
            try
            {
                var borderColor = (WpfColor)WpfColorConverter.ConvertFromString(shade.BorderColorHex);
                ColorHelper.ToHsv(borderColor, out _borderHue, out _borderSat, out _borderInt, out double bOp);
                BorderOpacityPercent = bOp;
                _borderR = borderColor.R;
                _borderG = borderColor.G;
                _borderB = borderColor.B;
            }
            catch
            {
                BorderOpacityPercent = 50;
                _borderHue = 0;
                _borderSat = 80;
                _borderInt = 90;
            }

            DataContext = this;
            InitializeComponent();
            WindowPlacementService.ApplyAppIcon(this);

            AutoOrgCheck.IsChecked = Settings != null ? FileRoutingService.GetMainInbox(Settings.Shades) == shade : shade.IsAutoOrganizer;

            if (BorderHueSlider != null) BorderHueSlider.Value = _borderHue;
            if (BorderSaturationSlider != null) BorderSaturationSlider.Value = _borderSat;
            if (BorderIntensitySlider != null) BorderIntensitySlider.Value = _borderInt;
            if (BorderOpacitySlider != null) BorderOpacitySlider.Value = BorderOpacityPercent;

            if (DockGapBox != null && Settings != null)
            {
                DockGapBox.Text = Settings.DockMarginGap.ToString("0");
            }

            if (TitleModeCombo != null)
            {
                TitleModeCombo.SelectedIndex = shade.TitleBarMode switch
                {
                    0 => 2, // Nie
                    1 => 1, // Mouse-Over
                    _ => 0  // Immer
                };
            }

            UpdateColorPreview();
            UpdateBorderColorPreview();
            UpdateShadowColorPreview();
            InitShapeList();
            InitFontFamilies();

            _isInitializing = false;
        }

        protected override void OnClosed(EventArgs e)
        {
            if (DialogResult != true)
            {
                _originalValues.Restore();
            }
            base.OnClosed(e);
        }

        private void InitFontFamilies()
        {
            if (TitleFontFamilyCombo != null)
            {
                FontListProvider.Fill(TitleFontFamilyCombo, Shade.TitleFontFamilyName ?? Shade.FontFamilyName);
            }

            if (ItemFontFamilyCombo != null)
            {
                FontListProvider.Fill(ItemFontFamilyCombo, Shade.ItemFontFamilyName ?? Shade.FontFamilyName);
            }

            if (IconOpacitySlider != null)
            {
                IconOpacitySlider.Value = Math.Clamp((Shade.IconOpacity > 0 ? Shade.IconOpacity : 1.0) * 100.0, 10, 100);
            }

            UpdateTextColorsPreview();
            UpdateIconTintPreview();
        }

        /// <summary>Eine Kachel der Formauswahl: Name, Vorschau-Geometrie und gemeinsamer Pinsel in Shade-Farbe.</summary>
        public class ShapeItem
        {
            public string DisplayName { get; set; } = string.Empty;
            public string? RelativePath { get; set; }
            public System.Windows.Media.Geometry? Preview { get; set; }
            public WpfSolidColorBrush? Fill { get; set; }
        }

        // Alle Vorschauen teilen sich diesen Pinsel – ändert sich die Farbe, färben sich alle Kacheln mit um
        private readonly WpfSolidColorBrush _shapePreviewFill = new(WpfColor.FromRgb(0x80, 0x80, 0x80));

        // Standardform (abgerundetes Rechteck) im selben 512er-Raster wie die eingebauten Formen
        private static readonly System.Windows.Media.Geometry DefaultShapePreview = CreateDefaultShapePreview();

        private static System.Windows.Media.Geometry CreateDefaultShapePreview()
        {
            var geometry = new System.Windows.Media.RectangleGeometry(new Rect(8, 60, 496, 392), 40, 40);
            geometry.Freeze();
            return geometry;
        }

        private void InitShapeList()
        {
            if (ShapeList == null) return;

            var items = ShapeService.GetAvailableShapes().Select(s => new ShapeItem
            {
                DisplayName = s.DisplayName,
                RelativePath = s.RelativePath
            }).ToList();

            // Falls ein benutzerdefinierter Pfad außerhalb des shapes-Ordners gesetzt ist
            if (!string.IsNullOrWhiteSpace(Shade.CustomShapePath) && !items.Any(i => string.Equals(i.RelativePath, Shade.CustomShapePath, StringComparison.OrdinalIgnoreCase)))
            {
                items.Add(new ShapeItem
                {
                    DisplayName = LocalizationService.Instance.Format("Shape_CustomPrefix", System.IO.Path.GetFileNameWithoutExtension(Shade.CustomShapePath)),
                    RelativePath = Shade.CustomShapePath
                });
            }

            foreach (var item in items)
            {
                item.Preview = string.IsNullOrEmpty(item.RelativePath)
                    ? DefaultShapePreview
                    : ShapeService.GetShapeGeometry(item.RelativePath) ?? DefaultShapePreview;
                item.Fill = _shapePreviewFill;
            }
            UpdateShapePreviewFill();

            ShapeList.ItemsSource = items;
            var selected = items.FirstOrDefault(i => string.Equals(i.RelativePath, Shade.CustomShapePath, StringComparison.OrdinalIgnoreCase)) ?? items[0];
            ShapeList.SelectedItem = selected;
        }

        private void ShapeList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ShapeList?.SelectedItem is ShapeItem item)
            {
                Shade.CustomShapePath = item.RelativePath;
            }
        }

        /// <summary>Vorschauen in der Grundfarbe des Shades; zu dunkle Farben aufhellen, damit die Form sichtbar bleibt.</summary>
        private void UpdateShapePreviewFill()
        {
            byte Lift(byte c) => (byte)Math.Max((int)c, 70);
            _shapePreviewFill.Color = WpfColor.FromRgb(Lift(_baseR), Lift(_baseG), Lift(_baseB));
        }

        private void BrowseShape_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = LocalizationService.Instance.Get("Shape_BrowseTitle"),
                Filter = LocalizationService.Instance.Get("Shape_BrowseFilter")
            };

            if (dlg.ShowDialog() == true)
            {
                Shade.CustomShapePath = dlg.FileName;
                InitShapeList();
            }
        }

        private void UpdateColorPreview()
        {
            UpdateShapePreviewFill();
            if (ColorPreviewBorder != null)
            {
                ColorPreviewBorder.Background = new WpfSolidColorBrush(WpfColor.FromRgb(_baseR, _baseG, _baseB));
            }
        }

        private void UpdateBorderColorPreview()
        {
            if (BorderColorPreview != null)
            {
                var color = ColorHelper.FromHsv(_borderHue, _borderSat, _borderInt, BorderOpacityPercent);
                BorderColorPreview.Background = new WpfSolidColorBrush(color);
            }
        }

        private void UpdateShadowColorPreview()
        {
            if (ShadowColorPreview != null)
            {
                try
                {
                    var color = ColorHelper.HexToColor(Shade.ShadowColorHex, WpfColors.Black);
                    ShadowColorPreview.Background = new WpfSolidColorBrush(color);
                }
                catch
                {
                    ShadowColorPreview.Background = new WpfSolidColorBrush(WpfColors.Black);
                }
            }
        }

        private void BorderColorSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isInitializing) return;
            if (BorderHueSlider == null || BorderSaturationSlider == null || BorderIntensitySlider == null || BorderOpacitySlider == null)
                return;

            _borderColorChanged = true;
            _borderHue = BorderHueSlider.Value;
            _borderSat = BorderSaturationSlider.Value;
            _borderInt = BorderIntensitySlider.Value;
            BorderOpacityPercent = BorderOpacitySlider.Value;

            var color = ColorHelper.FromHsv(_borderHue, _borderSat, _borderInt, BorderOpacityPercent);
            _borderR = color.R;
            _borderG = color.G;
            _borderB = color.B;

            UpdateBorderColorPreview();
        }

        private void SetBorderColorFromRgb(byte r, byte g, byte b)
        {
            _borderColorChanged = true;
            _borderR = r; _borderG = g; _borderB = b;
            var c = WpfColor.FromArgb(255, r, g, b);
            ColorHelper.ToHsv(c, out _borderHue, out _borderSat, out _borderInt, out _);

            if (BorderHueSlider != null) BorderHueSlider.Value = _borderHue;
            if (BorderSaturationSlider != null) BorderSaturationSlider.Value = _borderSat;
            if (BorderIntensitySlider != null) BorderIntensitySlider.Value = _borderInt;

            UpdateBorderColorPreview();
        }

        private void BorderPresetRed_Click(object sender, RoutedEventArgs e) => SetBorderColorFromRgb(255, 68, 68);
        private void BorderPresetBlue_Click(object sender, RoutedEventArgs e) => SetBorderColorFromRgb(68, 136, 255);
        private void BorderPresetGreen_Click(object sender, RoutedEventArgs e) => SetBorderColorFromRgb(68, 255, 136);
        private void BorderPresetPurple_Click(object sender, RoutedEventArgs e) => SetBorderColorFromRgb(170, 68, 255);
        private void BorderPresetOrange_Click(object sender, RoutedEventArgs e) => SetBorderColorFromRgb(255, 170, 68);
        private void BorderPresetWhite_Click(object sender, RoutedEventArgs e) => SetBorderColorFromRgb(240, 240, 240);
        private void BorderPresetDark_Click(object sender, RoutedEventArgs e) => SetBorderColorFromRgb(60, 60, 60);

        private void DirPreset_BottomRight(object sender, RoutedEventArgs e) => SetShadowAngle(315);
        private void DirPreset_BottomLeft(object sender, RoutedEventArgs e) => SetShadowAngle(225);
        private void DirPreset_TopRight(object sender, RoutedEventArgs e) => SetShadowAngle(45);
        private void DirPreset_TopLeft(object sender, RoutedEventArgs e) => SetShadowAngle(135);
        private void DirPreset_Bottom(object sender, RoutedEventArgs e) => SetShadowAngle(270);

        private void SetShadowAngle(double angle)
        {
            if (ShadowDirectionSlider != null) ShadowDirectionSlider.Value = angle;
        }

        private void ScalePreset50_Click(object sender, RoutedEventArgs e) { IconScalePercent = 50; if (IconScaleSlider != null) IconScaleSlider.Value = 50; }
        private void ScalePreset100_Click(object sender, RoutedEventArgs e) { IconScalePercent = 100; if (IconScaleSlider != null) IconScaleSlider.Value = 100; }
        private void ScalePreset150_Click(object sender, RoutedEventArgs e) { IconScalePercent = 150; if (IconScaleSlider != null) IconScaleSlider.Value = 150; }
        private void ScalePreset200_Click(object sender, RoutedEventArgs e) { IconScalePercent = 200; if (IconScaleSlider != null) IconScaleSlider.Value = 200; }
        private void ScalePreset300_Click(object sender, RoutedEventArgs e) { IconScalePercent = 300; if (IconScaleSlider != null) IconScaleSlider.Value = 300; }

        private void PresetRed_Click(object sender, RoutedEventArgs e)
        {
            _baseR = 40; _baseG = 6; _baseB = 6;
            SetBorderColorFromRgb(255, 68, 68);
            UpdateColorPreview();
        }

        private void PresetDark_Click(object sender, RoutedEventArgs e)
        {
            _baseR = 20; _baseG = 20; _baseB = 20;
            SetBorderColorFromRgb(136, 136, 136);
            UpdateColorPreview();
        }

        private void PresetNavy_Click(object sender, RoutedEventArgs e)
        {
            _baseR = 8; _baseG = 20; _baseB = 40;
            SetBorderColorFromRgb(68, 136, 255);
            UpdateColorPreview();
        }

        private void PresetGreen_Click(object sender, RoutedEventArgs e)
        {
            _baseR = 8; _baseG = 35; _baseB = 16;
            SetBorderColorFromRgb(68, 255, 136);
            UpdateColorPreview();
        }

        private void PresetPurple_Click(object sender, RoutedEventArgs e)
        {
            _baseR = 35; _baseG = 8; _baseB = 38;
            SetBorderColorFromRgb(170, 68, 255);
            UpdateColorPreview();
        }

        private void PresetOrange_Click(object sender, RoutedEventArgs e)
        {
            _baseR = 45; _baseG = 20; _baseB = 8;
            SetBorderColorFromRgb(255, 170, 68);
            UpdateColorPreview();
        }

        private void OpenBorderColorPicker_Click(object sender, RoutedEventArgs e)
        {
            using var colorDialog = new ColorDialog
            {
                Color = System.Drawing.Color.FromArgb(_borderR, _borderG, _borderB),
                FullOpen = true
            };

            if (colorDialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                SetBorderColorFromRgb(colorDialog.Color.R, colorDialog.Color.G, colorDialog.Color.B);
            }
        }

        private void OpenShadowColorPicker_Click(object sender, RoutedEventArgs e)
        {
            var curColor = ColorHelper.HexToColor(Shade.ShadowColorHex, WpfColors.Black);
            using var colorDialog = new ColorDialog
            {
                Color = System.Drawing.Color.FromArgb(curColor.R, curColor.G, curColor.B),
                FullOpen = true
            };

            if (colorDialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                Shade.ShadowColorHex = $"#{colorDialog.Color.R:X2}{colorDialog.Color.G:X2}{colorDialog.Color.B:X2}";
                UpdateShadowColorPreview();
            }
        }

        private void OpenColorPicker_Click(object sender, RoutedEventArgs e)
        {
            using var colorDialog = new ColorDialog
            {
                Color = System.Drawing.Color.FromArgb(_baseR, _baseG, _baseB),
                FullOpen = true
            };

            if (colorDialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                _baseR = colorDialog.Color.R;
                _baseG = colorDialog.Color.G;
                _baseB = colorDialog.Color.B;

                byte bR = (byte)Math.Min(255, _baseR + 50);
                byte bG = (byte)Math.Min(255, _baseG + 50);
                byte bB = (byte)Math.Min(255, _baseB + 50);
                SetBorderColorFromRgb(bR, bG, bB);

                UpdateColorPreview();
            }
        }

        private void ScreenEyeDropper_Click(object sender, RoutedEventArgs e)
        {
            ScreenColorPickerService.PickColor(color =>
            {
                if (color.HasValue)
                {
                    _baseR = color.Value.R;
                    _baseG = color.Value.G;
                    _baseB = color.Value.B;

                    byte bR = (byte)Math.Min(255, _baseR + 50);
                    byte bG = (byte)Math.Min(255, _baseG + 50);
                    byte bB = (byte)Math.Min(255, _baseB + 50);
                    SetBorderColorFromRgb(bR, bG, bB);

                    UpdateColorPreview();
                }
            });
        }

        private void UpdateTextColorsPreview()
        {
            if (TitleTextColorPreview != null)
            {
                TitleTextColorPreview.Background = new WpfSolidColorBrush(ColorHelper.HexToColor(Shade.TitleTextColorHex ?? "#E0E0E0", WpfColor.FromRgb(224, 224, 224)));
            }
            if (ItemTextColorPreview != null)
            {
                ItemTextColorPreview.Background = new WpfSolidColorBrush(ColorHelper.HexToColor(Shade.ItemTextColorHex ?? "#F0F0F0", WpfColor.FromRgb(240, 240, 240)));
            }
        }

        private void UpdateIconTintPreview()
        {
            if (IconTintColorPreview != null)
            {
                if (string.IsNullOrWhiteSpace(Shade.IconTintColorHex))
                {
                    IconTintColorPreview.Background = System.Windows.Media.Brushes.Transparent;
                }
                else
                {
                    IconTintColorPreview.Background = new WpfSolidColorBrush(ColorHelper.HexToColor(Shade.IconTintColorHex, WpfColors.Transparent));
                }
            }
        }

        private void TitleTextColor_Click(object sender, RoutedEventArgs e)
        {
            using var colorDialog = new ColorDialog
            {
                AllowFullOpen = true,
                FullOpen = true
            };

            if (colorDialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                Shade.TitleTextColorHex = $"#{colorDialog.Color.R:X2}{colorDialog.Color.G:X2}{colorDialog.Color.B:X2}";
                UpdateTextColorsPreview();
            }
        }

        private void ItemTextColor_Click(object sender, RoutedEventArgs e)
        {
            using var colorDialog = new ColorDialog
            {
                AllowFullOpen = true,
                FullOpen = true
            };

            if (colorDialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                Shade.ItemTextColorHex = $"#{colorDialog.Color.R:X2}{colorDialog.Color.G:X2}{colorDialog.Color.B:X2}";
                UpdateTextColorsPreview();
            }
        }

        private void IconTintPresetOriginal_Click(object sender, RoutedEventArgs e)
        {
            Shade.IconTintColorHex = null;
            UpdateIconTintPreview();
        }

        private void IconTintPresetRed_Click(object sender, RoutedEventArgs e)
        {
            Shade.IconTintColorHex = "#EB0000";
            UpdateIconTintPreview();
        }

        private void IconTintPresetWhite_Click(object sender, RoutedEventArgs e)
        {
            Shade.IconTintColorHex = "#FFFFFF";
            UpdateIconTintPreview();
        }

        private void IconTintPresetCyan_Click(object sender, RoutedEventArgs e)
        {
            Shade.IconTintColorHex = "#00F0FF";
            UpdateIconTintPreview();
        }

        private void IconTintPresetGreen_Click(object sender, RoutedEventArgs e)
        {
            Shade.IconTintColorHex = "#00FF66";
            UpdateIconTintPreview();
        }

        private void IconTintPresetGold_Click(object sender, RoutedEventArgs e)
        {
            Shade.IconTintColorHex = "#FFCC00";
            UpdateIconTintPreview();
        }

        private void IconTintColorPicker_Click(object sender, RoutedEventArgs e)
        {
            using var colorDialog = new ColorDialog
            {
                AllowFullOpen = true,
                FullOpen = true
            };

            if (colorDialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                Shade.IconTintColorHex = $"#{colorDialog.Color.R:X2}{colorDialog.Color.G:X2}{colorDialog.Color.B:X2}";
                UpdateIconTintPreview();
            }
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            CommitToModel();
            DialogResult = true;
        }

        private void Apply_Click(object sender, RoutedEventArgs e)
        {
            CommitToModel();
            _originalValues = new PropertySnapshot(Shade, NonDialogProperties);
            Applied?.Invoke();
        }

        /// <summary>Überträgt die Eingaben ins Modell (Speichern und Anwenden).</summary>
        private void CommitToModel()
        {
            Shade.Title = TitleBox.Text;
            
            if (TitleModeCombo != null)
            {
                Shade.TitleBarMode = TitleModeCombo.SelectedIndex switch
                {
                    1 => 1, // Mouse-Over
                    2 => 0, // Nie
                    _ => 2  // Immer
                };
                Shade.ShowTitleBar = (Shade.TitleBarMode != 0);
            }

            // Getrennte Typografie
            if (TitleFontFamilyCombo != null && TitleFontFamilyCombo.SelectedIndex >= 0)
            {
                Shade.TitleFontFamilyName = FontListProvider.GetSelectedFont(TitleFontFamilyCombo);
            }
            if (TitleFontSizeSlider != null)
            {
                Shade.TitleFontSize = Math.Clamp(Math.Round(TitleFontSizeSlider.Value), 9, 22);
            }

            if (ItemFontFamilyCombo != null && ItemFontFamilyCombo.SelectedIndex >= 0)
            {
                Shade.ItemFontFamilyName = FontListProvider.GetSelectedFont(ItemFontFamilyCombo);
            }
            if (ItemFontSizeSlider != null)
            {
                Shade.ItemFontSize = Math.Clamp(Math.Round(ItemFontSizeSlider.Value), 8, 18);
            }

            if (IconOpacitySlider != null)
            {
                Shade.IconOpacity = Math.Clamp(IconOpacitySlider.Value / 100.0, 0.1, 1.0);
            }

            Shade.HideShortcutArrows = HideShortcutArrowsCheck.IsChecked ?? false;
            Shade.ShowItemLabels = ShowItemLabelsCheck.IsChecked ?? true;
            Shade.EnableChameleonMode = ChameleonCheck.IsChecked ?? false;

            Shade.IconScale = Math.Clamp(IconScalePercent / 100.0, 0.5, 3.0);
            Shade.SingleClickLaunch = SingleClickCheck.IsChecked ?? false;
            Shade.ShowBorder = ShowBorderCheck.IsChecked ?? true;
            Shade.ShowRoundedCorners = ShowRoundedCheck.IsChecked ?? true;
            Shade.ChamferedCorners = ChamferCheck.IsChecked ?? false;
            Shade.ShowResizeGrip = ShowResizeGripCheck.IsChecked ?? true;
            Shade.IsAlwaysOnTop = AlwaysOnTopCheck.IsChecked ?? false;
            Shade.ExcludeFromQuickHide = ExcludeQuickHideCheck.IsChecked ?? false;

            if (BorderThicknessSlider != null)
            {
                Shade.BorderThickness = Math.Clamp(Math.Round(BorderThicknessSlider.Value), 1, 8);
            }

            // Nur neu berechnen, wenn der Rahmen geändert wurde - die HSV-Rundung würde die Farbe
            // sonst bei jedem Speichern leicht verschieben.
            if (_borderColorChanged)
            {
                var finalBorderColor = ColorHelper.FromHsv(_borderHue, _borderSat, _borderInt, BorderOpacityPercent);
                Shade.BorderColorHex = $"#{finalBorderColor.A:X2}{finalBorderColor.R:X2}{finalBorderColor.G:X2}{finalBorderColor.B:X2}";
            }

            Shade.EnableShadow = EnableShadowCheck.IsChecked ?? true;
            if (ShadowDirectionSlider != null)
            {
                Shade.ShadowDirection = Math.Clamp(Math.Round(ShadowDirectionSlider.Value), 0, 360);
            }
            if (ShadowDepthSlider != null)
            {
                Shade.ShadowDepth = Math.Clamp(Math.Round(ShadowDepthSlider.Value), 0, 50);
            }
            if (ShadowBlurSlider != null)
            {
                Shade.ShadowBlurRadius = Math.Clamp(Math.Round(ShadowBlurSlider.Value), 0, 50);
            }
            if (ShadowOpacitySlider != null)
            {
                Shade.ShadowOpacity = Math.Clamp(ShadowOpacitySlider.Value / 100.0, 0.0, 1.0);
            }

            if (Settings != null && double.TryParse(DockGapBox.Text, out double gap))
            {
                Settings.DockMarginGap = Math.Clamp(gap, 0, 100); // gleicher Bereich wie im Einstellungsfenster
            }

            // Haupt-Inbox gibt es nur einmal: Häkchen macht diesen Shade dazu, Entfernen nur, wenn er es war
            bool wantInbox = AutoOrgCheck.IsChecked ?? false;
            if (Settings != null)
            {
                bool isInbox = FileRoutingService.GetMainInbox(Settings.Shades) == Shade;
                if (wantInbox) FileRoutingService.SetMainInbox(Settings.Shades, Shade);
                else if (isInbox) FileRoutingService.SetMainInbox(Settings.Shades, null);
            }
            else
            {
                Shade.IsAutoOrganizer = wantInbox;
            }
            Shade.AutoOrganizeExtensions = AutoOrganizeRulesBox?.Text?.Trim();
            Shade.ActiveTab.AutoOrganizeRules = Shade.AutoOrganizeExtensions;

            byte alpha = (byte)Math.Clamp((OpacityPercent / 100.0) * 255, 10, 255);
            Shade.BackgroundColorHex = $"#{alpha:X2}{_baseR:X2}{_baseG:X2}{_baseB:X2}";
        }

        private void AppendRule(string rule)
        {
            if (AutoOrganizeRulesBox == null) return;
            var current = AutoOrganizeRulesBox.Text.Trim();
            if (string.IsNullOrEmpty(current))
            {
                AutoOrganizeRulesBox.Text = rule;
            }
            else if (!current.Contains(rule, StringComparison.OrdinalIgnoreCase))
            {
                AutoOrganizeRulesBox.Text = current + ";" + rule;
            }
        }

        private void AddCategoryRule_Documents(object sender, RoutedEventArgs e) => AppendRule("Category:Documents");
        private void AddCategoryRule_Images(object sender, RoutedEventArgs e) => AppendRule("Category:Images");
        private void AddCategoryRule_Media(object sender, RoutedEventArgs e) => AppendRule("Category:Media");
        private void AddCategoryRule_Installers(object sender, RoutedEventArgs e) => AppendRule("Category:Installers");
        private void AddCategoryRule_Archives(object sender, RoutedEventArgs e) => AppendRule("Category:Archives");
        private void AddCategoryRule_Web(object sender, RoutedEventArgs e) => AppendRule("Category:Web;steam://rungameid/");
        private void AddCategoryRule_Shortcuts(object sender, RoutedEventArgs e) => AppendRule("Category:Shortcuts");
        private void AddCategoryRule_Folders(object sender, RoutedEventArgs e) => AppendRule("Category:Folders");

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }
    }
}
