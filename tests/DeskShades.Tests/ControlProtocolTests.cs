using DeskShades.Remote;
using DeskShades.Services;

namespace DeskShades.Tests;

public class ControlProtocolTests
{
    [Theory]
    [InlineData(new[] { "--hide" }, "hide")]
    [InlineData(new[] { "--autostart", "--SHOW" }, "show")]
    [InlineData(new[] { " --toggle-peek " }, "toggle-peek")]
    [InlineData(new[] { "--exit" }, "exit")]
    [InlineData(new[] { "--restart" }, null)]
    [InlineData(new string[0], null)]
    [InlineData(new[] { "hide", "-hide", "--hide;calc", "--pin" }, null)]
    public void FindCommand_NimmtNurBekannteArgumente(string[] args, string? expected)
    {
        Assert.Equal(expected, ControlPipeService.FindCommand(args));
    }

    [Theory]
    [InlineData("hide", "hide", null)]
    [InlineData("  TOGGLE-PEEK \r", "toggle-peek", null)]
    [InlineData("pin 3f2a9c1e-0000-4b1a-9d2e-123456789abc", "pin", "3f2a9c1e-0000-4b1a-9d2e-123456789abc")]
    [InlineData("show abc-123", "show", "abc-123")]
    [InlineData("subscribe", "subscribe", null)]
    [InlineData("exit", "exit", null)]
    public void TryParse_Gueltig(string line, string verb, string? shadeId)
    {
        Assert.True(ControlProtocol.TryParse(line, out var command));
        Assert.Equal(verb, command.Verb);
        Assert.Equal(shadeId, command.ShadeId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("delete")]
    [InlineData("pin")]                     // pin nur mit Shade
    [InlineData("subscribe abc")]
    [InlineData("exit abc")]                // beenden nur global
    [InlineData("hide ../etc")]
    [InlineData("hide a b")]
    [InlineData("hide abc;calc")]
    public void TryParse_Ungueltig(string line)
    {
        Assert.False(ControlProtocol.TryParse(line, out _));
    }

    [Fact]
    public void TryParse_LehntUeberlangeZeileAb()
    {
        Assert.False(ControlProtocol.TryParse("hide " + new string('a', ControlProtocol.MaxLineLength), out _));
    }

    [Fact]
    public void Format_IstUmkehrungVonTryParse()
    {
        var command = new ControlCommand(ControlProtocol.TogglePin, "abc-1");
        Assert.True(ControlProtocol.TryParse(ControlProtocol.Format(command), out var parsed));
        Assert.Equal(command, parsed);
    }

    [Fact]
    public void ShadeNames_MachtDoppelteUndLeereTitelEindeutig()
    {
        var names = ShadeNames.Build(new[]
        {
            new ShadeState { Id = "1", Title = "Spiele" },
            new ShadeState { Id = "2", Title = "spiele" },
            new ShadeState { Id = "3", Title = " " },
            new ShadeState { Id = "4", Title = "Spiele (2)" },
        });

        Assert.Equal(new[] { "Spiele", "spiele (2)", ShadeNames.Untitled, "Spiele (2) (2)" }, names.Select(n => n.Name));
        Assert.Equal(new[] { "1", "2", "3", "4" }, names.Select(n => n.Id));
    }
}
