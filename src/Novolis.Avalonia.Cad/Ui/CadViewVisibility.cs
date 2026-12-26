using Novolis.Avalonia.Cad.Core;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Ui;

internal static class CadViewVisibility
{
    public static bool IsShown(CadDocumentSession session, CadEntity entity) =>
        entity.Visible && session.Visibility.IsEntityEffectivelyVisible(entity.Id);

    public static bool IsShown(CadDocumentSession session, Guid entityId)
    {
        var entity = session.Document.Entities.FirstOrDefault(candidate => candidate.Id == entityId);
        return entity is not null && IsShown(session, entity);
    }
}
