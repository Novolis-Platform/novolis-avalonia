using System.Numerics;
using Avalonia;
using Novolis.Avalonia.Cad.Services;
using Novolis.Cad.Evaluation;
using Novolis.Cad.Primitives;
using Novolis.Cad.SceneBridge;
using Novolis.Math.Geometry;
using Novolis.Modeling;

namespace Novolis.Avalonia.Cad.Ui;

/// <summary>Depth-aware Draft 3D pick: tessellated faces first, then nearby edges and curves.</summary>
internal sealed class CadDraft3DPicker
{
    private readonly CadModelEvaluator _evaluator = new();
    private readonly List<EvaluatedMesh> _meshes = [];
    private readonly Dictionary<Guid, CadEntity> _entities = [];
    private readonly Dictionary<Guid, EvaluatedMesh> _meshById = [];
    private readonly Dictionary<Guid, (Vector3 Min, Vector3 Max)> _bounds = [];
    private CadDocument? _document;
    private bool _dirty = true;
    private float? _clipY;
    private bool _includeVolumes;
    private int _visibilityStamp;
    private bool _overlaysOnly;
    private bool _showsLookOverlays;
    private bool _hullCarriesLook;

    internal int CachedMeshCount => _meshes.Count;

    internal CadEntity? Hit(
        CadDocument document,
        Func<CadEntity, bool> visible,
        Vector3 eye,
        Vector3 target,
        float fieldOfViewDegrees,
        Size size,
        Point screen,
        Matrix4x4 vp,
        float pickPixels,
        float? clipY,
        bool includeVolumes)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(visible);
        if (size.Width < 1 || size.Height < 1)
            return null;

        bool Shown(CadEntity entity) => entity.Visible && visible(entity);
        EnsureMeshes(document, Shown, clipY, includeVolumes);
        var meshes = _meshes;
        var ray = BuildRay(eye, target, fieldOfViewDegrees, size, screen);
        var face = MeshPicker.Pick(meshes, ray, SceneEditMode.Object, maxDistance: 2000f);
        if (face is { } hit
            && _entities.TryGetValue(hit.SourceId, out var solid)
            && visible(solid))
            return solid;

        CadEntity? best = null;
        var bestDist = pickPixels;
        foreach (var entity in document.Entities)
        {
            if (!visible(entity))
                continue;
            if (CadMeshPreview.SkipDefaultShade(document, entity, _overlaysOnly, _showsLookOverlays, _hullCarriesLook))
                continue;
            var dist = EdgeOrCurveDistance(entity, screen, vp, size, includeVolumes, pickPixels);
            if (dist < bestDist)
            {
                bestDist = dist;
                best = entity;
            }
        }

