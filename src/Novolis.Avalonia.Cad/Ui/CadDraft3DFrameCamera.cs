using System.Numerics;
using Novolis.Cad.Primitives;
using Novolis.Cad.Query;
using Novolis.Simulation.View;

namespace Novolis.Avalonia.Cad.Ui;

/// <summary>Draft 3D framing distances that keep close-ups outside nearby walls.</summary>
internal static class CadDraft3DFrameCamera
{
    internal const float MinContextDistance = 1.8f;
    internal const float SmallFrameRadius = 1.2f;
    internal const float ClearViewRadius = 8f;

    internal static float DistanceFor(float radius, float minDistance, float maxDistance)
    {
        var framed = MathF.Max(minDistance, MathF.Max(0.02f, radius) * 2.6f);
        if (radius < SmallFrameRadius)
            framed = MathF.Max(framed, MinContextDistance);
        else if (radius < 4f)
            framed = MathF.Max(framed, 2.4f);
        return System.Math.Clamp(framed, minDistance, maxDistance);
    }

    internal static void UnstickFromThinSolids(
        OrbitCameraRig orbit,
        CadDocument document,
        float framedRadius)
    {
        ArgumentNullException.ThrowIfNull(orbit);
        ArgumentNullException.ThrowIfNull(document);

        if (framedRadius < ClearViewRadius)
        {
            ClearView(orbit, document, framedRadius);
            return;
        }

        PullOutOfThinSolids(orbit, document, framedRadius);
    }

    internal static void ClearView(OrbitCameraRig orbit, CadDocument document, float framedRadius)
    {
        ArgumentNullException.ThrowIfNull(orbit);
        ArgumentNullException.ThrowIfNull(document);

        var occluders = CollectThinOccluders(document, orbit.Target, orbit.Distance + framedRadius + 2f);
        if (IsClear(orbit, occluders))
            return;

        var start = (orbit.Yaw, orbit.Pitch, orbit.Distance);
        if (TryCloserViews(orbit, occluders, start.Distance))
            return;
        if (TryCandidateViews(orbit, occluders, start))
            return;

        orbit.Yaw = start.Yaw;
        orbit.Pitch = start.Pitch;
        orbit.Distance = start.Distance;
        orbit.Yaw += MathF.PI;
        if (!IsClear(orbit, occluders))
            orbit.Yaw = start.Yaw;
    }

    internal static bool EyeInsideThinSolid(Vector3 eye, CadDocument document, float framedRadius)
    {
        foreach (var entity in document.Entities)
        {
            if (!entity.Visible)
                continue;
            if (!CadQuery.TryBounds(document, entity, out var bounds))
                continue;
            if (!IsThinOccluder(bounds.Size, framedRadius))
                continue;
            if (Contains(bounds, eye, 0.02f))
                return true;
        }

        return false;
    }

    internal static bool IsThinOccluder(Vector3 size, float framedRadius)
    {
        var min = MathF.Min(size.X, MathF.Min(size.Y, size.Z));
        var max = MathF.Max(size.X, MathF.Max(size.Y, size.Z));
        _ = framedRadius;
        return min < 0.8f && max >= 0.4f;
    }

    private static void PullOutOfThinSolids(OrbitCameraRig orbit, CadDocument document, float framedRadius)
    {
        if (!EyeInsideThinSolid(orbit.BuildEyePosition(), document, framedRadius))
            return;

        orbit.Yaw += MathF.PI;
        if (!EyeInsideThinSolid(orbit.BuildEyePosition(), document, framedRadius))
            return;

        orbit.Yaw -= MathF.PI;
        for (var step = 0; step < 8; step++)
        {
            orbit.Distance = System.Math.Clamp(orbit.Distance * 1.3f, orbit.MinDistance, orbit.MaxDistance);
            if (!EyeInsideThinSolid(orbit.BuildEyePosition(), document, framedRadius))
                return;
            if (orbit.Distance >= orbit.MaxDistance)
                return;
        }
    }

    private static bool TryCloserViews(OrbitCameraRig orbit, List<CadQueryBounds> occluders, float distance)
    {
        foreach (var scale in new[] { 0.7f, 0.5f, 0.38f })
        {
            orbit.Distance = System.Math.Clamp(
                MathF.Max(MinContextDistance, distance * scale),
                orbit.MinDistance,
                orbit.MaxDistance);
            if (orbit.Distance + 0.05f < distance && IsClear(orbit, occluders))
                return true;
        }

        return false;
    }

