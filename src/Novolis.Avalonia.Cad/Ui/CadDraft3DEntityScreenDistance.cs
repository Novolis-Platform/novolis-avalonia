using System.Numerics;
using Avalonia;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Ui;

internal static class CadDraft3DEntityScreenDistance
{
    internal static float Measure(CadEntity entity, Point screen, Matrix4x4 vp, Size size)
    {
        return entity.Kind.ToLowerInvariant() switch
        {
            "line" or "wall" or "dimension" when entity.A is not null && entity.B is not null =>
                CadDraft3DProjection.ScreenDistSegment(screen, vp, size, CadVec.To(entity.A), CadVec.To(entity.B)),
            "rect" when entity.A is not null && entity.B is not null =>
                RectDistance(entity, screen, vp, size),
            "circle" when entity.Center is not null =>
                CircleDistance(entity, screen, vp, size),
            _ => DefaultPointDistance(entity, screen, vp, size),
        };
    }

    private static float RectDistance(CadEntity entity, Point screen, Matrix4x4 vp, Size size)
    {
        var a = CadVec.To(entity.A!);
        var b = CadVec.To(entity.B!);
        var p0 = new Vector3(a.X, a.Y, a.Z);
        var p1 = new Vector3(b.X, a.Y, a.Z);
        var p2 = new Vector3(b.X, a.Y, b.Z);
        var p3 = new Vector3(a.X, a.Y, b.Z);
        var best = CadDraft3DProjection.ScreenDistSegment(screen, vp, size, p0, p1);
        best = MathF.Min(best, CadDraft3DProjection.ScreenDistSegment(screen, vp, size, p1, p2));
        best = MathF.Min(best, CadDraft3DProjection.ScreenDistSegment(screen, vp, size, p2, p3));
        return MathF.Min(best, CadDraft3DProjection.ScreenDistSegment(screen, vp, size, p3, p0));
    }

    private static float CircleDistance(CadEntity entity, Point screen, Matrix4x4 vp, Size size)
    {
        var c = CadVec.To(entity.Center!);
        var best = float.MaxValue;
        if (CadDraft3DProjection.TryProject(vp, size, c, out var cs))
            best = MathF.Min(best, (float)Point.Distance(screen, cs));

        for (var i = 0; i < 16; i++)
        {
            var ang = i / 16f * MathF.PI * 2f;
            var pt = c + new Vector3(MathF.Cos(ang) * entity.Radius, 0, MathF.Sin(ang) * entity.Radius);
            if (CadDraft3DProjection.TryProject(vp, size, pt, out var s))
                best = MathF.Min(best, (float)Point.Distance(screen, s));
        }

        return best;
    }

    private static float DefaultPointDistance(CadEntity entity, Point screen, Matrix4x4 vp, Size size)
    {
        var best = float.MaxValue;
        foreach (var pt in CadVec.EnumerateWorldPoints(entity))
        {
            if (CadDraft3DProjection.TryProject(vp, size, pt, out var s))
                best = MathF.Min(best, (float)Point.Distance(screen, s));
        }

        return best;
    }
}