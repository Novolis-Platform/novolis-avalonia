namespace Novolis.Avalonia.Cad.Ui;

/// <summary>One Draft 3D pane in single or quad layout. Coordinates are viewport DIPs, origin top-left.</summary>
public readonly record struct CadDraft3DPane(
    int Index,
    double X,
    double Y,
    double Width,
    double Height,
    CadStandardView DefaultView,
    string Label);
