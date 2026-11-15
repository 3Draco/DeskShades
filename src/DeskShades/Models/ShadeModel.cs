using System.Collections.ObjectModel;
using System.Text.Json.Serialization;

namespace DeskShades.Models
{
    public class ShadeItemModel
    {
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string Title { get; set; } = string.Empty;
        public string TargetPath { get; set; } = string.Empty;
        public bool IsDirectory { get; set; }
        public string? IconOverridePath { get; set; }

        // Position innerhalb des Shade-Icon-Bereichs (relativ zum Shade-Fenster)
        public double X { get; set; }
        public double Y { get; set; }

        // Ursprüngliche Position des echten Desktop-Icons, damit es beim Entfernen
        // aus dem Shade wieder sichtbar an der alten Stelle auftaucht.
        public int? OriginalDesktopX { get; set; }
        public int? OriginalDesktopY { get; set; }
    }

    public class ShadeTabModel
    {
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string Title { get; set; } = DeskShades.Services.LocalizationService.Instance.Get("Tab_MainTitle");
        public ObservableCollection<ShadeItemModel> Items { get; set; } = new();

        // Auto-Organize Rule spezifisch für diesen Tab
        public bool IsAutoOrganizer { get; set; } = false;
        public string? AutoOrganizeRules { get; set; } // z.B. "Category:Images" oder ".exe;.msi" oder "steam://rungameid/"

        // Sortierung & Layout pro Tab
        public bool AutoArrangeIcons { get; set; } = true;
    }

    public class ShadeModel
    {
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string Title { get; set; } = DeskShades.Services.LocalizationService.Instance.Get("App_NewShadeDefaultTitle");
        public double X { get; set; } = 100;
        public double Y { get; set; } = 100;
        public double Width { get; set; } = 320;
        public double Height { get; set; } = 220;
        
        // Always on Top (Über allen Anwendungsfenstern)
        public bool IsAlwaysOnTop { get; set; } = false;
        
        // Transparenz & Farbe
        public string BackgroundColorHex { get; set; } = "#88330505"; // Getöntes Dunkelrot mit Alphakanal
        public string BorderColorHex { get; set; } = "#44FF4444";
        public double BorderThickness { get; set; } = 1.0;
        public double CornerRadius { get; set; } = 8;
        public bool ShowBorder { get; set; } = true;
        public bool ShowRoundedCorners { get; set; } = true;
        // Mit ShowRoundedCorners: Ecken um CornerRadius abschrägen statt abrunden
        public bool ChamferedCorners { get; set; }
        
        // Schlagschatten (DropShadow Effect)
        public bool EnableShadow { get; set; } = true;
        public double ShadowBlurRadius { get; set; } = 14;
        public double ShadowDepth { get; set; } = 5;
        public double ShadowDirection { get; set; } = 315; // 0 bis 360 Grad
        public double ShadowOpacity { get; set; } = 0.55;
        public string ShadowColorHex { get; set; } = "#000000";

        // Formenvorlage / Custom Mask (z. B. "shapes/tech_folder.png", "shapes/diamond.png" oder leer für Standard-Rechteck)
        public string? CustomShapePath { get; set; }

        // Chameleon™ Mode (Automatische Wallpaper-Farbanpassung)
        public bool EnableChameleonMode { get; set; } = false;

        // Typografie & Text-Styling (getrennt nach Titelleiste und Icon-Beschriftung)
        public string? TitleFontFamilyName { get; set; } // null = System-Standard oder Shade.FontFamilyName
        public double TitleFontSize { get; set; } = 12.0;
        public string TitleTextColorHex { get; set; } = "#E0E0E0";

        public string? ItemFontFamilyName { get; set; } // null = System-Standard oder Shade.FontFamilyName
        public double ItemFontSize { get; set; } = 10.0;
        public string ItemTextColorHex { get; set; } = "#F0F0F0";

        // Für Abwärtskompatibilität alter Konfigurationen
        public string? FontFamilyName
        {
            get => TitleFontFamilyName ?? ItemFontFamilyName;
            set
            {
                if (TitleFontFamilyName == null) TitleFontFamilyName = value;
                if (ItemFontFamilyName == null) ItemFontFamilyName = value;
            }
        }

        // Icon-Styling & Farbtönung
        public bool HideShortcutArrows { get; set; } = false; // Verknüpfungspfeil (.lnk) nicht einblenden
        public bool ShowItemLabels { get; set; } = true; // Namen unter den Icons (aus: nur Icons, enger gesetzt, Name im Tooltip)
        public double IconSpacing { get; set; } = 0; // zusätzlicher Abstand zwischen den Icons (DIPs bei 100 % Symbolgröße, -10 bis 60)
        public string? IconTintColorHex { get; set; } // z.B. "#EB0000" für Rot, "#FFFFFF" für Monochrom Weiß, null für Originalfarben
        public double IconOpacity { get; set; } = 1.0; // 0.1 bis 1.0 Deckkraft der Icon-Bilder

