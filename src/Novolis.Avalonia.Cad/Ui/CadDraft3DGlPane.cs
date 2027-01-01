using System.Numerics;

namespace Novolis.Avalonia.Cad.Ui;

/// <summary>One GL Draft 3D pane. Present stores DIPs; the GL control converts to framebuffer pixels.</summary>
internal readonly record struct CadDraft3DGlPane(
    Matrix4x4 ViewProjection,
    float X,
    float Y,
    float Width,
    float Height,
    float OrbitDistance,
    bool Simple = false,
    bool DrawEdges = false,
    bool FillCanvas = false,
    bool LightEdges = false,
    bool DrawMesh = true);
