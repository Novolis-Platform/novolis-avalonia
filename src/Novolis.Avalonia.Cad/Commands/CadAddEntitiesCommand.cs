using Novolis.Avalonia.Cad.Core;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Commands;

/// <summary>Adds several entities as one undo step and selects the listed roots.</summary>
public sealed class CadAddEntitiesCommand : ICadCommand
{
    private readonly List<CadEntity> _entities;
    private readonly Guid[] _select;

    public CadAddEntitiesCommand(IEnumerable<CadEntity> entities, IEnumerable<Guid> select)
    {
        _entities = entities.ToList();
        _select = select.ToArray();
    }

    public string Label => _entities.Count == 1 ? $"Add {_entities[0].Kind}" : $"Add {_entities.Count} entities";

    public void Execute(CadDocumentSession session)
    {
        foreach (var entity in _entities)
        {
            entity.WithLayer(session.Document);
            if (session.Document.Entities.All(e => e.Id != entity.Id))
                session.Document.Entities.Add(entity);
        }

        if (_select.Length > 0)
            session.SelectEntities(_select);
    }

    public void Undo(CadDocumentSession session)
    {
        var ids = _entities.Select(e => e.Id).ToHashSet();
        session.Document.Entities.RemoveAll(e => ids.Contains(e.Id));
        session.SelectEntities(session.SelectedIds.Where(id => !ids.Contains(id)));
    }
}
