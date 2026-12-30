using System.Drawing;
using System.Numerics;
using Novolis.Avalonia.Cad.Core;
using Novolis.Avalonia.Cad.Ui;
using Novolis.Cad.Evaluation;
using Novolis.Cad.SceneBridge.Tessellation;
using Novolis.Cad.Primitives;
using Novolis.Avalonia.Raylib;
using Novolis.Math.Geometry;
using Novolis.Raylib.Colors;
using Novolis.Raylib.Rendering;
using Novolis.Simulation.View;
using RayCamera = Novolis.Raylib.Rendering.Camera;

namespace Novolis.Avalonia.Cad.Services;

public sealed class CadModelRenderer
{
    private static readonly Color Background = Color.FromArgb(255, 28, 28, 32);
    private static readonly Color GridMajor = Color.FromArgb(255, 48, 52, 58);
    private static readonly Color GridMinor = Color.FromArgb(255, 36, 38, 42);
    private static readonly Color Sketch = Color.FromArgb(255, 180, 200, 230);
    private static readonly Color Solid = Color.FromArgb(255, 120, 150, 170);
    private static readonly Color Selected = Color.FromArgb(255, 255, 200, 80);
    private static readonly Color Hud = Color.FromArgb(255, 180, 180, 190);

    private readonly CadDocumentSession _session;
    private readonly CadEditorSettings _settings;
    private readonly OrbitCameraRig _orbit = new()
    {
        Target = new Vector3(0f, 0.5f, 0f),
        Distance = 24f,
        MinDistance = 2f,
        MaxDistance = 400f,
        Yaw = 0.9f,
        Pitch = 0.45f,
    };

    public CadModelEvaluator? Evaluator { get; set; }

    /// <summary>Optional exterior renderer scoped to this CAD editor session.</summary>
    public CadExteriorHooks? ExteriorHooks { get; set; }

    public CadWorkspace Workspace { get; set; } = CadWorkspace.Preview;

    /// <summary>When true, Preview uses the first-person walk camera.</summary>
    public bool Walkabout { get; set; }

    public CadWalkCamera Walk { get; } = new();

    public CadModelRenderer(CadDocumentSession session, CadEditorSettings? settings = null)
    {
        _session = session;
        _settings = settings ?? new CadEditorSettings();
    }

    public OrbitCameraRig Orbit => _orbit;

    public void Bind(RaylibHostControl host) =>
        host.FrameRendering += (_, e) => OnFrame(e.DeltaSeconds, e.ScreenWidth, e.ScreenHeight);

    public void Fit()
    {
        var (center, radius) = EntityBounds.Compute(_session.Document);
        _orbit.Target = center + new Vector3(0, System.Math.Max(0.2f, radius * 0.08f), 0);
        _orbit.Distance = System.Math.Clamp(System.Math.Max(2.4f, radius * 3.6f), _orbit.MinDistance, _orbit.MaxDistance);
        if (Walkabout)
            PlaceWalk();
    }

    public void PlaceWalk()
    {
        var (center, radius) = EntityBounds.Compute(_session.Document);
        var min = center - new Vector3(radius);
        var max = center + new Vector3(radius);
        Walk.Place(min, max, center);
    }

    public void PlaceWalkFrom(Vector3 eye, Vector3 target) => Walk.PlaceFromEye(eye, target);

    public void ApplyDocumentCamera()
    {
        var cam = _session.Document.Camera;
        if (cam.Target is { Length: >= 3 })
            _orbit.Target = CadVec.To(cam.Target);
        if (cam.Distance > 1f)
            _orbit.Distance = System.Math.Clamp(cam.Distance, _orbit.MinDistance, _orbit.MaxDistance);
        _orbit.Yaw = cam.Yaw;
        _orbit.Pitch = cam.Pitch;
    }

    /// <summary>Near-orthographic plan look for Model view.</summary>
    public void ApplyTopDown()
    {
        var (center, radius) = EntityBounds.Compute(_session.Document);
        _orbit.Target = new Vector3(center.X, _settings.Settings.DrawElevation, center.Z);
        _orbit.Distance = System.Math.Clamp(System.Math.Max(20f, radius * 2.4f), _orbit.MinDistance, _orbit.MaxDistance);
        _orbit.Yaw = 0f;
        _orbit.Pitch = 1.35f;
    }

