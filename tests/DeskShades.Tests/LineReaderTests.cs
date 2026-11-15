using System.Text;
using DeskShades.Remote;

namespace DeskShades.Tests;

public class LineReaderTests
{
    private static LineReader Reader(string text, int max = 100, int buffer = 8192) =>
        new(new MemoryStream(Encoding.UTF8.GetBytes(text)), max, buffer);

    [Fact]
    public async Task LiestZeilenUeberPuffergrenzenHinweg()
    {
        // Puffer von 3 Byte: Zeilen und das mehrbytige „ü“ liegen quer über mehreren Lesevorgängen
        var reader = Reader("show\nhüde x\n\nlast", buffer: 3);
        Assert.Equal("show", await reader.ReadLineAsync(default));
        Assert.Equal("hüde x", await reader.ReadLineAsync(default));
        Assert.Equal("", await reader.ReadLineAsync(default));
        // Rest ohne Zeilenumbruch gilt nicht als Zeile
        Assert.Null(await reader.ReadLineAsync(default));
    }

    [Fact]
    public async Task UeberlangeZeileWirftIOException()
    {
        var reader = Reader(new string('a', 11) + "\n", max: 10);
        await Assert.ThrowsAsync<IOException>(() => reader.ReadLineAsync(default));
    }

    [Fact]
    public async Task ZeileGenauAmLimitIstErlaubt()
    {
        var reader = Reader(new string('a', 10) + "\n", max: 10);
        Assert.Equal(new string('a', 10), await reader.ReadLineAsync(default));
    }
}
