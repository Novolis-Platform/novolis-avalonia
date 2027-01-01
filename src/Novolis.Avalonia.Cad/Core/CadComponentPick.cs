using System.Numerics;

namespace Novolis.Avalonia.Cad.Core;

/// <summary>One picked face, edge, or point on a CAD solid.</summary>
public sealed class CadComponentPick
{
    public Guid EntityId { get; init; }

    public CadComponentKind Kind { get; init; }

    public string? FaceName { get; init; }

    public int Index { get; init; }

    public int IndexB { get; init; }

    public Vector3 Point { get; init; }

    public Vector3 PointB { get; init; }

    public Vector3 Normal { get; init; }

    public string Label => Kind switch
    {
        CadComponentKind.Face => string.IsNullOrWhiteSpace(FaceName) ? "face" : FaceName,
        CadComponentKind.Edge => "edge",
        _ => "point",
    };

    public bool SameAs(CadComponentPick other) =>
        EntityId == other.EntityId
        && Kind == other.Kind
        && Index == other.Index
        && IndexB == other.IndexB
        && string.Equals(FaceName, other.FaceName, StringComparison.OrdinalIgnoreCase);
}
