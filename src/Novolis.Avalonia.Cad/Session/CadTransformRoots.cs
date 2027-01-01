using Novolis.Avalonia.Cad.Core;

namespace Novolis.Avalonia.Cad.Session;

internal static class CadTransformRoots
{
    public static List<Guid> Selected(CadDocumentSession document, CadCommandDto command)
    {
        if (command.MemberIds is { Length: > 0 })
            return command.MemberIds.Distinct().ToList();
        if (command.EntityId is { } one)
            return [one];
        if (document.SelectedIds.Count > 0)
            return [.. document.SelectedIds];
        return document.SelectedId is { } selected ? [selected] : [];
    }
}
