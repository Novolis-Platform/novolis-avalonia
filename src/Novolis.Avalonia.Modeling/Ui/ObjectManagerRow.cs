using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Novolis.Avalonia.GraphicalProfile;
using Novolis.Modeling;
using Profile = Novolis.Avalonia.GraphicalProfile.GraphicalProfile;

namespace Novolis.Avalonia.Modeling.Ui;

/// <summary>Cinema 4D-style Object Manager row: visibility dot, type icon, name.</summary>
internal static class ObjectManagerRow
{
    public static Control Build(
        SceneDocument document,
        SceneNode node,
        Action<SceneNode> toggleVisible,
        Action<SceneNode> beginRename)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(toggleVisible);
        ArgumentNullException.ThrowIfNull(beginRename);

        var visible = node.Visible;
        var mixed = HasMixedVisibility(document, node);
        var effectivelyVisible = document.IsEffectivelyVisible(node);
        var dot = new Button
        {
            Width = 14,
            Height = 14,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 6, 0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Name = "scene.objectManager.visible." + node.Id.ToString("N"),
            Content = new Border
            {
                Width = 9,
                Height = 9,
                CornerRadius = new CornerRadius(5),
                Background = mixed
                    ? Profile.WarningBrush
                    : visible
                        ? Profile.AccentBrush
                        : Profile.MutedBrush,
                BorderBrush = Profile.BorderBrush,
                BorderThickness = new Thickness(1),
            },
        };
        ToolTip.SetTip(dot, visible ? "Hide" : "Show");
        dot.Click += (_, e) =>
        {
            toggleVisible(node);
            e.Handled = true;
        };

        var icon = new TextBlock
        {
            Text = Icon(node),
            Width = 16,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0),
        };
        GraphicalProfileBinding.Bind(icon, TextBlock.ForegroundProperty, Profile.MutedResourceKey);

        var name = new TextBlock
        {
            Text = node.Name,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Opacity = effectivelyVisible ? 1 : 0.45,
        };
        GraphicalProfileBinding.Bind(name, TextBlock.ForegroundProperty, Profile.TextResourceKey);

        var row = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(dot, Dock.Left);
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(dot);
        row.Children.Add(icon);
        row.Children.Add(name);
        row.DoubleTapped += (_, _) => beginRename(node);
        ToolTip.SetTip(row, $"{KindLabel(node)} · {node.Name}");
        return row;
    }

    public static string Icon(SceneNode node) => node switch
    {
        LightNode => "☀",
        CameraNode => "◎",
        MeshNode mesh => mesh.Vertices is { Length: > 0 } ? "◆" : mesh.Primitive switch
        {
            MeshPrimitiveKind.Sphere or MeshPrimitiveKind.Disc => "●",
            MeshPrimitiveKind.Landscape => "≋",
            _ => "◼",
        },
        MaterialNode => "◐",
        GeneratorNode generator => generator.Generator == GeneratorKind.Boole ? "⊖" : "⧉",
        EffectorNode => "✳",
        SplineNode => "〰",
        ModifierNode => "✎",
        GroupNode => "▢",
        NullNode => "◇",
        _ => "○",
    };

    public static string KindLabel(SceneNode node) => node switch
    {
        GroupNode => "Group",
        MeshNode => "Mesh",
        MaterialNode => "Material",
        LightNode => "Light",
        CameraNode => "Camera",
        GeneratorNode => "Generator",
        EffectorNode => "Effector",
        SplineNode => "Spline",
        ModifierNode => "Modifier",
        NullNode => "Null",
        _ => "Node",
    };

    private static bool HasMixedVisibility(SceneDocument document, SceneNode node)
    {
        var children = document.ChildrenOf(node.Id).ToList();
        if (children.Count == 0)
            return false;
        var anyOn = false;
        var anyOff = false;
        foreach (var child in children)
        {
            if (child.Visible && document.IsEffectivelyVisible(child))
                anyOn = true;
            else
                anyOff = true;
            if (anyOn && anyOff)
                return true;
        }

        return false;
    }
}
