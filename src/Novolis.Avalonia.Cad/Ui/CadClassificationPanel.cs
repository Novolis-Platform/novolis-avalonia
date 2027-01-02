using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Novolis.Avalonia.Cad.Core;
using Novolis.Avalonia.Cad.Session;
using Novolis.Avalonia.GraphicalProfile;
using Profile = Novolis.Avalonia.GraphicalProfile.GraphicalProfile;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Ui;

/// <summary>
/// Layer, space, and tag managers. Each axis has its own list, counts, and actions.
/// </summary>
public sealed class CadClassificationPanel : UserControl
{
    private readonly CadDocumentSession _document;
    private CadSessionService? _session;
    private readonly Button _layersTab = Tab("Layers", "cad.studio.classify.layers");
    private readonly Button _spacesTab = Tab("Spaces", "cad.studio.classify.spaces");
    private readonly Button _tagsTab = Tab("Tags", "cad.studio.classify.tags");
    private readonly ListBox _list = new()
    {
        MinHeight = 88,
        MaxHeight = 120,
        FontSize = 11,
        Name = "cad.studio.classify.list",
    };
    private readonly Button _viewBtn = Action("View", "cad.studio.classify.view");
    private readonly Button _soloBtn = Action("Solo", "cad.studio.classify.solo");
    private readonly Button _lockBtn = Action("Lock", "cad.studio.classify.lock");
    private readonly Button _selectBtn = Action("Select", "cad.studio.classify.select");
    private readonly Button _isolateBtn = Action("Isolate", "cad.studio.classify.isolate");
    private readonly Button _volumeBtn = Action("Volume", "cad.studio.classify.volume");
    private readonly Button _refreshBtn = Action("Refresh", "cad.studio.classify.refresh");
    private readonly Button _assignBtn = Action("Assign", "cad.studio.classify.assign");
    private readonly Button _addBtn = Action("New", "cad.studio.classify.add");
    private string _axis = "layers";
    private bool _refreshing;

