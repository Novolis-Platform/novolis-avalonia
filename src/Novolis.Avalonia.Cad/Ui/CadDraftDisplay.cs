namespace Novolis.Avalonia.Cad.Ui;

/// <summary>Chooses the Draft 3D look for a pane. Directional views stay on simple shade.</summary>
internal static class CadDraftDisplay
{
    public static CadDraftDisplayMode ForPane(
        CadDraftDisplayMode selected,
        CadDraft3DLayout layout,
        CadStandardView paneView,
        float yaw,
        float pitch,
        CadDraftDisplayMode? paneOverride = null)
    {
        if (paneOverride is { } chosen)
            return chosen;

        if (selected is CadDraftDisplayMode.Wire or CadDraftDisplayMode.Hidden or CadDraftDisplayMode.Simple)
            return selected;

        if (layout == CadDraft3DLayout.Quad)
            return paneView == CadStandardView.Iso ? selected : CadDraftDisplayMode.Simple;

        if (CadViewportOrientationHud.TryMatchStandardView(yaw, pitch, out var named)
            && named != CadStandardView.Iso)
            return CadDraftDisplayMode.Simple;

        return selected;
    }

    public static bool UsesMeshShade(CadDraftDisplayMode mode) =>
        mode != CadDraftDisplayMode.Wire;

    public static bool FillCanvas(CadDraftDisplayMode mode) =>
        mode == CadDraftDisplayMode.Hidden;

    public static bool DrawEdges(CadDraftDisplayMode mode) =>
        mode is CadDraftDisplayMode.Simple or CadDraftDisplayMode.ShadedEdges or CadDraftDisplayMode.Hidden;

    public static bool LightEdges(CadDraftDisplayMode mode) =>
        mode == CadDraftDisplayMode.Hidden;

    public static bool SimpleLook(CadDraftDisplayMode mode) =>
        mode == CadDraftDisplayMode.Simple;

    public static string HudName(CadDraftDisplayMode mode) => mode switch
    {
        CadDraftDisplayMode.Wire => "Wire",
        CadDraftDisplayMode.Hidden => "Hidden",
        CadDraftDisplayMode.Simple => "Simple",
        CadDraftDisplayMode.Shaded => "Shaded",
        _ => "Shaded edges",
    };

    public static string MenuName(CadDraftDisplayMode mode) => mode switch
    {
        CadDraftDisplayMode.Wire => "Wireframe",
        CadDraftDisplayMode.Hidden => "Hidden line",
        CadDraftDisplayMode.Simple => "Simple shade",
        CadDraftDisplayMode.Shaded => "Shaded",
        _ => "Shaded with edges",
    };

    public static readonly CadDraftDisplayMode[] AllModes =
    [
        CadDraftDisplayMode.Wire,
        CadDraftDisplayMode.Hidden,
        CadDraftDisplayMode.Simple,
        CadDraftDisplayMode.Shaded,
        CadDraftDisplayMode.ShadedEdges,
    ];
}
