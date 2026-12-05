using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Commands;

internal static class EntityGeometrySnapshotAnchors
{
    internal static void CopyTo(EntityGeometrySnapshot snapshot, CadEntity entity)
    {
        entity.A = EntityGeometrySnapshot.CloneArray(snapshot.A);
        entity.B = EntityGeometrySnapshot.CloneArray(snapshot.B);
        entity.Center = EntityGeometrySnapshot.CloneArray(snapshot.Center);
        entity.HalfExtents = EntityGeometrySnapshot.CloneArray(snapshot.HalfExtents);
    }
}