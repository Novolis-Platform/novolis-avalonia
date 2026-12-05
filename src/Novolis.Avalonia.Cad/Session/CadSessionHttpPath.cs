namespace Novolis.Avalonia.Cad.Session;

internal static class CadSessionHttpPath
{
    internal static string Normalize(string? absolutePath)
    {
        var path = (absolutePath ?? "/").TrimEnd('/');
        return path.Length == 0 ? "/" : path;
    }
}