    private static bool TryCandidateViews(
        OrbitCameraRig orbit,
        List<CadQueryBounds> occluders,
        (float Yaw, float Pitch, float Distance) start)
    {
        float[] yawDeltas = [0f, MathF.PI, MathF.PI * 0.5f, -MathF.PI * 0.5f, MathF.PI * 0.25f, -MathF.PI * 0.25f];
        float[] pitches = [start.Pitch, 0.9f, 1.2f, 0.25f];
        float[] distances =
        [
            start.Distance,
            MathF.Max(MinContextDistance, start.Distance * 0.5f),
            3.2f,
        ];
        foreach (var candidateDistance in distances)
        {
            foreach (var candidatePitch in pitches)
            {
                foreach (var yawDelta in yawDeltas)
                {
                    orbit.Yaw = start.Yaw + yawDelta;
                    orbit.Pitch = System.Math.Clamp(candidatePitch, orbit.MinPitch, MathF.PI * 0.49f);
                    orbit.Distance = System.Math.Clamp(candidateDistance, orbit.MinDistance, orbit.MaxDistance);
                    if (IsClear(orbit, occluders))
                        return true;
                }
            }
        }

        return false;
    }

    private static List<CadQueryBounds> CollectThinOccluders(CadDocument document, Vector3 target, float range)
    {
        var occluders = new List<CadQueryBounds>();
        foreach (var entity in document.Entities)
        {
            if (!entity.Visible)
                continue;
            if (!CadQuery.TryBounds(document, entity, out var bounds))
                continue;
            if (!IsThinOccluder(bounds.Size, 0f))
                continue;
            if (!Near(bounds, target, range))
                continue;
            occluders.Add(bounds);
        }

        return occluders;
    }

    private static bool IsClear(OrbitCameraRig orbit, List<CadQueryBounds> occluders)
    {
        var eye = orbit.BuildEyePosition();
        foreach (var bounds in occluders)
        {
            if (Contains(bounds, eye, 0.02f))
                return false;
        }

        var toTarget = orbit.Target - eye;
        var distance = toTarget.Length();
        if (distance < 0.05f)
            return false;
        var dir = toTarget / distance;
        var limit = distance - 0.12f;
        foreach (var bounds in occluders)
        {
            if (Contains(bounds, orbit.Target, 0.05f))
                continue;
            if (RayAabb(eye, dir, bounds.Min, bounds.Max, out var t) && t > 0.02f && t < limit)
                return false;
        }

        return true;
    }

    private static bool Near(CadQueryBounds bounds, Vector3 point, float range)
    {
        var closest = new Vector3(
            System.Math.Clamp(point.X, bounds.Min.X, bounds.Max.X),
            System.Math.Clamp(point.Y, bounds.Min.Y, bounds.Max.Y),
            System.Math.Clamp(point.Z, bounds.Min.Z, bounds.Max.Z));
        return (closest - point).Length() <= range;
    }

    private static bool Contains(CadQueryBounds bounds, Vector3 point, float pad) =>
        point.X >= bounds.Min.X - pad && point.X <= bounds.Max.X + pad
        && point.Y >= bounds.Min.Y - pad && point.Y <= bounds.Max.Y + pad
        && point.Z >= bounds.Min.Z - pad && point.Z <= bounds.Max.Z + pad;

    private static bool RayAabb(Vector3 origin, Vector3 dir, Vector3 min, Vector3 max, out float t)
    {
        t = 0;
        var tmin = 0f;
        var tmax = float.MaxValue;
        if (!ClipAxis(origin.X, dir.X, min.X, max.X, ref tmin, ref tmax)
            || !ClipAxis(origin.Y, dir.Y, min.Y, max.Y, ref tmin, ref tmax)
            || !ClipAxis(origin.Z, dir.Z, min.Z, max.Z, ref tmin, ref tmax))
            return false;
        t = tmin;
        return tmax >= 0;
    }

    private static bool ClipAxis(float origin, float dir, float min, float max, ref float tmin, ref float tmax)
    {
        if (MathF.Abs(dir) < 1e-8f)
            return origin >= min && origin <= max;
        var inv = 1f / dir;
        var t1 = (min - origin) * inv;
        var t2 = (max - origin) * inv;
        if (t1 > t2)
            (t1, t2) = (t2, t1);
        tmin = MathF.Max(tmin, t1);
        tmax = MathF.Min(tmax, t2);
        return tmin <= tmax;
    }
}
