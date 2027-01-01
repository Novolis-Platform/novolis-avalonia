using System.Globalization;
using Novolis.Avalonia.Cad.Commands;
using Novolis.Avalonia.Cad.Core;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Session;

internal static class CadFeatureActions
{
    public static CadCommandResultDto AddSketch(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var elev = PropFloat(command, "elevation", 0f);
        var pts = ParsePoints(command);
        var sketch = pts is { Count: >= 3 }
            ? CadFeatureAuthoring.AddSketchFromPoints(document.Document, pts, pts[0][1], Prop(command, "name"))
            : CadFeatureAuthoring.AddSketch(document.Document, CadSketchFrame.Ground(elev), Prop(command, "name"));
        bus.Execute(new AddEntityCommand(sketch));
        document.SelectedId = sketch.Id;
        return Ok(CadSessionActionIds.AddSketch, $"Sketch {sketch.Id}", [sketch.Id.ToString()]);
    }

    public static CadCommandResultDto Extrude(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var height = PropFloat(command, "height", 0.02f);
        var cut = string.Equals(command.Mode, "cut", StringComparison.OrdinalIgnoreCase)
                  || Prop(command, "cut") is "true" or "1";
        var end = Prop(command, "end") ?? command.Operation ?? "blind";
        var sketch = ResolveSketch(document, command);
        var createdSketch = false;
        if (sketch is null)
        {
            var pts = ParsePoints(command);
            if (pts is { Count: >= 3 })
            {
                sketch = CadFeatureAuthoring.AddSketchFromPoints(document.Document, pts, pts[0][1], "Sketch");
                createdSketch = true;
            }
            else if (document.SelectedEntity is { } selected && CadSketchProfile.TryRingFromEntity(selected, out var ring))
            {
                sketch = CadFeatureAuthoring.AddSketch(document.Document, CadSketchFrame.Ground(ring[0].Y), "Sketch");
                CadFeatureAuthoring.Attach(document.Document, sketch, selected);
                createdSketch = true;
            }
        }

        if (sketch is null)
            return Fail(CadSessionActionIds.ExtrudeProfile, "Select a sketch, rect, circle, or closed profile.", "badArgs");

        Guid? target = null;
        if (cut)
        {
            target = command.TargetId ?? FindTargetSolid(document, sketch.Id);
            if (target is null)
                return Fail(CadSessionActionIds.ExtrudeCut, "Cut-Extrude needs a target solid.", "badArgs");
        }

        var feature = CadFeatureAuthoring.AddExtrude(document.Document, sketch.Id, height, cut, target, end);
        if (createdSketch)
            bus.Execute(new AddEntityCommand(sketch));
        bus.Execute(new AddEntityCommand(feature));
        document.SelectedId = feature.Id;
        return Ok(cut ? CadSessionActionIds.ExtrudeCut : CadSessionActionIds.ExtrudeProfile, $"{feature.Name} {feature.Id}", [feature.Id.ToString()]);
    }

    public static CadCommandResultDto Revolve(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var sketch = ResolveSketch(document, command);
        if (sketch is null)
            return Fail(CadSessionActionIds.Revolve, "Select a sketch to revolve.", "badArgs");
        var degrees = PropFloat(command, "degrees", 360f);
        var frame = CadSketchFrame.FromSketch(sketch);
        var feature = CadFeatureAuthoring.AddRevolve(document.Document, sketch.Id, frame.Origin, frame.V, degrees);
        bus.Execute(new AddEntityCommand(feature));
        document.SelectedId = feature.Id;
        return Ok(CadSessionActionIds.Revolve, $"Revolve {feature.Id}", [feature.Id.ToString()]);
    }

