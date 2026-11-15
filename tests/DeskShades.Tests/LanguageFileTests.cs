using System.Text.Json;

namespace DeskShades.Tests;

/// <summary>Sprachdateien: gleiche Schlüssel in allen Sprachen.</summary>
public class LanguageFileTests
{
    private static Dictionary<string, string> Load(string culture)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src", "DeskShades", "lang"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var path = Path.Combine(dir!.FullName, "src", "DeskShades", "lang", culture + ".json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return doc.RootElement.GetProperty("Strings").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString() ?? "");
    }

    [Fact]
    public void AlleSprachenHabenDieselbenSchluessel()
    {
        var de = Load("de-DE");
        var en = Load("en-US");
        Assert.Empty(de.Keys.Except(en.Keys));
        Assert.Empty(en.Keys.Except(de.Keys));
    }
}
