namespace DeskShades.Models
{
    /// <summary>
    /// Die optischen Einstellungen eines Shades ("Aussehen kopieren/einfügen", "Shade duplizieren").
    /// Titel, Position, Größe, Inhalt und Verhalten (Auto-Organizer, Immer sichtbar, Always on Top,
    /// Ein-Klick-Start) gehören bewusst nicht dazu. Neue Felder in ShadeModel müssen hier oder in
    /// ShadeAppearanceTests.NotAppearance eingeordnet werden - der Test schlägt sonst fehl.
    /// </summary>
    public sealed class ShadeAppearance
    {
        // Farbe, Rahmen & Ecken
        public string BackgroundColorHex { get; init; } = string.Empty;
        public string BorderColorHex { get; init; } = string.Empty;
        public double BorderThickness { get; init; }
        public double CornerRadius { get; init; }
        public bool ShowBorder { get; init; }
        public bool ShowRoundedCorners { get; init; }
        public bool ChamferedCorners { get; init; }

        // Schlagschatten
        public bool EnableShadow { get; init; }
        public double ShadowBlurRadius { get; init; }
        public double ShadowDepth { get; init; }
        public double ShadowDirection { get; init; }
        public double ShadowOpacity { get; init; }
        public string ShadowColorHex { get; init; } = string.Empty;

        // Form & Chamäleon
        public string? CustomShapePath { get; init; }
        public bool EnableChameleonMode { get; init; }

        // Typografie
        public string? TitleFontFamilyName { get; init; }
        public double TitleFontSize { get; init; }
        public string TitleTextColorHex { get; init; } = string.Empty;
        public string? ItemFontFamilyName { get; init; }
        public double ItemFontSize { get; init; }
        public string ItemTextColorHex { get; init; } = string.Empty;

        // Icons
        public bool HideShortcutArrows { get; init; }
        public bool ShowItemLabels { get; init; } = true;
        public double IconSpacing { get; init; }
        public string? IconTintColorHex { get; init; }
        public double IconOpacity { get; init; }
        public double IconScale { get; init; }

        // Titelleiste & Bedienelemente
        public int TitleBarMode { get; init; }
        public bool ShowTitleBar { get; init; }
        public bool ShowResizeGrip { get; init; }
        public bool FadeOnHover { get; init; }

        public static ShadeAppearance From(ShadeModel s) => new()
        {
            BackgroundColorHex = s.BackgroundColorHex,
            BorderColorHex = s.BorderColorHex,
            BorderThickness = s.BorderThickness,
            CornerRadius = s.CornerRadius,
            ShowBorder = s.ShowBorder,
            ShowRoundedCorners = s.ShowRoundedCorners,
            ChamferedCorners = s.ChamferedCorners,
            EnableShadow = s.EnableShadow,
            ShadowBlurRadius = s.ShadowBlurRadius,
            ShadowDepth = s.ShadowDepth,
            ShadowDirection = s.ShadowDirection,
            ShadowOpacity = s.ShadowOpacity,
            ShadowColorHex = s.ShadowColorHex,
            CustomShapePath = s.CustomShapePath,
            EnableChameleonMode = s.EnableChameleonMode,
            TitleFontFamilyName = s.TitleFontFamilyName,
            TitleFontSize = s.TitleFontSize,
            TitleTextColorHex = s.TitleTextColorHex,
            ItemFontFamilyName = s.ItemFontFamilyName,
            ItemFontSize = s.ItemFontSize,
            ItemTextColorHex = s.ItemTextColorHex,
            HideShortcutArrows = s.HideShortcutArrows,
            ShowItemLabels = s.ShowItemLabels,
            IconSpacing = s.IconSpacing,
            IconTintColorHex = s.IconTintColorHex,
            IconOpacity = s.IconOpacity,
            IconScale = s.IconScale,
            TitleBarMode = s.TitleBarMode,
            ShowTitleBar = s.ShowTitleBar,
            ShowResizeGrip = s.ShowResizeGrip,
            FadeOnHover = s.FadeOnHover
        };

        public void ApplyTo(ShadeModel s)
        {
            s.BackgroundColorHex = BackgroundColorHex;
            s.BorderColorHex = BorderColorHex;
            s.BorderThickness = BorderThickness;
            s.CornerRadius = CornerRadius;
            s.ShowBorder = ShowBorder;
            s.ShowRoundedCorners = ShowRoundedCorners;
            s.ChamferedCorners = ChamferedCorners;
            s.EnableShadow = EnableShadow;
            s.ShadowBlurRadius = ShadowBlurRadius;
            s.ShadowDepth = ShadowDepth;
            s.ShadowDirection = ShadowDirection;
            s.ShadowOpacity = ShadowOpacity;
            s.ShadowColorHex = ShadowColorHex;
            s.CustomShapePath = CustomShapePath;
            s.EnableChameleonMode = EnableChameleonMode;
            s.TitleFontFamilyName = TitleFontFamilyName;
            s.TitleFontSize = TitleFontSize;
            s.TitleTextColorHex = TitleTextColorHex;
            s.ItemFontFamilyName = ItemFontFamilyName;
            s.ItemFontSize = ItemFontSize;
            s.ItemTextColorHex = ItemTextColorHex;
            s.HideShortcutArrows = HideShortcutArrows;
            s.ShowItemLabels = ShowItemLabels;
            s.IconSpacing = IconSpacing;
            s.IconTintColorHex = IconTintColorHex;
            s.IconOpacity = IconOpacity;
            s.IconScale = IconScale;
            s.TitleBarMode = TitleBarMode;
            s.ShowTitleBar = ShowTitleBar;
            s.ShowResizeGrip = ShowResizeGrip;
            s.FadeOnHover = FadeOnHover;
        }
    }
}