    public static CadCommandResultDto Hole(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var target = command.TargetId ?? document.SelectedId ?? FindTargetSolid(document, Guid.Empty);
        if (target is null)
            return Fail(CadSessionActionIds.Hole, "Select a solid to hole.", "noSelection");
        var entity = document.Document.Entities.FirstOrDefault(e => e.Id == target.Value);
        if (entity is null)
            return Fail(CadSessionActionIds.Hole, "Target solid missing.", "badEntity");

        var diameter = PropFloat(command, "diameter", 0.008f);
        float? depth = command.Properties is not null && command.Properties.ContainsKey("depth")
            ? PropFloat(command, "depth", 0f)
            : null;
        var face = document.SelectedComponent is { Kind: CadComponentKind.Face } selectedFace
                   && selectedFace.EntityId == entity.Id
            ? selectedFace
            : null;
        var center = command.Center is { Length: >= 3 }
            ? CadVec.To(command.Center)
            : face is not null
                ? face.Point
                : SolidCenterTop(document.Document, entity);
        var normal = command.Axis is { Length: >= 3 }
            ? CadVec.To(command.Axis)
            : face is not null
                ? face.Normal
                : System.Numerics.Vector3.UnitY;
        var hole = CadFeatureAuthoring.AddHole(document.Document, entity.Id, center, normal, diameter, depth, entity.Name);
        bus.Execute(new AddEntityCommand(hole));
        document.SelectedId = hole.Id;
        return Ok(CadSessionActionIds.Hole, $"Hole {hole.Id}", [hole.Id.ToString()]);
    }

    public static CadCommandResultDto Fillet(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var target = command.TargetId ?? document.SelectedId;
        if (target is null)
            return Fail(CadSessionActionIds.Fillet, "Select a solid to fillet.", "noSelection");
        var radius = PropFloat(command, "radius", 0.002f);
        var fillet = CadFeatureAuthoring.AddFillet(document.Document, target.Value, radius);
        bus.Execute(new AddEntityCommand(fillet));
        document.SelectedId = fillet.Id;
        return Ok(CadSessionActionIds.Fillet, $"Fillet {fillet.Id}", [fillet.Id.ToString()]);
    }

    public static CadCommandResultDto Chamfer(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var target = command.TargetId ?? document.SelectedId;
        if (target is null)
            return Fail(CadSessionActionIds.Chamfer, "Select a solid to chamfer.", "noSelection");
        var distance = PropFloat(command, "distance", PropFloat(command, "thickness", 0.002f));
        var chamfer = CadFeatureAuthoring.AddChamfer(document.Document, target.Value, distance);
        bus.Execute(new AddEntityCommand(chamfer));
        document.SelectedId = chamfer.Id;
        return Ok(CadSessionActionIds.Chamfer, $"Chamfer {chamfer.Id}", [chamfer.Id.ToString()]);
    }

    public static CadCommandResultDto Sweep(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var profile = ResolveProfile(document, command);
        var path = ResolvePath(document, command, profile?.Id);
        if (profile is null || path is null)
            return Fail(CadSessionActionIds.Sweep, "Select a closed profile and a path.", "badArgs");
        var feature = CadFeatureAuthoring.AddSweep(document.Document, profile.Id, path.Id);
        bus.Execute(new AddEntityCommand(feature));
        document.SelectedId = feature.Id;
        return Ok(CadSessionActionIds.Sweep, $"Sweep {feature.Id}", [feature.Id.ToString()]);
    }

    public static CadCommandResultDto Loft(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var profiles = ResolveProfiles(document, command);
        if (profiles.Count < 2)
            return Fail(CadSessionActionIds.Loft, "Select at least two closed profiles.", "badArgs");
        var feature = CadFeatureAuthoring.AddLoft(document.Document, profiles);
        bus.Execute(new AddEntityCommand(feature));
        document.SelectedId = feature.Id;
        return Ok(CadSessionActionIds.Loft, $"Loft {feature.Id}", [feature.Id.ToString()]);
    }

    public static CadCommandResultDto Shell(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var target = command.TargetId ?? document.SelectedId;
        if (target is null)
            return Fail(CadSessionActionIds.Shell, "Select a solid to shell.", "noSelection");
        var thickness = PropFloat(command, "thickness", PropFloat(command, "distance", 0.01f));
        var shell = CadFeatureAuthoring.AddShell(document.Document, target.Value, thickness);
        bus.Execute(new AddEntityCommand(shell));
        document.SelectedId = shell.Id;
        return Ok(CadSessionActionIds.Shell, $"Shell {shell.Id}", [shell.Id.ToString()]);
    }