    public void OrbitDrag(float dx, float dy)
    {
        if (Walkabout)
            Walk.Look(dx, dy);
        else
            _orbit.AddLookDelta(dx * 0.01f, dy * 0.01f);
    }

    public void Zoom(float delta)
    {
        if (Walkabout)
            Walk.Speed = System.Math.Clamp(Walk.Speed * (delta > 0 ? 1.12f : 0.89f), 0.6f, 40f);
        else
            _orbit.AdjustDistance(delta > 0 ? -1.5f : 1.5f);
    }

    private void OnFrame(float deltaSeconds, int screenWidth, int screenHeight)
    {
        _ = screenWidth;
        _ = screenHeight;
        Graphics.ClearBackground(Background);
        if (Walkabout)
            Walk.Tick(deltaSeconds);
        var eye = Walkabout ? Walk.Eye : _orbit.BuildEyePosition();
        var target = Walkabout ? Walk.Target : _orbit.Target;
        var fov = Walkabout ? Walk.FieldOfViewDegrees : _orbit.FieldOfViewDegrees;
        var camera = RayCamera.Perspective(eye, target, Vector3.UnitY, fov);
        World.Begin(camera);
        var elev = _settings.Settings.DrawElevation;
        var gridExtent = EstimateGridExtent();
        World.DrawGrid((int)System.Math.Clamp(gridExtent, 16, 128), 1f);
        DrawGrid(gridExtent);

        var exterior = ExteriorHooks;
        var useExterior = exterior?.ShouldUse?.Invoke(_session.Document) == true
                          && !_settings.Settings.IsolateLevel
                          && exterior.Draw is not null;
        if (useExterior)
        {
            exterior!.Draw!(_session.Document);
        }
        else
        {
            DrawDraftingPlane(elev, gridExtent);
            CadEvaluationCache? cache = null;
            if (Evaluator is not null)
            {
                cache = Evaluator.Evaluate(_session.Document);
                DrawEvaluated(cache);
            }

            foreach (var entity in _session.Document.Entities)
            {
                if (ShouldSkip(entity))
                    continue;
                // Avoid double-drawing solids already in eval cache
                if (cache is not null && cache.ModeledMeshes.ContainsKey(entity.Id))
                    continue;
                if (cache is not null && cache.CadMeshes.ContainsKey(entity.Id))
                    continue;
                DrawEntity(entity, entity.Id == _session.SelectedId, eye);
            }
        }

        World.End();
        var level = CadDocumentHierarchy.LevelIndexFromElevation(_session.Document, elev);
        var label = Workspace switch
        {
            CadWorkspace.Modeling => "Modeling",
            CadWorkspace.Cad => "CAD",
            _ when Walkabout => "Walkabout",
            _ => "Preview",
        };
        if (useExterior)
        {
            var hud = exterior?.HudLines?.Invoke(_session.Document);
            var title = hud?.Title ?? "exterior";
            var hint = hud?.Hint ?? "Isolate ON = level CAD · Isolate OFF = exterior · MMB orbit";
            Graphics.DrawText(
                $"{label} — {_session.Document.Name} · {title}",
                8,
                8,
                14,
                Hud);
            Graphics.DrawText(hint, 8, 26, 12, Hud);
        }
        else
        {
            Graphics.DrawText(
                $"{label} — {_session.Document.Name} · {_session.Document.Entities.Count} ents · draw Y={elev:0.##} (level {level})",
                8,
                8,
                14,
                Hud);
            Graphics.DrawText(
                Walkabout
                    ? "WASD walk · mouse look · Space/C up/down · Shift faster · wheel speed"
                    : "LMB draw/select · MMB/RMB/Alt+LMB orbit · wheel zoom",
                8,
                26,
                12,
                Hud);
        }
    }

