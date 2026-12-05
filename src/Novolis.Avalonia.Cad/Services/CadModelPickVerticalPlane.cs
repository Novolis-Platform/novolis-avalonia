using System.Numerics;
using Avalonia;

namespace Novolis.Avalonia.Cad.Services;

internal static class CadModelPickVerticalPlane
{
    internal static bool TryHit(
        Vector3 eye,
        Vector3 target,
        float fieldOfViewDegrees,
        Size viewportSize,
        Point screen,
        Vector3 anchor,
        out Vector3 hit)
    {
        hit = default;
        if (!CadModelPickRay.TryBuild(eye, target, fieldOfViewDegrees, viewportSize, screen, out var dir))
            return false;

        var normal = CadModelPickPlaneNormal.VerticalFacingCamera(eye, target, anchor);
        var denom = Vector3.Dot(dir, normal);
        if (MathF.Abs(denom) < 1e-6f)
            return false;

        var t = Vector3.Dot(anchor - eye, normal) / denom;
        if (t < 0.05f)
            return false;

        hit = eye + dir * t;
        return true;
    }

}