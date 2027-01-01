using Novolis.Avalonia.Cad.Core;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Commands;

public sealed class DeleteEntitiesCommand : ICadCommand
{
    private readonly List<CadEntity> _removed = [];
    private readonly HashSet<Guid> _ids;
    private List<CadInstance>? _instancesBefore;

    public DeleteEntitiesCommand(IEnumerable<Guid> ids) => _ids = ids.ToHashSet();

    public string Label => "Delete";

    public void Execute(CadDocumentSession session)
    {
        _removed.Clear();
        var ids = CadAssembly.IncludePlacementMembers(session.Document, _ids);
        _instancesBefore = session.Document.Instances?.ToList();
        foreach (var entity in session.Document.Entities.Where(e => ids.Contains(e.Id)).ToList())
        {
            _removed.Add(entity);
            session.Document.Entities.Remove(entity);
        }

        CadAssembly.DropPlacementsTouching(session.Document, ids);

        if (session.SelectedId is { } sid && ids.Contains(sid))
            session.SelectedId = null;
    }

    public void Undo(CadDocumentSession session)
    {
        foreach (var entity in _removed)
        {
            if (session.Document.Entities.All(e => e.Id != entity.Id))
                session.Document.Entities.Add(entity);
        }

        if (_instancesBefore is not null)
            session.Document.Instances = [.. _instancesBefore];
    }
}
