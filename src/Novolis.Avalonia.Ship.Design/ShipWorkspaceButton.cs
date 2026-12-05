using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Novolis.Avalonia.Ship.Design.Session;
using Novolis.Ship.Design;

namespace Novolis.Avalonia.Ship.Design;

internal sealed class ShipWorkspaceButton
{
    private readonly Button _button;
    private readonly ShipDesignSession _design;
    private readonly ShipWorkspaceKind _kind;
    private readonly Action? _onEnter;

    private ShipWorkspaceButton(
        Button button,
        ShipDesignSession design,
        ShipWorkspaceKind kind,
        Action? onEnter)
    {
        _button = button;
        _design = design;
        _kind = kind;
        _onEnter = onEnter;
        _button.Click += OnClick;
    }

    internal static Button Create(
        string label,
        ShipDesignSession design,
        ShipWorkspaceKind kind,
        Action? onEnter)
    {
        var btn = new Button { Content = label, Padding = new Thickness(10, 4) };
        _ = new ShipWorkspaceButton(btn, design, kind, onEnter);
        return btn;
    }

    private void OnClick(object? sender, RoutedEventArgs e)
    {
        _design.SetWorkspace(_kind);
        _onEnter?.Invoke();
    }
}