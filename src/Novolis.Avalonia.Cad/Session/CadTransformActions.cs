using System.Globalization;
using System.Numerics;
using Novolis.Avalonia.Cad.Commands;
using Novolis.Avalonia.Cad.Core;
using Novolis.Avalonia.Cad.Services;
using Novolis.Cad.Primitives;
using Novolis.Cad.Query;

namespace Novolis.Avalonia.Cad.Session;

internal static class CadTransformActions
{
    public static CadCommandResultDto Copy(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var roots = SelectedRoots(document, command);
        if (roots.Count == 0)
            return Fail(CadSessionActionIds.Copy, "Select objects to copy.", "noSelection");

        var copies = CadEntityClone.CopyGraphs(document.Document, roots, out var copiedRoots);
        if (copies.Count == 0)
            return Fail(CadSessionActionIds.Copy, "Nothing to copy.", "noSelection");

        var dx = PropFloat(command, "dx", command.Spacing is { Length: >= 1 } ? command.Spacing[0] : 1f);
        var dy = PropFloat(command, "dy", command.Spacing is { Length: >= 2 } ? command.Spacing[1] : 0f);
        var dz = PropFloat(command, "dz", command.Spacing is { Length: >= 3 } ? command.Spacing[2] : 0f);
        bus.Execute(new CadAddEntitiesCommand(copies, copiedRoots));
        if (MathF.Abs(dx) + MathF.Abs(dy) + MathF.Abs(dz) > 1e-6f)
            CadQuery.TranslateGraphs(document.Document, copiedRoots, dx, dy, dz);
        document.SelectEntities(copiedRoots);
        return Ok(CadSessionActionIds.Copy, $"Copied {copiedRoots.Length}.", copiedRoots.Select(id => id.ToString()).ToArray());
    }

