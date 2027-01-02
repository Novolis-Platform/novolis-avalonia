using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Novolis.Agent.Core;
using Novolis.Agent.Surface;
using Novolis.Avalonia.Modeling.Session;
using Novolis.Modeling;

namespace Novolis.Avalonia.Modeling.Ui;

public sealed class LookToolStrip : StackPanel
{
    public LookToolStrip(SceneSessionService session, bool staging = false)
    {
        ArgumentNullException.ThrowIfNull(session);
        Orientation = Orientation.Horizontal;
        Spacing = 4;
        Margin = new Thickness(8, 4);
        Children.Add(Chrome.Btn("Camera", () => session.Execute(new AgentCommand { ActionId = SceneSessionActionIds.AddCamera })));
        if (!staging)
            Children.Add(Chrome.Btn("Material", () => session.Execute(new AgentCommand { ActionId = SceneSessionActionIds.AddMaterial })));
        Children.Add(Chrome.Btn("Point", () => AddLight(session, LightKind.Omni)));
        Children.Add(Chrome.Btn("Spot", () => AddLight(session, LightKind.Spot)));
        Children.Add(Chrome.Btn("Directional", () => AddLight(session, LightKind.Infinite)));
        Children.Add(Chrome.Btn("Area", () => AddLight(session, LightKind.Area)));
        Children.Add(Chrome.Btn("Path", () => session.Execute(new AgentCommand { ActionId = SceneSessionActionIds.AddSpline, Name = "Path" })));
        Children.Add(Chrome.Btn("Engine", () => AddEmitter(session, "engine")));
        Children.Add(Chrome.Btn("Glow", () => AddEmitter(session, "glow")));
    }

    private static void AddLight(SceneSessionService session, LightKind kind) =>
        session.Execute(new AgentCommand
        {
            ActionId = SceneSessionActionIds.AddLight,
            LightKind = kind.ToString().ToLowerInvariant(),
        });

    private static void AddEmitter(SceneSessionService session, string kind) =>
        session.Execute(new AgentCommand
        {
            ActionId = SceneSessionActionIds.AddEmitter,
            LightKind = kind,
        });
}