        return best;
    }

    internal void Invalidate()
    {
        _dirty = true;
        _document = null;
        _evaluator.Invalidate();
    }

    internal void Prepare(
        CadDocument document,
        Func<CadEntity, bool> visible,
        float? clipY = null,
        bool includeVolumes = false)
    {
        bool Shown(CadEntity entity) => entity.Visible && visible(entity);
        EnsureMeshes(document, Shown, clipY, includeVolumes);
    }

    private void EnsureMeshes(
        CadDocument document,
        Func<CadEntity, bool> shown,
        float? clipY,
        bool includeVolumes)
    {
        var visibilityStamp = VisibilityStamp(document, shown);
        if (!_dirty
            && ReferenceEquals(_document, document)
            && visibilityStamp == _visibilityStamp
            && Nullable.Equals(_clipY, clipY)
            && _includeVolumes == includeVolumes)
            return;

        _meshes.Clear();
        _entities.Clear();
        _meshById.Clear();
        _bounds.Clear();
        _document = document;
        _dirty = false;
        _visibilityStamp = visibilityStamp;
        _clipY = clipY;
        _includeVolumes = includeVolumes;
        _overlaysOnly = CadMeshPreview.ShowsOnlyOverlays(document, shown);
        _showsLookOverlays = CadMeshPreview.ShowsLookOverlays(document);
        _hullCarriesLook = CadMeshPreview.HullCarriesLook(document);

        var cache = _evaluator.Evaluate(document);
        var consumed = CadConsumedOperands.Collect(document);
        foreach (var entity in document.Entities)
        {
            if (!shown(entity) || consumed.Contains(entity.Id))
                continue;
            if (!includeVolumes && SkipVolume(entity.Kind))
                continue;
            if (CadMeshPreview.SkipDefaultShade(document, entity, _overlaysOnly, _showsLookOverlays, _hullCarriesLook))
                continue;
            if (!TryMesh(cache, entity, out var mesh) || mesh.TriangleCount == 0)
                continue;
            mesh = CadMeshPreview.DraftMesh(entity, mesh);
            if (!TryClip(mesh, clipY, out mesh))
                continue;

            Vector3[] vertices = [.. mesh.Vertices];
            var evaluated = new EvaluatedMesh
            {
                SourceId = entity.Id,
                Vertices = vertices,
                Indices = [.. mesh.Indices],
                World = Matrix4x4.Identity,
                Bounds = MeshBounds.FromVertices(vertices),
            };
            _entities[entity.Id] = entity;
            _meshById[entity.Id] = evaluated;
            _bounds[entity.Id] = (evaluated.Bounds.Min, evaluated.Bounds.Max);
            _meshes.Add(evaluated);
        }
    }

    private float EdgeOrCurveDistance(
        CadEntity entity,
        Point screen,
        Matrix4x4 vp,
        Size size,
        bool includeVolumes,
        float pickPixels)
    {
        if (_entities.ContainsKey(entity.Id))
        {
            if (!includeVolumes)
                return float.MaxValue;
            if (!ScreenBoundsNear(entity.Id, screen, vp, size, pickPixels))
                return float.MaxValue;
            return MeshEdgeDistance(entity.Id, screen, vp, size);
        }

        if (!includeVolumes && SkipVolume(entity.Kind))
            return float.MaxValue;

        return CadDraft3DEntityScreenDistance.Measure(entity, screen, vp, size);
    }

    private float MeshEdgeDistance(Guid id, Point screen, Matrix4x4 vp, Size size)
    {
        if (!_meshById.TryGetValue(id, out var mesh))
            return float.MaxValue;

        var best = float.MaxValue;
        var seen = new HashSet<(int, int)>();
        for (var t = 0; t + 2 < mesh.Indices.Length; t += 3)
        {
            best = MathF.Min(best, EdgeDistance(mesh, seen, mesh.Indices[t], mesh.Indices[t + 1], screen, vp, size));
            best = MathF.Min(best, EdgeDistance(mesh, seen, mesh.Indices[t + 1], mesh.Indices[t + 2], screen, vp, size));
            best = MathF.Min(best, EdgeDistance(mesh, seen, mesh.Indices[t + 2], mesh.Indices[t], screen, vp, size));
        }

        return best;
    }

    private static float EdgeDistance(
        EvaluatedMesh mesh,
        HashSet<(int, int)> seen,
        int a,
        int b,
        Point screen,
        Matrix4x4 vp,
        Size size)
    {
        var key = a < b ? (a, b) : (b, a);
        if (!seen.Add(key))
            return float.MaxValue;
        return CadDraft3DProjection.ScreenDistSegment(screen, vp, size, mesh.Vertices[key.Item1], mesh.Vertices[key.Item2]);
    }

    private bool ScreenBoundsNear(Guid id, Point screen, Matrix4x4 vp, Size size, float pickPixels)
    {
        if (!_bounds.TryGetValue(id, out var bounds))
            return false;

        var minX = double.PositiveInfinity;
        var minY = double.PositiveInfinity;
        var maxX = double.NegativeInfinity;
        var maxY = double.NegativeInfinity;
        var projected = 0;
        for (var i = 0; i < 8; i++)
        {
            var corner = new Vector3(
                (i & 1) == 0 ? bounds.Min.X : bounds.Max.X,
                (i & 2) == 0 ? bounds.Min.Y : bounds.Max.Y,
                (i & 4) == 0 ? bounds.Min.Z : bounds.Max.Z);
            if (!CadDraft3DProjection.TryProject(vp, size, corner, out var point))
                continue;
            projected++;
            minX = System.Math.Min(minX, point.X);
            minY = System.Math.Min(minY, point.Y);
            maxX = System.Math.Max(maxX, point.X);
            maxY = System.Math.Max(maxY, point.Y);
        }

        if (projected == 0)
            return true;

        return screen.X >= minX - pickPixels
            && screen.X <= maxX + pickPixels
            && screen.Y >= minY - pickPixels
            && screen.Y <= maxY + pickPixels;
    }

    private static Novolis.Modeling.Ray BuildRay(
        Vector3 eye,
        Vector3 target,
        float fieldOfViewDegrees,
        Size size,
        Point screen)
    {
        if (!CadModelPickRay.TryBuild(eye, target, fieldOfViewDegrees, size, screen, out var dir))
            dir = Vector3.Normalize(target - eye);
        return new Novolis.Modeling.Ray(eye, dir);
    }

    private static bool TryMesh(CadEvaluationCache cache, CadEntity entity, out EditableMesh mesh)
    {
        if (cache.ModeledMeshes.TryGetValue(entity.Id, out mesh!))
            return true;
        if (cache.CadMeshes.TryGetValue(entity.Id, out mesh!))
            return true;
        mesh = CadEntityTessellator.TryTessellate(entity)!;
        return mesh is not null;
    }

    private static bool SkipVolume(string kind) => CadMeshPreview.IsPreviewVolume(kind);

    private static int VisibilityStamp(CadDocument document, Func<CadEntity, bool> shown)
    {
        var hash = new HashCode();
        foreach (var entity in document.Entities)
        {
            hash.Add(entity.Id);
            hash.Add(shown(entity));
        }

        return hash.ToHashCode();
    }

    private static bool TryClip(EditableMesh mesh, float? clipY, out EditableMesh clipped)
    {
        clipped = mesh;
        if (clipY is not { } clip)
            return true;
        if (CadMeshSectionClip.Crosses(mesh, clip))
            clipped = CadMeshSectionClip.ClipBelow(mesh, clip);
        else if (mesh.Vertices.Count > 0 && MinY(mesh) > clip)
            return false;
        return clipped.TriangleCount > 0;
    }

    private static float MinY(EditableMesh mesh)
    {
        var minY = float.PositiveInfinity;
        foreach (var vertex in mesh.Vertices)
        {
            if (vertex.Y < minY)
                minY = vertex.Y;
        }

        return minY;
    }
}
