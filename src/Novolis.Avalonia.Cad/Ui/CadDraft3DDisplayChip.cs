using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Novolis.Avalonia.Cad.Ui;

/// <summary>Quiet Draft 3D pane chip. Click opens the rendering menu for that view.</summary>
internal sealed class CadDraft3DDisplayChip : Button
{
    public CadDraft3DDisplayChip(int paneIndex)
    {
        PaneIndex = paneIndex;
        SetIdPrefix("cad.draft3d.display");
        FontSize = 12;
        MinHeight = 22;
        Padding = new Thickness(8, 2, 8, 2);
        Margin = new Thickness(0);
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        HorizontalContentAlignment = HorizontalAlignment.Center;
        VerticalContentAlignment = VerticalAlignment.Center;
        Background = new SolidColorBrush(Color.FromArgb(230, 36, 46, 58));
        BorderBrush = new SolidColorBrush(Color.FromArgb(200, 170, 196, 214));
        BorderThickness = new Thickness(1);
        Foreground = Brushes.White;
        ToolTip.SetTip(this, "Rendering for this view");
        Click += (_, _) => OpenRequested?.Invoke(PaneIndex);
        PointerPressed += OnChipPointerPressed;
        SetMode(CadDraftDisplayMode.Simple);
    }

    public int PaneIndex { get; }

    public event Action<int>? OpenRequested;

    public void SetIdPrefix(string prefix)
    {
        var id = $"{prefix}.{PaneIndex}";
        AutomationProperties.SetName(this, id);
        if (!IsInitialized)
            Name = id;
    }

    public void SetMode(CadDraftDisplayMode mode)
    {
        Content = new TextBlock
        {
            Text = CadDraftDisplay.HudName(mode) + "  ▾",
            FontSize = 12,
            Foreground = Brushes.White,
            IsHitTestVisible = false,
        };
    }

    private void OnChipPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        OpenRequested?.Invoke(PaneIndex);
        e.Handled = true;
    }
}
