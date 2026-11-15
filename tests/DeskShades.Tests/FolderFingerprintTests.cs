using Fingerprint = DeskShades.Views.ShadeUndoAction.FolderFingerprint;

namespace DeskShades.Tests;

/// <summary>Rückgängig einer Ordner-Kopie: nur wenn der Ordner seit dem Kopieren unverändert ist.</summary>
public class FolderFingerprintTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    private string CopiedFolder()
    {
        _temp.CreateFile(@"Kopie\a.txt", "aaa");
        _temp.CreateFile(@"Kopie\Unter\b.txt", "bb");
        return _temp.Combine("Kopie");
    }

    [Fact]
    public void UnveraendertGleich()
    {
        var folder = CopiedFolder();
        Assert.Equal(Fingerprint.Of(folder), Fingerprint.Of(folder));
    }

    [Fact]
    public void NeueDateiImUnterordnerWeichtAb()
    {
        var folder = CopiedFolder();
        var before = Fingerprint.Of(folder);
        _temp.CreateFile(@"Kopie\Unter\neu.txt", "später dazu");
        Assert.NotEqual(before, Fingerprint.Of(folder));
    }

    [Fact]
    public void GeaenderteDateiWeichtAb()
    {
        var folder = CopiedFolder();
        var before = Fingerprint.Of(folder);
        File.WriteAllText(Path.Combine(folder, "a.txt"), "deutlich länger als vorher");
        Assert.NotEqual(before, Fingerprint.Of(folder));
    }

    [Fact]
    public void FehlenderOrdnerGibtNull()
    {
        Assert.Null(Fingerprint.Of(_temp.Combine("gibt-es-nicht")));
    }
}
