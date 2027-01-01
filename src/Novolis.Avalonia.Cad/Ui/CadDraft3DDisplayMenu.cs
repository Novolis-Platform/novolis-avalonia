using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Novolis.Avalonia.Cad.Ui;

/// <summary>In-viewport rendering menu for one Draft 3D pane.</summary>
internal sealed class CadDraft3DDisplayMenu : Border
{
    private readonly StackPanel _items = new() { Spacing = 1 };
    private readonly Dictionary<CadDraftDisplayMode, Button> _buttons = [];

    public CadDraft3DDisplayMenu()
    {
        IsVisible = false;
        Background = new SolidColorBrush(Color.FromArgb(240, 28, 36, 46));
        BorderBrush = new SolidColorBrush(Color.FromArgb(200, 170, 196, 214));
        BorderThickness = new Thickness(1);
        Padding = new Thickness(4);
        Child = _items;
        foreach (var mode in CadDraftDisplay.AllModes)
        {
            var button = new Button
            {
                Content = CadDraftDisplay.MenuName(mode),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(10, 4),
                MinHeight = 24,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = Brushes.White,
                FontSize = 12,
            };
            var chosen = mode;
            button.Click += (_, _) => ModeChosen?.Invoke(PaneIndex, chosen);
            _buttons[mode] = button;
            _items.Children.Add(button);
        }

        ApplyIds("cad.draft3d.display", 0);
    }

    public int PaneIndex { get; private set; }

    public event Action<int, CadDraftDisplayMode>? ModeChosen;

    public void Show(int paneIndex, string idPrefix, CadDraftDisplayMode current)
    {
        PaneIndex = paneIndex;
        ApplyIds(idPrefix, paneIndex);
        foreach (var (mode, button) in _buttons)
            button.FontWeight = mode == current ? FontWeight.SemiBold : FontWeight.Normal;

        IsVisible = true;
    }

    public void Hide() => IsVisible = false;

    public void SetIdPrefix(string idPrefix) => ApplyIds(idPrefix, PaneIndex);

    private void ApplyIds(string idPrefix, int paneIndex)
    {
        AutomationProperties.SetName(this, $"{idPrefix}.{paneIndex}.menu");
        foreach (var (mode, button) in _buttons)
            AutomationProperties.SetName(button, $"{idPrefix}.{paneIndex}.{CadDraftDisplayModeParser.ToStorage(mode)}");
    }
}
