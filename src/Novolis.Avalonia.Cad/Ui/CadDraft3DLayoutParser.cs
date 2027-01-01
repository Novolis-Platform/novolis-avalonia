namespace Novolis.Avalonia.Cad.Ui;

/// <summary>Parses Draft 3D layout names used by the session and Studio chrome.</summary>
public static class CadDraft3DLayoutParser
{
    public static bool TryParse(string? value, out CadDraft3DLayout layout)
    {
        layout = CadDraft3DLayout.Single;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        switch (value.Trim().ToLowerInvariant())
        {
            case "single" or "one" or "full":
                layout = CadDraft3DLayout.Single;
                return true;
            case "quad" or "all" or "allviews" or "all-views" or "four" or "multi":
                layout = CadDraft3DLayout.Quad;
                return true;
            default:
                return false;
        }
    }

    public static string ToStorage(CadDraft3DLayout layout) =>
        layout == CadDraft3DLayout.Quad ? "quad" : "single";
}
