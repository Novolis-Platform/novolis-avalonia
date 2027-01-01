using Novolis.Avalonia.Cad.Commands;
using Novolis.Avalonia.Cad.Core;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Session;

internal static class CadHierarchyActions
{
    public static CadCommandResultDto Group(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var members = Selection(document, command);
        if (members.Count == 0)
            return Fail(CadSessionActionIds.Group, "Select objects to group.", "noSelection");
        if (members.Any(id => CadInsertDisplay.IsMember(document.Document, id)))
            return Fail(CadSessionActionIds.Group, "Referenced objects stay with their insert. Open the reference to edit them.", "insertMember");

        var before = CadHierarchyChangeCommand.Snapshot(document.Document);
        var parent = CadHierarchyEdit.CommonParent(document.Document, members);
        var group = new CadEntity
        {
            Id = Guid.NewGuid(),
            Name = "Group",
            Kind = "group",
            MemberIds = [.. members],
        }.WithLayer(document.Document);
        CadEntityOwnership.SetParent(group, parent);
        document.Document.Entities.Add(group);
        CadHierarchyEdit.Reparent(document.Document, members, group.Id);
        Commit(bus, document, "Group", before);
        document.SelectEntities([group.Id]);
        return Ok(CadSessionActionIds.Group, $"Grouped {members.Count} objects.");
    }

    public static CadCommandResultDto Ungroup(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var selected = Selection(document, command);
        var groups = selected
            .Select(id => document.Document.Entities.FirstOrDefault(entity => entity.Id == id))
            .Where(entity => entity is not null && string.Equals(entity.Kind, "group", StringComparison.OrdinalIgnoreCase))
            .Cast<CadEntity>()
            .ToList();
        if (groups.Count == 0)
            return Fail(CadSessionActionIds.Ungroup, "Select a group to ungroup.", "noGroup");

        var before = CadHierarchyChangeCommand.Snapshot(document.Document);
        var released = new List<Guid>();
        foreach (var group in groups)
        {
            var children = CadHierarchyEdit.Descendants(document.Document, group.Id)
                .Where(id => id != group.Id)
                .Where(id => CadEntityOwnership.ParentOf(document.Document.Entities.First(entity => entity.Id == id)) == group.Id)
                .ToList();
            var parent = CadEntityOwnership.ParentOf(group);
            CadHierarchyEdit.Reparent(document.Document, children, parent);
            document.Document.Entities.RemoveAll(entity => entity.Id == group.Id);
            released.AddRange(children);
        }

        Commit(bus, document, "Ungroup", before);
        if (released.Count > 0)
            document.SelectEntities(released);
        return Ok(CadSessionActionIds.Ungroup, "Ungrouped the selection.");
    }

    public static CadCommandResultDto Reparent(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var ids = Selection(document, command);
        if (ids.Count == 0)
            return Fail(CadSessionActionIds.Reparent, "Select objects to move in the hierarchy.", "noSelection");
        if (!TryEditable(document, ids, CadSessionActionIds.Reparent, out var fail))
            return fail;

        Guid? parentId = command.TargetId;
        if (string.Equals(command.Mode, "root", StringComparison.OrdinalIgnoreCase))
            parentId = null;
        else if (parentId is null)
            return Fail(CadSessionActionIds.Reparent, "Drop onto a parent object, or move out to the parent.", "noParent");

        var before = CadHierarchyChangeCommand.Snapshot(document.Document);
        try
        {
            CadHierarchyEdit.Reparent(document.Document, ids, parentId);
        }
        catch (InvalidOperationException ex)
        {
            Restore(document, before);
            return Fail(CadSessionActionIds.Reparent, ex.Message, "badParent");
        }

        Commit(bus, document, "Reparent", before);
        document.SelectEntities(ids);
        return Ok(CadSessionActionIds.Reparent, parentId is null ? "Moved to the document." : "Moved under the parent.");
    }

