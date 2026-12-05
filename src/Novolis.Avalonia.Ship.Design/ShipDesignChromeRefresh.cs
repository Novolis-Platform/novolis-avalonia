using Avalonia.Controls;
using Novolis.Avalonia.Ship.Design.Grips;
using Novolis.Avalonia.Ship.Design.Session;
using Novolis.Ship.Design;
using Novolis.Avalonia.Ship.Design.Ui;

namespace Novolis.Avalonia.Ship.Design;

internal static class ShipDesignChromeRefresh
{
    internal static void RefreshInspector(TextBlock inspector, ShipDesignSession design)
    {
        inspector.Text = design.HasShip
            ? ShipDesignInspector.Format(design)
            : "Clean slate — expand Create ship, then draw Wall / Room on the deck plan.";
    }

    internal static void RefreshStatus(TextBlock status, ShipDesignSession design)
    {
        var gripCount = design.HasShip
            ? ShipGripCatalog.ForSelection(design.Design, design.SelectedObjectId).Count
            : 0;
        var name = design.HasShip ? design.Design.Ship.Name : "(untitled)";
        var msg = design.StatusMessage;
        var val = design.Validation;
        var lockMode = design.AngleLockEnabled ? "ANG15"
            : design.OrthoLocked ? "ORTHO"
            : design.SnapEnabled ? "SNAP" : "OFF";
        status.Text = string.IsNullOrWhiteSpace(msg)
            ? $"{design.Workspace} · {name} · deck {design.ActiveDeckIndex}"
              + $" · {design.ActiveTool}"
              + $" · {lockMode}/{design.LastSnapKind}"
              + $" · val {(val.Ok ? "OK" : "FAIL")}({val.Issues.Count})"
              + $" · {design.Analysis.Worst}"
              + $" · grips {gripCount}"
            : msg;
    }

    internal static void Refresh(
        TextBlock inspector,
        TextBlock status,
        Control analysisPanel,
        ShipDesignSession design)
    {
        RefreshInspector(inspector, design);
        RefreshStatus(status, design);
        analysisPanel.IsVisible = design.Workspace == ShipWorkspaceKind.Analyze && design.HasShip;
    }
}