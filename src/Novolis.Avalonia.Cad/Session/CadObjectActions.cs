using System.Globalization;
using System.Numerics;
using Novolis.Avalonia.Cad.Commands;
using Novolis.Avalonia.Cad.Core;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Session;

/// <summary>Rename, visibility, classification, and placement for the current selection.</summary>
internal static class CadObjectActions
{
    public static CadCommandResultDto Rename(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var ids = Selection(document, command);
        if (ids.Count == 0)
            return Fail(CadSessionActionIds.Rename, "Select an object to rename.", "noSelection");
        var name = (command.Prompt ?? command.Kind ?? Prop(command, "name") ?? "").Trim();
        if (name.Length == 0)
            return Fail(CadSessionActionIds.Rename, "Type a name.", "badName");

        bus.Execute(new MutateEntitiesCommand(ids, "Rename", entity =>
        {
            var before = entity.Name;
            return (e => e.Name = name, e => e.Name = before);
        }));
        return Ok(CadSessionActionIds.Rename, ids.Count == 1 ? $"Renamed to {name}." : $"Renamed {ids.Count} objects to {name}.");
    }

    public static CadCommandResultDto SetVisible(
        CadCommandBus bus,
        CadDocumentSession document,
        CadCommandDto command,
        bool visible)
    {
        var id = visible ? CadSessionActionIds.Show : CadSessionActionIds.Hide;
        var ids = Selection(document, command);
        if (ids.Count == 0)
            return Fail(id, visible ? "Select an object to show." : "Select an object to hide.", "noSelection");

        if (string.Equals(command.Mode, "viewport", StringComparison.OrdinalIgnoreCase))
        {
            document.SetObjectsVisibleInView(ids, visible);
            return Ok(id, visible ? $"Shown {ids.Count} in the viewport." : $"Hidden {ids.Count} in the viewport.");
        }

        bus.Execute(new MutateEntitiesCommand(ids, visible ? "Show" : "Hide", entity =>
        {
            var before = entity.Visible;
            return (e => e.Visible = visible, e => e.Visible = before);
        }));
        return Ok(id, visible ? $"Shown {ids.Count}." : $"Hidden {ids.Count}.");
    }

    public static CadCommandResultDto SetLayer(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var ids = Selection(document, command);
        if (ids.Count == 0)
            return Fail(CadSessionActionIds.SetLayer, "Select an object to assign a layer.", "noSelection");

        var name = (command.Kind ?? command.Prompt ?? Prop(command, "layer") ?? "").Trim();
        Guid? layerId = null;
        if (name.Length > 0 && !string.Equals(name, "none", StringComparison.OrdinalIgnoreCase))
        {
            var layer = document.Document.Layers.FirstOrDefault(candidate =>
                string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase));
            if (layer is null)
                return Fail(CadSessionActionIds.SetLayer, $"No layer named '{name}'.", "badLayer");
            layerId = layer.Id;
        }