    public static CadCommandResultDto Reorder(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var ids = Selection(document, command);
        if (ids.Count == 0)
            return Fail(CadSessionActionIds.Reorder, "Select objects to reorder.", "noSelection");
        if (!TryEditable(document, ids, CadSessionActionIds.Reorder, out var fail))
            return fail;

        var mode = command.Mode ?? "before";
        if (string.Equals(mode, "child", StringComparison.OrdinalIgnoreCase))
            return Reparent(bus, document, command);

        Guid? parentId = null;
        Guid? beforeId = command.TargetId;
        if (command.TargetId is { } targetId)
        {
            var target = document.Document.Entities.FirstOrDefault(entity => entity.Id == targetId);
            if (target is null)
                return Fail(CadSessionActionIds.Reorder, "The drop target was not found.", "noTarget");
            parentId = CadEntityOwnership.ParentOf(target);
            if (string.Equals(mode, "after", StringComparison.OrdinalIgnoreCase))
            {
                var siblings = CadHierarchyEdit.Siblings(document.Document, parentId);
                var index = siblings.ToList().FindIndex(entity => entity.Id == targetId);
                beforeId = index >= 0 && index + 1 < siblings.Count ? siblings[index + 1].Id : null;
            }
        }

        var before = CadHierarchyChangeCommand.Snapshot(document.Document);
        try
        {
            CadHierarchyEdit.Reorder(document.Document, ids, parentId, beforeId);
        }
        catch (InvalidOperationException ex)
        {
            Restore(document, before);
            return Fail(CadSessionActionIds.Reorder, ex.Message, "badParent");
        }

        Commit(bus, document, "Reorder", before);
        document.SelectEntities(ids);
        return Ok(CadSessionActionIds.Reorder, "Reordered the selection.");
    }

    public static CadCommandResultDto MoveOut(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var ids = Selection(document, command);
        if (ids.Count == 0)
            return Fail(CadSessionActionIds.MoveOut, "Select objects to move out of their parent.", "noSelection");
        if (!TryEditable(document, ids, CadSessionActionIds.MoveOut, out var fail))
            return fail;

        var before = CadHierarchyChangeCommand.Snapshot(document.Document);
        CadHierarchyEdit.MoveOut(document.Document, ids);
        Commit(bus, document, "Move out", before);
        document.SelectEntities(ids);
        return Ok(CadSessionActionIds.MoveOut, "Moved the selection out of its parent.");
    }

    public static CadCommandResultDto SelectChildren(CadDocumentSession document, CadCommandDto command)
    {
        var ids = Selection(document, command);
        if (ids.Count == 0)
            return Fail(CadSessionActionIds.SelectChildren, "Select an object to include its children.", "noSelection");

        var all = ids.SelectMany(id => CadHierarchyEdit.Descendants(document.Document, id)).Distinct().ToList();
        document.SelectEntities(all);
        return Ok(CadSessionActionIds.SelectChildren, $"Selected {all.Count} objects.");
    }

    private static void Commit(CadCommandBus bus, CadDocumentSession document, string label, List<CadEntity> before)
    {
        var after = CadHierarchyChangeCommand.Snapshot(document.Document);
        Restore(document, before);
        bus.Execute(new CadHierarchyChangeCommand(label, before, after));
    }

    private static void Restore(CadDocumentSession document, List<CadEntity> snapshot)
    {
        document.Document.Entities.Clear();
        foreach (var entity in snapshot)
            document.Document.Entities.Add(CadReplaceEntitiesCommand.Clone(entity));
    }

    private static bool TryEditable(
        CadDocumentSession document,
        IReadOnlyList<Guid> ids,
        string actionId,
        out CadCommandResultDto fail)
    {
        fail = null!;
        foreach (var id in ids)
        {
            if (CadInsertDisplay.IsMember(document.Document, id))
            {
                fail = Fail(actionId, "Referenced objects stay with their insert. Open the reference to edit them.", "insertMember");
                return false;
            }

            var entity = document.Document.Entities.FirstOrDefault(candidate => candidate.Id == id);
            if (entity is not null && document.IsLayerLocked(entity))
            {
                fail = Fail(actionId, "Unlock the layer before moving objects in the hierarchy.", "locked");
                return false;
            }
        }

        return true;
    }

    private static List<Guid> Selection(CadDocumentSession document, CadCommandDto command)
    {
        if (command.MemberIds is { Length: > 0 })
            return [.. command.MemberIds];
        if (command.EntityId is { } id)
            return [id];
        if (document.SelectedIds.Count > 0)
            return [.. document.SelectedIds];
        if (document.SelectedGroupIds.Count > 0)
            return [.. document.SelectedGroupIds];
        return document.SelectedId is { } selected ? [selected] : [];
    }

    private static CadCommandResultDto Ok(string id, string message) =>
        new() { Ok = true, ActionId = id, Message = message };

    private static CadCommandResultDto Fail(string id, string message, string code) =>
        new() { Ok = false, ActionId = id, Message = message, ErrorCode = code };
}
