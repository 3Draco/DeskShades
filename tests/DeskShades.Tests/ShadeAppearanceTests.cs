using System.Reflection;
using DeskShades.Models;

namespace DeskShades.Tests
{
    public class ShadeAppearanceTests
    {
        // ShadeModel-Felder, die bewusst NICHT zum Aussehen gehören
        private static readonly HashSet<string> NotAppearance = new()
        {
            nameof(ShadeModel.Id), nameof(ShadeModel.Title),
            nameof(ShadeModel.X), nameof(ShadeModel.Y), nameof(ShadeModel.Width), nameof(ShadeModel.Height),
            nameof(ShadeModel.IsRolledUp), nameof(ShadeModel.ExpandedHeight), nameof(ShadeModel.DisplayProfiles),
            nameof(ShadeModel.IsAlwaysOnTop), nameof(ShadeModel.IsAutoOrganizer), nameof(ShadeModel.AutoOrganizeExtensions),
            nameof(ShadeModel.ExcludeFromQuickHide), nameof(ShadeModel.HiddenOverride), nameof(ShadeModel.SingleClickLaunch), nameof(ShadeModel.AutoArrangeIcons), nameof(ShadeModel.CenterHorizontally), nameof(ShadeModel.CenterVertically), nameof(ShadeModel.LegacyCenterIcons),
            nameof(ShadeModel.Tabs), nameof(ShadeModel.ActiveTabIndex), nameof(ShadeModel.LegacyItems),
            nameof(ShadeModel.FontFamilyName) // Altlast, ergibt sich aus Title-/ItemFontFamilyName
        };

        private static PropertyInfo[] AppearanceProperties =>
            typeof(ShadeAppearance).GetProperties(BindingFlags.Public | BindingFlags.Instance);

        [Fact]
        public void EveryShadeModelProperty_IsClassified()
        {
            var appearance = AppearanceProperties.Select(p => p.Name).ToHashSet();
            var unclassified = typeof(ShadeModel).GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.CanWrite)
                .Select(p => p.Name)
                .Where(n => !appearance.Contains(n) && !NotAppearance.Contains(n))
                .ToList();

            Assert.Empty(unclassified);
            Assert.Empty(appearance.Intersect(NotAppearance));
        }

        [Fact]
        public void CopyAndApply_TransfersAllAppearanceFields()
        {
            var source = new ShadeModel();
            int i = 1;
            foreach (var p in AppearanceProperties)
            {
                var target = typeof(ShadeModel).GetProperty(p.Name)!;
                object value = p.PropertyType == typeof(bool) ? !(bool)target.GetValue(source)!
                    : p.PropertyType == typeof(int) ? i
                    : p.PropertyType == typeof(double) ? i + 0.5
                    : "#" + p.Name;
                target.SetValue(source, value);
                i++;
            }

            var dest = new ShadeModel();
            ShadeAppearance.From(source).ApplyTo(dest);

            foreach (var p in AppearanceProperties)
            {
                var prop = typeof(ShadeModel).GetProperty(p.Name)!;
                Assert.Equal(prop.GetValue(source), prop.GetValue(dest));
            }
        }

        [Fact]
        public void Apply_KeepsTitlePositionAndItems()
        {
            var source = new ShadeModel { Title = "Vorlage", X = 10, Y = 20, Width = 500, BackgroundColorHex = "#11223344" };
            var dest = new ShadeModel { Title = "Spiele", X = 300, Y = 400, Width = 200, IsAutoOrganizer = true };
            dest.EnsureTabs();
            dest.ActiveTab.Items.Add(new ShadeItemModel { TargetPath = @"C:\spiel.lnk" });

            ShadeAppearance.From(source).ApplyTo(dest);

            Assert.Equal("#11223344", dest.BackgroundColorHex);
            Assert.Equal("Spiele", dest.Title);
            Assert.Equal(300, dest.X);
            Assert.Equal(400, dest.Y);
            Assert.Equal(200, dest.Width);
            Assert.True(dest.IsAutoOrganizer);
            Assert.Single(dest.AllItems);
        }
    }
}