    private bool ShouldSkip(CadEntity entity)
    {
        if (!entity.Visible || !IsEntityVisible(entity.Id))
            return true;

        var kind = entity.Kind.ToLowerInvariant();
        // Generators / adapters are evaluated into meshes; skip raw op entities when we have cache
        if (kind is "boolean" or "weld" or "optimize" or "bridge" or "arrayinstance" or "instance"
            or "symmetry" or "clone" or "connect" or "split" or "meshfromsolid" or "group"
            or "material" or "light" or "camera" or "extrude" or "revolve" or "hole"
            or "fillet" or "chamfer" or "sweep" or "loft" or "shell" or "sketchrelation")
            return true;

        return _settings.Settings.IsolateLevel
               && CadVec.LooksLikeStackedDocument(_session.Document)
               && !CadVec.MatchesLevel(entity, _settings.Settings.DrawElevation, _settings.Settings.LevelTolerance);
    }

    private bool IsEntityVisible(Guid entityId) =>
        CadViewVisibility.IsShown(_session, entityId);

    private void DrawEvaluated(CadEvaluationCache cache)
    {
        var consumed = CadConsumedOperands.Collect(_session.Document);
        foreach (var (id, mesh) in cache.ModeledMeshes)
        {
            if (!IsEntityVisible(id) || consumed.Contains(id))
                continue;
            var selected = id == _session.SelectedId;
            DrawEditableMesh(mesh, selected ? Selected : Solid);
        }

        foreach (var inst in cache.Instances)
        {
            if (!IsEntityVisible(inst.SourceId))
                continue;
            if (inst.Mesh is null)
                continue;
            var copy = inst.Mesh.Clone();
            copy.Transform(inst.Transform);
            DrawEditableMesh(copy, Solid);
        }

        if (Workspace == CadWorkspace.Preview)
        {
            foreach (var light in cache.Lights)
            {
                if (!IsEntityVisible(light.Id))
                    continue;
                if (light.Center is null)
                    continue;
                var c = CadVec.To(light.Center);
                World.DrawSphere(c, 0.15f, Color.FromArgb(255, 255, 220, 120));
            }

            foreach (var cam in cache.Cameras)
            {
                if (!IsEntityVisible(cam.Id))
                    continue;
                if (cam.Center is null)
                    continue;
                var c = CadVec.To(cam.Center);
                World.DrawCube(c, 0.2f, 0.2f, 0.35f, Color.FromArgb(255, 120, 200, 255));
            }
        }
    }

    private static void DrawEditableMesh(EditableMesh mesh, Color color)
    {
        for (var i = 0; i < mesh.Indices.Count; i += 3)
        {
            var a = mesh.Vertices[mesh.Indices[i]];
            var b = mesh.Vertices[mesh.Indices[i + 1]];
            var c = mesh.Vertices[mesh.Indices[i + 2]];
            World.DrawLine(a, b, color);
            World.DrawLine(b, c, color);
            World.DrawLine(c, a, color);
        }
    }

    private static void DrawDraftingPlane(float elev, float extent)
    {
        var y = elev + 0.02f;
        var c = Color.FromArgb(60, 90, 140, 180);
        World.DrawLine(new Vector3(-extent, y, -extent), new Vector3(extent, y, -extent), c);
        World.DrawLine(new Vector3(extent, y, -extent), new Vector3(extent, y, extent), c);
        World.DrawLine(new Vector3(extent, y, extent), new Vector3(-extent, y, extent), c);
        World.DrawLine(new Vector3(-extent, y, extent), new Vector3(-extent, y, -extent), c);
        World.DrawLine(new Vector3(-2, y, 0), new Vector3(2, y, 0), Color.FromArgb(120, 200, 220, 255));
        World.DrawLine(new Vector3(0, y, -2), new Vector3(0, y, 2), Color.FromArgb(120, 200, 220, 255));
    }

    private float EstimateGridExtent()
    {
        var (_, radius) = EntityBounds.Compute(_session.Document);
        return System.Math.Clamp(radius * 1.2f, 20f, 120f);
    }

    private static void DrawGrid(float extent)
    {
        const float step = 1f;
        for (float o = -extent; o <= extent; o += step)
        {
            var major = System.Math.Abs(o) < 0.01f || System.Math.Abs(o % 5f) < 0.01f;
            var c = major ? GridMajor : GridMinor;
            World.DrawLine(new Vector3(-extent, 0.01f, o), new Vector3(extent, 0.01f, o), c);
            World.DrawLine(new Vector3(o, 0.01f, -extent), new Vector3(o, 0.01f, extent), c);
        }
    }

