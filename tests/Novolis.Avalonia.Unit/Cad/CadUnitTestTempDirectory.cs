namespace Novolis.Avalonia.Unit.Cad;

internal sealed class CadUnitTestTempDirectory : IDisposable
{
    internal CadUnitTestTempDirectory(string namePrefix)
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), namePrefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    internal string Path { get; }

    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); } catch { /* ignore */ }
    }
}