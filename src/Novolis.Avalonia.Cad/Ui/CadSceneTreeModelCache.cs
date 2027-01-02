using System.Text.Json;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Ui;

/// <summary>Retains the ownership model independently of the current Objects filter.</summary>
internal sealed class CadSceneTreeModelCache(Func<CadDocument, CadHierarchyNode> build)
{
    private ModelStamp? _stamp;

    public CadHierarchyNode? Model { get; private set; }

    public bool Refresh(CadDocument document)
    {
        var registry = document.Properties?.GetValueOrDefault(CadSemanticRegistry.DocumentPropertyKey) ?? default;
        var instances = new HashCode();
        foreach (var instance in document.Instances ?? [])
        {
            instances.Add(instance.Id);
            instances.Add(instance.DefinitionId);
            instances.Add(instance.Name);
            instances.Add(instance.RootMember);
            instances.Add(instance.Members);
            instances.Add(instance.Members.Count);
        }

        var stamp = new ModelStamp(document, document.ModifiedAt, document.Entities.Count, registry, instances.ToHashCode());
        if (stamp == _stamp)
            return false;

        Model = build(document);
        _stamp = stamp;
        return true;
    }

    // JsonElement identity changes on registry replacement, without allocating its raw JSON on every refresh.
    // In-place model edits use CadDocumentSession.MarkDirty to advance ModifiedAt.
    private sealed record ModelStamp(
        CadDocument Document, string? ModifiedAt, int EntityCount, JsonElement Registry, int InstanceKey);
}
