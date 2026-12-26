using System.Numerics;
using Avalonia;
using Avalonia.Media;

namespace Novolis.Avalonia.Cad.Ui;

internal static class CadDraft3DBoxGridPainter
{
    internal static void Draw(
        DrawingContext context,
        Matrix4x4 vp,
        Size size,
        float elev,
        float extent,
        float gridStep,
        IPen floorMinor,
        IPen floorMajor,
        IPen vertPen,
        bool volume = true)
    {
        var step = MathF.Max(0.05f, gridStep);
        var y0 = elev;
        var y1 = elev + MathF.Max(step * 4f, MathF.Min(12f, extent * 0.45f));

        DrawFloorGrid(context, vp, size, extent, step, y0, floorMinor, floorMajor);
        if (!volume)
            return;
        DrawVerticalPosts(context, vp, size, extent, step, y0, y1, vertPen);
        DrawTopRing(context, vp, size, extent, y1, vertPen);
    }

    private static void DrawFloorGrid(
        DrawingContext context,
        Matrix4x4 vp,
        Size size,
        float extent,
        float step,
        float y0,
        IPen minor,
        IPen major)
    {
        for (var x = -extent; x <= extent + 1e-4f; x += step)
        {
            var isMajor = MathF.Abs(x % (step * 5f)) < step * 0.01f || MathF.Abs(x) < 1e-4f;
            CadDraft3DWorldLine.Draw(
                context, vp, size,
                new Vector3(x, y0, -extent), new Vector3(x, y0, extent),
                isMajor ? major : minor);
        }

        for (var z = -extent; z <= extent + 1e-4f; z += step)
        {
            var isMajor = MathF.Abs(z % (step * 5f)) < step * 0.01f || MathF.Abs(z) < 1e-4f;
            CadDraft3DWorldLine.Draw(
                context, vp, size,
                new Vector3(-extent, y0, z), new Vector3(extent, y0, z),
                isMajor ? major : minor);
        }
    }

    private static void DrawVerticalPosts(
        DrawingContext context,
        Matrix4x4 vp,
        Size size,
        float extent,
        float step,
        float y0,
        float y1,
        IPen pen)
    {
        var majorStep = step * 5f;
        for (var x = -extent; x <= extent + 1e-4f; x += majorStep)
        {
            for (var z = -extent; z <= extent + 1e-4f; z += majorStep)
                CadDraft3DWorldLine.Draw(context, vp, size, new Vector3(x, y0, z), new Vector3(x, y1, z), pen);
        }
    }

    private static void DrawTopRing(
        DrawingContext context,
        Matrix4x4 vp,
        Size size,
        float extent,
        float y1,
        IPen pen)
    {
        CadDraft3DWorldLine.Draw(context, vp, size, new Vector3(-extent, y1, -extent), new Vector3(extent, y1, -extent), pen);
        CadDraft3DWorldLine.Draw(context, vp, size, new Vector3(extent, y1, -extent), new Vector3(extent, y1, extent), pen);
        CadDraft3DWorldLine.Draw(context, vp, size, new Vector3(extent, y1, extent), new Vector3(-extent, y1, extent), pen);
        CadDraft3DWorldLine.Draw(context, vp, size, new Vector3(-extent, y1, extent), new Vector3(-extent, y1, -extent), pen);
    }
}