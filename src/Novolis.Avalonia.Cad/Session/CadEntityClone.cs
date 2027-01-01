using Novolis.Avalonia.Cad.Commands;
using Novolis.Cad.Primitives;
using Novolis.Cad.Query;

namespace Novolis.Avalonia.Cad.Session;

internal static class CadEntityClone
{
    public static List<CadEntity> CopyGraphs(CadDocument document, IReadOnlyList<Guid> roots, out Guid[] copiedRoots)
    {
        var map = new Dictionary<Guid, Guid>();
        var copies = new List<CadEntity>();
        foreach (var root in roots)
        {
            foreach (var id in CadQuery.GraphIds(document, root))
            {
                if (map.ContainsKey(id))
                    continue;
                var source = document.Entities.FirstOrDefault(e => e.Id == id);
                if (source is null)
                    continue;
                var clone = CadReplaceEntitiesCommand.Clone(source);
                clone.Id = Guid.NewGuid();
                clone.Name = string.IsNullOrWhiteSpace(source.Name) ? source.Kind : source.Name + " copy";
                map[id] = clone.Id;
                copies.Add(clone);
            }
        }

        foreach (var clone in copies)
            Remap(clone, map);

        copiedRoots = roots.Where(map.ContainsKey).Select(id => map[id]).ToArray();
        return copies;
    }

    private static void Remap(CadEntity entity, Dictionary<Guid, Guid> map)
    {
        entity.ParentId = Map(entity.ParentId, map);
        entity.TargetId = Map(entity.TargetId, map);
        entity.CutterId = Map(entity.CutterId, map);
        entity.LeftId = Map(entity.LeftId, map);
        entity.RightId = Map(entity.RightId, map);
        entity.SourceId = Map(entity.SourceId, map);
        entity.InputId = Map(entity.InputId, map);
        entity.PrototypeId = Map(entity.PrototypeId, map);
        entity.ShapeId = Map(entity.ShapeId, map);
        entity.HostWallId = Map(entity.HostWallId, map);
        entity.FloorShapeId = Map(entity.FloorShapeId, map);
        entity.CeilingShapeId = Map(entity.CeilingShapeId, map);
        if (entity.MemberIds is { Count: > 0 })
            entity.MemberIds = entity.MemberIds.Select(id => map.TryGetValue(id, out var next) ? next : id).ToList();
    }

    private static Guid? Map(Guid? id, Dictionary<Guid, Guid> map) =>
        id is { } value && map.TryGetValue(value, out var next) ? next : id;
}
