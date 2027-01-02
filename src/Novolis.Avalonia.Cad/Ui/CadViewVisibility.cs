using Novolis.Avalonia.Cad.Core;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Ui;

internal static class CadViewVisibility
{
    public static bool IsShown(CadDocumentSession session, CadEntity entity) =>
        session.IsObjectVisibleInView(entity)
        && session.IsLayerVisible(entity)
        && session.Visibility.IsEntityEffectivelyVisible(entity.Id)
        && BelowSlice(session, entity);

    private static bool BelowSlice(CadDocumentSession session, CadEntity entity)
    {
        if (session.SliceTopY is not { } clip)
            return true;
        var any = false;
        foreach (var point in CadVec.EnumerateWorldPoints(entity))
        {
            any = true;
            if (point.Y <= clip + 1e-4f)
                return true;
        }

        return !any;
    }

    public static bool IsShown(CadDocumentSession session, Guid entityId)
    {
        var entity = session.Document.Entities.FirstOrDefault(candidate => candidate.Id == entityId);
        return entity is not null && IsShown(session, entity);
    }
}
