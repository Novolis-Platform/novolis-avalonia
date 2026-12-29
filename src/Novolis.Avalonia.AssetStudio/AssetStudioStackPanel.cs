using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Novolis.Avalonia.Agent;
using Novolis.Avalonia.GraphicalProfile;
using Novolis.Visual.Materials;
using Profile = Novolis.Avalonia.GraphicalProfile.GraphicalProfile;
using ProfileBinding = Novolis.Avalonia.GraphicalProfile.GraphicalProfileBinding;

namespace Novolis.Avalonia.AssetStudio;

/// <summary>
/// Ordered stack projection for the current visual recipe.
/// </summary>
public sealed class AssetStudioStackPanel : AssetStudioPanel
{
    private readonly ListBox _items;
    private readonly Button _add;
    private readonly Button _remove;
    private readonly Button _mute;
    private IReadOnlyList<string> _stackItems = [];
    private IReadOnlyList<MaterialLayer> _layers = [];

    public AssetStudioStackPanel(IEnumerable<string>? items = null)
        : base(
            "Stack",
            CreateContent(out var list, out var add, out var remove, out var mute),
            "assetstudio.panel.stack")
    {
        _items = list;
        _add = add;
        _remove = remove;
        _mute = mute;
        _add.Click += (_, _) => AddLayerRequested?.Invoke(this, EventArgs.Empty);
        _remove.Click += (_, _) =>
        {
            if (SelectedLayer is { } layer)
                RemoveLayerRequested?.Invoke(this, layer.Id);
        };
        _mute.Click += (_, _) =>
        {
            if (SelectedLayer is { } layer)
                MuteLayerRequested?.Invoke(this, layer);
        };
        SetItems(items ?? []);
    }

    public event EventHandler? AddLayerRequested;

    public event EventHandler<string>? RemoveLayerRequested;

    public event EventHandler<MaterialLayer>? MuteLayerRequested;

    /// <summary>List control used by keyboard and assistive workflows.</summary>
    public ListBox ItemsControl => _items;

    /// <summary>Current ordered stack labels.</summary>
    public IReadOnlyList<string> Items => _stackItems;

    public MaterialLayer? SelectedLayer =>
        _items.SelectedIndex >= 0 && _items.SelectedIndex < _layers.Count
            ? _layers[_items.SelectedIndex]
            : null;

    /// <summary>Replaces the stack projection.</summary>
    public void SetItems(IEnumerable<string> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        _layers = [];
        _stackItems = items
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .ToArray();
        _items.ItemsSource = _stackItems;
        _items.SelectedIndex = _stackItems.Count == 0 ? -1 : 0;
        SetLayerActionsEnabled(false);
    }

    /// <summary>Shows editable material layers.</summary>
    public void SetLayers(IEnumerable<MaterialLayer> layers, Func<MaterialLayer, string> format)
    {
        ArgumentNullException.ThrowIfNull(layers);
        ArgumentNullException.ThrowIfNull(format);
        _layers = layers.ToArray();
        _stackItems = _layers.Select(format).ToArray();
        _items.ItemsSource = _stackItems;
        _items.SelectedIndex = _stackItems.Count == 0 ? -1 : 0;
        SetLayerActionsEnabled(_layers.Count > 0);
    }

    private void SetLayerActionsEnabled(bool enabled)
    {
        _add.IsEnabled = true;
        _remove.IsEnabled = enabled;
        _mute.IsEnabled = enabled;
    }

    private static Control CreateContent(
        out ListBox list,
        out Button add,
        out Button remove,
        out Button mute)
    {
        list = new ListBox
        {
            SelectionMode = SelectionMode.Single,
            MinHeight = 120,
        };
        list.SetValue(
            AutomationProperties.NameProperty,
            "Ordered visual stack");
        list.SetValue(
            AutomationProperties.AutomationIdProperty,
            "assetstudio.stack.items");
        AgentProperties.SetId(list, "assetstudio.stack.items");
        list.ItemTemplate = new FuncDataTemplate<string>(
            (item, _) =>
            {
                var row = new TextBlock
                {
                    Text = item,
                    Margin = new Thickness(6, 4),
                    TextWrapping = TextWrapping.Wrap,
                };
                ProfileBinding.Bind(
                    row,
                    TextBlock.ForegroundProperty,
                    Profile.TextResourceKey);
                return row;
            },
            supportsRecycling: true);

        add = LayerButton("Add layer", "assetstudio.stack.add");
        remove = LayerButton("Remove", "assetstudio.stack.remove");
        mute = LayerButton("Mute", "assetstudio.stack.mute");
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Margin = new Thickness(0, 0, 0, 6),
            Children = { add, remove, mute },
        };

        var layout = new DockPanel();
        DockPanel.SetDock(actions, Dock.Top);
        layout.Children.Add(actions);
        layout.Children.Add(new ScrollViewer
        {
            Content = list,
            HorizontalScrollBarVisibility =
                global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        });
        return layout;
    }

    private static Button LayerButton(string label, string automationId)
    {
        var button = new Button
        {
            Content = label,
            Padding = new Thickness(8, 4),
        };
        ProfileBinding.Bind(button, Button.BackgroundProperty, Profile.RaisedResourceKey);
        ProfileBinding.Bind(button, Button.ForegroundProperty, Profile.TextResourceKey);
        button.SetValue(AutomationProperties.AutomationIdProperty, automationId);
        button.SetValue(AutomationProperties.NameProperty, label);
        AgentProperties.SetId(button, automationId);
        return button;
    }
}