    public static CadCommandResultDto SetFeatureSize(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var id = command.EntityId ?? document.SelectedId;
        if (id is null)
            return Fail(CadSessionActionIds.SetFeatureSize, "Select a feature.", "noSelection");
        var entity = document.Document.Entities.FirstOrDefault(e => e.Id == id.Value);
        if (entity is null)
            return Fail(CadSessionActionIds.SetFeatureSize, "Entity not found.", "badEntity");
        var field = Prop(command, "field") ?? command.Kind ?? "height";
        var value = PropFloat(command, "value", entity.Height);
        var beforeRadius = entity.Radius;
        var beforeHeight = entity.Height;
        var beforeThickness = entity.Thickness;
        var beforeValue = entity.Value;
        float[]? beforeHe = entity.HalfExtents is null ? null : (float[])entity.HalfExtents.Clone();
        if (!CadFeatureAuthoring.TrySetSize(entity, field, value))
            return Fail(CadSessionActionIds.SetFeatureSize, $"Unknown size field '{field}'.", "badArgs");
        entity.Radius = beforeRadius;
        entity.Height = beforeHeight;
        entity.Thickness = beforeThickness;
        entity.Value = beforeValue;
        if (beforeHe is not null)
            entity.HalfExtents = (float[])beforeHe.Clone();

        bus.Execute(new MutateEntityFieldsCommand(
            entity.Id,
            $"size {field}",
            e => CadFeatureAuthoring.TrySetSize(e, field, value),
            e =>
            {
                e.Radius = beforeRadius;
                e.Height = beforeHeight;
                e.Thickness = beforeThickness;
                e.Value = beforeValue;
                if (beforeHe is not null)
                    e.HalfExtents = (float[])beforeHe.Clone();
            }));

        if (entity.ParentId is { } parent)
            CadSketchSolver.Solve(document.Document, parent);
        else if (CadFeatureKinds.IsSketch(entity.Kind))
            CadSketchSolver.Solve(document.Document, entity.Id);

        return Ok(CadSessionActionIds.SetFeatureSize, $"{field} → {value.ToString(CultureInfo.InvariantCulture)}", [entity.Id.ToString()]);
    }

    public static CadCommandResultDto SolveSketch(CadDocumentSession document, CadCommandDto command)
    {
        var sketch = ResolveSketch(document, command);
        if (sketch is null)
            return Fail(CadSessionActionIds.SolveSketch, "No sketch to solve.", "badArgs");
        var result = CadSketchSolver.Solve(document.Document, sketch.Id);
        return Ok(
            CadSessionActionIds.SolveSketch,
            result.FullyDefined ? "Sketch fully defined." : $"Sketch under-defined ({result.RemainingDof} DOF).",
            [sketch.Id.ToString()]);
    }

    public static void AttachToActiveSketch(CadDocumentSession document, CadEntity entity)
    {
        var sketch = CadFeatureAuthoring.ActiveSketch(document.Document);
        if (sketch is null)
            return;
        if (CadFeatureKinds.Normalize(entity.Kind) is "line" or "circle" or "rect" or "arc" or "polyline" or "spline")
            CadFeatureAuthoring.Attach(document.Document, sketch, entity);
    }

    private static CadEntity? ResolveProfile(CadDocumentSession document, CadCommandDto command)
    {
        if (command.SourceId is { } source)
            return document.Document.Entities.FirstOrDefault(e => e.Id == source && IsProfile(e));
        foreach (var id in SelectionIds(document, command))
        {
            var entity = document.Document.Entities.FirstOrDefault(e => e.Id == id);
            if (entity is not null && IsProfile(entity))
                return entity;
        }

        return ResolveSketch(document, command);
    }

    private static CadEntity? ResolvePath(CadDocumentSession document, CadCommandDto command, Guid? except)
    {
        if (command.TargetId is { } target)
            return document.Document.Entities.FirstOrDefault(e => e.Id == target && IsPath(e));
        foreach (var id in SelectionIds(document, command))
        {
            if (except is { } skip && id == skip)
                continue;
            var entity = document.Document.Entities.FirstOrDefault(e => e.Id == id);
            if (entity is not null && IsPath(entity))
                return entity;
        }

        return null;
    }

