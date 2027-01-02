using System.Numerics;
using Novolis.Avalonia.Modeling.Session;
using Novolis.Modeling;

namespace Novolis.Avalonia.Modeling.Services;

/// <summary>Builds a consistent wireframe line set for OpenGL / CPU / Vulkan presenters.</summary>
public static class WireSceneLineBuilder
{
    /// <summary>Clears and fills <paramref name="dst"/> with grid, mesh edges, light and camera gizmos.</summary>
    public static void Build(SceneSessionService session, List<WireSegment> dst, int gridHalf = 16)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(dst);
        dst.Clear();

        for (var i = -gridHalf; i <= gridHalf; i++)
        {
            Add(dst, new Vector3(i, 0, -gridHalf), new Vector3(i, 0, gridHalf), 55, 75, 95);
            Add(dst, new Vector3(-gridHalf, 0, i), new Vector3(gridHalf, 0, i), 55, 75, 95);
        }

        foreach (var mesh in session.Evaluator.Cache.EvaluatedMeshes)
        {
            var selected = session.Document.SelectionId == mesh.SourceId;
            byte r = selected ? (byte)90 : (byte)140;
            byte g = selected ? (byte)220 : (byte)175;
            byte b = selected ? (byte)230 : (byte)195;
            AppendMeshEdges(dst, mesh, r, g, b);
        }

        foreach (var light in session.Evaluator.Cache.Lights)
            AppendLightGizmo(dst, light, session.Document.SelectionId == light.Source.Id);

        foreach (var cam in session.Evaluator.Cache.Cameras)
            AppendCameraGizmo(dst, cam, session.Document.SelectionId == cam.Source.Id);

