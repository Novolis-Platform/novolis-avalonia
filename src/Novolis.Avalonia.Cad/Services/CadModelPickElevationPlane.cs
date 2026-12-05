using System.Numerics;
using Avalonia;

namespace Novolis.Avalonia.Cad.Services;

internal static class CadModelPickElevationPlane
{
    internal static bool TryHit(
        Vector3 eye,
        Vector3 target,
        float fieldOfViewDegrees,
        Size viewportSize,
        Point screen,
        float elevation,
        out Vector3 hit)
    {
        hit = default;
        if (!CadModelPickRay.TryBuild(eye, target, fieldOfViewDegrees, viewportSize, screen, out var dir))
            return false;

        if (MathF.Abs(dir.Y) < 1e-6f)
            return false;

        var t = (elevation - eye.Y) / dir.Y;
        if (t < 0.05f)
            return false;

        hit = eye + dir * t;
        return true;
    }
}