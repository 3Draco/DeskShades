using System.Windows;
using System.Windows.Controls;
using DeskShades.Models;
using DeskShades.Services;
using WpfColor = System.Windows.Media.Color;
using WpfSolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace DeskShades.Views
{
    public partial class GlobalSettingsWindow
    {

        private void InitAppearancePage()
        {
            LoadSelectedShadeAppearance();
        }

        private ShadeModel? GetSelectedTargetShade()
        {
            if (ShadeTargetComboBox?.SelectedItem is ShadeTargetItem item)
            {
                return item.Shade;
            }
            return null;
        }

        private void ShadeTargetComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingUi) return;
            LoadSelectedShadeAppearance();
        }

        private void LoadSelectedShadeAppearance()
        {
            if (SliderOpacity == null || SliderIntensity == null || SliderHue == null || SliderSaturation == null)
                return;

            var prevUpdating = _isUpdatingUi;
            _isUpdatingUi = true;
            try
            {
                var shade = GetSelectedTargetShade() ?? Settings.Shades.FirstOrDefault();
                string hexColor = shade?.BackgroundColorHex ?? "#88330505";
                string borderHex = shade?.BorderColorHex ?? "#44FF4444";
                double borderThickness = shade?.BorderThickness ?? 1.0;
                bool enableShadow = shade?.EnableShadow ?? true;
                double shadowBlur = shade?.ShadowBlurRadius ?? 14;
                double shadowDepth = shade?.ShadowDepth ?? 5;
                double shadowDir = shade?.ShadowDirection ?? 315;
                double shadowOpacity = shade?.ShadowOpacity ?? 0.55;
                string shadowColorHex = shade?.ShadowColorHex ?? "#000000";

                int titleMode = shade?.TitleBarMode ?? 2;
                bool showBorder = shade?.ShowBorder ?? true;
                bool rounded = shade?.ShowRoundedCorners ?? true;
                bool chamfered = shade?.ChamferedCorners ?? false;
                bool fade = shade?.FadeOnHover ?? false;

                var color = ColorHelper.HexToColor(hexColor, WpfColor.FromArgb(136, 51, 5, 5));
                ColorHelper.ToHsv(color, out double hue, out double saturation, out double intensity, out double opacity);

                var borderColor = ColorHelper.HexToColor(borderHex, WpfColor.FromArgb(70, 255, 70, 70));
                ColorHelper.ToHsv(borderColor, out double bHue, out double bSat, out double bInt, out double bOp);

                SliderOpacity.Value = opacity;
                SliderIntensity.Value = intensity;
                SliderHue.Value = hue;
                SliderSaturation.Value = saturation;

                if (RadioTitleNever != null) RadioTitleNever.IsChecked = (titleMode == 0);
                if (RadioTitleHover != null) RadioTitleHover.IsChecked = (titleMode == 1);
                if (RadioTitleAlways != null) RadioTitleAlways.IsChecked = (titleMode == 2);

                if (CheckShowBorder != null) CheckShowBorder.IsChecked = showBorder;
                if (CheckRoundedCorners != null) CheckRoundedCorners.IsChecked = rounded;
                if (CheckChamferCorners != null) CheckChamferCorners.IsChecked = chamfered;
                if (CheckFadeOnHover != null) CheckFadeOnHover.IsChecked = fade;

                if (SliderBorderThickness != null) SliderBorderThickness.Value = borderThickness;
                if (SliderBorderOpacity != null) SliderBorderOpacity.Value = bOp;
                if (SliderBorderHue != null) SliderBorderHue.Value = bHue;
                if (SliderBorderSaturation != null) SliderBorderSaturation.Value = bSat;
                if (SliderBorderIntensity != null) SliderBorderIntensity.Value = bInt;

                if (CheckEnableShadow != null) CheckEnableShadow.IsChecked = enableShadow;
                if (SliderShadowBlur != null) SliderShadowBlur.Value = shadowBlur;
                if (SliderShadowDepth != null) SliderShadowDepth.Value = shadowDepth;
                if (SliderShadowDirection != null) SliderShadowDirection.Value = shadowDir;
                if (SliderShadowOpacity != null) SliderShadowOpacity.Value = shadowOpacity * 100;

                double titleFontSize = shade?.TitleFontSize > 0 ? shade.TitleFontSize : 12.0;
                double itemFontSize = shade?.ItemFontSize > 0 ? shade.ItemFontSize : 10.0;
                if (SliderGlobalTitleFontSize != null) SliderGlobalTitleFontSize.Value = titleFontSize;
                if (SliderGlobalItemFontSize != null) SliderGlobalItemFontSize.Value = itemFontSize;

                // Schrift-Auswahl zum gewählten Ziel passend anzeigen
                if (GlobalFontFamilyCombo?.ItemsSource != null)
                {
                    var target = GetSelectedTargetShade();
                    var font = target != null ? (target.TitleFontFamilyName ?? target.ItemFontFamilyName) : Settings.GlobalFontFamilyName;
                    FontListProvider.Select(GlobalFontFamilyCombo, font);
                }

                UpdateLiveColorPreview(color);
                UpdateBorderColorPreview(borderHex);
                UpdateShadowColorPreview(shadowColorHex);
            }
            finally
            {
                _isUpdatingUi = prevUpdating;
            }
        }

        private void UpdateLiveColorPreview(WpfColor color)
        {
            if (LiveColorPreview != null)
            {
                LiveColorPreview.Background = new WpfSolidColorBrush(color);
            }
        }

        private void UpdateBorderColorPreview(string hex)
        {
            if (BorderColorPreview != null)
            {
                try
                {
                    var color = (WpfColor)System.Windows.Media.ColorConverter.ConvertFromString(hex);
                    BorderColorPreview.Background = new WpfSolidColorBrush(color);
                }
                catch
                {
                    BorderColorPreview.Background = new WpfSolidColorBrush(WpfColor.FromArgb(70, 255, 70, 70));
                }
            }
        }

        private void UpdateShadowColorPreview(string hex)
        {
            if (ShadowColorPreview != null)
            {
                try
                {
                    var color = ColorHelper.HexToColor(hex, System.Windows.Media.Colors.Black);
                    ShadowColorPreview.Background = new WpfSolidColorBrush(color);
                }
                catch
                {
                    ShadowColorPreview.Background = new WpfSolidColorBrush(System.Windows.Media.Colors.Black);
                }
            }
        }

        private void ShadowDirectionSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isUpdatingUi || Settings == null) return;

            double dir = Math.Clamp(Math.Round(e.NewValue), 0, 360);
            var targetShade = GetSelectedTargetShade();
            if (targetShade == null)
            {
                foreach (var f in Settings.Shades) f.ShadowDirection = dir;
            }
            else
            {
                targetShade.ShadowDirection = dir;
            }

            _app?.ApplyVisualsToAllWindows();
        }

        private void GlobalDirPreset_BottomRight(object sender, RoutedEventArgs e) => SetGlobalShadowAngle(315);
        private void GlobalDirPreset_BottomLeft(object sender, RoutedEventArgs e) => SetGlobalShadowAngle(225);
        private void GlobalDirPreset_TopRight(object sender, RoutedEventArgs e) => SetGlobalShadowAngle(45);
        private void GlobalDirPreset_TopLeft(object sender, RoutedEventArgs e) => SetGlobalShadowAngle(135);
        private void GlobalDirPreset_Bottom(object sender, RoutedEventArgs e) => SetGlobalShadowAngle(270);

        private void SetGlobalShadowAngle(double angle)
        {
            if (SliderShadowDirection != null) SliderShadowDirection.Value = angle;
        }

        private enum HsvChannel { Hue, Saturation, Intensity, Opacity }

        /// <summary>Ziel der Änderung: der gewählte Shade oder (bei "Alle Shades") alle.</summary>
        private IEnumerable<ShadeModel> TargetShades()
        {
            var target = GetSelectedTargetShade();
            return target != null ? new[] { target } : Settings.Shades;
        }

        /// <summary>
        /// Ändert nur einen HSV-Kanal einer Farbe. So übernimmt z.B. eine Transparenz-Änderung unter
        /// "Alle Shades" nicht zusätzlich Farbton und Sättigung des ersten Shades für alle anderen.
        /// </summary>
        private static string WithHsvChannel(string hex, WpfColor fallback, HsvChannel channel, double value)
        {
            var color = ColorHelper.HexToColor(hex, fallback);
            ColorHelper.ToHsv(color, out double h, out double s, out double i, out double o);
            switch (channel)
            {
                case HsvChannel.Hue: h = value; break;
                case HsvChannel.Saturation: s = value; break;
                case HsvChannel.Intensity: i = value; break;
                case HsvChannel.Opacity: o = value; break;
            }
            return ColorHelper.ColorToHex(ColorHelper.FromHsv(h, s, i, o));
        }

        private static readonly WpfColor DefaultBackground = WpfColor.FromArgb(136, 51, 5, 5);
        private static readonly WpfColor DefaultBorder = WpfColor.FromArgb(70, 255, 70, 70);

        private void ColorSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isUpdatingUi || SliderHue == null || SliderSaturation == null || SliderIntensity == null || SliderOpacity == null || Settings == null)
                return;

            HsvChannel? channel = sender == SliderHue ? HsvChannel.Hue
                : sender == SliderSaturation ? HsvChannel.Saturation
                : sender == SliderIntensity ? HsvChannel.Intensity
                : sender == SliderOpacity ? HsvChannel.Opacity
                : null;

            var color = ColorHelper.FromHsv(SliderHue.Value, SliderSaturation.Value, SliderIntensity.Value, SliderOpacity.Value);
            UpdateLiveColorPreview(color);

            if (channel is HsvChannel ch)
            {
                // Regler: nur den geänderten Kanal übernehmen, eigene Rahmenfarben bleiben unangetastet
                double value = ((Slider)sender).Value;
                foreach (var shade in TargetShades())
                {
                    shade.BackgroundColorHex = WithHsvChannel(shade.BackgroundColorHex, DefaultBackground, ch, value);
                }
            }
            else
            {
                // Farbwähler / Pipette: komplette Farbe setzen und passenden Rahmen ableiten
                string hex = ColorHelper.ColorToHex(color);
                string borderHex = ColorHelper.CreateBorderColorHex(color);
                foreach (var shade in TargetShades())
                {
                    shade.BackgroundColorHex = hex;
                    shade.BorderColorHex = borderHex;
                }
                LoadSelectedShadeAppearance(); // Rahmen-Regler nachführen
            }

            _app?.ApplyVisualsToAllWindows();
        }

        private void BorderSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isUpdatingUi || Settings == null) return;

            if (sender == SliderBorderThickness && SliderBorderThickness != null)
            {
                double thickness = Math.Clamp(Math.Round(SliderBorderThickness.Value), 1, 8);
                foreach (var shade in TargetShades()) shade.BorderThickness = thickness;
            }
            else if (SliderBorderOpacity != null && SliderBorderHue != null && SliderBorderSaturation != null && SliderBorderIntensity != null)
            {
                HsvChannel ch = sender == SliderBorderHue ? HsvChannel.Hue
                    : sender == SliderBorderSaturation ? HsvChannel.Saturation
                    : sender == SliderBorderIntensity ? HsvChannel.Intensity
                    : HsvChannel.Opacity;
                double value = ((Slider)sender).Value;

                foreach (var shade in TargetShades())
                {
                    shade.BorderColorHex = WithHsvChannel(shade.BorderColorHex, DefaultBorder, ch, value);
                }

                var col = ColorHelper.FromHsv(SliderBorderHue.Value, SliderBorderSaturation.Value, SliderBorderIntensity.Value, SliderBorderOpacity.Value);
                UpdateBorderColorPreview(ColorHelper.ColorToHex(col));
            }

            _app?.ApplyVisualsToAllWindows();
        }

        private void BorderColorPicker_Click(object sender, RoutedEventArgs e)
        {
            if (Settings == null) return;

            var targetShade = GetSelectedTargetShade() ?? Settings.Shades.FirstOrDefault();
            string currentBorderHex = targetShade?.BorderColorHex ?? "#44FF4444";
            var currentColor = ColorHelper.HexToColor(currentBorderHex, WpfColor.FromArgb(70, 255, 70, 70));

            using var colorDialog = new System.Windows.Forms.ColorDialog
            {
                Color = System.Drawing.Color.FromArgb(currentColor.R, currentColor.G, currentColor.B),
                FullOpen = true
            };

            if (colorDialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                var newColor = WpfColor.FromArgb(currentColor.A, colorDialog.Color.R, colorDialog.Color.G, colorDialog.Color.B);
                ColorHelper.ToHsv(newColor, out double hue, out double sat, out double val, out _);

                var prevUpdating = _isUpdatingUi;
                _isUpdatingUi = true;
                try
                {
                    if (SliderBorderHue != null) SliderBorderHue.Value = hue;
                    if (SliderBorderSaturation != null) SliderBorderSaturation.Value = sat;
                    if (SliderBorderIntensity != null) SliderBorderIntensity.Value = val;
                }
                finally { _isUpdatingUi = prevUpdating; }

                var newBorderHex = ColorHelper.ColorToHex(newColor);
                UpdateBorderColorPreview(newBorderHex);

                if (GetSelectedTargetShade() == null)
                {
                    foreach (var f in Settings.Shades) f.BorderColorHex = newBorderHex;
                }
                else
                {
                    targetShade!.BorderColorHex = newBorderHex;
                }

                _app?.ApplyVisualsToAllWindows();
            }
        }

        private void ShadowColorPicker_Click(object sender, RoutedEventArgs e)
        {
            if (Settings == null) return;

            var targetShade = GetSelectedTargetShade() ?? Settings.Shades.FirstOrDefault();
            string currentShadowHex = targetShade?.ShadowColorHex ?? "#000000";
            var currentColor = ColorHelper.HexToColor(currentShadowHex, System.Windows.Media.Colors.Black);

            using var colorDialog = new System.Windows.Forms.ColorDialog
            {
                Color = System.Drawing.Color.FromArgb(currentColor.R, currentColor.G, currentColor.B),
                FullOpen = true
            };

            if (colorDialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                var newShadowHex = $"#{colorDialog.Color.R:X2}{colorDialog.Color.G:X2}{colorDialog.Color.B:X2}";
                UpdateShadowColorPreview(newShadowHex);

                if (GetSelectedTargetShade() == null)
                {
                    foreach (var f in Settings.Shades) f.ShadowColorHex = newShadowHex;
                }
                else
                {
                    targetShade!.ShadowColorHex = newShadowHex;
                }

                _app?.ApplyVisualsToAllWindows();
            }
        }

        private void InitGlobalFontFamilies()
        {
            if (GlobalFontFamilyCombo == null) return;
            var target = GetSelectedTargetShade();
            FontListProvider.Fill(GlobalFontFamilyCombo,
                target != null ? (target.TitleFontFamilyName ?? target.ItemFontFamilyName) : Settings.GlobalFontFamilyName);
        }

        private void GlobalFontFamilyCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingUi || GlobalFontFamilyCombo == null || GlobalFontFamilyCombo.SelectedIndex < 0) return;

            string? fontName = FontListProvider.GetSelectedFont(GlobalFontFamilyCombo);
            if (GetSelectedTargetShade() == null)
            {
                Settings.GlobalFontFamilyName = fontName;
            }

            // Direkt setzen: der Kompatibilitäts-Setter FontFamilyName schreibt nur in leere Felder,
            // dadurch ließ sich die Schrift nur einmal ändern und nie zurücksetzen.
            foreach (var shade in TargetShades())
            {
                shade.TitleFontFamilyName = fontName;
                shade.ItemFontFamilyName = fontName;
            }

            _app?.ApplyVisualsToAllWindows();
        }

        private void FontSizeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isUpdatingUi || Settings == null) return;

            foreach (var shade in TargetShades())
            {
                if (sender == SliderGlobalTitleFontSize)
                {
                    shade.TitleFontSize = Math.Clamp(Math.Round(SliderGlobalTitleFontSize.Value), 9, 22);
                }
                else if (sender == SliderGlobalItemFontSize)
                {
                    shade.ItemFontSize = Math.Clamp(Math.Round(SliderGlobalItemFontSize.Value), 8, 18);
                }
            }

            _app?.ApplyVisualsToAllWindows();
        }

        private void GlobalTitleTextColor_Click(object sender, RoutedEventArgs e)
        {
            using var colorDialog = new System.Windows.Forms.ColorDialog
            {
                AllowFullOpen = true,
                FullOpen = true
            };

            if (colorDialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                string hex = $"#{colorDialog.Color.R:X2}{colorDialog.Color.G:X2}{colorDialog.Color.B:X2}";
                Settings.GlobalTitleTextColorHex = hex;

                var targetShade = GetSelectedTargetShade();
                if (targetShade == null)
                {
                    foreach (var s in Settings.Shades) s.TitleTextColorHex = hex;
                }
                else
                {
                    targetShade.TitleTextColorHex = hex;
                }

                _app?.ApplyVisualsToAllWindows();
            }
        }

        private void GlobalItemTextColor_Click(object sender, RoutedEventArgs e)
        {
            using var colorDialog = new System.Windows.Forms.ColorDialog
            {
                AllowFullOpen = true,
                FullOpen = true
            };

            if (colorDialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                string hex = $"#{colorDialog.Color.R:X2}{colorDialog.Color.G:X2}{colorDialog.Color.B:X2}";
                Settings.GlobalItemTextColorHex = hex;

                var targetShade = GetSelectedTargetShade();
                if (targetShade == null)
                {
                    foreach (var s in Settings.Shades) s.ItemTextColorHex = hex;
                }
                else
                {
                    targetShade.ItemTextColorHex = hex;
                }

                _app?.ApplyVisualsToAllWindows();
            }
        }

        private void GlobalColorPicker_Click(object sender, RoutedEventArgs e)
        {
            using var colorDialog = new System.Windows.Forms.ColorDialog
            {
                AllowFullOpen = true,
                FullOpen = true
            };

            if (colorDialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                var color = WpfColor.FromArgb(255, colorDialog.Color.R, colorDialog.Color.G, colorDialog.Color.B);
                ColorHelper.ToHsv(color, out double hue, out double sat, out double val, out _);

                var prev = _isUpdatingUi;
                _isUpdatingUi = true;
                try
                {
                    if (SliderHue != null) SliderHue.Value = hue;
                    if (SliderSaturation != null) SliderSaturation.Value = sat;
                    if (SliderIntensity != null) SliderIntensity.Value = val;
                }
                finally { _isUpdatingUi = prev; }

                ColorSlider_ValueChanged(this, new RoutedPropertyChangedEventArgs<double>(0, 0));
            }
        }

        private void GlobalEyeDropper_Click(object sender, RoutedEventArgs e)
        {
            ScreenColorPickerService.PickColor(pickedColor =>
            {
                if (pickedColor.HasValue)
                {
                    ColorHelper.ToHsv(pickedColor.Value, out double hue, out double sat, out double val, out _);

                    var prev = _isUpdatingUi;
                    _isUpdatingUi = true;
                    try
                    {
                        if (SliderHue != null) SliderHue.Value = hue;
                        if (SliderSaturation != null) SliderSaturation.Value = sat;
                        if (SliderIntensity != null) SliderIntensity.Value = val;
                    }
                    finally { _isUpdatingUi = prev; }

                    ColorSlider_ValueChanged(this, new RoutedPropertyChangedEventArgs<double>(0, 0));
                }
            });
        }

        private void ShadowCheck_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi || CheckEnableShadow == null || Settings == null) return;
            bool enable = CheckEnableShadow.IsChecked ?? true;

            var targetShade = GetSelectedTargetShade();
            if (targetShade == null)
            {
                foreach (var f in Settings.Shades) f.EnableShadow = enable;
            }
            else
            {
                targetShade.EnableShadow = enable;
            }

            _app?.ApplyVisualsToAllWindows();
        }

        private void ShadowSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isUpdatingUi || SliderShadowBlur == null || SliderShadowOpacity == null || SliderShadowDepth == null || Settings == null) return;
            // Nur den bewegten Regler übernehmen (sonst überschreibt "Alle Shades" die anderen Werte)
            foreach (var shade in TargetShades())
            {
                if (sender == SliderShadowBlur) shade.ShadowBlurRadius = Math.Clamp(Math.Round(SliderShadowBlur.Value), 0, 50);
                else if (sender == SliderShadowDepth) shade.ShadowDepth = Math.Clamp(Math.Round(SliderShadowDepth.Value), 0, 50);
                else if (sender == SliderShadowOpacity) shade.ShadowOpacity = Math.Clamp(SliderShadowOpacity.Value / 100.0, 0.0, 1.0);
            }

            _app?.ApplyVisualsToAllWindows();
        }

        private void TitleModeRadio_Checked(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi || RadioTitleNever == null || RadioTitleHover == null || RadioTitleAlways == null || Settings == null)
                return;

            int mode = 2;
            if (RadioTitleNever.IsChecked == true) mode = 0;
            else if (RadioTitleHover.IsChecked == true) mode = 1;
            else if (RadioTitleAlways.IsChecked == true) mode = 2;

            var targetShade = GetSelectedTargetShade();
            if (targetShade == null)
            {
                foreach (var f in Settings.Shades)
                {
                    f.TitleBarMode = mode;
                    f.ShowTitleBar = (mode != 0);
                }
            }
            else
            {
                targetShade.TitleBarMode = mode;
                targetShade.ShowTitleBar = (mode != 0);
            }

            _app?.ApplyVisualsToAllWindows();
        }

        private void TweakCheck_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi || CheckShowBorder == null || CheckRoundedCorners == null || CheckFadeOnHover == null || Settings == null)
                return;

            // Nur die angeklickte Checkbox übernehmen
            foreach (var shade in TargetShades())
            {
                if (sender == CheckShowBorder) shade.ShowBorder = CheckShowBorder.IsChecked ?? true;
                else if (sender == CheckRoundedCorners) shade.ShowRoundedCorners = CheckRoundedCorners.IsChecked ?? true;
                else if (sender == CheckChamferCorners) shade.ChamferedCorners = CheckChamferCorners.IsChecked ?? false;
                else if (sender == CheckFadeOnHover) shade.FadeOnHover = CheckFadeOnHover.IsChecked ?? false;
            }

            _app?.ApplyVisualsToAllWindows();
        }

        private void ResetColorDefaults_Click(object sender, RoutedEventArgs e)
        {
            if (SliderOpacity == null || SliderIntensity == null || SliderHue == null || SliderSaturation == null || Settings == null)
                return;

            var prevUpdating = _isUpdatingUi;
            _isUpdatingUi = true;
            try
            {
                SliderOpacity.Value = 55;
                SliderIntensity.Value = 25;
                SliderHue.Value = 0;
                SliderSaturation.Value = 80;

                var color = ColorHelper.FromHsv(0, 80, 25, 55);
                string hex = ColorHelper.ColorToHex(color);
                string borderHex = ColorHelper.CreateBorderColorHex(color);

                UpdateLiveColorPreview(color);

                var targetShade = GetSelectedTargetShade();
                if (targetShade == null)
                {
                    foreach (var f in Settings.Shades)
                    {
                        f.BackgroundColorHex = hex;
                        f.BorderColorHex = borderHex;
                    }
                }
                else
                {
                    targetShade.BackgroundColorHex = hex;
                    targetShade.BorderColorHex = borderHex;
                }

                _app?.ApplyVisualsToAllWindows();
            }
            finally
            {
                _isUpdatingUi = prevUpdating;
            }

            LoadSelectedShadeAppearance(); // Rahmen-Regler an die neue Rahmenfarbe anpassen
        }
    }
}
