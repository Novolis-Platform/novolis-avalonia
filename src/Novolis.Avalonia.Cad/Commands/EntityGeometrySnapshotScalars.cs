using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Commands;

internal static class EntityGeometrySnapshotScalars
{
    internal static void CopyTo(EntityGeometrySnapshot snapshot, CadEntity entity)
    {
        entity.Radius = snapshot.Radius;
        entity.Height = snapshot.Height;
        entity.Closed = snapshot.Closed;
    }
}