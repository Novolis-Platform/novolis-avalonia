using System.Numerics;

namespace Novolis.Avalonia.Cad.Services;

internal static class CadModelPickPlaneNormal
{
    internal static Vector3 VerticalFacingCamera(Vector3 eye, Vector3 target, Vector3 anchor)
    {
        var toward = HorizontalOnXZ(eye - anchor);
        if (toward.LengthSquared() >= 1e-8f)
            return Vector3.Normalize(toward);

        var forward = HorizontalOnXZ(target - eye);
        toward = forward.LengthSquared() < 1e-8f ? Vector3.UnitZ : -forward;
        return Vector3.Normalize(toward);
    }

    private static Vector3 HorizontalOnXZ(Vector3 v) => new(v.X, 0, v.Z);
}