using Novolis.Avalonia.Cad.Ui;
using Novolis.Avalonia.Ship.Design.Plan;
using Novolis.Avalonia.Ship.Design.Session;

namespace Novolis.Avalonia.Ship.Design;

internal sealed class ShipDesignChromeWorkspaceSink
{
    private readonly ShipDesignSession _design;
    private readonly ShipDeckPlanViewport _planViewport;
    private readonly CadEditorSurface? _cadEditor;

    internal ShipDesignChromeWorkspaceSink(
        ShipDesignSession design,
        ShipDeckPlanViewport planViewport,
        CadEditorSurface? cadEditor)
    {
        _design = design;
        _planViewport = planViewport;
        _cadEditor = cadEditor;
    }

    internal void OnDesignChanged() =>
        ShipDesignChromeWorkspaceVisibility.Apply(_design, _planViewport, _cadEditor);
}