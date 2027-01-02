using Novolis.Avalonia.Cad.Core;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Session;

internal static class CadClassificationActions
{
    public static CadCommandResultDto SetLayerVisible(CadDocumentSession document, CadCommandDto command)
    {
        var layer = FindLayer(document, command);
        if (layer is null)
            return Fail(CadSessionActionIds.SetLayerVisible, "Pick a layer.", "badLayer");
        layer.Visible = Flag(command, layer.Visible);
        document.Notify();
        return Ok(CadSessionActionIds.SetLayerVisible, layer.Visible ? $"Shown layer {layer.Name}." : $"Hid layer {layer.Name}.");
    }

    public static CadCommandResultDto SetLayerLocked(CadDocumentSession document, CadCommandDto command)
    {
        var layer = FindLayer(document, command);
        if (layer is null)
            return Fail(CadSessionActionIds.SetLayerLocked, "Pick a layer.", "badLayer");
        layer.Locked = Flag(command, layer.Locked);
        document.Notify();
        return Ok(CadSessionActionIds.SetLayerLocked, layer.Locked ? $"Locked layer {layer.Name}." : $"Unlocked layer {layer.Name}.");
    }

    public static CadCommandResultDto SoloLayer(CadDocumentSession document, CadCommandDto command)
    {
        var name = NameOf(command);
        if (string.IsNullOrWhiteSpace(name))
        {
            document.SetSoloLayer(null);
            return Ok(CadSessionActionIds.SoloLayer, "Cleared layer solo.");
        }

        var layer = CadClassification.FindLayerByName(document.Document, name);
        if (layer is null)
            return Fail(CadSessionActionIds.SoloLayer, $"No layer named '{name}'.", "badLayer");
        document.SetSoloLayer(document.SoloLayerId == layer.Id ? null : layer.Id);
        return Ok(CadSessionActionIds.SoloLayer, document.SoloLayerId is null ? "Cleared layer solo." : $"Solo layer {layer.Name}.");
    }

    public static CadCommandResultDto AddLayer(CadDocumentSession document, CadCommandDto command)
    {
        var name = NameOf(command);
        if (string.IsNullOrWhiteSpace(name))
            name = NextLayerName(document.Document);
        if (CadClassification.FindLayerByName(document.Document, name) is not null)
            return Fail(CadSessionActionIds.AddLayer, $"Layer '{name}' already exists.", "badLayer");
        document.Document.Layers.Add(new CadLayer { Name = name, Visible = true });
        document.MarkDirty();
        return Ok(CadSessionActionIds.AddLayer, $"Added layer {name}.");
    }

    public static CadCommandResultDto SelectLayer(CadDocumentSession document, CadCommandDto command)
    {
        var layer = FindLayer(document, command);
        if (layer is null)
            return Fail(CadSessionActionIds.SelectLayer, "Pick a layer.", "badLayer");
        var ids = document.Document.Entities.Where(entity => entity.LayerId == layer.Id).Select(entity => entity.Id).ToArray();
        document.SelectEntities(ids);
        return Ok(CadSessionActionIds.SelectLayer, $"Selected {ids.Length} on layer {layer.Name}.");
    }

    public static CadCommandResultDto SelectSpace(CadDocumentSession document, CadCommandDto command)
    {
        var name = NameOf(command);
        if (string.IsNullOrWhiteSpace(name))
            return Fail(CadSessionActionIds.SelectSpace, "Pick one named space.", "badSpace");
        var group = CadClassificationAxes.ManagerSpaces(document.Document)
            .FirstOrDefault(node => string.Equals(node.Name, name, StringComparison.OrdinalIgnoreCase));
        if (group is not null)
        {
            document.SelectEntities(group.EntityIds);
            return Ok(CadSessionActionIds.SelectSpace, $"Selected space {group.Name}.");
        }

        if (CadClassificationAxes.FindManagedSpace(document.Document, name) is { } managed)
        {
            document.SelectEntities(CadClassification.ContentsOfSpace(document.Document, managed));
            return Ok(CadSessionActionIds.SelectSpace, $"Selected space {name}.");
        }

        var spaces = CadClassification.SpacesNamed(document.Document, name);
        if (spaces.Count != 1)
        {
            var unique = CadDocumentHierarchy.Spaces(document.Document)
                .FirstOrDefault(node => string.Equals(node.Name, name, StringComparison.OrdinalIgnoreCase));
            if (unique?.EntityId is { } spaceId)
            {
                var space = document.Document.Entities.First(entity => entity.Id == spaceId);
                document.SelectEntities(CadClassification.ContentsOfSpace(document.Document, space));
                return Ok(CadSessionActionIds.SelectSpace, $"Selected space {unique.Name}.");
            }

            return Fail(CadSessionActionIds.SelectSpace, "Pick one named space.", "badSpace");
        }

        var ids = CadClassification.ContentsOfSpace(document.Document, spaces[0]);
        document.SelectEntities(ids);
        return Ok(CadSessionActionIds.SelectSpace, $"Selected space {spaces[0].Name}.");
    }

    public static CadCommandResultDto RefreshMembership(CadDocumentSession document)
    {
        CadClassification.RefreshMembership(document.Document);
        document.MarkDirty();
        return Ok(CadSessionActionIds.RefreshMembership, "Refreshed space membership from volumes.");
    }

    public static CadCommandResultDto SelectTag(CadDocumentSession document, CadCommandDto command)
    {
        var tag = NameOf(command);
        if (string.IsNullOrWhiteSpace(tag))
            return Fail(CadSessionActionIds.SelectTag, "Pick a tag.", "badTag");
        var tagged = CadClassificationAxes.ManagerTags(document.Document)
            .FirstOrDefault(node => string.Equals(node.Name, tag, StringComparison.OrdinalIgnoreCase));
        var ids = tagged?.EntityIds.ToArray()
            ?? document.Document.Entities.Where(entity => CadClassification.HasTag(entity, tag)).Select(entity => entity.Id).ToArray();
        document.SelectEntities(ids);
        return Ok(CadSessionActionIds.SelectTag, $"Selected {ids.Length} tagged {tag}.");
    }

    private static CadLayer? FindLayer(CadDocumentSession document, CadCommandDto command)
    {
        var name = NameOf(command);
        return string.IsNullOrWhiteSpace(name) ? null : CadClassification.FindLayerByName(document.Document, name);
    }

    private static string NameOf(CadCommandDto command) =>
        (command.Kind ?? command.Prompt ?? Prop(command, "name") ?? Prop(command, "layer") ?? Prop(command, "space") ?? Prop(command, "tag") ?? "").Trim();

    private static string? Prop(CadCommandDto command, string key) =>
        command.Properties is not null && command.Properties.TryGetValue(key, out var value) ? value : null;

    private static bool Flag(CadCommandDto command, bool current)
    {
        var raw = (command.Mode ?? Prop(command, "value") ?? "").Trim();
        if (raw.Length == 0)
            return !current;
        return raw is "1" or "true" or "on" or "yes";
    }

    private static string NextLayerName(CadDocument document)
    {
        var n = document.Layers.Count;
        while (CadClassification.FindLayerByName(document, n.ToString()) is not null)
            n++;
        return n.ToString();
    }

    private static CadCommandResultDto Ok(string id, string message) =>
        new() { Ok = true, ActionId = id, Message = message };

    private static CadCommandResultDto Fail(string id, string message, string code) =>
        new() { Ok = false, ActionId = id, Message = message, ErrorCode = code };
}
