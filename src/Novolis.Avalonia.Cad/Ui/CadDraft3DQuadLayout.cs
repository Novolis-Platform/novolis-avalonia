namespace Novolis.Avalonia.Cad.Ui;

/// <summary>Cinema 4D-style Draft 3D 4-up: Top | Iso over Front | Right.</summary>
public static class CadDraft3DQuadLayout
{
    public const int PaneCount = 4;

    public static CadDraft3DPane Pane(double width, double height, int index)
    {
        var panes = Panes(width, height);
        var i = index < 0 ? 0 : index >= PaneCount ? PaneCount - 1 : index;
        return panes[i];
    }

    public static CadDraft3DPane[] Panes(double width, double height)
    {
        var midX = width * 0.5;
        var midY = height * 0.5;
        return
        [
            new(0, 0, 0, midX, midY, CadStandardView.Top, "Top"),
            new(1, midX, 0, width - midX, midY, CadStandardView.Iso, "Iso"),
            new(2, 0, midY, midX, height - midY, CadStandardView.Front, "Front"),
            new(3, midX, midY, width - midX, height - midY, CadStandardView.Right, "Right"),
        ];
    }

    public static int HitIndex(double width, double height, double x, double y)
    {
        if (width < 2 || height < 2)
            return -1;
        var right = x >= width * 0.5;
        var bottom = y >= height * 0.5;
        return (bottom ? 2 : 0) + (right ? 1 : 0);
    }
}
