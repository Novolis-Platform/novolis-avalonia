using System.Numerics;
using Avalonia;

namespace Novolis.Avalonia.Cad.Services;

/// <summary>Screen → world helpers for drafting on a horizontal plane in the model orbit view.</summary>
public static class CadModelPick
{
    /// <summary>
    /// Cast a camera ray through a screen pixel and intersect the plane <c>Y = elevation</c>.
    /// </summary>
    public static bool TryHitElevationPlane(
        Vector3 eye,
        Vector3 target,
        float fieldOfViewDegrees,
        Size viewportSize,
        Point screen,
        float elevation,
        out Vector3 hit) =>
        CadModelPickElevationPlane.TryHit(eye, target, fieldOfViewDegrees, viewportSize, screen, elevation, out hit);

    /// <summary>
    /// Cast a camera ray and intersect a vertical plane through <paramref name="anchor"/>
    /// facing the camera (for Y-axis locked moves).
    /// </summary>
    public static bool TryHitVerticalPlaneFacingCamera(
        Vector3 eye,
        Vector3 target,
        float fieldOfViewDegrees,
        Size viewportSize,
        Point screen,
        Vector3 anchor,
        out Vector3 hit) =>
        CadModelPickVerticalPlane.TryHit(eye, target, fieldOfViewDegrees, viewportSize, screen, anchor, out hit);
}