        public bool FadeOnHover { get; set; } = false; // Ausgeblendete/halbtransparente Shades bei Hover hervorheben
        public bool IsRolledUp { get; set; } = false;
        public double ExpandedHeight { get; set; } = 220;
        
        // Titelleisten-Modus: 0 = Nie, 1 = Bei Mouse-Over, 2 = Immer
        public int TitleBarMode { get; set; } = 2;
        public bool ShowTitleBar { get; set; } = true;
        public bool ShowResizeGrip { get; set; } = true;

        // Auto-Organize Rule (auf Shade-Ebene oder Tab-Ebene)
        public bool IsAutoOrganizer { get; set; } = false; // Nimmt neue Desktop-Dateien automatisch auf
        public string? AutoOrganizeExtensions { get; set; } // z.B. ".png;.jpg;.jpeg;.gif" oder "Category:Documents"

        // Schnell-Verstecken (Quick-Hide) Ausschluss
        public bool ExcludeFromQuickHide { get; set; } = false; // Wenn true, bleibt dieser Shade beim Doppelklick-Verstecken immer sichtbar

        // Einzeln ein-/ausgeblendet (Fernsteuerung, z.B. Touch Portal): null = folgt dem globalen Ein-/Ausblenden.
        // Globales Ein-/Ausblenden setzt es wieder auf null.
        public bool? HiddenOverride { get; set; }

        // Icon-Skalierung (1.0 = 100%, 0.5 = 50%, bis 3.0 = 300%)
        public double IconScale { get; set; } = 1.0;

        // Ein-Klick-Start (One-Click Launch / Dock-Modus)
        public bool SingleClickLaunch { get; set; } = false;

        // Multi-Monitor / Display-Profile Koordinaten
        public Dictionary<string, DisplayPositionModel> DisplayProfiles { get; set; } = new();

        // Tabs-System (Reiter in diesem Shade)
        public ObservableCollection<ShadeTabModel> Tabs { get; set; } = new();
        public int ActiveTabIndex { get; set; } = 0;

        // Legacy / Root-Items: werden nur noch beim Laden gelesen und von EnsureTabs() in die Tabs
        // migriert. Einzige Quelle der Wahrheit für Items sind die Tabs (ActiveTab.Items).
        [JsonPropertyName("Items")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<ShadeItemModel>? LegacyItems { get; set; }

        // Wenn aktiv, werden Icons im Raster neu angeordnet
        public bool AutoArrangeIcons { get; set; } = true;
        // Beim automatischen Anordnen: jede Reihe waagerecht mittig bzw. den Icon-Block senkrecht mittig
        public bool CenterHorizontally { get; set; } = false;
        public bool CenterVertically { get; set; } = false;

        // Kurzzeitig (2026-11-15) gab es nur "CenterIcons" für beides – beim Laden auf beide Schalter verteilen
        [JsonPropertyName("CenterIcons")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? LegacyCenterIcons
        {
            get => null;
            set { if (value == true) CenterHorizontally = CenterVertically = true; }
        }

        /// <summary>
        /// Stellt sicher, dass mindestens ein Tab existiert und migriert alte Root-Items in die Tabs.
        /// </summary>
        public void EnsureTabs()
        {
            if (Tabs.Count == 0)
            {
                var mainTab = new ShadeTabModel
                {
                    Title = string.IsNullOrWhiteSpace(Title) ? DeskShades.Services.LocalizationService.Instance.Get("Tab_MainTitle") : Title,
                    IsAutoOrganizer = IsAutoOrganizer,
                    AutoOrganizeRules = AutoOrganizeExtensions,
                    AutoArrangeIcons = AutoArrangeIcons
                };

                var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in LegacyItems ?? Enumerable.Empty<ShadeItemModel>())
                {
                    if (seenPaths.Add(item.TargetPath)) mainTab.Items.Add(item);
                }

                Tabs.Add(mainTab);
            }
            else if (LegacyItems is { Count: > 0 })
            {
                // Ältere Versionen haben neue Items teils nur in die Root-Liste geschrieben.
                // Items, die in keinem Tab stehen, gehören zum damals aktiven Tab.
                var knownIds = new HashSet<string>(Tabs.SelectMany(t => t.Items).Select(i => i.Id));
                var knownPaths = new HashSet<string>(Tabs.SelectMany(t => t.Items).Select(i => i.TargetPath), StringComparer.OrdinalIgnoreCase);
                var targetTab = Tabs[ActiveTabIndex >= 0 && ActiveTabIndex < Tabs.Count ? ActiveTabIndex : 0];
                foreach (var item in LegacyItems)
                {
                    if (knownIds.Contains(item.Id) || !knownPaths.Add(item.TargetPath)) continue;
                    targetTab.Items.Add(item);
                }
            }
            LegacyItems = null;

            if (ActiveTabIndex < 0 || ActiveTabIndex >= Tabs.Count)
            {
                ActiveTabIndex = 0;
            }
        }

        [JsonIgnore]
        public IEnumerable<ShadeItemModel> AllItems => Tabs.SelectMany(t => t.Items);

        /// <summary>Anzahl aller Einträge über alle Tabs (Anzeige in der Übersicht der Einstellungen).</summary>
        [JsonIgnore]
        public int ItemCount => Tabs.Sum(t => t.Items.Count);

        [JsonIgnore]
        public ShadeTabModel ActiveTab
        {
            get
            {
                EnsureTabs();
                if (ActiveTabIndex < 0 || ActiveTabIndex >= Tabs.Count)
                    ActiveTabIndex = 0;
                return Tabs[ActiveTabIndex];
            }
        }
    }

