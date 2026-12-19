using DeskShades.Services;
using DeskShades.Views;

namespace DeskShades.Tests
{
    /// <summary>Absicherungen aus der Sicherheitsprüfung vom 2026-12-19.</summary>
    public class SecurityReviewTests : IDisposable
    {
        private readonly TempDirectory _temp = new();

        public void Dispose() => _temp.Dispose();

        private static string Desktop => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

        [Fact]
        public void IsOnDesktop_FileOnDesktop_True()
        {
            Assert.True(ShadeWindow.IsOnDesktop(Path.Combine(Desktop, "Bericht.pdf")));
        }

        [Theory]
        [InlineData("..")]   // = Benutzerprofil
        [InlineData(".")]    // = Desktop-Ordner selbst
        [InlineData(@"..\Desktop")]
        public void IsOnDesktop_DotSegments_False(string suffix)
        {
            // Solche Pfade aus Zwischenablage/Drag-Daten durften früher gelöscht werden
            Assert.False(ShadeWindow.IsOnDesktop(Path.Combine(Desktop, suffix)));
        }

        [Fact]
        public void IsOnDesktop_RelativePath_False()
        {
            Assert.False(ShadeWindow.IsOnDesktop("Bericht.pdf"));
        }

        [Fact]
        public void ShapeGeometry_OversizedPathFile_IsRejected()
        {
            // Über 1 MB Pfaddaten: abgelehnt statt die Oberfläche beim Parsen lahmzulegen
            var file = _temp.CreateFile("riesig.path", "M 0,0 " + string.Concat(Enumerable.Repeat("L 1,1 ", 200_000)) + "Z");
            Assert.Null(ShapeService.GetShapeGeometry(file));
        }

        [Fact]
        public void ShapeGeometry_SmallPathFile_Loads()
        {
            var file = _temp.CreateFile("klein.path", "M 0,0 L 10,0 L 10,10 Z");
            Assert.NotNull(ShapeService.GetShapeGeometry(file));
        }

        [Theory]
        [InlineData("{\"Info\":{\"Name\":\"x\"},\"Settings\":null}")]
        [InlineData("{\"Info\":{\"Name\":\"x\"}}")]
        [InlineData("[]")]
        public void RestoreSnapshot_WithoutSettings_ReturnsNull(string json)
        {
            // Früher wurde daraus eine leere Konfiguration und „Wiederherstellen“ entfernte alle Shades
            var file = _temp.CreateFile("snapshot.json", json);
            Assert.Null(SnapshotService.RestoreSnapshot(file));
        }

        [Fact]
        public void RestoreSnapshot_NullShadesInOldSnapshot_IsSanitized()
        {
            // Alter Snapshot (CoordinateVersion 0) mit "Shades": null - die Umrechnung stürzte daran ab
            var file = _temp.CreateFile("snapshot.json", "{\"Info\":{\"Name\":\"x\"},\"Settings\":{\"Shades\":null}}");
            var restored = SnapshotService.RestoreSnapshot(file);
            Assert.NotNull(restored);
            Assert.NotNull(restored!.Shades);
        }
    }
}
