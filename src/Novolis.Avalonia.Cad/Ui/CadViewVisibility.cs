using Novolis.Avalonia.Cad.Core;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Ui;

internal static class CadViewVisibility
{
    public static bool IsShown(CadDocumentSession session, CadEntity entity) =>
        entity.Visible
        && session.Visibility.IsEntityEffectivelyVisible(entity.Id)
        && BelowSlice(session, entity);

    private static bool BelowSlice(CadDocumentSession session, CadEntity entity)
    {
        if (session.SliceTopY is not { } clip)
            return true;
        var points = CadVec.EnumerateWorldPoints(entity).ToArray();
        if (points.Length == 0)
            return true;
        return points.Min(point => point.Y) <= clip + 1e-4f;
    }

    public static bool IsShown(CadDocumentSession session, Guid entityId)
    {
        var entity = session.Document.Entities.FirstOrDefault(candidate => candidate.Id == entityId);
        return entity is not null && IsShown(session, entity);
    }
}