        AppendSplines(dst, session);
        AppendSelectionAxes(dst, session, SelectionAxisLength(session));
    }

    /// <summary>Appends visible spline polylines.</summary>
    public static void AppendSplines(List<WireSegment> dst, SceneSessionService session)
    {
        foreach (var spline in session.Document.Nodes.OfType<SplineNode>())
        {
            if (!session.Document.IsEffectivelyVisible(spline))
                continue;
            var world = SplineWorld(session.Document, spline);
            var points = SceneSpline.DisplayPoints(spline, world);
            if (points.Count < 2)
                continue;
            var selected = session.Document.SelectionId == spline.Id;
            byte r = selected ? (byte)255 : (byte)80;
            byte g = selected ? (byte)210 : (byte)190;
            byte b = selected ? (byte)70 : (byte)255;
            for (var i = 0; i < points.Count - 1; i++)
                Add(dst, points[i], points[i + 1], r, g, b);
            if (spline.Closed && Vector3.DistanceSquared(points[^1], points[0]) > 1e-10f)
                Add(dst, points[^1], points[0], r, g, b);
        }
    }

    private static Matrix4x4 SplineWorld(SceneDocument document, SceneNode node)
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

    private static float SelectionAxisLength(SceneSessionService session)
    {
        if (session.Document.SelectionId is not { } sid)
            return 1.6f;

        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        var any = false;
        foreach (var mesh in session.Evaluator.Cache.EvaluatedMeshes)
        {
            if (mesh.Vertices.Length == 0)
                continue;
            var under = mesh.SourceId == sid;
            if (!under)
            {
                var current = session.Document.Find(mesh.SourceId);
                while (current is not null)
                {
                    if (current.Id == sid)
                    {
                        under = true;
                        break;
                    }

                    current = current.ParentId is { } parentId ? session.Document.Find(parentId) : null;
                }
            }

            if (!under)
                continue;
            foreach (var v in mesh.Vertices)
            {
                var p = Vector3.Transform(v, mesh.World);
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
                any = true;
            }
        }

        return any ? MathF.Max(1.2f, Vector3.Distance(min, max) * 0.45f) : 1.6f;
    }

    /// <summary>Appends the RGB move axes for the current selection.</summary>
    public static void AppendSelectionAxes(
        List<WireSegment> dst,
        SceneSessionService session,
        float length = 1.6f,
        SceneGizmoAxis highlight = SceneGizmoAxis.None)
    {
        if (!SceneGizmo.TryGetOrigin(session, out var origin))
            return;

        AddAxis(dst, origin, Vector3.UnitX, length, highlight == SceneGizmoAxis.X, 220, 70, 70);
        AddAxis(dst, origin, Vector3.UnitY, length, highlight == SceneGizmoAxis.Y, 70, 200, 90);
        AddAxis(dst, origin, Vector3.UnitZ, length, highlight == SceneGizmoAxis.Z, 70, 120, 220);
    }

    private static void AddAxis(
        List<WireSegment> dst,
        Vector3 origin,
        Vector3 axis,
        float length,
        bool highlight,
        byte r,
        byte g,
        byte b)
    {
        if (highlight)
        {
            r = 255;
            g = 230;
            b = 80;
        }

        Add(dst, origin, origin + axis * length, r, g, b);
        var tip = origin + axis * length;
        var side = axis == Vector3.UnitY ? Vector3.UnitX : Vector3.UnitY;
        var other = Vector3.Normalize(Vector3.Cross(axis, side));
        var head = length * 0.12f;
        Add(dst, tip, tip - axis * head + other * head * 0.45f, r, g, b);
        Add(dst, tip, tip - axis * head - other * head * 0.45f, r, g, b);
    }

    private static void AppendMeshEdges(List<WireSegment> dst, EvaluatedMesh mesh, byte r, byte g, byte b)
    {
        var edges = new HashSet<(int, int)>();
        var idx = mesh.Indices;
        for (var t = 0; t + 2 < idx.Length; t += 3)
        {
            AddEdge(edges, idx[t], idx[t + 1]);
            AddEdge(edges, idx[t + 1], idx[t + 2]);
            AddEdge(edges, idx[t + 2], idx[t]);
        }

        var world = mesh.World;
        foreach (var (ia, ib) in edges)
        {
            var pa = Vector3.Transform(mesh.Vertices[ia], world);
            var pb = Vector3.Transform(mesh.Vertices[ib], world);
            Add(dst, pa, pb, r, g, b);
        }
    }

    private static void AppendLightGizmo(List<WireSegment> dst, EvaluatedNode ev, bool selected)
    {
        if (ev.Source is not LightNode light)
            return;

        var p = ev.WorldPosition;
        byte r = selected ? (byte)255 : (byte)System.Math.Clamp((int)(light.Color[0] * 255), 40, 255);
        byte g = selected ? (byte)200 : (byte)System.Math.Clamp((int)(light.Color[1] * 255), 40, 255);
        byte b = selected ? (byte)80 : (byte)System.Math.Clamp((int)(light.Color[2] * 255), 40, 255);
        if (!light.Enabled)
        {
            r = g = b = 80;
        }

        const float s = 0.35f;
        Add(dst, p + new Vector3(-s, 0, 0), p + new Vector3(s, 0, 0), r, g, b);
        Add(dst, p + new Vector3(0, -s, 0), p + new Vector3(0, s, 0), r, g, b);
        Add(dst, p + new Vector3(0, 0, -s), p + new Vector3(0, 0, s), r, g, b);
        Add(dst, p, p + new Vector3(0, -1.2f, 0), r, g, b);
    }

    private static void AppendCameraGizmo(List<WireSegment> dst, EvaluatedNode ev, bool selected)
    {
        var p = ev.WorldPosition;
        byte r = selected ? (byte)255 : (byte)180;
        byte g = selected ? (byte)160 : (byte)180;
        byte b = selected ? (byte)60 : (byte)200;
        const float hx = 0.18f, hy = 0.12f, hz = 0.22f;
        var c000 = p + new Vector3(-hx, -hy, -hz);
        var c001 = p + new Vector3(-hx, -hy, hz);
        var c010 = p + new Vector3(-hx, hy, -hz);
        var c011 = p + new Vector3(-hx, hy, hz);
        var c100 = p + new Vector3(hx, -hy, -hz);
        var c101 = p + new Vector3(hx, -hy, hz);
        var c110 = p + new Vector3(hx, hy, -hz);
        var c111 = p + new Vector3(hx, hy, hz);
        Add(dst, c000, c001, r, g, b); Add(dst, c001, c011, r, g, b); Add(dst, c011, c010, r, g, b); Add(dst, c010, c000, r, g, b);
        Add(dst, c100, c101, r, g, b); Add(dst, c101, c111, r, g, b); Add(dst, c111, c110, r, g, b); Add(dst, c110, c100, r, g, b);
        Add(dst, c000, c100, r, g, b); Add(dst, c001, c101, r, g, b); Add(dst, c010, c110, r, g, b); Add(dst, c011, c111, r, g, b);
    }

    private static void Add(List<WireSegment> dst, Vector3 a, Vector3 b, byte r, byte g, byte bl) =>
        dst.Add(new WireSegment(a, b, r, g, bl));

    private static void AddEdge(HashSet<(int, int)> set, int a, int b)
    {
        if (a == b) return;
        set.Add(a < b ? (a, b) : (b, a));
    }
}
