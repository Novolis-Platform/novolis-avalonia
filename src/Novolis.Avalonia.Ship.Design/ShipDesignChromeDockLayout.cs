using Avalonia.Controls;
using Profile = Novolis.Avalonia.GraphicalProfile.GraphicalProfile;

namespace Novolis.Avalonia.Ship.Design;

internal static class ShipDesignChromeDockLayout
{
    internal static DockPanel Build(
        Control tools,
        Control? cadToolStrip,
        Control workspaceBar,
        Control analysisStrip,
        Control snapRow,
        Control status,
        Control right,
        Control centerHost)
    {
        var body = new DockPanel();
        DockPanel.SetDock(tools, Dock.Top);
        if (cadToolStrip is not null)
            DockPanel.SetDock(cadToolStrip, Dock.Top);
        DockPanel.SetDock(workspaceBar, Dock.Top);
        DockPanel.SetDock(analysisStrip, Dock.Top);
        DockPanel.SetDock(snapRow, Dock.Top);
        DockPanel.SetDock(status, Dock.Bottom);
        DockPanel.SetDock(right, Dock.Right);
        body.Children.Add(tools);
        if (cadToolStrip is not null)
            body.Children.Add(cadToolStrip);
        body.Children.Add(workspaceBar);
        body.Children.Add(analysisStrip);
        body.Children.Add(snapRow);
        body.Children.Add(status);
        body.Children.Add(right);
        body.Children.Add(centerHost);
        return body;
    }

    internal static ScrollViewer BuildRightRail(StackPanel rightStack) =>
        new()
        {
            Width = 360,
            Content = rightStack,
            Background = Profile.SurfaceBrush,
        };

    internal static Panel BuildCenterHost(Control planViewport, Control? cadEditor, Control editorSurface)
    {
        var centerHost = new Panel();
        centerHost.Children.Add(planViewport);
        if (cadEditor is not null)
            centerHost.Children.Add(cadEditor);
        else
            centerHost.Children.Add(editorSurface);
        return centerHost;
    }
}