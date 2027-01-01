using System.Numerics;
using Novolis.Avalonia.Cad.Commands;
using Novolis.Cad.Primitives;
using Novolis.Cad.SceneBridge;
using Novolis.Cad.SceneBridge.Tessellation;

namespace Novolis.Avalonia.Cad.Core;

/// <summary>Moves, rotates, and scales Draft 3D point, edge, and face selections.</summary>
internal static class CadComponentEdit
{
    private const float WeldMeters = 1e-4f;
    private const float CoplanarDot = 0.985f;

    public static bool IsComponentMode(CadSelectionMode mode) =>
        mode is CadSelectionMode.Face or CadSelectionMode.Edge or CadSelectionMode.Vertex;

    public static bool HasSelection(CadDocumentSession document) =>
        IsComponentMode(document.SelectionMode) && document.SelectedComponents.Count > 0;

    public static bool TryBegin(
        CadDocumentSession document,
        out CadComponentEditState state,
        out string error)
    {
        state = new CadComponentEditState();
        error = "";
        if (!HasSelection(document))
        {
            error = "Select a point, edge, or face to edit.";
            return false;
        }

        foreach (var pick in document.SelectedComponents)
        {
            var clone = ClonePick(pick);
            state.Picks.Add(clone);
            state.BeforePicks.Add(ClonePick(pick));
        }

        var ids = state.Picks.Select(pick => pick.EntityId).Distinct().ToList();
        foreach (var id in ids)
        {
            var entity = document.Document.Entities.FirstOrDefault(candidate => candidate.Id == id);
            if (entity is null)
            {
                error = "The selected solid is missing.";
                Restore(document.Document, state.Before);
                return false;
            }

            if (document.IsLayerLocked(entity))
            {
                error = "The selected solid is on a locked layer.";
                Restore(document.Document, state.Before);
                return false;
            }

            state.Before.Add(CadReplaceEntitiesCommand.Clone(entity));
            if (!Bake(document.Document, entity))
            {
                error = "Could not bake the solid for component editing.";
                Restore(document.Document, state.Before);
                return false;
            }
        }

        foreach (var pick in state.Picks)
        {
            var entity = document.Document.Entities.First(candidate => candidate.Id == pick.EntityId);
            if (!TryResolveVertices(entity, pick, out var vertices))
            {
                error = "Could not resolve the selected component.";
                Restore(document.Document, state.Before);
                return false;
            }

            if (!state.Vertices.TryGetValue(entity.Id, out var set))
            {
                set = [];
                state.Vertices[entity.Id] = set;
            }

            foreach (var index in vertices)
                set.Add(index);
        }

        return true;
    }

    public static void Translate(CadDocument document, CadComponentEditState state, Vector3 delta)
    {
        if (delta == Vector3.Zero)
            return;
        Transform(document, state, point => point + delta);
        RefreshPicks(document, state, pick => ClonePick(pick, pick.Point + delta, pick.PointB + delta, pick.Normal));
    }

    public static void RotateY(CadDocument document, CadComponentEditState state, Vector3 pivot, float yawRadians)
    {
        Transform(document, state, point => pivot + CadDocumentXform.Rotate(point - pivot, yawRadians));
        RefreshPicks(
            document,
            state,
            pick => ClonePick(
                pick,
                pivot + CadDocumentXform.Rotate(pick.Point - pivot, yawRadians),
                pivot + CadDocumentXform.Rotate(pick.PointB - pivot, yawRadians),
                CadDocumentXform.Rotate(pick.Normal, yawRadians)));
    }

    public static void Scale(CadDocument document, CadComponentEditState state, Vector3 pivot, float factor)
    {
        Transform(document, state, point => pivot + (point - pivot) * factor);
        RefreshPicks(
            document,
            state,
            pick => ClonePick(
                pick,
                pivot + (pick.Point - pivot) * factor,
                pivot + (pick.PointB - pivot) * factor,
                pick.Normal));
    }

    public static bool TryPivot(CadDocumentSession document, out Vector3 pivot)
    {
        pivot = default;
        if (!HasSelection(document))
            return false;

        var sum = Vector3.Zero;
        var count = 0;
        foreach (var pick in document.SelectedComponents)
        {
            if (pick.Kind == CadComponentKind.Edge)
            {
                sum += (pick.Point + pick.PointB) * 0.5f;
                count++;
                continue;
            }

            sum += pick.Point;
            count++;
        }

        if (count == 0)
            return false;
        pivot = sum / count;
        return true;
    }

    public static List<CadEntity> Capture(CadDocument document, CadComponentEditState state) =>
        state.Before
            .Select(before => document.Entities.First(entity => entity.Id == before.Id))
            .Select(CadReplaceEntitiesCommand.Clone)
            .ToList();

    public static void Restore(CadDocument document, IReadOnlyList<CadEntity> snapshots)
    {
        for (var i = 0; i < document.Entities.Count; i++)
        {
            var match = snapshots.FirstOrDefault(entity => entity.Id == document.Entities[i].Id);
            if (match is not null)
                document.Entities[i] = CadReplaceEntitiesCommand.Clone(match);
        }
    }

