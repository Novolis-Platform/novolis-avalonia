using Novolis.Avalonia.Cad.Core;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Commands;

/// <summary>One undo step that mutates several entities.</summary>
public sealed class MutateEntitiesCommand : ICadCommand
{
    private readonly Guid[] _ids;
    private readonly string _label;
    private readonly Func<CadEntity, (Action<CadEntity> Apply, Action<CadEntity> Revert)> _edit;
    private readonly List<(Guid Id, Action<CadEntity> Revert)> _reverts = [];

    public MutateEntitiesCommand(
        IEnumerable<Guid> ids,
        string label,
        Func<CadEntity, (Action<CadEntity> Apply, Action<CadEntity> Revert)> edit)
    {
        _ids = ids.Distinct().ToArray();
        _label = label;
        _edit = edit;
    }

    public string Label => _label;

    public void Execute(CadDocumentSession session)
    {
        _reverts.Clear();
        foreach (var id in _ids)
        {
            var entity = session.Document.Entities.FirstOrDefault(candidate => candidate.Id == id);
            if (entity is null)
                continue;
            var (apply, revert) = _edit(entity);
            apply(entity);
            _reverts.Add((id, revert));
        }

        if (_ids.Length > 0)
            session.SetSelection(_ids[0]);
    }

    public void Undo(CadDocumentSession session)
    {
        foreach (var (id, revert) in _reverts)
        {
            var entity = session.Document.Entities.FirstOrDefault(candidate => candidate.Id == id);
            if (entity is not null)
                revert(entity);
        }

        if (_ids.Length > 0)
            session.SetSelection(_ids[0]);
    }
}
