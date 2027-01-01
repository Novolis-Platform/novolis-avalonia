using Novolis.Avalonia.Cad.Core;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Commands;

/// <summary>Undo step that replaces the document entity list after a hierarchy edit.</summary>
public sealed class CadHierarchyChangeCommand : ICadCommand
{
    private readonly string _label;
    private readonly List<CadEntity> _before;
    private readonly List<CadEntity> _after;

    public CadHierarchyChangeCommand(string label, IEnumerable<CadEntity> before, IEnumerable<CadEntity> after)
    {
        _label = label;
        _before = before.Select(CadReplaceEntitiesCommand.Clone).ToList();
        _after = after.Select(CadReplaceEntitiesCommand.Clone).ToList();
    }

    public string Label => _label;

    public void Execute(CadDocumentSession session) => Restore(session, _after);

    public void Undo(CadDocumentSession session) => Restore(session, _before);

    public static List<CadEntity> Snapshot(CadDocument document) =>
        document.Entities.Select(CadReplaceEntitiesCommand.Clone).ToList();

    private static void Restore(CadDocumentSession session, List<CadEntity> snapshot)
    {
        session.Document.Entities.Clear();
        foreach (var entity in snapshot)
            session.Document.Entities.Add(CadReplaceEntitiesCommand.Clone(entity));
    }
}
