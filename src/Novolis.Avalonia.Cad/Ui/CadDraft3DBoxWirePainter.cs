using System.Numerics;
using Avalonia;
using Avalonia.Media;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Ui;

internal static class CadDraft3DBoxWirePainter
{
    internal static void Draw(
        DrawingContext context,
        Matrix4x4 vp,
        Size size,
        CadEntity entity,
        IPen pen)
    {
        if (!CadShipGeometry.TryGetBox(entity, out var center, out var halfExtents))
            return;
        var corners = BoxCorners(center, halfExtents);
        DrawEdges(context, vp, size, corners, pen);
    }

    private static Vector3[] BoxCorners(Vector3 c, Vector3 halfExtents)
    {
        var hx = halfExtents.X;
        var hy = halfExtents.Y;
        var hz = halfExtents.Z;
        var corners = new Vector3[8];
        var n = 0;
        for (var iy = -1; iy <= 1; iy += 2)
        for (var iz = -1; iz <= 1; iz += 2)
        for (var ix = -1; ix <= 1; ix += 2)
            corners[n++] = c + new Vector3(ix * hx, iy * hy, iz * hz);
        return corners;
    }

    private static void DrawEdges(DrawingContext context, Matrix4x4 vp, Size size, Vector3[] corners, IPen pen)
    {
        ReadOnlySpan<int> edges =
        [
            0, 1, 1, 3, 3, 2, 2, 0,
            4, 5, 5, 7, 7, 6, 6, 4,
            0, 4, 1, 5, 2, 6, 3, 7,
        ];
        for (var i = 0; i < edges.Length; i += 2)
            CadDraft3DWorldLine.Draw(context, vp, size, corners[edges[i]], corners[edges[i + 1]], pen);
    }
}