    public static CadCommandResultDto Rotate(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var degrees = PropFloat(command, "degrees", PropFloat(command, "arg0", 90f));
        var yaw = degrees * (MathF.PI / 180f);
        if (CadComponentEdit.IsComponentMode(document.SelectionMode))
        {
            if (!CadComponentEdit.TryPivot(document, out var componentPivot))
                return Fail(CadSessionActionIds.Rotate, "Select a point, edge, or face to rotate.", "noSelection");
            var componentOrigin = command.Center is { Length: >= 3 } ? CadVec.To(command.Center) : componentPivot;
            if (!CadComponentEdit.TryCommit(
                    bus,
                    document,
                    "Rotate",
                    state => CadComponentEdit.RotateY(document.Document, state, componentOrigin, yaw),
                    out var error))
                return Fail(CadSessionActionIds.Rotate, error, "noSelection");
            return Ok(CadSessionActionIds.Rotate, $"Rotated {degrees.ToString("0.###", CultureInfo.InvariantCulture)}°.");
        }

        var roots = SelectedRoots(document, command);
        if (roots.Count == 0)
            return Fail(CadSessionActionIds.Rotate, "Select objects to rotate.", "noSelection");
        var ids = GraphIds(document.Document, roots);
        var live = ids.Select(id => document.Document.Entities.First(e => e.Id == id)).ToList();
        var before = live.Select(CadReplaceEntitiesCommand.Clone).ToList();
        var pivot = command.Center is { Length: >= 3 }
            ? CadVec.To(command.Center)
            : CadEntityScale.PivotOf(live);
        var origin = pivot - CadDocumentXform.Rotate(pivot, yaw);
        foreach (var entity in live)
            CadDocumentXform.Apply(entity, origin, yaw);
        var after = live.Select(CadReplaceEntitiesCommand.Clone).ToList();
        Restore(document, before);
        bus.Execute(new CadReplaceEntitiesCommand("Rotate", before, after));
        return Ok(CadSessionActionIds.Rotate, $"Rotated {degrees.ToString("0.###", CultureInfo.InvariantCulture)}°.");
    }

    public static CadCommandResultDto Scale(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var factor = PropFloat(command, "factor", PropFloat(command, "arg0", 0f));
        if (factor <= 1e-5f)
            return Fail(CadSessionActionIds.Scale, "Scale factor must be greater than zero.", "badArgs");
        if (CadComponentEdit.IsComponentMode(document.SelectionMode))
        {
            if (!CadComponentEdit.TryPivot(document, out var componentPivot))
                return Fail(CadSessionActionIds.Scale, "Select a point, edge, or face to scale.", "noSelection");
            var componentOrigin = command.Center is { Length: >= 3 } ? CadVec.To(command.Center) : componentPivot;
            if (!CadComponentEdit.TryCommit(
                    bus,
                    document,
                    "Scale",
                    state => CadComponentEdit.Scale(document.Document, state, componentOrigin, factor),
                    out var error))
                return Fail(CadSessionActionIds.Scale, error, "noSelection");
            return Ok(CadSessionActionIds.Scale, $"Scaled by {factor.ToString("0.###", CultureInfo.InvariantCulture)}.");
        }

        var roots = SelectedRoots(document, command);
        if (roots.Count == 0)
            return Fail(CadSessionActionIds.Scale, "Select objects to scale.", "noSelection");
        var ids = GraphIds(document.Document, roots);
        var live = ids.Select(id => document.Document.Entities.First(e => e.Id == id)).ToList();
        var before = live.Select(CadReplaceEntitiesCommand.Clone).ToList();
        var pivot = command.Center is { Length: >= 3 }
            ? CadVec.To(command.Center)
            : CadEntityScale.PivotOf(live);
        foreach (var entity in live)
            CadEntityScale.Apply(entity, pivot, factor);
        var after = live.Select(CadReplaceEntitiesCommand.Clone).ToList();
        Restore(document, before);
        bus.Execute(new CadReplaceEntitiesCommand("Scale", before, after));
        return Ok(CadSessionActionIds.Scale, $"Scaled by {factor.ToString("0.###", CultureInfo.InvariantCulture)}.");
    }

    public static CadCommandResultDto PolarArray(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var source = command.SourceId ?? command.EntityId ?? document.SelectedId;
        if (source is null)
            return Fail(CadSessionActionIds.PolarArray, "Select an object to array.", "noSelection");
        var count = command.Counts is { Length: >= 1 } ? command.Counts[0] : (int)PropFloat(command, "count", PropFloat(command, "arg0", 6f));
        if (count < 2) count = 2;
        if (count > 64) count = 64;
        var step = command.StepRadians ?? (MathF.PI * 2f / count);
        var axis = command.Axis is { Length: >= 3 } ? command.Axis : [0f, 1f, 0f];
        var id = CadModelingActions.AddRadialClone(bus, source.Value, count, axis, step, command.Realization ?? "instances");
        return Ok(CadSessionActionIds.PolarArray, $"Polar array {id}.");
    }

    private static List<Guid> SelectedRoots(CadDocumentSession document, CadCommandDto command)
    {
        if (command.MemberIds is { Length: > 0 })
            return command.MemberIds.ToList();
        if (command.EntityId is { } one)
            return [one];
        if (document.SelectedIds.Count > 0)
            return document.SelectedIds.ToList();
        return document.SelectedId is { } selected ? [selected] : [];
    }

    private static List<Guid> GraphIds(CadDocument document, IReadOnlyList<Guid> roots)
    {
        var ids = new List<Guid>();
        var seen = new HashSet<Guid>();
        foreach (var root in roots)
        {
            foreach (var id in CadQuery.GraphIds(document, root))
            {
                if (seen.Add(id))
                    ids.Add(id);
            }
        }

        return ids;
    }

    private static void Restore(CadDocumentSession document, List<CadEntity> before)
    {
        for (var i = 0; i < document.Document.Entities.Count; i++)
        {
            var match = before.FirstOrDefault(e => e.Id == document.Document.Entities[i].Id);
            if (match is not null)
                document.Document.Entities[i] = CadReplaceEntitiesCommand.Clone(match);
        }
    }

    private static float PropFloat(CadCommandDto command, string key, float fallback)
    {
        if (command.Properties is not null
            && command.Properties.TryGetValue(key, out var raw)
            && float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            return value;
        return fallback;
    }

    private static CadCommandResultDto Ok(string id, string message, string[]? artifacts = null) =>
        new() { Ok = true, ActionId = id, Message = message, Paths = artifacts };

    private static CadCommandResultDto Fail(string id, string message, string code) =>
        new() { Ok = false, ActionId = id, Message = message, ErrorCode = code };
}
