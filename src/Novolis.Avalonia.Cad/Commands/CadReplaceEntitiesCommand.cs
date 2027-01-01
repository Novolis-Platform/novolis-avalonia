using System.Text.Json;
using Novolis.Avalonia.Cad.Core;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Commands;

/// <summary>Replaces entity snapshots so rotate, scale, offset, trim, and extend undo cleanly.</summary>
public sealed class CadReplaceEntitiesCommand : ICadCommand
{
    private readonly string _label;
    private readonly Dictionary<Guid, CadEntity> _before;
    private readonly Dictionary<Guid, CadEntity> _after;

    public CadReplaceEntitiesCommand(string label, IEnumerable<CadEntity> before, IEnumerable<CadEntity> after)
    {
        _label = label;
        _before = before.ToDictionary(e => e.Id, Clone);
        _after = after.ToDictionary(e => e.Id, Clone);
    }

    public string Label => _label;

    public void Execute(CadDocumentSession session) => Restore(session, _after);

    public void Undo(CadDocumentSession session) => Restore(session, _before);

    public static CadEntity Clone(CadEntity entity)
    {
        var json = JsonSerializer.Serialize(entity, CadJson.PlainOptions);
        return JsonSerializer.Deserialize<CadEntity>(json, CadJson.PlainOptions)
               ?? throw new InvalidOperationException("Could not clone CAD entity.");
    }

    private static void Restore(CadDocumentSession session, Dictionary<Guid, CadEntity> snapshots)
    {
        for (var i = 0; i < session.Document.Entities.Count; i++)
        {
            var id = session.Document.Entities[i].Id;
            if (snapshots.TryGetValue(id, out var snapshot))
                session.Document.Entities[i] = Clone(snapshot);
        }

        if (snapshots.Count > 0)
            session.SelectEntities(snapshots.Keys);
    }
}
