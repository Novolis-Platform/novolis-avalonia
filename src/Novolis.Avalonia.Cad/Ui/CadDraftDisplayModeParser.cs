namespace Novolis.Avalonia.Cad.Ui;

/// <summary>Parses Draft 3D display mode names used by the session and Studio chrome.</summary>
public static class CadDraftDisplayModeParser
{
    public static bool TryParse(string? value, out CadDraftDisplayMode mode)
    {
        mode = CadDraftDisplayMode.Simple;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        switch (value.Trim().ToLowerInvariant())
        {
            case "wire" or "wireframe":
                mode = CadDraftDisplayMode.Wire;
                return true;
            case "hidden" or "hiddenline" or "hlr":
                mode = CadDraftDisplayMode.Hidden;
                return true;
            case "simple" or "wiresimple" or "wireshaded":
                mode = CadDraftDisplayMode.Simple;
                return true;
            case "shaded" or "shade":
                mode = CadDraftDisplayMode.Shaded;
                return true;
            case "shadededges" or "shaded-edges" or "edges":
                mode = CadDraftDisplayMode.ShadedEdges;
                return true;
            default:
                return false;
        }
    }

    public static string ToStorage(CadDraftDisplayMode mode) => mode switch
    {
        CadDraftDisplayMode.Wire => "wire",
        CadDraftDisplayMode.Hidden => "hidden",
        CadDraftDisplayMode.Simple => "simple",
        CadDraftDisplayMode.Shaded => "shaded",
        _ => "shadededges",
    };
}