    public CadClassificationPanel(CadDocumentSession document)
    {
        _document = document;
        var tabs = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            Margin = new Thickness(4, 2, 4, 2),
            Children = { _layersTab, _spacesTab, _tagsTab },
        };
        var actions = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(4, 2, 4, 4),
            Children = { _viewBtn, _soloBtn, _lockBtn, _selectBtn, _isolateBtn, _volumeBtn, _refreshBtn, _assignBtn, _addBtn },
        };
        var layout = new DockPanel();
        DockPanel.SetDock(tabs, Dock.Top);
        DockPanel.SetDock(actions, Dock.Bottom);
        layout.Children.Add(tabs);
        layout.Children.Add(actions);
        layout.Children.Add(_list);
        Content = layout;
        Name = "cad.studio.classify";
        ClipToBounds = true;
        MinHeight = 140;
        GraphicalProfileBinding.Bind(this, BackgroundProperty, Profile.SurfaceResourceKey);
        _layersTab.Click += (_, _) => SetAxis("layers");
        _spacesTab.Click += (_, _) => SetAxis("spaces");
        _tagsTab.Click += (_, _) => SetAxis("tags");
        _viewBtn.Click += (_, _) => ToggleView();
        _soloBtn.Click += (_, _) => ToggleSolo();
        _lockBtn.Click += (_, _) => ToggleLock();
        _selectBtn.Click += (_, _) => SelectCurrent();
        _isolateBtn.Click += (_, _) => IsolateCurrent();
        _volumeBtn.Click += (_, _) => ShowVolume();
        _refreshBtn.Click += (_, _) => RefreshMembership();
        _assignBtn.Click += (_, _) => AssignCurrent();
        _addBtn.Click += (_, _) => AddLayer();
        _list.SelectionChanged += (_, _) => SyncButtons();
        _list.DoubleTapped += (_, _) => SelectCurrent();
        _document.Changed += Refresh;
        Refresh();
    }

    public CadSessionService? SessionService
    {
        get => _session;
        set => _session = value;
    }

    public void Refresh()
    {
        if (_refreshing)
            return;
        _refreshing = true;
        try
        {
            var selected = SelectedName();
            _list.ItemsSource = ItemsForAxis();
            if (selected is not null && _list.ItemsSource is IEnumerable<string> items)
            {
                var match = items.FirstOrDefault(item =>
                    string.Equals(NameFromLabel(item), selected, StringComparison.OrdinalIgnoreCase));
                if (match is not null)
                    _list.SelectedItem = match;
            }

            SyncButtons();
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void SetAxis(string axis)
    {
        _axis = axis;
        Refresh();
    }

    private List<string> ItemsForAxis()
    {
        if (_axis == "spaces")
        {
            return CadClassificationAxes.ManagerSpaces(_document.Document)
                .Where(node => !string.IsNullOrWhiteSpace(node.Name))
                .Select(node => $"{node.Name}  ({node.EntityIds.Count})")
                .ToList();
        }

        if (_axis == "tags")
        {
            return CadClassificationAxes.ManagerTags(_document.Document)
                .Where(node => !string.IsNullOrWhiteSpace(node.Name))
                .Select(node =>
                {
                    var family = CadClassificationAxes.TagFamily(node.Name);
                    var label = string.Equals(family, node.Name, StringComparison.OrdinalIgnoreCase)
                        ? node.Name
                        : family + " / " + node.Name;
                    return $"{label}  ({node.EntityIds.Count})";
                })
                .OrderBy(label => label, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        return CadDocumentHierarchy.Layers(_document.Document)
            .Select(node =>
            {
                var layer = _document.Document.Layers.First(candidate =>
                    string.Equals(candidate.Name, node.Name, StringComparison.OrdinalIgnoreCase));
                return $"{LayerFlags(layer)}  {layer.Name}  ({node.EntityIds.Count})";
            })
            .ToList();
    }

    private string LayerFlags(CadLayer layer)
    {
        var view = layer.Visible ? "V" : "·";
        var solo = _document.SoloLayerId == layer.Id ? "S" : "·";
        var locked = layer.Locked ? "L" : "·";
        return $"{view}{solo}{locked}";
    }

    private string? SelectedName()
    {
        if (_list.SelectedItem is not string label)
            return null;
        return NameFromLabel(label);
    }

    private string? NameFromLabel(string label)
    {
        var text = label;
        var count = text.LastIndexOf("  (", StringComparison.Ordinal);
        if (count >= 0)
            text = text[..count];
        if (_axis == "layers")
        {
            var split = text.IndexOf("  ", StringComparison.Ordinal);
            return split >= 0 ? text[(split + 2)..] : text;
        }

        if (_axis == "tags")
        {
            var slash = text.LastIndexOf(" / ", StringComparison.Ordinal);
            return slash >= 0 ? text[(slash + 3)..] : text;
        }

        return text;
    }

    private void SyncButtons()
    {
        var layers = _axis == "layers";
        var spaces = _axis == "spaces";
        _viewBtn.IsVisible = layers;
        _soloBtn.IsVisible = layers;
        _lockBtn.IsVisible = layers;
        _addBtn.IsVisible = layers;
        _isolateBtn.IsVisible = spaces;
        _volumeBtn.IsVisible = spaces;
        _refreshBtn.IsVisible = spaces;
        var has = SelectedName() is not null;
        _viewBtn.IsEnabled = has;
        _soloBtn.IsEnabled = has;
        _lockBtn.IsEnabled = has;
        _selectBtn.IsEnabled = has;
        _isolateBtn.IsEnabled = has && !string.Equals(SelectedName(), CadClassificationAxes.HullSpaceName, StringComparison.OrdinalIgnoreCase);
        _volumeBtn.IsEnabled = has && !string.Equals(SelectedName(), CadClassificationAxes.HullSpaceName, StringComparison.OrdinalIgnoreCase);
        _refreshBtn.IsEnabled = true;
        _assignBtn.IsEnabled = has && (_document.SelectedId is not null || _document.SelectedIds.Count > 0);
    }

    private void ToggleView()
    {
        if (SelectedName() is { } name)
            Execute(CadSessionActionIds.SetLayerVisible, name);
    }

    private void ToggleSolo()
    {
        if (SelectedName() is { } name)
            Execute(CadSessionActionIds.SoloLayer, name);
    }

    private void ToggleLock()
    {
        if (SelectedName() is { } name)
            Execute(CadSessionActionIds.SetLayerLocked, name);
    }

    private void SelectCurrent()
    {
        if (SelectedName() is not { } name)
            return;
        var action = _axis switch
        {
            "spaces" => CadSessionActionIds.SelectSpace,
            "tags" => CadSessionActionIds.SelectTag,
            _ => CadSessionActionIds.SelectLayer,
        };
        Execute(action, name);
    }

    private void IsolateCurrent()
    {
        if (SelectedName() is { } name)
            Execute(CadSessionActionIds.IsolateSpace, name);
    }

    private void ShowVolume()
    {
        if (SelectedName() is not { } name)
            return;
        if (CadClassificationAxes.FindManagedSpace(_document.Document, name) is not { } space)
            return;
        _document.SelectEntities([space.Id]);
        Refresh();
    }

    private void RefreshMembership() => Execute(CadSessionActionIds.RefreshMembership, "");

    private void AssignCurrent()
    {
        if (SelectedName() is not { } name)
            return;
        if (_axis == "layers")
            Execute(CadSessionActionIds.SetLayer, name);
        else if (_axis == "spaces")
            Execute(CadSessionActionIds.SetSpace, name);
        else
        {
            var existing = _document.SelectedEntity?.Tags ?? [];
            var tags = existing.Contains(name, StringComparer.OrdinalIgnoreCase)
                ? existing
                : [.. existing, name];
            Execute(CadSessionActionIds.SetTags, string.Join(", ", tags));
        }
    }

    private void AddLayer() => Execute(CadSessionActionIds.AddLayer, "");

    private void Execute(string actionId, string name)
    {
        if (_session is null)
            return;
        var result = _session.Execute(new CadCommandDto
        {
            ActionId = actionId,
            Kind = name,
            Prompt = name,
        });
        if (!result.Ok)
            return;
        Refresh();
    }

    private static Button Tab(string text, string id) => new()
    {
        Content = text,
        FontSize = 11,
        Padding = new Thickness(8, 2),
        Name = id,
    };

    private static Button Action(string text, string id) => new()
    {
        Content = text,
        FontSize = 11,
        Padding = new Thickness(6, 2),
        Margin = new Thickness(0, 0, 4, 2),
        Name = id,
    };
}
