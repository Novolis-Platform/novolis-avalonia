using Novolis.Avalonia.Cad.Ui;

namespace Novolis.Avalonia.Ship.Design;

internal static class ShipDesignChromeCadEditorBootstrap
{
    internal static void HideUntilModel(CadEditorSurface? cadEditor)
    {
        if (cadEditor is null)
            return;
        cadEditor.IsVisible = false;
        cadEditor.ToolStrip.IsVisible = false;
    }
}