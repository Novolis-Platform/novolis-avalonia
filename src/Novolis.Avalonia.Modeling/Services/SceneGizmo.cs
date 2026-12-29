using System.Numerics;
using Novolis.Avalonia.Modeling.Session;
using Novolis.Modeling;

namespace Novolis.Avalonia.Modeling.Services;

/// <summary>Shared origin, length, pick, and drag math for the XYZ move helper.</summary>
public static class SceneGizmo
{
    public static bool TryGetOrigin(SceneSessionService session, out Vector3 origin)
    {
        origin = default;
        if (session.Document.SelectionId is not { } sid)
            return false;

        var sum = Vector3.Zero;
        var count = 0;
        foreach (var mesh in session.Evaluator.Cache.EvaluatedMeshes)
        {
            if (mesh.Vertices.Length == 0 || !IsUnder(session.Document, mesh.SourceId, sid))
                continue;
            foreach (var v in mesh.Vertices)
            {
                sum += Vector3.Transform(v, mesh.World);
                count++;
            }
        }

        if (count > 0)
        {
            origin = sum / count;
            return true;
        }

        if (session.Document.Find(sid) is { } node)
        {
            origin = Vector3.Transform(Vector3.Zero, WorldMatrix(session.Document, node));
            return true;
        }

        return false;
    }

    private static Matrix4x4 WorldMatrix(SceneDocument document, SceneNode node)
    {
        var world = node.Transform.ToMatrix();
        var current = node.ParentId is { } parentId ? document.Find(parentId) : null;
        while (current is not null)
        {
            world *= current.Transform.ToMatrix();
            current = current.ParentId is { } nextId ? document.Find(nextId) : null;
        }

        return world;
    }

    public static float AxisLength(SceneSessionService session, SceneViewportCamera camera)
    {
        var length = MathF.Max(0.9f, camera.Orbit.Distance * 0.14f);
        if (session.Document.SelectionId is not { } sid)
            return length;

        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        var any = false;
        foreach (var mesh in session.Evaluator.Cache.EvaluatedMeshes)
        {
            if (mesh.Vertices.Length == 0 || !IsUnder(session.Document, mesh.SourceId, sid))
                continue;
            foreach (var v in mesh.Vertices)
            {
                var p = Vector3.Transform(v, mesh.World);
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
                any = true;
            }
        }

        if (any)
        {
            var diagonal = Vector3.Distance(min, max);
            length = MathF.Max(length, diagonal * 0.45f);
        }

        return length;
    }

    public static Vector3 AxisVector(SceneGizmoAxis axis) => axis switch
    {
        SceneGizmoAxis.X => Vector3.UnitX,
        SceneGizmoAxis.Y => Vector3.UnitY,
        SceneGizmoAxis.Z => Vector3.UnitZ,
        _ => Vector3.Zero,
    };

    public static bool TryProject(
        SceneViewportCamera camera,
        Vector3 world,
        float width,
        float height,
        out Vector2 screen)
    {
        screen = default;
        if (width < 1f || height < 1f)
            return false;

        var clip = Vector4.Transform(new Vector4(world, 1f), camera.BuildViewProjection(width / height));
        if (clip.W <= 0.0001f)
            return false;

        var ndcX = clip.X / clip.W;
        var ndcY = clip.Y / clip.W;
        screen = new Vector2(
            (ndcX * 0.5f + 0.5f) * width,
            (1f - (ndcY * 0.5f + 0.5f)) * height);
        return true;
    }

    public static SceneGizmoAxis PickAxis(
        SceneViewportCamera camera,
        Vector3 origin,
        float length,
        float localX,
        float localY,
        float width,
        float height,
        float pixelTolerance = 14f)
    {
        if (!TryProject(camera, origin, width, height, out var originScreen))
            return SceneGizmoAxis.None;

        var pointer = new Vector2(localX, localY);
        var best = SceneGizmoAxis.None;
        var bestDist = pixelTolerance;
        foreach (var axis in new[] { SceneGizmoAxis.X, SceneGizmoAxis.Y, SceneGizmoAxis.Z })
        {
            var tip = origin + AxisVector(axis) * length;
            if (!TryProject(camera, tip, width, height, out var tipScreen))
                continue;
            var dist = DistanceToSegment(pointer, originScreen, tipScreen);
            if (dist < bestDist)
            {
                bestDist = dist;
                best = axis;
            }
        }

        return best;
    }

    public static Vector3 DragDelta(
        SceneViewportCamera camera,
        SceneGizmoAxis axis,
        Vector3 origin,
        float length,
        float fromX,
        float fromY,
        float toX,
        float toY,
        float width,
        float height)
    {
        var dir = AxisVector(axis);
        if (dir == Vector3.Zero)
            return Vector3.Zero;

        if (TryProject(camera, origin, width, height, out var originScreen)
            && TryProject(camera, origin + dir * length, width, height, out var tipScreen))
        {
            var axisScreen = tipScreen - originScreen;
            var axisLenSq = axisScreen.LengthSquared();
            if (axisLenSq >= 16f)
            {
                var mouse = new Vector2(toX - fromX, toY - fromY);
                var t = Vector2.Dot(mouse, axisScreen) / axisLenSq;
                return dir * (t * length);
            }
        }

        var scale = camera.Orbit.Distance * 0.0025f;
        var fallback = axis == SceneGizmoAxis.Y ? -(toY - fromY) : toX - fromX;
        return dir * (fallback * scale);
    }

    private static bool IsUnder(SceneDocument document, Guid nodeId, Guid ancestorId)
    {
        var current = document.Find(nodeId);
        while (current is not null)
        {
            if (current.Id == ancestorId)
                return true;
            current = current.ParentId is { } parentId ? document.Find(parentId) : null;
        }

        return false;
    }

    private static float DistanceToSegment(Vector2 point, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        var lenSq = ab.LengthSquared();
        if (lenSq < 0.0001f)
            return Vector2.Distance(point, a);
        var t = System.Math.Clamp(Vector2.Dot(point - a, ab) / lenSq, 0f, 1f);
        return Vector2.Distance(point, a + ab * t);
    }
}
