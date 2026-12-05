using System.Numerics;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Ui;

internal static class CadEntityBoxMutator
{
    internal static void SetAxisX(CadEntity entity, Vector3 center, float halfX)
    {
        entity.HalfExtents![0] = halfX;
        entity.Center = CadVec.Xyz(center.X, center.Y, center.Z);
    }

    internal static void SetAxisZ(CadEntity entity, Vector3 center, float halfZ)
    {
        entity.HalfExtents![2] = halfZ;
        entity.Center = CadVec.Xyz(center.X, center.Y, center.Z);
    }
}