    public static void ApplyPicks(CadDocumentSession document, IReadOnlyList<CadComponentPick> picks) =>
        document.SetComponents(picks);

    public static bool TryCommit(
        CadCommandBus bus,
        CadDocumentSession document,
        string label,
        Action<CadComponentEditState> mutate,
        out string error)
    {
        if (!TryBegin(document, out var state, out error))
            return false;

        var beforePicks = state.BeforePicks.Select(pick => ClonePick(pick)).ToList();
        mutate(state);
        var after = Capture(document.Document, state);
        var afterPicks = state.Picks.Select(pick => ClonePick(pick)).ToList();
        Restore(document.Document, state.Before);
        bus.Execute(new CadMoveComponentsCommand(label, state.Before, after, beforePicks, afterPicks));
        return true;
    }

    private static bool Bake(CadDocument document, CadEntity entity)
    {
        if (entity.Kind.Equals("mesh", StringComparison.OrdinalIgnoreCase)
            && entity.MeshVertices is { Count: > 0 }
            && entity.MeshIndices is { Count: > 0 })
            return true;

        var meshes = CadFeatureRebuild.Evaluate(document);
        if (!meshes.TryGetValue(entity.Id, out var mesh) || mesh.VertexCount == 0 || mesh.TriangleCount == 0)
            return false;

        entity.Kind = "mesh";
        CadSolidTessellator.StoreOnEntity(entity, mesh);
        entity.Center = null;
        entity.HalfExtents = null;
        entity.A = null;
        entity.B = null;
        entity.Min = null;
        entity.Max = null;
        entity.Points = null;
        entity.Radius = 0f;
        entity.Height = 0f;
        entity.RadiusTop = 0f;
        entity.RotationY = 0f;
        return true;
    }

    private static bool TryResolveVertices(CadEntity entity, CadComponentPick pick, out HashSet<int> vertices)
    {
        vertices = [];
        if (entity.MeshVertices is not { Count: > 0 } points || entity.MeshIndices is not { Count: > 0 } indices)
            return false;

        switch (pick.Kind)
        {
            case CadComponentKind.Vertex:
                if (pick.Index < 0 || pick.Index >= points.Count)
                    return false;
                vertices.Add(pick.Index);
                break;
            case CadComponentKind.Edge:
                if (pick.Index < 0 || pick.Index >= points.Count || pick.IndexB < 0 || pick.IndexB >= points.Count)
                    return false;
                vertices.Add(pick.Index);
                vertices.Add(pick.IndexB);
                break;
            default:
                CollectFaceVertices(points, indices, pick, vertices);
                break;
        }

        if (vertices.Count == 0)
            return false;
        Weld(points, vertices);
        return true;
    }

