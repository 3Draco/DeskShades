using System.Diagnostics;
using DeskShades.Models;
using DeskShades.Services;

namespace DeskShades.Tests
{
    public class FileRoutingServiceTests : IDisposable
    {
        private readonly TempDirectory _temp = new();

        public void Dispose() => _temp.Dispose();

        private static ShadeModel ShadeWithTabRule(string rule, string title = "Shade")
        {
            var shade = new ShadeModel { Title = title };
            shade.Tabs.Add(new ShadeTabModel { Title = "Tab", AutoOrganizeRules = rule });
            return shade;
        }

        private static ShadeTabModel? MatchTab(string path, params ShadeModel[] shades)
            => FileRoutingService.MatchTarget(path, shades).Tab;

        [Fact]
        public void NoShades_ReturnsNull()
        {
            var (shade, tab) = FileRoutingService.MatchTarget(@"C:\x\a.png", Array.Empty<ShadeModel>());
            Assert.Null(shade);
            Assert.Null(tab);
        }

        [Theory]
        [InlineData("Category:Images", @"C:\x\Foto.PNG")]
        [InlineData("Category:Documents", @"C:\x\Brief.docx")]
        [InlineData(".exe", @"C:\x\setup.exe")]
        [InlineData("exe", @"C:\x\setup.exe")]
        [InlineData(".msi; .exe", @"C:\x\setup.exe")]
        [InlineData("Setup*", @"C:\x\Setup_v2.zip")]
        [InlineData("*Entwurf*", @"C:\x\Angebot_Entwurf_3.docx")]
        [InlineData("Rechnung_????.pdf", @"C:\x\Rechnung_2026.pdf")]
        public void FileRules_Match(string rule, string path)
        {
            var shade = ShadeWithTabRule(rule);
            Assert.Same(shade.Tabs[0], MatchTab(path, shade));
        }

        [Theory]
        [InlineData("Category:Images", @"C:\x\Brief.docx")]
        [InlineData(".exe", @"C:\x\setup.msi")]
        [InlineData("Setup*", @"C:\x\MeinSetup.zip")]
        [InlineData("Rechnung_????.pdf", @"C:\x\Rechnung_26.pdf")]
        public void FileRules_NoMatch(string rule, string path)
        {
            Assert.Null(MatchTab(path, ShadeWithTabRule(rule)));
        }

        [Theory]
        [InlineData("Category:Folders")]
        [InlineData("folder")]
        [InlineData("Ordner")]
        public void FolderRules_MatchDirectories(string rule)
        {
            var dir = _temp.CreateDirectory("Projekte");
            var shade = ShadeWithTabRule(rule);
            Assert.Same(shade.Tabs[0], MatchTab(dir, shade));
        }

        [Fact]
        public void FolderRule_DoesNotMatchFiles()
        {
            var file = _temp.CreateFile("a.txt");
            Assert.Null(MatchTab(file, ShadeWithTabRule("folder")));
        }

        [Theory]
        [InlineData("steam://")]
        [InlineData("steam://rungameid/")]
        [InlineData("*rungameid*")]
        public void UrlRules_MatchUrlFileContent(string rule)
        {
            var url = _temp.CreateFile("Spiel.url", "[InternetShortcut]\r\nURL=steam://rungameid/12345\r\nIconIndex=0\r\n");
            var shade = ShadeWithTabRule(rule);
            Assert.Same(shade.Tabs[0], MatchTab(url, shade));
        }

        [Fact]
        public void UrlRule_DoesNotMatchOtherProtocol()
        {
            var url = _temp.CreateFile("Seite.url", "[InternetShortcut]\r\nURL=https://example.com\r\n");
            Assert.Null(MatchTab(url, ShadeWithTabRule("steam://")));
        }

        [Fact]
        public void UrlFile_OnlyHeadIsRead()
        {
            // Riesige ".url"-Datei: URL-Zeile weit hinten wird nicht mehr gelesen (nur die ersten 100 Zeilen)
            var lines = Enumerable.Repeat("Rauschen", 5000).Append("URL=steam://rungameid/1");
            var url = _temp.CreateFile("Gross.url", string.Join("\r\n", lines));
            Assert.Null(MatchTab(url, ShadeWithTabRule("steam://")));
        }

        [Fact]
        public void CatastrophicWildcard_ReturnsWithinTimeout()
        {
            // Viele "*" gegen einen langen Namen ohne Treffer: ohne Regex-Timeout hängt das Backtracking
            var longName = @"C:\x\" + new string('a', 5000);
            var shade = ShadeWithTabRule("*a*a*a*a*a*a*a*b");

            var watch = Stopwatch.StartNew();
            var tab = MatchTab(longName, shade);
            watch.Stop();

            Assert.Null(tab);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"Dauerte {watch.Elapsed}");
        }

        [Fact]
        public void TabRule_OverridesShadeRule()
        {
            var shade = new ShadeModel { AutoOrganizeExtensions = ".png" };
            shade.Tabs.Add(new ShadeTabModel { Title = "Ohne Regel" });
            shade.Tabs.Add(new ShadeTabModel { Title = "Bilder", AutoOrganizeRules = ".jpg" });

            // Tab 0 erbt die Shade-Regel ".png", Tab 1 hat eine eigene Regel
            Assert.Same(shade.Tabs[0], MatchTab(@"C:\x\a.png", shade));
            Assert.Same(shade.Tabs[1], MatchTab(@"C:\x\a.jpg", shade));
        }

