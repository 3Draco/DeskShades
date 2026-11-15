using System.Collections.ObjectModel;
using System.IO;
using DeskShades.Models;

namespace DeskShades.Services
{
    /// <summary>
    /// Bringt geladene Einstellungen (shades.json, .bak, Snapshot) in einen gültigen Zustand. Die Datei kann von
    /// Hand bearbeitet oder alt sein: ein einziger unsinniger Wert (negative Breite, NaN, "Shades": null) ließ
    /// sonst das Erzeugen der Fenster scheitern und brach den restlichen Start ab.
    /// </summary>
    internal static class SettingsSanitizer
    {
        private const double MinSize = 50, MaxSize = 10000, MaxCoordinate = 100000;

        public static void Sanitize(AppSettings settings)
        {
            settings.Shades ??= new();
            for (int i = settings.Shades.Count - 1; i >= 0; i--)
            {
                if (settings.Shades[i] == null) settings.Shades.RemoveAt(i);
                else Sanitize(settings.Shades[i]);
            }
            settings.GlobalIconScale = Clamp(settings.GlobalIconScale, 0.5, 3.0, 1.0);
            settings.DockSnapDistance = Clamp(settings.DockSnapDistance, 0, 200, 15);
            settings.DockMarginGap = Clamp(settings.DockMarginGap, 0, 200, 6);
        }

        private static void Sanitize(ShadeModel shade)
        {
            shade.Id = string.IsNullOrWhiteSpace(shade.Id) ? Guid.NewGuid().ToString() : shade.Id;
            shade.Title ??= string.Empty;
            shade.X = Clamp(shade.X, -MaxCoordinate, MaxCoordinate, 100);
            shade.Y = Clamp(shade.Y, -MaxCoordinate, MaxCoordinate, 100);
            shade.Width = Clamp(shade.Width, MinSize, MaxSize, 320);
            shade.Height = Clamp(shade.Height, 1, MaxSize, 220);
            shade.ExpandedHeight = Clamp(shade.ExpandedHeight, MinSize, MaxSize, 220);
            shade.IconScale = Clamp(shade.IconScale, 0.5, 3.0, 1.0);
            shade.IconSpacing = Clamp(shade.IconSpacing, -10, 60, 0);
            shade.IconOpacity = Clamp(shade.IconOpacity, 0.1, 1.0, 1.0);
            shade.TitleFontSize = Clamp(shade.TitleFontSize, 6, 72, 12);
            shade.ItemFontSize = Clamp(shade.ItemFontSize, 6, 72, 10);
            shade.BorderThickness = Clamp(shade.BorderThickness, 0, 50, 1);
            shade.CornerRadius = Clamp(shade.CornerRadius, 0, 500, 8);
            shade.ShadowBlurRadius = Clamp(shade.ShadowBlurRadius, 0, 200, 14);
            shade.ShadowDepth = Clamp(shade.ShadowDepth, 0, 200, 5);
            shade.ShadowDirection = Clamp(shade.ShadowDirection, 0, 360, 315);
            shade.ShadowOpacity = Clamp(shade.ShadowOpacity, 0, 1, 0.55);
            shade.DisplayProfiles ??= new();
            shade.CustomShapePath = MigrateShapePath(shade.CustomShapePath);

            shade.Tabs ??= new ObservableCollection<ShadeTabModel>();
            for (int i = shade.Tabs.Count - 1; i >= 0; i--)
            {
                var tab = shade.Tabs[i];
                if (tab == null) { shade.Tabs.RemoveAt(i); continue; }
                tab.Items ??= new();
                for (int j = tab.Items.Count - 1; j >= 0; j--)
                {
                    var item = tab.Items[j];
                    if (item == null || string.IsNullOrWhiteSpace(item.TargetPath)) { tab.Items.RemoveAt(j); continue; }
                    item.X = Clamp(item.X, 0, MaxCoordinate, 0);
                    item.Y = Clamp(item.Y, 0, MaxCoordinate, 0);
                }
            }
            shade.EnsureTabs();
        }

        /// <summary>Umbenannte Form-Presets: „cyber_badge“ heißt seit 2026-11 „plakette“.</summary>
        internal static string? MigrateShapePath(string? path) =>
            path != null && string.Equals(Path.GetFileNameWithoutExtension(path), "cyber_badge", StringComparison.OrdinalIgnoreCase)
                ? "shapes/plakette.path"
                : path;

        /// <summary>Begrenzt auf [min, max]; NaN/Unendlich → <paramref name="fallback"/>.</summary>
        internal static double Clamp(double value, double min, double max, double fallback) =>
            double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
    }
}
