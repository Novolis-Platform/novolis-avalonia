using Novolis.Cad.Primitives;
using Novolis.Cad.Query;

namespace Novolis.Avalonia.Cad.Ui;

/// <summary>
/// Draft 3D floor grid sits on the document underside so Plan deck elevation
/// does not slice the live shaded view.
/// </summary>
internal static class CadDraft3DGridElevation
{
    internal static float ForDocument(CadDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return CadQuery.TryBounds(document, out var bounds) ? bounds.Min.Y : 0f;
    }
}