    private static List<Guid> ResolveProfiles(CadDocumentSession document, CadCommandDto command)
    {
        var ids = command.MemberIds is { Length: > 0 }
            ? command.MemberIds.ToList()
            : SelectionIds(document, command);
        return ids
            .Select(id => document.Document.Entities.FirstOrDefault(e => e.Id == id))
            .Where(entity => entity is not null && IsProfile(entity))
            .Select(entity => entity!.Id)
            .ToList();
    }

    private static List<Guid> SelectionIds(CadDocumentSession document, CadCommandDto command)
    {
        if (command.MemberIds is { Length: > 0 })
            return [.. command.MemberIds];
        if (document.SelectedIds.Count > 0)
            return [.. document.SelectedIds];
        return document.SelectedId is { } id ? [id] : [];
    }

    private static bool IsProfile(CadEntity entity)
    {
        var kind = CadFeatureKinds.Normalize(entity.Kind);
        return kind is "sketch" or "circle" or "rect" or "polyline";
    }

    private static bool IsPath(CadEntity entity)
    {
        var kind = CadFeatureKinds.Normalize(entity.Kind);
        return kind is "line" or "polyline" or "spline" or "arc";
    }

    private static CadEntity? ResolveSketch(CadDocumentSession document, CadCommandDto command)
    {
        if (command.SourceId is { } source)
            return document.Document.Entities.FirstOrDefault(e => e.Id == source && CadFeatureKinds.IsSketch(e.Kind));
        if (document.SelectedEntity is { } selected && CadFeatureKinds.IsSketch(selected.Kind))
            return selected;
        if (document.SelectedEntity?.ParentId is { } parent)
        {
            var owner = document.Document.Entities.FirstOrDefault(e => e.Id == parent);
            if (owner is not null && CadFeatureKinds.IsSketch(owner.Kind))
                return owner;
        }

        return CadFeatureAuthoring.ActiveSketch(document.Document);
    }

    private static Guid? FindTargetSolid(CadDocumentSession document, Guid except)
    {
        var consumed = CadConsumedOperands.Collect(document.Document);
        return document.Document.Entities
            .LastOrDefault(e => e.Id != except && e.IsSolid && !consumed.Contains(e.Id))
            ?.Id;
    }

    private static System.Numerics.Vector3 SolidCenterTop(CadDocument document, CadEntity entity)
    {
        if (entity.Center is { Length: >= 3 } && entity.HalfExtents is { Length: >= 3 })
            return CadVec.To(entity.Center) + new System.Numerics.Vector3(0f, entity.HalfExtents[1], 0f);
        if (entity.Center is { Length: >= 3 } && entity.Height > 0f)
            return CadVec.To(entity.Center) + new System.Numerics.Vector3(0f, entity.Height * 0.5f, 0f);
        if (entity.Center is { Length: >= 3 })
            return CadVec.To(entity.Center);
        _ = document;
        return System.Numerics.Vector3.Zero;
    }

    private static List<float[]>? ParsePoints(CadCommandDto command)
    {
        var raw = Prop(command, "points");
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        var pts = new List<float[]>();
        foreach (var part in raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var bits = part.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (bits.Length < 3)
                continue;
            pts.Add(
            [
                float.Parse(bits[0], CultureInfo.InvariantCulture),
                float.Parse(bits[1], CultureInfo.InvariantCulture),
                float.Parse(bits[2], CultureInfo.InvariantCulture),
            ]);
        }

        return pts;
    }

    private static string? Prop(CadCommandDto command, string key) =>
        command.Properties is not null && command.Properties.TryGetValue(key, out var v) ? v : null;

    private static float PropFloat(CadCommandDto command, string key, float fallback)
    {
        var raw = Prop(command, key);
        return raw is not null && float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;
    }

    private static CadCommandResultDto Ok(string id, string message, string[]? ids = null) =>
        new() { Ok = true, ActionId = id, Message = message, Paths = ids };

    private static CadCommandResultDto Fail(string id, string message, string code) =>
        new() { Ok = false, ActionId = id, Message = message, ErrorCode = code };
}
