using System.Numerics;
using Avalonia;
using Avalonia.Media;

namespace Novolis.Avalonia.Cad.Ui;

internal static class CadDraft3DWorldLine
{
    internal static void Draw(
        DrawingContext context,
        Matrix4x4 vp,
        Size size,
        Vector3 a,
        Vector3 b,
        IPen pen)
    {
        if (!CadDraft3DProjection.TryProject(vp, size, a, out var sa)
            || !CadDraft3DProjection.TryProject(vp, size, b, out var sb))
            return;
        context.DrawLine(pen, sa, sb);
    }
}