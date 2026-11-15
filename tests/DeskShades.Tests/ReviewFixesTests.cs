using System.Text.Json;
using DeskShades.Models;
using DeskShades.Services;

namespace DeskShades.Tests;

/// <summary>Absicherungen aus dem Code-Review vom 2026-11-14.</summary>
public class ReviewFixesTests
{
    [Theory]
    [InlineData("CON", true)]
    [InlineData("nul.txt", true)]
    [InlineData("Com1", true)]
    [InlineData("LPT9.log", true)]
    [InlineData("CONsole", false)]
    [InlineData("Bericht.txt", false)]
    public void IsReservedDeviceName(string name, bool expected)
    {
        Assert.Equal(expected, FileTransferService.IsReservedDeviceName(name));
    }

    [Fact]
    public void TryNormalizeFileName_WeistGeraetenamenAb()
    {
        Assert.False(FileTransferService.TryNormalizeFileName("aux.txt", out _));
        Assert.True(FileTransferService.TryNormalizeFileName("Auxiliar.txt", out _));
    }

    [Theory]
    [InlineData(@"..\..\Windows\evil", ".._.._Windows_evil")]
    [InlineData("a:b/c", "a_b_c")]
    [InlineData("  ", "Neu")]
    [InlineData("CON", "CON_")]
    [InlineData("Textdokument", "Textdokument")]
    public void SanitizeFileName(string input, string expected)
    {
        Assert.Equal(expected, FileTransferService.SanitizeFileName(input, "Neu"));
    }

    [Theory]
    [InlineData("\"C:\\Program Files\\App\\app.exe\" /new \"%1\"", "C:\\Program Files\\App\\app.exe", "/new \"C:\\Users\\x\\Neu 1.txt\"")]
    [InlineData("\"C:\\App\\app.exe\" %1", "C:\\App\\app.exe", "\"C:\\Users\\x\\Neu 1.txt\"")]
    [InlineData("notepad.exe %1", "notepad.exe", "\"C:\\Users\\x\\Neu 1.txt\"")]
    public void TrySplitCommand_SetztPfadInAnfuehrungszeichen(string command, string exe, string args)
    {
        Assert.True(ShellNewService.TrySplitCommand(command, @"C:\Users\x\Neu 1.txt", out var e, out var a));
        Assert.Equal(exe, e);
        Assert.Equal(args, a);
    }

    [Fact]
    public void TrySplitCommand_UnvollstaendigeAnfuehrungszeichen()
    {
        Assert.False(ShellNewService.TrySplitCommand("\"C:\\App\\app.exe %1", "x", out _, out _));
        Assert.False(ShellNewService.TrySplitCommand("   ", "x", out _, out _));
    }

    [Fact]
    public void IsValidIdList_PrueftLaengenfelder()
    {
        // gültig: ein Element (cb=4, 2 Byte Daten) + Abschluss 0
        Assert.True(VirtualShellItems.IsValidIdList(new byte[] { 4, 0, 1, 2, 0, 0 }, 0));
        // leere Liste (Desktop-Wurzel)
        Assert.True(VirtualShellItems.IsValidIdList(new byte[] { 0, 0 }, 0));
        // cb zeigt über das Pufferende
        Assert.False(VirtualShellItems.IsValidIdList(new byte[] { 200, 0, 1, 2 }, 0));
        // cb < 2 (Endlosschleife/Unsinn)
        Assert.False(VirtualShellItems.IsValidIdList(new byte[] { 1, 0, 0, 0 }, 0));
        // kein Abschluss
        Assert.False(VirtualShellItems.IsValidIdList(new byte[] { 4, 0, 1, 2 }, 0));
        // Offset außerhalb
        Assert.False(VirtualShellItems.IsValidIdList(new byte[] { 0, 0 }, 5));
        Assert.False(VirtualShellItems.IsValidIdList(new byte[] { 0, 0 }, -1));
    }

    [Fact]
    public void Sanitize_ReparierUnsinnigeWerte()
    {
        var json = """
            { "Shades": [ { "Width": -5, "Height": "NaN", "X": "Infinity", "IconScale": 99, "Tabs": null } ] }
            """;
        var settings = JsonSerializer.Deserialize<AppSettings>(json,
            new JsonSerializerOptions { NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals })!;
        SettingsSanitizer.Sanitize(settings);

        var shade = Assert.Single(settings.Shades);
        Assert.Equal(50, shade.Width);
        Assert.Equal(220, shade.Height);
        Assert.Equal(100, shade.X);
        Assert.Equal(3.0, shade.IconScale);
        Assert.Single(shade.Tabs);
    }

    [Fact]
    public void ChamferGeometry_FuelltGenauDieGroesseUndBegrenztDieSchraege()
    {
        var geometry = ShapeService.CreateChamferGeometry(300, 40, 30);
        Assert.Equal(new System.Windows.Rect(0, 0, 300, 40), geometry.Bounds);
        // Schräge höchstens halbe Höhe (20): die Mitte der linken Kante liegt noch in der Form
        Assert.True(geometry.FillContains(new System.Windows.Point(1, 20)));
        Assert.False(geometry.FillContains(new System.Windows.Point(1, 1)));
    }

    [Theory]
    [InlineData("shapes/cyber_badge.path", "shapes/plakette.path")]
    [InlineData("cyber_badge", "shapes/plakette.path")]
    [InlineData("shapes/shield.path", "shapes/shield.path")]
    [InlineData(null, null)]
    public void Sanitize_AlteFormNamenWerdenUmbenannt(string? path, string? expected)
    {
        Assert.Equal(expected, SettingsSanitizer.MigrateShapePath(path));
    }

    [Fact]
    public void Sanitize_ShadesNull()
    {
        var settings = JsonSerializer.Deserialize<AppSettings>("""{ "Shades": null }""")!;
        SettingsSanitizer.Sanitize(settings);
        Assert.Empty(settings.Shades);
    }
}
