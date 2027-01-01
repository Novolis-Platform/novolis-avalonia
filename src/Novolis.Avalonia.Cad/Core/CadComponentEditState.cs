using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Core;

/// <summary>Live component-edit capture: original solids, baked vertex sets, and picks.</summary>
internal sealed class CadComponentEditState
{
    public List<CadEntity> Before { get; } = [];

    public Dictionary<Guid, HashSet<int>> Vertices { get; } = [];

    public List<CadComponentPick> Picks { get; } = [];

    public List<CadComponentPick> BeforePicks { get; } = [];
}
