using System.Numerics;
using Novolis.Simulation.View;

namespace Novolis.Avalonia.Cad.Services;

/// <summary>Shared Draft 3D / walkabout / still camera pose.</summary>
public static class CadPreviewCamera
{
    public static void SeedWalk(CadWalkCamera walk, OrbitCameraRig orbit, float fieldOfViewDegrees)
    {
        ArgumentNullException.ThrowIfNull(walk);
        ArgumentNullException.ThrowIfNull(orbit);
        walk.PlaceFromEye(orbit.BuildEyePosition(), orbit.Target);
        walk.FieldOfViewDegrees = fieldOfViewDegrees > 1f ? fieldOfViewDegrees : orbit.FieldOfViewDegrees;
    }

    public static void ApplyWalkToOrbit(OrbitCameraRig orbit, CadWalkCamera walk)
    {
        ArgumentNullException.ThrowIfNull(orbit);
        ArgumentNullException.ThrowIfNull(walk);
        var eye = walk.Eye;
        var target = walk.Target;
        var offset = eye - target;
        var distance = offset.Length();
        if (distance < 0.05f)
        {
            distance = 0.05f;
            offset = Vector3.Normalize(offset.LengthSquared() < 1e-8f ? -Vector3.UnitZ : offset) * distance;
            target = eye - offset;
        }

        orbit.SnapTarget(target);
        orbit.Distance = System.Math.Clamp(distance, orbit.MinDistance, orbit.MaxDistance);
        orbit.Pitch = MathF.Asin(System.Math.Clamp(offset.Y / distance, -1f, 1f));
        orbit.Yaw = MathF.Atan2(offset.X, offset.Z);
        orbit.FieldOfViewDegrees = walk.FieldOfViewDegrees;
    }
}
