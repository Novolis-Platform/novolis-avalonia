using Avalonia.Controls;
using Novolis.Avalonia.Cad.Session;
using Novolis.Avalonia.Cad.Ui;
using Novolis.Avalonia.Ship.Design.Plan;
using Novolis.Avalonia.Ship.Design.Session;
using Novolis.Avalonia.Ship.Design.Ui;

namespace Novolis.Avalonia.Ship.Design;

internal static class ShipDesignChromeShellFactory
{
    internal static Control Build(
        CadSessionService cad,
        ShipDesignSession design,
        Control editorSurface,
        TextBlock inspector,
        TextBlock status)
    {
        var toolsController = new ShipArchitectToolController(design);
        var planViewport = new ShipDeckPlanViewport(design, toolsController);
        var analysisPanel = ShipAnalysisPanel.Build(design);
        analysisPanel.IsVisible = false;

        var statusLine = new ShipDesignChromeStatusLine(design, status);
        var chromeStatusSink = new ShipDesignChromeStatusSink(inspector, status, analysisPanel, design);
        chromeStatusSink.OnDesignChanged();
        design.Changed += chromeStatusSink.OnDesignChanged;

        var cadEditor = editorSurface as CadEditorSurface;
        ShipDesignChromeCadEditorBootstrap.HideUntilModel(cadEditor);

        var workspaceSink = new ShipDesignChromeWorkspaceSink(design, planViewport, cadEditor);
        design.Changed += workspaceSink.OnDesignChanged;

        var shellCallbacks = new ShipDesignChromeShellCallbacks(
            design, toolsController, planViewport, chromeStatusSink, statusLine.Set);

        var tools = ShipObjectToolStrip.Build(design, toolsController, statusLine.Set);
        var snapRow = ShipSnapSettings.Build(design);
        var analysisHighlight = new ShipAnalysisHighlightSink(design, planViewport);
        var analysisStrip = ShipAnalysisStatusStrip.Build(design, analysisHighlight.OnHighlight);
        var workspaceBar = ShipDesignChromeWorkspaceBar.Build(design, shellCallbacks);
        workspaceBar.Children.Add(ShipDesignChromeExportButton.Build(shellCallbacks));

        var create = ShipCreatePanel.Build(design, shellCallbacks.OnShipCreated);
        var rightStack = ShipDesignChromeRightRail.Assemble(
            create, analysisPanel, ShipDeckNavigator.Build(design),
            ShipPlanObjectList.Build(design), ShipPropertyEditor.Build(design), inspector);
        var right = ShipDesignChromeDockLayout.BuildRightRail(rightStack);
        var centerHost = ShipDesignChromeDockLayout.BuildCenterHost(planViewport, cadEditor, editorSurface);
        var body = ShipDesignChromeDockLayout.Build(
            tools, cadEditor?.ToolStrip, workspaceBar, analysisStrip, snapRow, status, right, centerHost);

        workspaceSink.OnDesignChanged();
        return body;
    }
}