using Novolis.Avalonia.Cad.Ui;
using Novolis.Avalonia.Ship.Design.Plan;
using Novolis.Avalonia.Ship.Design.Session;

namespace Novolis.Avalonia.Ship.Design;

internal static class ShipDesignChromeWorkspaceVisibility
{
    internal static void Apply(
        ShipDesignSession design,
        ShipDeckPlanViewport planViewport,
        CadEditorSurface? cadEditor)
    {
        var model = design.Workspace == ShipWorkspaceKind.Model && design.HasShip;
        planViewport.IsVisible = !model;
        if (cadEditor is null)
        {
            if (!model && design.HasShip)
                planViewport.Fit();
            return;
        }

        cadEditor.IsVisible = model;
        cadEditor.ToolStrip.IsVisible = model;
        if (model)
        {
            cadEditor.SetWorkspace(CadWorkspace.Cad);
            cadEditor.Fit();
        }
        else if (design.HasShip)
            planViewport.Fit();
    }
}