        [Fact]
        public void SpecificRule_WinsOverAutoInboxOfEarlierShade()
        {
            var inbox = new ShadeModel { Title = "Inbox" };
            inbox.Tabs.Add(new ShadeTabModel { IsAutoOrganizer = true });
            var images = ShadeWithTabRule("Category:Images", "Bilder");

            var (shade, _) = FileRoutingService.MatchTarget(@"C:\x\a.png", new[] { inbox, images });

            Assert.Same(images, shade);
        }

        [Fact]
        public void NoRuleMatch_FallsBackToAutoInboxTab()
        {
            var inbox = new ShadeModel { Title = "Inbox" };
            inbox.Tabs.Add(new ShadeTabModel { Title = "Normal" });
            inbox.Tabs.Add(new ShadeTabModel { Title = "Eingang", IsAutoOrganizer = true });

            Assert.Same(inbox.Tabs[1], MatchTab(@"C:\x\unbekannt.xyz", ShadeWithTabRule(".png"), inbox));
        }

        [Fact]
        public void NoRuleMatch_FallsBackToAutoOrganizerShadeActiveTab()
        {
            var inbox = new ShadeModel { Title = "Inbox", IsAutoOrganizer = true };
            inbox.Tabs.Add(new ShadeTabModel());
            inbox.Tabs.Add(new ShadeTabModel());
            inbox.ActiveTabIndex = 1;

            Assert.Same(inbox.Tabs[1], MatchTab(@"C:\x\a.xyz", inbox));
        }

        [Fact]
        public void RuleTabWithLegacyInboxFlag_IsNoCatchAll()
        {
            // Ältere Versionen setzten IsAutoOrganizer zusammen mit den Regeln eines Tabs
            var stl = new ShadeModel { Title = "3D" };
            stl.Tabs.Add(new ShadeTabModel { AutoOrganizeRules = ".stl", IsAutoOrganizer = true });
            var inbox = new ShadeModel { Title = "Inbox", IsAutoOrganizer = true };
            inbox.Tabs.Add(new ShadeTabModel());

            Assert.Same(stl, FileRoutingService.MatchTarget(@"C:\x\teil.stl", new[] { stl, inbox }).Shade);
            Assert.Same(inbox, FileRoutingService.MatchTarget(@"C:\x\brief.pdf", new[] { stl, inbox }).Shade);
        }

        [Fact]
        public void SetMainInbox_LeavesExactlyOneInbox()
        {
            var a = new ShadeModel { Title = "A", IsAutoOrganizer = true };
            a.Tabs.Add(new ShadeTabModel { IsAutoOrganizer = true });
            var b = new ShadeModel { Title = "B" };
            b.Tabs.Add(new ShadeTabModel());
            var rules = ShadeWithTabRule(".stl", "3D");
            var shades = new[] { a, b, rules };

            FileRoutingService.SetMainInbox(shades, b);

            Assert.Same(b, FileRoutingService.GetMainInbox(shades));
            Assert.False(a.IsAutoOrganizer);
            Assert.False(a.Tabs[0].IsAutoOrganizer);
            Assert.Equal(".stl", rules.Tabs[0].AutoOrganizeRules);
            Assert.Same(b, FileRoutingService.MatchTarget(@"C:\x\x.xyz", shades).Shade);
        }

        [Fact]
        public void NormalizeMainInbox_KeepsFirstMarkedShade()
        {
            var first = new ShadeModel { Title = "Erste" };
            first.Tabs.Add(new ShadeTabModel { IsAutoOrganizer = true });
            var second = new ShadeModel { Title = "Zweite", IsAutoOrganizer = true };
            second.Tabs.Add(new ShadeTabModel());
            var shades = new List<ShadeModel> { first, second };

            FileRoutingService.NormalizeMainInbox(shades);

            Assert.True(first.IsAutoOrganizer);
            Assert.True(first.Tabs[0].IsAutoOrganizer);
            Assert.False(second.IsAutoOrganizer);
        }

        [Fact]
        public void SetMainInbox_Null_RemovesInbox()
        {
            var a = new ShadeModel { Title = "A", IsAutoOrganizer = true };
            a.Tabs.Add(new ShadeTabModel { IsAutoOrganizer = true });

            FileRoutingService.SetMainInbox(new[] { a }, null);

            Assert.Null(FileRoutingService.GetMainInbox(new[] { a }));
            Assert.Null(FileRoutingService.MatchTarget(@"C:\x\a.xyz", new[] { a }).Shade);
        }

        [Theory]
        [InlineData("steam://rungameid/1?0", "steam://rungameid/1*", true)]
        [InlineData("steam://rungameid/12", "steam://rungameid/1?", true)] // „?“ gilt jetzt auch bei URLs
        [InlineData("steam://rungameid/123", "steam://rungameid/1?", false)]
        [InlineData("Setup.exe", "setup*", true)]
        [InlineData("Bild01.png", "Bild??.png", true)]
        [InlineData("a+b(1).txt", "a+b(?).txt", true)] // Regex-Sonderzeichen gelten wörtlich
        public void Wildcard_GleicheRegelnFuerNamenUndUrls(string input, string pattern, bool expected)
        {
            Assert.Equal(expected, FileRoutingService.IsWildcardMatch(input, pattern));
        }
    }
}
