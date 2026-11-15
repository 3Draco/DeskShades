using DeskShades.Services;

namespace DeskShades.Tests;

public class ThemeServiceTests
{
    [Theory]
    [InlineData("System", "System")]
    [InlineData("dark", "Dark")]
    [InlineData("Cyber", "System")] // Design 2026-11 entfernt
    [InlineData("Cyberpunk", "System")] // noch älterer Name
    [InlineData(null, "System")]
    [InlineData("Unbekannt", "System")]
    public void Normalize_EntfernteUndUnbekannteDesignsWerdenSystem(string? value, string expected)
    {
        Assert.Equal(expected, ThemeService.Normalize(value));
    }
}
