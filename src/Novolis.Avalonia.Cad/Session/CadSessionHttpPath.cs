namespace Novolis.Avalonia.Cad.Session;

internal static class CadSessionHttpPath
{
    internal static string Normalize(string? absolutePath)
    {
        var path = (absolutePath ?? "/").TrimEnd('/');
        if (path.Length == 0)
            return "/";
        if (path.StartsWith("/agent/", StringComparison.OrdinalIgnoreCase))
            return "/session/" + path["/agent/".Length..];
        return path;
    }
}