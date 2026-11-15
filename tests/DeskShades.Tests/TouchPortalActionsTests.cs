using System.Text.Json;
using DeskShades.Remote;
using DeskShades.TouchPortal;

namespace DeskShades.Tests;

public class TouchPortalActionsTests
{
    [Theory]
    [InlineData(PluginActions.AllVisibility, "Hide", ControlProtocol.Hide)]
    [InlineData(PluginActions.ShadeVisibility, "Toggle", ControlProtocol.Toggle)]
    [InlineData(PluginActions.AllFront, "Bring to front", ControlProtocol.Peek)]
    [InlineData(PluginActions.ShadeFront, "Back to desktop", ControlProtocol.Unpeek)]
    [InlineData(PluginActions.ShadePin, "Pin on top", ControlProtocol.Pin)]
    [InlineData(PluginActions.ShadePin, "Toggle", ControlProtocol.TogglePin)]
    [InlineData(PluginActions.AllVisibility, "Pin on top", null)]
    [InlineData("com.draco.deskshades.action.unknown", "Show", null)]
    public void ToVerb(string actionId, string mode, string? expected)
    {
        Assert.Equal(expected, PluginActions.ToVerb(actionId, mode));
    }

    /// <summary>Jede Aktion, jeder Modus und jedes Datenfeld der entry.tp muss im Code bekannt sein (und umgekehrt).</summary>
    [Fact]
    public void EntryTp_PasstZumCode()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "DeskShades.TouchPortal", "entry.tp");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        Assert.Equal(PluginActions.PluginId, doc.RootElement.GetProperty("id").GetString());

        var category = doc.RootElement.GetProperty("categories")[0];
        var actionIds = new List<string>();
        foreach (var action in category.GetProperty("actions").EnumerateArray())
        {
            var id = action.GetProperty("id").GetString()!;
            actionIds.Add(id);
            var data = action.GetProperty("data").EnumerateArray().ToDictionary(d => d.GetProperty("id").GetString()!);

            Assert.True(data.ContainsKey(PluginActions.ModeDataId(id)), id);
            foreach (var mode in data[PluginActions.ModeDataId(id)].GetProperty("valueChoices").EnumerateArray())
            {
                Assert.NotNull(PluginActions.ToVerb(id, mode.GetString()));
            }
            Assert.Equal(PluginActions.ShadeActions.Contains(id), data.ContainsKey(PluginActions.ShadeDataId(id)));
        }
        Assert.Equal(
            new[] { PluginActions.AllVisibility, PluginActions.AllFront }.Concat(PluginActions.ShadeActions).OrderBy(x => x),
            actionIds.OrderBy(x => x));

        var states = category.GetProperty("states").EnumerateArray().Select(s => s.GetProperty("id").GetString()).ToList();
        Assert.Contains(PluginActions.StateRunning, states);
        Assert.Contains(PluginActions.StateHidden, states);
        Assert.Contains(PluginActions.StateFront, states);
        Assert.Contains(PluginActions.StateShadeCount, states);

        // Events reagieren auf einen State: dessen Werte müssen zu den Auswahlwerten des Events passen
        var stateById = category.GetProperty("states").EnumerateArray().ToDictionary(s => s.GetProperty("id").GetString()!);
        var triggered = new List<string>();
        foreach (var ev in category.GetProperty("events").EnumerateArray())
        {
            var stateId = ev.GetProperty("valueStateId").GetString()!;
            if (stateId == "")
            {
                // Vom Plugin per triggerEvent ausgelöst: lokale Werte müssen zu den im Code gesendeten passen
                var eventId = ev.GetProperty("id").GetString()!;
                triggered.Add(eventId);
                var locals = ev.GetProperty("localstates").EnumerateArray().Select(l => l.GetProperty("id").GetString()).ToList();
                Assert.Equal(new[] { PluginActions.LocalShadeName(eventId) }, locals);
                continue;
            }
            Assert.True(stateById.ContainsKey(stateId), stateId);
            var choices = ev.GetProperty("valueChoices").EnumerateArray().Select(v => v.GetString()).ToList();
            Assert.Equal(new[] { PluginActions.On, PluginActions.Off }, choices);
            Assert.Equal(choices, stateById[stateId].GetProperty("valueChoices").EnumerateArray().Select(v => v.GetString()));
        }
        Assert.Equal(PluginActions.TriggeredEvents.OrderBy(x => x), triggered.OrderBy(x => x));
    }
}
