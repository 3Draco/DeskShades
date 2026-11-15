using System.Text;
using DeskShades.Services;

namespace DeskShades.Tests
{
    public class RecycleBinServiceTests : IDisposable
    {
        private readonly TempDirectory _temp = new();

        public void Dispose() => _temp.Dispose();

        /// <summary>$I-Datei im Format ab Windows 10 (Version 2).</summary>
        private static byte[] InfoV2(string originalPath, DateTime deletedUtc)
        {
            var path = Encoding.Unicode.GetBytes(originalPath + "\0");
            var data = new List<byte>();
            data.AddRange(BitConverter.GetBytes(2L));
            data.AddRange(BitConverter.GetBytes(123L));
            data.AddRange(BitConverter.GetBytes(deletedUtc.ToFileTimeUtc()));
            data.AddRange(BitConverter.GetBytes(path.Length / 2));
            data.AddRange(path);
            return data.ToArray();
        }

        /// <summary>$I-Datei im Format von Vista/7 (Version 1, Pfad mit fester Länge).</summary>
        private static byte[] InfoV1(string originalPath, DateTime deletedUtc)
        {
            var data = new byte[24 + 520];
            BitConverter.GetBytes(1L).CopyTo(data, 0);
            BitConverter.GetBytes(deletedUtc.ToFileTimeUtc()).CopyTo(data, 16);
            Encoding.Unicode.GetBytes(originalPath).CopyTo(data, 24);
            return data;
        }

        [Fact]
        public void ParseInfoFile_ReadsBothVersions()
        {
            var when = new DateTime(2026, 10, 28, 12, 0, 0, DateTimeKind.Utc);
            Assert.Equal((@"C:\Users\x\Desktop\a.txt", when), RecycleBinService.ParseInfoFile(InfoV2(@"C:\Users\x\Desktop\a.txt", when)));
            Assert.Equal((@"C:\Users\x\Desktop\b.txt", when), RecycleBinService.ParseInfoFile(InfoV1(@"C:\Users\x\Desktop\b.txt", when)));
            Assert.Null(RecycleBinService.ParseInfoFile(new byte[10]));
        }

        [Fact]
        public void RestoreFrom_MovesNewestMatchBack()
        {
            var bin = _temp.Combine("bin");
            Directory.CreateDirectory(bin);
            var original = _temp.Combine("Desktop", "Notiz.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(original)!);
            var now = DateTime.UtcNow;

            // Ältere Löschung derselben Datei und die gesuchte, neuere
            File.WriteAllBytes(Path.Combine(bin, "$IAAA.txt"), InfoV2(original, now.AddHours(-1)));
            File.WriteAllText(Path.Combine(bin, "$RAAA.txt"), "alt");
            File.WriteAllBytes(Path.Combine(bin, "$IBBB.txt"), InfoV2(original, now));
            File.WriteAllText(Path.Combine(bin, "$RBBB.txt"), "neu");

            Assert.True(RecycleBinService.RestoreFrom(bin, original, now.AddSeconds(-1)));

            Assert.Equal("neu", File.ReadAllText(original));
            Assert.False(File.Exists(Path.Combine(bin, "$IBBB.txt")));
            Assert.True(File.Exists(Path.Combine(bin, "$RAAA.txt")));
        }

        [Fact]
        public void RestoreFrom_RestoresFolder()
        {
            var bin = _temp.Combine("bin");
            var data = Path.Combine(bin, "$RCCC");
            Directory.CreateDirectory(data);
            File.WriteAllText(Path.Combine(data, "inhalt.txt"), "x");
            var original = _temp.Combine("Ordner");
            File.WriteAllBytes(Path.Combine(bin, "$ICCC"), InfoV2(original, DateTime.UtcNow));

            Assert.True(RecycleBinService.RestoreFrom(bin, original, DateTime.UtcNow.AddSeconds(-1)));
            Assert.True(File.Exists(Path.Combine(original, "inhalt.txt")));
        }

        [Fact]
        public void RestoreFrom_NeverOverwritesExisting()
        {
            var bin = _temp.Combine("bin");
            Directory.CreateDirectory(bin);
            var original = _temp.CreateFile("Notiz.txt", "neu angelegt");
            File.WriteAllBytes(Path.Combine(bin, "$IDDD.txt"), InfoV2(original, DateTime.UtcNow));
            File.WriteAllText(Path.Combine(bin, "$RDDD.txt"), "gelöscht");

            Assert.False(RecycleBinService.RestoreFrom(bin, original, DateTime.UtcNow.AddSeconds(-1)));
            Assert.Equal("neu angelegt", File.ReadAllText(original));
        }

        [Fact]
        public void RestoreFrom_IgnoresDeletionsBeforeTheAction()
        {
            var bin = _temp.Combine("bin");
            Directory.CreateDirectory(bin);
            var original = _temp.Combine("Notiz.txt");
            File.WriteAllBytes(Path.Combine(bin, "$IEEE.txt"), InfoV2(original, DateTime.UtcNow.AddDays(-2)));
            File.WriteAllText(Path.Combine(bin, "$REEE.txt"), "alt");

            Assert.False(RecycleBinService.RestoreFrom(bin, original, DateTime.UtcNow.AddSeconds(-1)));
            Assert.False(File.Exists(original));
        }
    }
}
