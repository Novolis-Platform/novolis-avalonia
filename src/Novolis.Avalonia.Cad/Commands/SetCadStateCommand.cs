using Novolis.Avalonia.Cad.Core;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Commands;

/// <summary>Undoable CAD state write (hatch open, elevator travel, light, visibility, position).</summary>
public sealed class SetCadStateCommand : ICadCommand
{
    private readonly string _id;
    private readonly float _value;
    private float _previous;
    private bool _captured;

    public SetCadStateCommand(string id, float value)
    {
        _id = id;
        _value = value;
    }

    public string Label => "Set state";

    public void Execute(CadDocumentSession session)
    {
        if (!_captured)
        {
            _previous = CadStates.Get(session.Document, _id);
            _captured = true;
        }

        CadStates.Set(session.Document, _id, _value);
    }

    public void Undo(CadDocumentSession session) =>
        CadStates.Set(session.Document, _id, _previous);
}
