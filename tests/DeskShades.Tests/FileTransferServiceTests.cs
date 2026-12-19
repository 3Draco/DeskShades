using System.Diagnostics;
using DeskShades.Services;

namespace DeskShades.Tests
{
    public class FileTransferServiceTests : IDisposable
    {
        private readonly TempDirectory _temp = new();

        public void Dispose() => _temp.Dispose();

        // --- GetUniqueTargetPath ---

        [Fact]
        public void GetUniqueTargetPath_FreeName_ReturnsSamePath()
        {
            var result = FileTransferService.GetUniqueTargetPath(_temp.Path, "Bericht.pdf", isDirectory: false);
            Assert.Equal(_temp.Combine("Bericht.pdf"), result);
        }

        [Fact]
        public void GetUniqueTargetPath_ExistingFile_AppendsCounterBeforeExtension()
        {
            _temp.CreateFile("Bericht.pdf");
            _temp.CreateFile("Bericht (2).pdf");

            var result = FileTransferService.GetUniqueTargetPath(_temp.Path, "Bericht.pdf", isDirectory: false);

            Assert.Equal(_temp.Combine("Bericht (3).pdf"), result);
        }

        [Fact]
        public void GetUniqueTargetPath_DirectoryWithDot_KeepsWholeNameAsBase()
        {
            _temp.CreateDirectory("Projekt.v2");

            var result = FileTransferService.GetUniqueTargetPath(_temp.Path, "Projekt.v2", isDirectory: true);

            Assert.Equal(_temp.Combine("Projekt.v2 (2)"), result);
        }

        [Fact]
        public void GetUniqueTargetPath_FileNameTakenByDirectory_IsNotReused()
        {
            _temp.CreateDirectory("Notizen.txt");

            var result = FileTransferService.GetUniqueTargetPath(_temp.Path, "Notizen.txt", isDirectory: false);

            Assert.Equal(_temp.Combine("Notizen (2).txt"), result);
        }

        // --- IsSameOrSubPath ---