    public class DisplayPositionModel
    {
        public double X { get; set; }
        public double Y { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public bool IsRolledUp { get; set; }
        public double ExpandedHeight { get; set; }
    }

    public class SnapshotInfoModel
    {
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string Name { get; set; } = string.Empty;
        public string FilePath { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; } = DateTime.Now;
        public string ScreenResolution { get; set; } = string.Empty;
        public int ShadeCount { get; set; }
        public bool IsAutoBackup { get; set; }
    }

    public class AppSettings
    {
        // 0 = Positionen von vor Per-Monitor-DPI (System-DIPs), 1 = X/Y in physischen Pixeln (siehe CoordinateMigration).
        // Größen (Width/Height) sind immer DIPs.
        public int CoordinateVersion { get; set; }

        public string Language { get; set; } = "de-DE";

        // Design der Bedienfenster: System, Light, Dark (siehe ThemeService). Fehlende oder alte Werte
        // (das entfernte Design „Cyber“) gelten als System.
        public string UiTheme { get; set; } = "System";
        public bool IsHiddenGlobally { get; set; } = false;
        public bool EnableDesktopDoubleClickToggle { get; set; } = true;
        [JsonPropertyName("HideNativeDesktopIconsWithShades")]
        public bool HideNativeDesktopIconsWithShades { get; set; } = false; // Doppelklick versteckt nur die Shades; Desktop-Symbole steuert Windows
        public bool AlwaysShowOnStartup { get; set; } = true;
        public bool AutoStartWithWindows { get; set; } = false;
        public bool AutoStartFast { get; set; } = false; // Autostart per Aufgabenplanung statt Run-Schlüssel (ohne Verzögerung)
        public bool EnableAutoOrganize { get; set; } = true;
        public bool EnableDocking { get; set; } = true;
        public double DockSnapDistance { get; set; } = 15; // Bis zu welcher Distanz gesnappt wird
        public double DockMarginGap { get; set; } = 6;      // Fester Abstand / Rahmen zwischen gedockten Shades
        public int GlobalTitleBarMode { get; set; } = 2; // 0 = Nie, 1 = Bei Mouse-Over, 2 = Immer
        public string GlobalBackgroundColorHex { get; set; } = "#88330505";
        public string GlobalBorderColorHex { get; set; } = "#44FF4444";
        public double GlobalIconScale { get; set; } = 1.0;

        // Globale Typografie & Chamäleon-Vorgaben
        public bool GlobalEnableChameleonMode { get; set; } = false;
        public string? GlobalFontFamilyName { get; set; }
        public string GlobalTitleTextColorHex { get; set; } = "#E0E0E0";
        public string GlobalItemTextColorHex { get; set; } = "#F0F0F0";
        public bool GlobalHideShortcutArrows { get; set; } = false;
        public string? GlobalIconTintColorHex { get; set; }

        // Peek-Funktion (Globaler Hotkey)
        public bool EnablePeek { get; set; } = true;
        public string PeekHotkey { get; set; } = "Ctrl+Alt+D"; // z.B. "Ctrl+Alt+D" oder "Ctrl+Shift+F12" (Win+Leertaste ist von Windows belegt)

        [JsonPropertyName("Shades")]
        public ObservableCollection<ShadeModel> Shades { get; set; } = new();
    }
}
