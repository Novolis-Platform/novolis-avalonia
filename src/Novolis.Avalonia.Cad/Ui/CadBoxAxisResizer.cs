using System.Numerics;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Ui;

internal static class CadBoxAxisResizer
{
    internal static void ResizeX(CadEntity entity, Vector3 world, bool min)
    {
        var c = CadVec.To(entity.Center!);
        var he = entity.HalfExtents!;
        var (center, half) = min
            ? CadBoxAxisFaceMath.MinFaceX(c, he[0], world.X)
            : CadBoxAxisFaceMath.MaxFaceX(c, he[0], world.X);
        CadEntityBoxMutator.SetAxisX(entity, center, half);
    }

    internal static void ResizeZ(CadEntity entity, Vector3 world, bool min)
    {
        var c = CadVec.To(entity.Center!);
        var he = entity.HalfExtents!;
        var (center, half) = min
            ? CadBoxAxisFaceMath.MinFaceZ(c, he[2], world.Z)
            : CadBoxAxisFaceMath.MaxFaceZ(c, he[2], world.Z);
        CadEntityBoxMutator.SetAxisZ(entity, center, half);
    }
}