    private void DrawEntity(CadEntity entity, bool selected, Vector3 eye)
    {
        var baseColor = ResolveColor(entity, selected, eye);
        switch (entity.Kind.ToLowerInvariant())
        {
            case "line" when entity.A is not null && entity.B is not null:
                DrawModelLine(entity, baseColor);
                break;
            case "circle" when entity.Center is not null:
                DrawModelCircle(entity, baseColor);
                break;
            case "rect" when entity.A is not null && entity.B is not null:
                DrawModelRect(entity, baseColor);
                break;
            case "spline" when entity.ControlPoints is { Count: >= 2 } && entity.Knots is not null:
                DrawModelSpline(entity, baseColor);
                break;
            case "box" when CadBoxGeometry.TryGetBox(entity, out var boxCenter, out var he):
                World.DrawCube(boxCenter, System.Math.Abs(he.X) * 2f, System.Math.Abs(he.Y) * 2f, System.Math.Abs(he.Z) * 2f, baseColor);
                break;
            case "wall":
                DrawWall(entity, baseColor);
                break;
            case "space" when entity.Points is { Count: >= 3 }:
                DrawSpaceFloor(entity, baseColor);
                break;
            case "opening":
                DrawOpening(entity, selected ? Selected : Color.FromArgb(255, 140, 120, 70));
                break;
            case "cylinder" when entity.Center is not null:
            case "tube" when entity.Center is not null:
                DrawModelCylinder(entity, baseColor);
                break;
            case "sphere" when entity.Center is not null:
                World.DrawSphere(CadVec.To(entity.Center), entity.Radius, baseColor);
                break;
            case "mesh" when entity.MeshVertices is { Count: > 0 } && entity.MeshIndices is { Count: > 0 }:
                DrawModelStoredMesh(entity, baseColor);
                break;
        }
    }

    private static void DrawModelLine(CadEntity entity, Color baseColor)
    {
        var lift = new Vector3(0, 0.02f, 0);
        World.DrawLine(CadVec.To(entity.A!) + lift, CadVec.To(entity.B!) + lift, baseColor);
    }

    private static void DrawModelCircle(CadEntity entity, Color baseColor)
    {
        var c = CadVec.To(entity.Center!) with { Y = 0.02f };
        const int segments = 48;
        Vector3? prev = null;
        for (var i = 0; i <= segments; i++)
        {
            var a = i * (MathF.PI * 2f / segments);
            var p = c + new Vector3(MathF.Cos(a) * entity.Radius, 0, MathF.Sin(a) * entity.Radius);
            if (prev is { } q)
                World.DrawLine(q, p, baseColor);
            prev = p;
        }
    }

    private static void DrawModelRect(CadEntity entity, Color baseColor)
    {
        var a = CadVec.To(entity.A!) with { Y = 0.02f };
        var b = CadVec.To(entity.B!) with { Y = 0.02f };
        var p0 = a;
        var p1 = new Vector3(b.X, 0.02f, a.Z);
        var p2 = b;
        var p3 = new Vector3(a.X, 0.02f, b.Z);
        World.DrawLine(p0, p1, baseColor);
        World.DrawLine(p1, p2, baseColor);
        World.DrawLine(p2, p3, baseColor);
        World.DrawLine(p3, p0, baseColor);
    }

    private static void DrawModelSpline(CadEntity entity, Color baseColor)
    {
        var degree = entity.Degree <= 0 ? 3 : entity.Degree;
        var cps = entity.ControlPoints!.Select(p => CadVec.To(p)).ToArray();
        var samples = NurbsCurve.Tessellate(degree, cps, entity.Knots!, entity.Weights, 64);
        for (var i = 1; i < samples.Length; i++)
        {
            var a = samples[i - 1] with { Y = 0.02f };
            var b = samples[i] with { Y = 0.02f };
            World.DrawLine(a, b, baseColor);
        }
    }

    private static void DrawModelCylinder(CadEntity entity, Color baseColor)
    {
        var mesh = CadSolidTessellator.TryTessellate(entity);
        if (mesh is null)
            return;
        for (var i = 0; i < mesh.Indices.Count; i += 3)
        {
            var a = mesh.Vertices[mesh.Indices[i]];
            var b = mesh.Vertices[mesh.Indices[i + 1]];
            var c = mesh.Vertices[mesh.Indices[i + 2]];
            World.DrawLine(a, b, baseColor);
            World.DrawLine(b, c, baseColor);
            World.DrawLine(c, a, baseColor);
        }
    }

