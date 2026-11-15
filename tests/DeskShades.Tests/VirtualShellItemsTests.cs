using DeskShades.Services;

namespace DeskShades.Tests
{
    public class VirtualShellItemsTests
    {
        [Theory]
        [InlineData("::{645FF040-5081-101B-9F08-00AA002F954E}")]
        [InlineData("::{20d04fe0-3aea-1069-a2d8-08002b30309d}")]
        [InlineData(@"::{26EE0668-A00A-44D7-9371-BEB064C98683}\::{BB06C0E4-D293-4F75-8A90-CB05B6477EEE}")]
        public void IsVirtual_NamespaceFolders_True(string path)
        {
            Assert.True(VirtualShellItems.IsVirtual(path));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData(@"C:\Users\Test\Desktop\datei.txt")]
        [InlineData(@"C:\")]
        [InlineData("steam://rungameid/123")]
        [InlineData("shell:::{645FF040-5081-101B-9F08-00AA002F954E}")]
        // Element in einem virtuellen Ordner (z.B. Datei auf einem Smartphone) – ohne Gerät nicht erreichbar
        [InlineData(@"::{20D04FE0-3AEA-1069-A2D8-08002B30309D}\\?\usb#vid_04e8\Phone\DCIM\bild.jpg")]
        [InlineData(@"::{031E4825-7B94-4DC3-B131-E946B44C8DD5}\Documents.library-ms")]
        public void IsVirtual_OtherPaths_False(string? path)
        {
            Assert.False(VirtualShellItems.IsVirtual(path));
        }

        [Fact]
        public void IsRecycleBin_IgnoresCase()
        {
            Assert.True(VirtualShellItems.IsRecycleBin("::{645ff040-5081-101b-9f08-00aa002f954e}"));
            Assert.False(VirtualShellItems.IsRecycleBin("::{20D04FE0-3AEA-1069-A2D8-08002B30309D}"));
        }

        [Fact]
        public void GetLaunchTarget_PrefixesShell()
        {
            Assert.Equal("shell:::{645FF040-5081-101B-9F08-00AA002F954E}", VirtualShellItems.GetLaunchTarget(VirtualShellItems.RecycleBinPath));
        }

        [Fact]
        public void GetDisplayName_RecycleBin_ReturnsLocalizedName()
        {
            var name = VirtualShellItems.GetDisplayName(VirtualShellItems.RecycleBinPath);
            Assert.False(string.IsNullOrWhiteSpace(name));
            Assert.DoesNotContain("{", name);
        }
    }
}