        bus.Execute(new MutateEntitiesCommand(ids, "Set layer", entity =>
        {
            var before = entity.LayerId;
            return (e => e.LayerId = layerId, e => e.LayerId = before);
        }));
        return Ok(CadSessionActionIds.SetLayer, name.Length == 0 ? "Cleared layer." : $"Layer → {name}.");
    }

    public static CadCommandResultDto SetTags(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var ids = Selection(document, command);
        if (ids.Count == 0)
            return Fail(CadSessionActionIds.SetTags, "Select an object to edit tags.", "noSelection");

        var raw = command.Prompt ?? command.Kind ?? Prop(command, "tags") ?? "";
        var tags = raw.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        bus.Execute(new MutateEntitiesCommand(ids, "Set tags", entity =>
        {
            var before = entity.Tags is null ? null : new List<string>(entity.Tags);
            return (
                e => e.Tags = tags.Count == 0 ? null : [.. tags],
                e => e.Tags = before is null ? null : [.. before]);
        }));
        return Ok(CadSessionActionIds.SetTags, tags.Count == 0 ? "Cleared tags." : "Tags → " + string.Join(", ", tags));
    }

    public static CadCommandResultDto SetSpace(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var ids = Selection(document, command);
        if (ids.Count == 0)
            return Fail(CadSessionActionIds.SetSpace, "Select an object to assign a space.", "noSelection");

        var name = (command.Kind ?? command.Prompt ?? Prop(command, "space") ?? "").Trim();
        Guid? spaceId = null;
        if (name.Length > 0 && !string.Equals(name, "none", StringComparison.OrdinalIgnoreCase))
        {
            var spaces = CadClassification.SpacesNamed(document.Document, name);
            if (spaces.Count == 0)
                return Fail(CadSessionActionIds.SetSpace, $"No space named '{name}'.", "badSpace");
            if (spaces.Count > 1)
                return Fail(CadSessionActionIds.SetSpace, $"Space name '{name}' is ambiguous.", "ambiguousSpace");
            spaceId = spaces[0].Id;
        }

        bus.Execute(new MutateEntitiesCommand(ids, "Set space", entity =>
        {
            var before = entity.SpaceIds is null ? null : new List<Guid>(entity.SpaceIds);
            return (
                e => e.SpaceIds = spaceId is { } id ? [id] : null,
                e => e.SpaceIds = before is null ? null : [.. before]);
        }));
        return Ok(CadSessionActionIds.SetSpace, spaceId is null ? "Cleared space." : $"Space → {name}.");
    }

    public static CadCommandResultDto SetLevel(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var ids = Selection(document, command);
        if (ids.Count == 0)
            return Fail(CadSessionActionIds.SetLevel, "Select an object to set its level.", "noSelection");

        var raw = command.Kind ?? command.Prompt ?? Prop(command, "level");
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var level))
            return Fail(CadSessionActionIds.SetLevel, "Type a level number.", "badLevel");

        bus.Execute(new MutateEntitiesCommand(ids, "Set level", entity =>
        {
            var before = entity.Level;
            return (e => e.Level = level, e => e.Level = before);
        }));
        return Ok(CadSessionActionIds.SetLevel, $"Level → {level}.");
    }

    public static CadCommandResultDto SetPose(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var ids = Selection(document, command);
        if (ids.Count != 1)
            return Fail(CadSessionActionIds.SetPose, "Select one object to set placement.", "noSelection");

        var entity = document.Document.Entities.FirstOrDefault(candidate => candidate.Id == ids[0]);
        if (entity is null || !CadWorkFrame.TryPose(entity, out var pose))
            return Fail(CadSessionActionIds.SetPose, "This object has no placement.", "badEntity");

        if (!TryFloat(command, "x", pose[0], out var x)
            || !TryFloat(command, "y", pose[1], out var y)
            || !TryFloat(command, "z", pose[2], out var z))
            return Fail(CadSessionActionIds.SetPose, "Type X, Y, and Z in meters.", "badPose");

        var dx = x - pose[0];
        var dy = y - pose[1];
        var dz = z - pose[2];
        if (MathF.Abs(dx) < 1e-6f && MathF.Abs(dy) < 1e-6f && MathF.Abs(dz) < 1e-6f)
            return Ok(CadSessionActionIds.SetPose, "Placement unchanged.");

        bus.Execute(new MoveEntitiesCommand(ids, dx, dy, dz));
        return Ok(CadSessionActionIds.SetPose, $"Moved to {x:0.###}, {y:0.###}, {z:0.###}.");
    }

    public static CadCommandResultDto SetCylinderNormal(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var ids = Selection(document, command);
        if (ids.Count != 1)
            return Fail(CadSessionActionIds.SetCylinderNormal, "Select one cylinder.", "noSelection");
        var entity = document.Document.Entities.FirstOrDefault(candidate => candidate.Id == ids[0]);
        if (entity is null || entity.Kind != "cylinder")
            return Fail(CadSessionActionIds.SetCylinderNormal, "Select a cylinder.", "badEntity");
        if (!TryFloat(command, "x", 0f, out var x)
            || !TryFloat(command, "y", 1f, out var y)
            || !TryFloat(command, "z", 0f, out var z))
            return Fail(CadSessionActionIds.SetCylinderNormal, "Type axis X, Y, and Z.", "badAxis");
        var axis = new Vector3(x, y, z);
        if (axis.LengthSquared() < 1e-10f)
            return Fail(CadSessionActionIds.SetCylinderNormal, "Axis must be non-zero.", "badAxis");
        axis = Vector3.Normalize(axis);
        var before = entity.Normal is { Length: >= 3 } prev ? (float[])prev.Clone() : null;
        var next = CadVec.From(axis);
        bus.Execute(new MutateEntityFieldsCommand(
            entity.Id,
            "Set cylinder axis",
            e => e.Normal = next,
            e => e.Normal = before is null ? null : (float[])before.Clone()));
        return Ok(CadSessionActionIds.SetCylinderNormal, $"Axis {axis.X:0.###}, {axis.Y:0.###}, {axis.Z:0.###}.");
    }

    public static List<Guid> Selection(CadDocumentSession document, CadCommandDto command)
    {
        if (command.MemberIds is { Length: > 0 })
            return command.MemberIds.Distinct().ToList();
        if (command.EntityId is { } id)
            return [id];
        if (document.SelectedIds.Count > 0)
            return [.. document.SelectedIds];
        if (document.SelectedId is { } selected)
            return [selected];
        return [];
    }

    private static bool TryFloat(CadCommandDto command, string key, float fallback, out float value)
    {
        value = fallback;
        var raw = Prop(command, key);
        if (string.IsNullOrWhiteSpace(raw))
            return true;
        return float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    private static string? Prop(CadCommandDto command, string key) =>
        command.Properties is not null && command.Properties.TryGetValue(key, out var value) ? value : null;

    private static CadCommandResultDto Ok(string id, string message) =>
        new() { Ok = true, ActionId = id, Message = message };

    private static CadCommandResultDto Fail(string id, string message, string code) =>
        new() { Ok = false, ActionId = id, Message = message, ErrorCode = code };
}