    private static void DrawModelStoredMesh(CadEntity entity, Color baseColor)
    {
        var mesh = CadSolidTessellator.FromStored(entity);
        for (var i = 0; i < mesh.Indices.Count; i += 3)
        {
            var a = mesh.Vertices[mesh.Indices[i]];
            var b = mesh.Vertices[mesh.Indices[i + 1]];
            var c = mesh.Vertices[mesh.Indices[i + 2]];
            World.DrawLine(a, b, baseColor);
            World.DrawLine(b, c, baseColor);
            World.DrawLine(c, a, baseColor);
        }
    }

    private Color ResolveColor(CadEntity entity, bool selected, Vector3 eye)
    {
        var color = ResolveBaseColor(entity, eye);
        if (!selected)
            return color;
        return Color.FromArgb(
            color.A,
            (color.R + Selected.R) / 2,
            (color.G + Selected.G) / 2,
            (color.B + Selected.B) / 2);
    }

    private Color ResolveBaseColor(CadEntity entity, Vector3 eye)
    {
        if (!string.IsNullOrWhiteSpace(entity.Material) || entity.ShapeId is not null || entity.Color is { Length: >= 3 }
            || !string.IsNullOrWhiteSpace(entity.Coating))
        {
            var material = CadMaterialLibrary.For(_session.Document).Resolve(entity);
            var center = entity.Center is { Length: >= 3 } ? CadVec.To(entity.Center) : Vector3.Zero;
            var view = eye - center;
            if (view.LengthSquared() < 1e-8f)
                view = Vector3.UnitZ;
            var shade = CadMaterialShade.Evaluate(material, Vector3.Normalize(view), new Vector3(0.42f, 0.78f, 0.46f), Vector3.Normalize(view));
            var alpha = material.Alpha;
            if (material.Transmission > 0.01f)
                alpha = System.Math.Min(alpha, 1f - 0.75f * material.Transmission);
            return Color.FromArgb(
                (int)System.Math.Clamp(alpha * 255f, 0, 255),
                (int)(shade[0] * 255f),
                (int)(shade[1] * 255f),
                (int)(shade[2] * 255f));
        }

        return entity.Kind.ToLowerInvariant() switch
        {
            "wall" when entity.Name?.StartsWith("hull", StringComparison.OrdinalIgnoreCase) == true =>
                Color.FromArgb(255, 95, 102, 112),
            "wall" => Color.FromArgb(255, 125, 132, 140),
            "space" when entity.Flags?.Hollow == true => Color.FromArgb(255, 36, 40, 46),
            "space" => Color.FromArgb(255, 58, 62, 68),
            "box" => Solid,
            "mannequin" => Color.FromArgb(255, 194, 158, 115),
            _ => entity.IsSolid ? Solid : Sketch,
        };
    }

    private static float LevelLift(CadEntity entity)
    {
        var kind = entity.Kind.ToLowerInvariant();
        if (kind is "wall" or "space" or "opening")
            return entity.Level * CadVec.LevelSpacingMeters;
        return 0f;
    }

    private static IEnumerable<(Vector3 A, Vector3 B)> WallSegments(CadEntity wall, float lift)
    {
        if (wall.Points is { Count: >= 2 } pts)
        {
            for (var i = 0; i < pts.Count - 1; i++)
            {
                yield return (
                    CadVec.To(pts[i]) + new Vector3(0, lift, 0),
                    CadVec.To(pts[i + 1]) + new Vector3(0, lift, 0));
            }

            yield break;
        }

        if (wall.A is not null && wall.B is not null)
        {
            yield return (
                CadVec.To(wall.A) + new Vector3(0, lift, 0),
                CadVec.To(wall.B) + new Vector3(0, lift, 0));
        }
    }

