using System.Text.Json.Serialization;

namespace Novolis.Avalonia.Cad.Core;

/// <summary>Mutable editor preferences (snap, grid, elevation, last document).</summary>
public sealed class CadEditorOptions
{
    public double LeftColumnPixels { get; set; } = 260;

    public double RightColumnPixels { get; set; } = 280;

    public bool SnapToGrid { get; set; } = true;

    public float GridStep { get; set; } = 0.5f;

    public string ViewMode { get; set; } = "draft";

    public string DisplayUnit { get; set; } = CadUnits.Meter;

    public string? LastDocumentPath { get; set; }

    /// <summary>Most recently opened or saved CAD and ship documents, newest first.</summary>
    public List<string>? RecentDocumentPaths { get; set; }

    public float DrawElevation { get; set; }

    public bool ContinuousLine { get; set; }

    public bool IsolateLevel { get; set; }

    public float LevelTolerance { get; set; } = 0.05f;

    /// <summary>Constrain interactive move: <c>none</c>, <c>x</c>, <c>y</c>, or <c>z</c>.</summary>
    public string AxisLock { get; set; } = "none";

    /// <summary>Draft 3D display: <c>wire</c>, <c>hidden</c>, <c>simple</c>, <c>shaded</c>, or <c>shadededges</c>.</summary>
    public string DisplayMode { get; set; } = "simple";

    /// <summary>Draft 3D layout: <c>single</c> or <c>quad</c> (Top / Iso / Front / Right).</summary>
    public string Draft3DLayout { get; set; } = "single";

    /// <summary>Hide geometry whose lowest point is at or above this world Y. Null shows the full model.</summary>
    /// <remarks>Session view only. Opening a document starts with the full model.</remarks>
    [JsonIgnore]
    public float? SliceTopY { get; set; }
}
