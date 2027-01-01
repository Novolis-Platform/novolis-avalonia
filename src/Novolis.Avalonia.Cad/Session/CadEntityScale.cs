using System.Numerics;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Session;

internal static class CadEntityScale
{
    public static void Apply(CadEntity entity, Vector3 pivot, float factor)
    {
        ScaleVec(entity.Center, pivot, factor);
        ScaleVec(entity.A, pivot, factor);
        ScaleVec(entity.B, pivot, factor);
        ScaleVec(entity.Min, pivot, factor);
        ScaleVec(entity.Max, pivot, factor);
        ScaleList(entity.Points, pivot, factor);
        ScaleList(entity.Footprint, pivot, factor);
        ScaleList(entity.ControlPoints, pivot, factor);
        ScaleList(entity.FitPoints, pivot, factor);
        ScaleList(entity.MeshVertices, pivot, factor);
        if (entity.HalfExtents is { Length: >= 3 })
        {
            entity.HalfExtents[0] *= factor;
            entity.HalfExtents[1] *= factor;
            entity.HalfExtents[2] *= factor;
        }

        entity.Radius *= factor;
        entity.RadiusTop *= factor;
        entity.Height *= factor;
        entity.Thickness *= factor;
        if (entity.SolidOffset is not null)
            ScaleVec(entity.SolidOffset, pivot, factor);
    }

    public static Vector3 PivotOf(IEnumerable<CadEntity> entities)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        var any = false;
        foreach (var entity in entities)
        {
            foreach (var p in CadVec.EnumerateWorldPoints(entity))
            {
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
                any = true;
            }
        }

        return any ? (min + max) * 0.5f : Vector3.Zero;
    }

    private static void ScaleList(List<float[]>? points, Vector3 pivot, float factor)
    {
        if (points is null)
            return;
        foreach (var point in points)
            ScaleVec(point, pivot, factor);
    }

    private static void ScaleVec(float[]? point, Vector3 pivot, float factor)
    {
        if (point is not { Length: >= 3 })
            return;
        point[0] = pivot.X + (point[0] - pivot.X) * factor;
        point[1] = pivot.Y + (point[1] - pivot.Y) * factor;
        point[2] = pivot.Z + (point[2] - pivot.Z) * factor;
    }
}