    private static void DrawWall(CadEntity wall, Color color)
    {
        var lift = LevelLift(wall);
        var h = System.Math.Max(0.5f, wall.Height);
        var thickness = System.Math.Max(0.08f, wall.Thickness <= 0 ? 0.15f : wall.Thickness);

        foreach (var (a, b) in WallSegments(wall, lift))
        {
            var dir = b - a;
            dir.Y = 0;
            var length = dir.Length();
            if (length < 1e-4f)
                continue;
            dir /= length;
            var mid = (a + b) * 0.5f + new Vector3(0, h * 0.5f, 0);
            DrawWallSlab(mid, dir, length, h, thickness, color);
        }
    }

    /// <summary>Wall slab: true AABB for cardinal runs; post-strip for diagonals.</summary>
    private static void DrawWallSlab(Vector3 center, Vector3 dir, float length, float height, float thickness, Color color)
    {
        if (MathF.Abs(dir.X) < 0.15f || MathF.Abs(dir.Z) < 0.15f)
        {
            var sx = MathF.Abs(dir.X) >= MathF.Abs(dir.Z) ? length : thickness;
            var sz = MathF.Abs(dir.Z) > MathF.Abs(dir.X) ? length : thickness;
            World.DrawCube(center, sx, height, sz, color);
            return;
        }

        var a = center - dir * (length * 0.5f) - new Vector3(0, height * 0.5f, 0);
        var b = center + dir * (length * 0.5f) - new Vector3(0, height * 0.5f, 0);
        World.DrawLine(a, b, color);
        World.DrawLine(a + new Vector3(0, height, 0), b + new Vector3(0, height, 0), color);
        const float step = 0.55f;
        for (var t = 0f; t <= 1.001f; t += step / System.Math.Max(0.55f, length))
        {
            var p = Vector3.Lerp(a, b, t);
            World.DrawCube(p + new Vector3(0, height * 0.5f, 0), thickness, height, thickness, color);
        }
    }

    /// <summary>Floor plate only — walls are separate entities (do not re-extrude space rings).</summary>
    private static void DrawSpaceFloor(CadEntity space, Color color)
    {
        var lift = LevelLift(space);
        var ring = space.Points!.Select(p => CadVec.To(p) + new Vector3(0, lift, 0)).ToArray();
        var min = ring[0];
        var max = ring[0];
        foreach (var p in ring)
        {
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }

        var floorY = min.Y;
        World.DrawCube(
            new Vector3((min.X + max.X) * 0.5f, floorY + 0.03f, (min.Z + max.Z) * 0.5f),
            System.Math.Max(0.2f, max.X - min.X),
            0.06f,
            System.Math.Max(0.2f, max.Z - min.Z),
            color);

        // Light footprint outline (plan cue), not vertical bulkheads.
        for (var i = 0; i < ring.Length; i++)
        {
            var a = ring[i] with { Y = floorY + 0.05f };
            var b = ring[(i + 1) % ring.Length] with { Y = floorY + 0.05f };
            World.DrawLine(a, b, Color.FromArgb(140, Sketch.R, Sketch.G, Sketch.B));
        }
    }

    private static void DrawOpening(CadEntity opening, Color color)
    {
        var lift = LevelLift(opening);
        IReadOnlyList<float[]>? ring = opening.Footprint ?? opening.Points;
        if (ring is { Count: >= 2 })
        {
            for (var i = 0; i < ring.Count; i++)
            {
                var a = CadVec.To(ring[i]) + new Vector3(0, lift + 0.05f, 0);
                var b = CadVec.To(ring[(i + 1) % ring.Count]) + new Vector3(0, lift + 0.05f, 0);
                World.DrawLine(a, b, color);
                World.DrawLine(
                    a + new Vector3(0, System.Math.Max(1f, opening.Height), 0),
                    b + new Vector3(0, System.Math.Max(1f, opening.Height), 0),
                    color);
            }

            return;
        }

        if (opening.A is not null && opening.B is not null)
        {
            var a = CadVec.To(opening.A) + new Vector3(0, lift, 0);
            var b = CadVec.To(opening.B) + new Vector3(0, lift, 0);
            var h = System.Math.Max(1f, opening.Height);
            World.DrawLine(a, b, color);
            World.DrawLine(a + new Vector3(0, h, 0), b + new Vector3(0, h, 0), color);
            World.DrawLine(a, a + new Vector3(0, h, 0), color);
            World.DrawLine(b, b + new Vector3(0, h, 0), color);
        }
    }
}