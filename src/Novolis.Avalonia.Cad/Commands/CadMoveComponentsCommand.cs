using Novolis.Avalonia.Cad.Core;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Commands;

/// <summary>Undoable point, edge, and face transform, including a bake from a parametric solid.</summary>
public sealed class CadMoveComponentsCommand : ICadCommand
{
    private readonly string _label;
    private readonly Dictionary<Guid, CadEntity> _before;
    private readonly Dictionary<Guid, CadEntity> _after;
    private readonly List<CadComponentPick> _beforePicks;
    private readonly List<CadComponentPick> _afterPicks;

    public CadMoveComponentsCommand(
        string label,
        IEnumerable<CadEntity> before,
        IEnumerable<CadEntity> after,
        IEnumerable<CadComponentPick> beforePicks,
        IEnumerable<CadComponentPick> afterPicks)
    {
        _label = label;
        _before = before.ToDictionary(entity => entity.Id, CadReplaceEntitiesCommand.Clone);
        _after = after.ToDictionary(entity => entity.Id, CadReplaceEntitiesCommand.Clone);
        _beforePicks = beforePicks.Select(ClonePick).ToList();
        _afterPicks = afterPicks.Select(ClonePick).ToList();
    }

    public string Label => _label;

    public void Execute(CadDocumentSession session) => Restore(session, _after, _afterPicks);

    public void Undo(CadDocumentSession session) => Restore(session, _before, _beforePicks);

    private static void Restore(
        CadDocumentSession session,
        Dictionary<Guid, CadEntity> snapshots,
        IReadOnlyList<CadComponentPick> picks)
    {
        for (var i = 0; i < session.Document.Entities.Count; i++)
        {
            var id = session.Document.Entities[i].Id;
            if (snapshots.TryGetValue(id, out var snapshot))
                session.Document.Entities[i] = CadReplaceEntitiesCommand.Clone(snapshot);
        }

        session.SetComponents(picks);
    }

    private static CadComponentPick ClonePick(CadComponentPick pick) =>
        new()
        {
            EntityId = pick.EntityId,
            Kind = pick.Kind,
            FaceName = pick.FaceName,
            Index = pick.Index,
            IndexB = pick.IndexB,
            Point = pick.Point,
            PointB = pick.PointB,
            Normal = pick.Normal,
        };
}
