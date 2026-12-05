using Novolis.Avalonia.Cad.Ui;
using Novolis.Cad.Primitives;
using Novolis.Ship.Design;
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
        var model = IsModelWorkspace(design);
        SetPlanVisibility(planViewport, model);
        if (cadEditor is null)
        {
            FitPlanWhenVisible(planViewport, design, model);
            return;
        }

        ApplyCadEditor(cadEditor, model);
        FitPlanWhenVisible(planViewport, design, model);
    }

    private static bool IsModelWorkspace(ShipDesignSession design) =>
        design.Workspace == ShipWorkspaceKind.Model && design.HasShip;

    private static void SetPlanVisibility(ShipDeckPlanViewport planViewport, bool model) =>
        planViewport.IsVisible = !model;

    private static void ApplyCadEditor(CadEditorSurface cadEditor, bool model)
    {
        cadEditor.IsVisible = model;
        cadEditor.ToolStrip.IsVisible = model;
        if (!model)
            return;
        cadEditor.SetWorkspace(CadWorkspace.Cad);
        cadEditor.Fit();
    }

    private static void FitPlanWhenVisible(
        ShipDeckPlanViewport planViewport,
        ShipDesignSession design,
        bool model)
    {
        if (!model && design.HasShip)
            planViewport.Fit();
    }
}