    private static void CollectFaceVertices(
        IReadOnlyList<float[]> points,
        IReadOnlyList<int> indices,
        CadComponentPick pick,
        HashSet<int> vertices)
    {
        var triangleCount = indices.Count / 3;
        if (pick.Index < 0 || pick.Index >= triangleCount)
        {
            CollectFacingVertices(points, indices, pick.Normal, vertices);
            return;
        }

        var normals = new Vector3[triangleCount];
        var adjacency = new Dictionary<(int, int), List<int>>();
        for (var t = 0; t < triangleCount; t++)
        {
            var ia = indices[t * 3];
            var ib = indices[t * 3 + 1];
            var ic = indices[t * 3 + 2];
            normals[t] = TriangleNormal(points, ia, ib, ic);
            AddAdjacency(adjacency, ia, ib, t);
            AddAdjacency(adjacency, ib, ic, t);
            AddAdjacency(adjacency, ic, ia, t);
        }

        var seen = new HashSet<int> { pick.Index };
        var queue = new Queue<int>();
        queue.Enqueue(pick.Index);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            var ia = indices[current * 3];
            var ib = indices[current * 3 + 1];
            var ic = indices[current * 3 + 2];
            vertices.Add(ia);
            vertices.Add(ib);
            vertices.Add(ic);
            foreach (var neighbor in Neighbors(adjacency, ia, ib, ic, current))
            {
                if (!seen.Add(neighbor))
                    continue;
                if (Vector3.Dot(normals[current], normals[neighbor]) < CoplanarDot)
                    continue;
                queue.Enqueue(neighbor);
            }
        }
    }

    private static void CollectFacingVertices(
        IReadOnlyList<float[]> points,
        IReadOnlyList<int> indices,
        Vector3 normal,
        HashSet<int> vertices)
    {
        var query = normal.LengthSquared() < 1e-12f ? Vector3.UnitY : Vector3.Normalize(normal);
        for (var t = 0; t + 2 < indices.Count; t += 3)
        {
            var ia = indices[t];
            var ib = indices[t + 1];
            var ic = indices[t + 2];
            if (Vector3.Dot(TriangleNormal(points, ia, ib, ic), query) < CoplanarDot)
                continue;
            vertices.Add(ia);
            vertices.Add(ib);
            vertices.Add(ic);
        }
    }

    private static IEnumerable<int> Neighbors(
        Dictionary<(int, int), List<int>> adjacency,
        int ia,
        int ib,
        int ic,
        int current)
    {
        foreach (var key in new[] { EdgeKey(ia, ib), EdgeKey(ib, ic), EdgeKey(ic, ia) })
        {
            if (!adjacency.TryGetValue(key, out var faces))
                continue;
            foreach (var face in faces)
            {
                if (face != current)
                    yield return face;
            }
        }
    }

    private static void AddAdjacency(Dictionary<(int, int), List<int>> adjacency, int a, int b, int triangle)
    {
        var key = EdgeKey(a, b);
        if (!adjacency.TryGetValue(key, out var faces))
        {
            faces = [];
            adjacency[key] = faces;
        }

        faces.Add(triangle);
    }

    private static (int, int) EdgeKey(int a, int b) => a < b ? (a, b) : (b, a);

    private static void Weld(IReadOnlyList<float[]> points, HashSet<int> vertices)
    {
        var seeds = vertices.Select(index => CadVec.To(points[index])).ToList();
        for (var i = 0; i < points.Count; i++)
        {
            if (vertices.Contains(i))
                continue;
            var point = CadVec.To(points[i]);
            if (seeds.Any(seed => Vector3.DistanceSquared(seed, point) <= WeldMeters * WeldMeters))
                vertices.Add(i);
        }
    }

    private static void Transform(CadDocument document, CadComponentEditState state, Func<Vector3, Vector3> map)
    {
        foreach (var (id, indices) in state.Vertices)
        {
            var entity = document.Entities.FirstOrDefault(candidate => candidate.Id == id);
            if (entity?.MeshVertices is not { Count: > 0 } points)
                continue;
            foreach (var index in indices)
            {
                if (index < 0 || index >= points.Count)
                    continue;
                points[index] = CadVec.From(map(CadVec.To(points[index])));
            }
        }
    }

    private static void RefreshPicks(
        CadDocument document,
        CadComponentEditState state,
        Func<CadComponentPick, CadComponentPick> fallback)
    {
        for (var i = 0; i < state.Picks.Count; i++)
        {
            var pick = state.Picks[i];
            var entity = document.Entities.FirstOrDefault(candidate => candidate.Id == pick.EntityId);
            if (entity?.MeshVertices is not { Count: > 0 } points)
            {
                state.Picks[i] = fallback(pick);
                continue;
            }

            if (pick.Kind == CadComponentKind.Vertex && pick.Index >= 0 && pick.Index < points.Count)
            {
                state.Picks[i] = ClonePick(pick, CadVec.To(points[pick.Index]), pick.PointB, pick.Normal);
                continue;
            }

            if (pick.Kind == CadComponentKind.Edge
                && pick.Index >= 0 && pick.Index < points.Count
                && pick.IndexB >= 0 && pick.IndexB < points.Count)
            {
                state.Picks[i] = ClonePick(
                    pick,
                    CadVec.To(points[pick.Index]),
                    CadVec.To(points[pick.IndexB]),
                    pick.Normal);
                continue;
            }

            if (state.Vertices.TryGetValue(pick.EntityId, out var faceVerts) && faceVerts.Count > 0)
            {
                var sum = Vector3.Zero;
                foreach (var index in faceVerts)
                    sum += CadVec.To(points[index]);
                state.Picks[i] = ClonePick(pick, sum / faceVerts.Count, pick.PointB, FaceNormal(entity, pick));
                continue;
            }

            state.Picks[i] = fallback(pick);
        }
    }

    private static Vector3 FaceNormal(CadEntity entity, CadComponentPick pick)
    {
        if (entity.MeshVertices is not { Count: > 0 } points
            || entity.MeshIndices is not { Count: > 0 } indices
            || pick.Index < 0
            || pick.Index * 3 + 2 >= indices.Count)
            return pick.Normal;
        var triangle = pick.Index * 3;
        return TriangleNormal(points, indices[triangle], indices[triangle + 1], indices[triangle + 2]);
    }

    private static Vector3 TriangleNormal(IReadOnlyList<float[]> points, int ia, int ib, int ic)
    {
        var a = CadVec.To(points[ia]);
        var b = CadVec.To(points[ib]);
        var c = CadVec.To(points[ic]);
        var n = Vector3.Cross(b - a, c - a);
        return n.LengthSquared() < 1e-12f ? Vector3.UnitY : Vector3.Normalize(n);
    }

    private static CadComponentPick ClonePick(
        CadComponentPick pick,
        Vector3? point = null,
        Vector3? pointB = null,
        Vector3? normal = null) =>
        new()
        {
            EntityId = pick.EntityId,
            Kind = pick.Kind,
            FaceName = pick.FaceName,
            Index = pick.Index,
            IndexB = pick.IndexB,
            Point = point ?? pick.Point,
            PointB = pointB ?? pick.PointB,
            Normal = normal ?? pick.Normal,
        };
}
