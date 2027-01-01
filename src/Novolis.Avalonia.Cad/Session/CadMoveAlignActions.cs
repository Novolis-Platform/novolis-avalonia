using System.Globalization;
using System.Numerics;
using Novolis.Avalonia.Cad.Commands;
using Novolis.Avalonia.Cad.Core;
using Novolis.Cad.Primitives;
using Novolis.Cad.Query;

namespace Novolis.Avalonia.Cad.Session;

internal static class CadMoveAlignActions
{
    public static CadCommandResultDto Move(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        if (!TryDelta(command, out var dx, out var dy, out var dz))
            return Fail(CadSessionActionIds.Move, "Enter a distance as dx,dy,dz in meters.", "badDistance");

        if (CadComponentEdit.IsComponentMode(document.SelectionMode))
        {
            if (!CadComponentEdit.HasSelection(document))
                return Fail(CadSessionActionIds.Move, "Select a point, edge, or face to move.", "noSelection");
            if (!CadComponentEdit.TryCommit(
                    bus,
                    document,
                    "Move",
                    state => CadComponentEdit.Translate(document.Document, state, new Vector3(dx, dy, dz)),
                    out var error))
                return Fail(CadSessionActionIds.Move, error, "noSelection");
            return Ok(CadSessionActionIds.Move, $"Moved {dx:0.###}, {dy:0.###}, {dz:0.###} m.");
        }

        var roots = MovableRoots(document, command);
        if (roots.Count == 0)
            return Fail(CadSessionActionIds.Move, "Select unlocked objects to move.", "noSelection");

        bus.Execute(new MoveEntitiesCommand(ExpandMoveIds(document, roots), dx, dy, dz));
        return Ok(CadSessionActionIds.Move, $"Moved {dx:0.###}, {dy:0.###}, {dz:0.###} m.");
    }

    public static CadCommandResultDto Align(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var roots = MovableRoots(document, command);
        if (roots.Count == 0 && !CadComponentEdit.HasSelection(document))
            return Fail(CadSessionActionIds.Align, "Select unlocked objects to align.", "noSelection");

        Vector3 destination;
        if (TryPoint(command, out destination))
        {
            // Destination point from the command.
        }
        else if (command.TargetId is { } targetId
                 || document.SelectedIds.Count >= 2)
        {
            var target = command.TargetId ?? document.SelectedIds[^1];
            var targetEntity = document.Document.Entities.FirstOrDefault(entity => entity.Id == target);
            if (targetEntity is null || !TryCentroid([targetEntity], out destination))
                return Fail(CadSessionActionIds.Align, "Pick a destination object or point.", "badTarget");
            roots.Remove(target);
            if (roots.Count == 0)
                return Fail(CadSessionActionIds.Align, "Select the objects to move, then the destination.", "noSelection");
        }
        else
        {
            return Fail(CadSessionActionIds.Align, "Enter a destination as x,y,z, or select a destination object.", "badTarget");
        }

        if (CadComponentEdit.IsComponentMode(document.SelectionMode))
        {
            if (!CadComponentEdit.TryPivot(document, out var source))
                return Fail(CadSessionActionIds.Align, "Select a point, edge, or face to align.", "noSelection");
            var delta = destination - source;
            if (!CadComponentEdit.TryCommit(
                    bus,
                    document,
                    "Align",
                    state => CadComponentEdit.Translate(document.Document, state, delta),
                    out var error))
                return Fail(CadSessionActionIds.Align, error, "noSelection");
            return Ok(CadSessionActionIds.Align, $"Aligned to {destination.X:0.###}, {destination.Y:0.###}, {destination.Z:0.###}.");
        }

        var moving = roots.Select(id => document.Document.Entities.First(entity => entity.Id == id)).ToList();
        if (!TryCentroid(moving, out var sourceCentroid))
            return Fail(CadSessionActionIds.Align, "The selection has no measurable point.", "badSelection");

        var dx = destination.X - sourceCentroid.X;
        var dy = destination.Y - sourceCentroid.Y;
        var dz = destination.Z - sourceCentroid.Z;
        bus.Execute(new MoveEntitiesCommand(ExpandMoveIds(document, roots), dx, dy, dz));
        return Ok(CadSessionActionIds.Align, $"Aligned to {destination.X:0.###}, {destination.Y:0.###}, {destination.Z:0.###}.");
    }

    private static List<Guid> MovableRoots(CadDocumentSession document, CadCommandDto command)
    {
        var roots = CadTransformRoots.Selected(document, command);
        return roots.Where(id =>
        {
            var entity = document.Document.Entities.FirstOrDefault(candidate => candidate.Id == id);
            return entity is not null
                   && !document.IsLayerLocked(entity)
                   && !CadInsertDisplay.IsMember(document.Document, id);
        }).ToList();
    }

    private static List<Guid> ExpandMoveIds(CadDocumentSession document, IReadOnlyList<Guid> roots)
    {
        var ids = new HashSet<Guid>(roots);
        foreach (var root in roots)
        {
            foreach (var id in CadQuery.GraphIds(document.Document, root))
                ids.Add(id);
            foreach (var member in CadInsertDisplay.MembersOf(document.Document, root))
                ids.Add(member);
        }

        return [.. ids];
    }

    private static bool TryDelta(CadCommandDto command, out float dx, out float dy, out float dz)
    {
        dx = dy = dz = 0f;
        if (command.Spacing is { Length: >= 3 })
        {
            dx = command.Spacing[0];
            dy = command.Spacing[1];
            dz = command.Spacing[2];
            return true;
        }

        if (TryFloat(command, "dx", out dx) | TryFloat(command, "dy", out dy) | TryFloat(command, "dz", out dz))
            return true;

        return TryTriple(command.Prompt ?? command.Kind, out dx, out dy, out dz);
    }

    private static bool TryPoint(CadCommandDto command, out Vector3 point)
    {
        point = default;
        if (command.Center is { Length: >= 3 })
        {
            point = new Vector3(command.Center[0], command.Center[1], command.Center[2]);
            return true;
        }

        if (TryFloat(command, "x", out var x) && TryFloat(command, "y", out var y) && TryFloat(command, "z", out var z))
        {
            point = new Vector3(x, y, z);
            return true;
        }

        if (!TryTriple(command.Prompt, out x, out y, out z))
            return false;
        point = new Vector3(x, y, z);
        return true;
    }

    private static bool TryTriple(string? raw, out float x, out float y, out float z)
    {
        x = y = z = 0f;
        if (string.IsNullOrWhiteSpace(raw))
            return false;
        var parts = raw.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 1 && float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x))
            return true;
        return parts.Length >= 3
               && float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x)
               && float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y)
               && float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out z);
    }

    private static bool TryFloat(CadCommandDto command, string key, out float value)
    {
        value = 0f;
        return command.Properties is not null
               && command.Properties.TryGetValue(key, out var raw)
               && float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    private static bool TryCentroid(IReadOnlyList<CadEntity> entities, out Vector3 centroid)
    {
        centroid = default;
        var min = new Vector3(float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity);
        var any = false;
        foreach (var entity in entities)
        {
            foreach (var point in CadVec.EnumerateWorldPoints(entity))
            {
                any = true;
                min = Vector3.Min(min, point);
                max = Vector3.Max(max, point);
            }
        }

        if (!any)
            return false;
        centroid = (min + max) * 0.5f;
        return true;
    }

    private static CadCommandResultDto Ok(string id, string message) =>
        new() { Ok = true, ActionId = id, Message = message };

    private static CadCommandResultDto Fail(string id, string message, string code) =>
        new() { Ok = false, ActionId = id, Message = message, ErrorCode = code };
}
