using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Unit.Cad;

internal static class CadBooleanTestEntities
{
    internal static CadEntity Box(Guid id, float[] center, float[] half) => new()
    {
        Id = id,
        Kind = "box",
        Center = center,
        HalfExtents = half,
    };

    internal static CadEntity Boolean(Guid id, string operation, Guid leftId, Guid rightId) => new()
    {
        Id = id,
        Kind = "boolean",
        Operation = operation,
        Mode = "solid",
        TargetId = leftId,
        CutterId = rightId,
        LeftId = leftId,
        RightId = rightId,
    };
}