        [Theory]
        [InlineData(@"C:\Users\Max\Desktop", @"C:\Users\Max\Desktop", true)]
        [InlineData(@"C:\Users\Max\Desktop\Max", @"C:\Users\Max", true)]
        [InlineData(@"c:\users\max\desktop", @"C:\Users\Max", true)]
        [InlineData(@"C:\Users\Max\Desktop\", @"C:\Users\Max\Desktop", true)]
        [InlineData(@"C:\Users\Max\Desktop", @"C:\Users\Max\Desktop\", true)]
        [InlineData(@"C:\Users\Max\Desktop\..\Desktop\X", @"C:\Users\Max\Desktop", true)]
        [InlineData(@"C:\Users\Max\Desktop", @"C:\Users\Max\Desk", false)]
        [InlineData(@"C:\Users\Max", @"C:\Users\Max\Desktop", false)]
        [InlineData(@"D:\Users\Max\Desktop", @"C:\Users\Max", false)]
        public void IsSameOrSubPath(string path, string ancestor, bool expected)
        {
            Assert.Equal(expected, FileTransferService.IsSameOrSubPath(path, ancestor));
        }

        // --- TransferToDesktop ---

        [Fact]
        public void TransferToDesktop_CopyFile_KeepsSource()
        {
            var source = _temp.CreateFile(@"src\a.txt", "inhalt");
            var target = _temp.Combine(@"desk\a.txt");
            Directory.CreateDirectory(_temp.Combine("desk"));

            FileTransferService.TransferToDesktop(source, target, move: false);

            Assert.True(File.Exists(source));
            Assert.Equal("inhalt", File.ReadAllText(target));
        }

        [Fact]
        public void TransferToDesktop_CopyDirectory_CopiesRecursively()
        {
            _temp.CreateFile(@"src\Ordner\a.txt", "A");
            _temp.CreateFile(@"src\Ordner\Unter\b.txt", "B");
            _temp.CreateDirectory(@"src\Ordner\Leer");
            var target = _temp.Combine(@"desk\Ordner");
            Directory.CreateDirectory(_temp.Combine("desk"));

            FileTransferService.TransferToDesktop(_temp.Combine(@"src\Ordner"), target, move: false);

            Assert.Equal("A", File.ReadAllText(Path.Combine(target, "a.txt")));
            Assert.Equal("B", File.ReadAllText(Path.Combine(target, @"Unter\b.txt")));
            Assert.True(Directory.Exists(Path.Combine(target, "Leer")));
            Assert.True(Directory.Exists(_temp.Combine(@"src\Ordner")));
        }

        [Fact]
        public void TransferToDesktop_MoveDirectorySameVolume_RemovesSource()
        {
            _temp.CreateFile(@"src\Ordner\a.txt");
            var source = _temp.Combine(@"src\Ordner");
            var target = _temp.Combine(@"desk\Ordner");
            Directory.CreateDirectory(_temp.Combine("desk"));

            FileTransferService.TransferToDesktop(source, target, move: true);

            Assert.False(Directory.Exists(source));
            Assert.True(File.Exists(Path.Combine(target, "a.txt")));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TransferToDesktop_TargetInsideSource_ThrowsWithoutCreatingAnything(bool move)
        {
            // Entspricht "Benutzerprofil auf den Shade ziehen": Ziel (Profil\Desktop\Profil) liegt in der Quelle
            var profile = _temp.CreateDirectory("Profil");
            _temp.CreateFile(@"Profil\Desktop\datei.txt");
            var target = Path.Combine(profile, "Desktop", "Profil");

            Assert.Throws<IOException>(() => FileTransferService.TransferToDesktop(profile, target, move));

            Assert.False(Directory.Exists(target));
            Assert.True(File.Exists(Path.Combine(profile, @"Desktop\datei.txt")));
        }

        [Fact]
        public void TransferToDesktop_DesktopFolderItself_Throws()
        {
            var desktop = _temp.CreateDirectory("Desktop");
            var target = Path.Combine(desktop, "Desktop");

            Assert.Throws<IOException>(() => FileTransferService.TransferToDesktop(desktop, target, move: false));
            Assert.False(Directory.Exists(target));
        }

        [Fact]
        public void CopyDirectory_SkipsJunctions()
        {
            var source = _temp.CreateDirectory("Quelle");
            _temp.CreateFile(@"Quelle\a.txt");
            // Junction zeigt auf die Quelle selbst - ohne Schutz wäre das eine Endlosschleife
            CreateJunction(Path.Combine(source, "Schleife"), source);
            var target = _temp.Combine("Ziel");

            bool complete = FileTransferService.CopyDirectory(source, target);

            Assert.True(File.Exists(Path.Combine(target, "a.txt")));
            Assert.False(Directory.Exists(Path.Combine(target, "Schleife")));
            // Übersprungen: beim Verschieben über Laufwerke darf die Quelle dann nicht gelöscht werden
            Assert.False(complete);
        }

        [Fact]
        public void CopyDirectory_WithoutLinks_IsComplete()
        {
            _temp.CreateFile(@"Quelle\Unter\a.txt");
            Assert.True(FileTransferService.CopyDirectory(_temp.Combine("Quelle"), _temp.Combine("Ziel")));
        }

        [Fact]
        public void TransferToDesktop_JunctionAsSource_TargetInsideRealFolder_Throws()
        {
            // Junction auf das „Profil“, Ziel liegt im echten Profil: ohne Auflösen endlose Kopie in sich selbst
            var profile = _temp.CreateDirectory("Profil");
            _temp.CreateFile(@"Profil\a.txt");
            var link = _temp.Combine("Link");
            CreateJunction(link, profile);
            var target = Path.Combine(profile, "Desktop", "Link");
            Directory.CreateDirectory(Path.Combine(profile, "Desktop"));

            Assert.Throws<IOException>(() => FileTransferService.TransferToDesktop(link, target, move: false));
            Assert.False(Directory.Exists(target));
        }

        private static void CreateJunction(string link, string target)
        {
            // Junctions brauchen (anders als Symlinks) keine Admin-Rechte oder den Entwicklermodus
            var psi = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var process = Process.Start(psi)!;
            process.WaitForExit();
            Assert.True(process.ExitCode == 0 && Directory.Exists(link), "Junction konnte nicht angelegt werden");
        }

        // --- TryNormalizeFileName ---

        [Theory]
        [InlineData("Bericht", "Bericht")]
        [InlineData("  Bericht  ", "Bericht")]
        [InlineData("Bericht.", "Bericht")]
        [InlineData("Bericht. . ", "Bericht")]
        [InlineData("Bericht.pdf", "Bericht.pdf")]
        [InlineData(".gitignore", ".gitignore")]
        public void TryNormalizeFileName_Valid(string input, string expected)
        {
            Assert.True(FileTransferService.TryNormalizeFileName(input, out var name));
            Assert.Equal(expected, name);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData(".")]
        [InlineData("..")]
        [InlineData("a/b")]
        [InlineData(@"a\b")]
        [InlineData("a:b")]
        [InlineData("a*b")]
        [InlineData("a?b")]
        [InlineData("a\"b")]
        [InlineData("a<b>")]
        [InlineData("a|b")]
        public void TryNormalizeFileName_Invalid(string? input)
        {
            Assert.False(FileTransferService.TryNormalizeFileName(input, out _));
        }
    }
}
