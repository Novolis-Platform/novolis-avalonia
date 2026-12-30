namespace Novolis.Avalonia.Render;

/// <summary>Agent ids for a studio render surface.</summary>
public sealed class StudioRenderIds
{
    public StudioRenderIds(string prefix)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prefix);
        Prefix = prefix;
    }

    public string Prefix { get; }

    public string Engine => Prefix + ".engine";
    public string Preset => Prefix + ".preset";
    public string Width => Prefix + ".width";
    public string Height => Prefix + ".height";
    public string Samples => Prefix + ".samples";
    public string Bounces => Prefix + ".bounces";
    public string Noise => Prefix + ".noise";
    public string Device => Prefix + ".device";
    public string Denoise => Prefix + ".denoise";
    public string PathSamples => Prefix + ".pathSamples";
    public string Camera => Prefix + ".camera";
    public string Format => Prefix + ".format";
    public string Antialias => Prefix + ".antialias";
    public string Alpha => Prefix + ".alpha";
    public string Transparent => Prefix + ".transparent";
    public string AmbientOcclusion => Prefix + ".ao";
    public string Ambient => Prefix + ".ambient";
    public string LockRatio => Prefix + ".lockRatio";
    public string AutoSave => Prefix + ".autoSave";
    public string FrameMode => Prefix + ".frameMode";
    public string Settings => Prefix + ".settings";
    public string SettingsOk => Prefix + ".settings.ok";
    public string SettingsCancel => Prefix + ".settings.cancel";
    public string Viewer => Prefix + ".viewer";
    public string Canvas => Prefix + ".canvas";
    public string Zoom => Prefix + ".zoom";
    public string ZoomOut => Prefix + ".zoomOut";
    public string ZoomIn => Prefix + ".zoomIn";
    public string ZoomFit => Prefix + ".zoomFit";
    public string ZoomActual => Prefix + ".zoomActual";
    public string SaveAs => Prefix + ".saveAs";
    public string Close => Prefix + ".close";
    public string History => Prefix + ".history";
    public string Current => Prefix + ".current";

    public static StudioRenderIds Cad { get; } = new("cad.studio.render");

    public static StudioRenderIds FourD { get; } = new("fourd.render");
}
