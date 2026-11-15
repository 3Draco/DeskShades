namespace DeskShades.Tests
{
    /// <summary>Eigener Temp-Ordner pro Test, wird danach samt Inhalt gelöscht.</summary>
    internal sealed class TempDirectory : IDisposable
    {
        public string Path { get; }

        public TempDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "DeskShades.Tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Combine(params string[] parts) => System.IO.Path.Combine(new[] { Path }.Concat(parts).ToArray());

        public string CreateFile(string relativePath, string content = "x")
        {
            var full = Combine(relativePath);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
            return full;
        }

        public string CreateDirectory(string relativePath) => Directory.CreateDirectory(Combine(relativePath)).FullName;

        public void Dispose()
        {
            try
            {
                // Directory.Delete folgt keinen Junctions, entfernt nur den Link
                Directory.Delete(Path, recursive: true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
