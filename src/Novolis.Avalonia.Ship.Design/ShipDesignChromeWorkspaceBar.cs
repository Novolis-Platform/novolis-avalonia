using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Novolis.Avalonia.Ship.Design.Session;
using Novolis.Ship.Design;

namespace Novolis.Avalonia.Ship.Design;

internal static class ShipDesignChromeWorkspaceBar
{
    internal static StackPanel Build(ShipDesignSession design, ShipDesignChromeShellCallbacks callbacks)
    {
        var workspaceBar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Margin = new Thickness(8, 4),
        };
        workspaceBar.Children.Add(ShipWorkspaceButton.Create(
            "PLAN", design, ShipWorkspaceKind.Plan, callbacks.OnPlanWorkspaceEnter));
        workspaceBar.Children.Add(ShipWorkspaceButton.Create(
            "MODEL", design, ShipWorkspaceKind.Model, callbacks.OnModelWorkspaceEnter));
        workspaceBar.Children.Add(ShipWorkspaceButton.Create(
            "ANALYZE", design, ShipWorkspaceKind.Analyze, callbacks.OnAnalyzeWorkspaceEnter));
        return workspaceBar;
    }
}