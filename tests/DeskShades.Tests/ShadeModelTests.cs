using System.Text.Json;
using DeskShades.Models;

namespace DeskShades.Tests
{
    public class ShadeModelTests
    {
        [Fact]
        public void EnsureTabs_NoTabs_MigratesLegacyItemsIntoMainTab()
        {
            var shade = new ShadeModel
            {
                Title = "Arbeit",
                IsAutoOrganizer = true,
                AutoOrganizeExtensions = ".pdf",
                LegacyItems = new List<ShadeItemModel>
                {
                    new() { TargetPath = @"C:\a.txt" },
                    new() { TargetPath = @"C:\A.TXT" },
                    new() { TargetPath = @"C:\b.txt" }
                }
            };

            shade.EnsureTabs();

            var tab = Assert.Single(shade.Tabs);
            Assert.Equal("Arbeit", tab.Title);
            Assert.True(tab.IsAutoOrganizer);
            Assert.Equal(".pdf", tab.AutoOrganizeRules);
            Assert.Equal(new[] { @"C:\a.txt", @"C:\b.txt" }, tab.Items.Select(i => i.TargetPath));
            Assert.Null(shade.LegacyItems);
        }

        [Fact]
        public void EnsureTabs_ExistingTabs_AddsOnlyUnknownLegacyItemsToActiveTab()
        {
            var known = new ShadeItemModel { TargetPath = @"C:\bekannt.txt" };
            var shade = new ShadeModel { ActiveTabIndex = 1 };
            shade.Tabs.Add(new ShadeTabModel { Items = { known } });
            shade.Tabs.Add(new ShadeTabModel());
            shade.LegacyItems = new List<ShadeItemModel>
            {
                new() { Id = known.Id, TargetPath = @"C:\anders.txt" },
                new() { TargetPath = @"C:\BEKANNT.txt" },
                new() { TargetPath = @"C:\neu.txt" }
            };

            shade.EnsureTabs();

            Assert.Single(shade.Tabs[0].Items);
            Assert.Equal(new[] { @"C:\neu.txt" }, shade.Tabs[1].Items.Select(i => i.TargetPath));
        }

        [Fact]
        public void ActiveTab_IndexOutOfRange_FallsBackToFirstTab()
        {
            var shade = new ShadeModel { ActiveTabIndex = 5 };
            shade.Tabs.Add(new ShadeTabModel());

            Assert.Same(shade.Tabs[0], shade.ActiveTab);
            Assert.Equal(0, shade.ActiveTabIndex);
        }

        [Fact]
        public void LoadLegacyConfig_OldFieldsAreMapped()
        {
            // Alte Konfiguration: Items auf Shade-Ebene, entferntes Feld "Arguments"
            const string json = """
            {
              "HideNativeDesktopIconsWithShades": false,
              "Shades": [
                {
                  "Title": "Alt",
                  "Items": [
                    { "Title": "Tool", "TargetPath": "C:\\Tools\\tool.exe", "Arguments": "-versteckt" }
                  ]
                }
              ]
            }
            """;

            var settings = JsonSerializer.Deserialize<AppSettings>(json)!;
            var shade = Assert.Single(settings.Shades);
            shade.EnsureTabs();

            Assert.False(settings.HideNativeDesktopIconsWithShades);
            Assert.Equal("Alt", shade.Title);
            var item = Assert.Single(shade.ActiveTab.Items);
            Assert.Equal(@"C:\Tools\tool.exe", item.TargetPath);
        }

        [Fact]
        public void LoadConfig_CenterIconsWirdZuBeidenRichtungen()
        {
            var shade = JsonSerializer.Deserialize<ShadeModel>("""{ "CenterIcons": true }""")!;
            Assert.True(shade.CenterHorizontally);
            Assert.True(shade.CenterVertically);

            var json = JsonSerializer.Serialize(shade);
            Assert.DoesNotContain("\"CenterIcons\"", json);
            Assert.Contains("\"CenterHorizontally\":true", json);
        }

        [Fact]
        public void SaveConfig_DoesNotWriteLegacyItemsOrRemovedFields()
        {
            var settings = new AppSettings();
            var shade = new ShadeModel();
            shade.EnsureTabs();
            shade.ActiveTab.Items.Add(new ShadeItemModel { TargetPath = @"C:\a.txt" });
            settings.Shades.Add(shade);

            var json = JsonSerializer.Serialize(settings);

            Assert.DoesNotContain("\"Items\":null", json);
            Assert.DoesNotContain("Arguments", json);
        }
    }
}
