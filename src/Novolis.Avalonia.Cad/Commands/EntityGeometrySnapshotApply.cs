using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Commands;

internal static class EntityGeometrySnapshotApply
{
    internal static void ApplyCore(EntityGeometrySnapshot snapshot, CadEntity entity)
    {
        EntityGeometrySnapshotAnchors.CopyTo(snapshot, entity);
        EntityGeometrySnapshotScalars.CopyTo(snapshot, entity);
    }

    internal static void ApplyCurveData(EntityGeometrySnapshot snapshot, CadEntity entity)
    {
        entity.ControlPoints = ClonePointList(snapshot.ControlPoints);
        entity.Knots = EntityGeometrySnapshot.CloneArray(snapshot.Knots);
        entity.Weights = EntityGeometrySnapshot.CloneArray(snapshot.Weights);
        entity.FitPoints = ClonePointList(snapshot.FitPoints);
    }

    private static List<float[]>? ClonePointList(List<float[]>? points) =>
        points?.Select(EntityGeometrySnapshot.CloneArray!).Where(p => p is not null).Cast<float[]>().ToList();
}