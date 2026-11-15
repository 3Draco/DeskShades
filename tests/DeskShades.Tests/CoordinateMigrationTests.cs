using System.Drawing;
using DeskShades.Models;
using DeskShades.Services;
using Monitor = DeskShades.Services.CoordinateMigration.Monitor;

namespace DeskShades.Tests;

/// <summary>Umrechnung alter Positionen (System-DPI) auf physische Pixel bei Per-Monitor-DPI.</summary>
public class CoordinateMigrationTests
{
    // Hochkant-Monitor 175 % links oberhalb, Hauptmonitor und dritter Monitor 100 %
    private static readonly Monitor[] Monitors =
    {
        new(new Rectangle(-1080, -2785, 1080, 3840), 1.75),
        new(new Rectangle(0, 0, 5760, 1080), 1.0),
        new(new Rectangle(5760, 0, 1920, 1080), 1.0),
    };

    private const string LegacyKey = "617x2194@-1080,-2785|5760x1080@0,0|1920x1080@5760,0";
    private const string PhysicalKey = "1080x3840@-1080,-2785|5760x1080@0,0|1920x1080@5760,0";

    [Fact]
    public void ShadeAufHauptmonitorBleibt()
    {
        Assert.Equal((4412.0, 236.0), CoordinateMigration.ToPhysical(4412, 236, Monitors, 1.0));
    }

    [Fact]
    public void ShadeAufHochkantMonitorWirdAufPhysischeKoordinatenGestreckt()
    {
        // Ecke bleibt, Abstand zur Monitorecke × 1,75
        Assert.Equal((-1080.0, -2785.0), CoordinateMigration.ToPhysical(-1080, -2785, Monitors, 1.0));
        Assert.Equal((-1080 + 175.0, -2785 + 350.0), CoordinateMigration.ToPhysical(-980, -2585, Monitors, 1.0));
    }

    [Fact]
    public void ProfilDerAktuellenAnordnungWirdUmbenanntUndUmgerechnet()
    {
        var shade = new ShadeModel { X = -980, Y = -2585, Width = 300, Height = 400 };
        shade.DisplayProfiles[LegacyKey] = new DisplayPositionModel { X = -980, Y = -2585, Width = 300, Height = 400 };
        shade.DisplayProfiles["5760x1080@0,0"] = new DisplayPositionModel { X = 10, Y = 20 };
        var settings = new AppSettings();
        settings.Shades.Add(shade);

        CoordinateMigration.Migrate(settings, Monitors, 1.0);

        Assert.Equal(CoordinateMigration.CurrentVersion, settings.CoordinateVersion);
        Assert.Equal((-905.0, -2435.0), (shade.X, shade.Y));
        Assert.Equal(300, shade.Width); // Größen bleiben DIPs
        Assert.False(shade.DisplayProfiles.ContainsKey(LegacyKey));
        Assert.Equal(-905, shade.DisplayProfiles[PhysicalKey].X);
        Assert.Equal(10, shade.DisplayProfiles["5760x1080@0,0"].X);
    }

    [Fact]
    public void LaeuftNurEinmal()
    {
        var shade = new ShadeModel { X = -980, Y = -2585 };
        var settings = new AppSettings();
        settings.Shades.Add(shade);
        CoordinateMigration.Migrate(settings, Monitors, 1.0);
        CoordinateMigration.Migrate(settings, Monitors, 1.0);
        Assert.Equal((-905.0, -2435.0), (shade.X, shade.Y));
    }

    [Fact]
    public void HauptmonitorMit150ProzentRechnetSystemDipsUm()
    {
        var monitors = new[] { new Monitor(new Rectangle(0, 0, 3840, 2160), 1.5) };
        Assert.Equal((300.0, 150.0), CoordinateMigration.ToPhysical(200, 100, monitors, 1.5));
    }
}
