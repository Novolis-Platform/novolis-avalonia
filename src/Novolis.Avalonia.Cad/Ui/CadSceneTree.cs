using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Novolis.Avalonia.Cad.Core;
using Novolis.Avalonia.Cad.Session;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Ui;

/// <summary>
/// Object Manager: ownership hierarchy, with space, layer, and tag as independent filters.
/// </summary>
public sealed class CadSceneTree : UserControl
{
    private readonly CadDocumentSession _session;
    private readonly TreeView _tree = new()
    {
        SelectionMode = SelectionMode.Single,
        Foreground = new SolidColorBrush(Color.FromRgb(220, 226, 234)),
    };
    private readonly TextBox _filter = new()
    {
        PlaceholderText = "Filter hierarchy",
        Margin = new Thickness(4, 4, 4, 2),
    };
    private readonly ComboBox _spaceFilter = AxisCombo("All spaces");
    private readonly ComboBox _layerFilter = AxisCombo("All layers");
    private readonly ComboBox _tagFilter = AxisCombo("All tags");
    private CadWorkspace _workspace = CadWorkspace.Cad;
    private bool _suppress;
    private bool _refreshing;
    private CadHierarchyNode? _model;
    private HashSet<Guid> _consumed = [];
    private readonly ObservableCollection<TreeViewItem> _roots = [];
    private string? _structureKey;

    public CadSceneTree(CadDocumentSession session)
    {
        _session = session;
        var axes = new StackPanel
        {
            Spacing = 2,
            Margin = new Thickness(4, 0, 4, 4),
            Children =
            {
                AxisRow("Space", _spaceFilter),
                AxisRow("Layer", _layerFilter),
                AxisRow("Tag", _tagFilter),
            },
        };
        var top = new StackPanel { Children = { _filter, axes } };
        var layout = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        layout.Children.Add(top);
        layout.Children.Add(_tree);
        Content = layout;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Stretch;
        _tree.MinHeight = 160;
        _tree.HorizontalAlignment = HorizontalAlignment.Stretch;
        _tree.VerticalAlignment = VerticalAlignment.Stretch;
        _filter.TextChanged += (_, _) => Refresh();
        _spaceFilter.SelectionChanged += OnAxisChanged;
        _layerFilter.SelectionChanged += OnAxisChanged;
        _tagFilter.SelectionChanged += OnAxisChanged;
        _tree.SelectionChanged += OnSelectionChanged;
        _session.Changed += Refresh;
        Refresh();
    }

    public CadSessionService? SessionService { get; set; }

    public CadWorkspace Workspace
    {
        get => _workspace;
        set
        {
            if (_workspace == value)
                return;
            _workspace = value;
            Refresh();
        }
    }

    public event Action<IReadOnlyList<Guid>>? EntitiesSelected;

    public event Action? RenameRequested;

    public void Refresh()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(Refresh);
            return;
        }

        if (_refreshing)
        {
            Dispatcher.UIThread.Post(Refresh, DispatcherPriority.Background);
            return;
        }

        _refreshing = true;
        _suppress = true;
        try
        {
            if (!ReferenceEquals(_tree.ItemsSource, _roots))
                _tree.ItemsSource = _roots;
            var key = StructureKey();
            if (key == _structureKey && _roots.Count > 0)
            {
                QueueSelect();
                return;
            }

            BindAxes();
            _consumed = CadConsumedOperands.Collect(_session.Document);
            ApplyClassificationFilter();
            var filter = _filter.Text?.Trim() ?? "";
            var allowed = FilteredIds();
            _model = CadDocumentHierarchy.Build(_session.Document);
            var expand = filter.Length > 0 || allowed is not null || _session.Document.Entities.Count <= 80;
            var items = _model.Children
                .Select(child => ToItem(child, filter, allowed, expand, depth: 0))
                .Where(item => item is not null)
                .Cast<TreeViewItem>()
                .ToList();
            _roots.Clear();
            foreach (var item in items)
                _roots.Add(item);
            _structureKey = key;
            QueueSelect();
        }
        catch (Exception ex)
        {
            _roots.Clear();
            _roots.Add(new TreeViewItem { Header = ex.Message });
            _structureKey = null;
            Dispatcher.UIThread.Post(() => _suppress = false, DispatcherPriority.Background);
        }
        finally
        {
            _refreshing = false;
        }
    }

    private string StructureKey()
    {
        var parts = new List<string>
        {
            _filter.Text?.Trim() ?? "",
            SelectedAxis(_spaceFilter, "All spaces") ?? "",
            SelectedAxis(_layerFilter, "All layers") ?? "",
            SelectedAxis(_tagFilter, "All tags") ?? "",
            _workspace.ToString(),
            _session.Document.Entities.Count.ToString(),
        };
        foreach (var entity in _session.Document.Entities)
        {
            parts.Add(entity.Id.ToString("N"));
            parts.Add(entity.Name ?? "");
            parts.Add(entity.Kind);
            parts.Add(entity.Visible ? "1" : "0");
            parts.Add(entity.ParentId?.ToString("N") ?? "");
        }

        foreach (var id in CadConsumedOperands.Collect(_session.Document).OrderBy(id => id))
            parts.Add("c:" + id.ToString("N"));
        return string.Join("|", parts);
    }

    private void QueueSelect()
    {
        var sid = _session.SelectedId;
        Dispatcher.UIThread.Post(() =>
        {
            _suppress = true;
            try
            {
                if (sid is { } id)
                    SelectByEntity(id);
                else
                    _tree.SelectedItem = null;
            }
            finally
            {
                Dispatcher.UIThread.Post(() => _suppress = false, DispatcherPriority.Background);
            }
        }, DispatcherPriority.Loaded);
    }

    private void BindAxes()
    {
        BindAxis(_spaceFilter, "All spaces", CadDocumentHierarchy.Spaces(_session.Document).Select(node => node.Name));
        BindAxis(_layerFilter, "All layers", CadDocumentHierarchy.Layers(_session.Document).Select(node => node.Name));
        BindAxis(_tagFilter, "All tags", CadDocumentHierarchy.Tags(_session.Document).Select(node => node.Name));
    }

    private static void BindAxis(ComboBox combo, string allLabel, IEnumerable<string> names)
    {
        var selected = combo.SelectedItem as string;
        var items = new List<string> { allLabel };
        items.AddRange(names);
        if (combo.ItemsSource is not IEnumerable<string> current || !current.SequenceEqual(items, StringComparer.Ordinal))
            combo.ItemsSource = items;
        combo.SelectedItem = selected is not null && items.Contains(selected) ? selected : allLabel;
        if (combo.SelectedItem is null)
            combo.SelectedIndex = 0;
    }

    private HashSet<Guid>? FilteredIds()
    {
        var filter = CurrentClassification();
        return filter is null ? null : CadClassificationQuery.SelectIds(_session.Document, filter);
    }

    private CadClassificationFilter? CurrentClassification()
    {
        var space = SelectedAxis(_spaceFilter, "All spaces");
        var layer = SelectedAxis(_layerFilter, "All layers");
        var tag = SelectedAxis(_tagFilter, "All tags");
        if (space is null && layer is null && tag is null)
            return null;

        var filter = new CadClassificationFilter();
        if (space is not null)
            filter.IncludeSpaceNames.Add(space);
        if (layer is not null)
            filter.IncludeLayerNames.Add(layer);
        if (tag is not null)
            filter.IncludeTags.Add(tag);
        return filter;
    }

    private void ApplyClassificationFilter()
    {
        var filter = CurrentClassification();
        var current = _session.Visibility.ClassificationFilter;
        if (SameFilter(filter, current))
            return;

        if (filter is null)
            _session.Visibility.ClearClassificationFilter();
        else
            _session.Visibility.SetClassificationFilter(_session.Document, filter);
    }

    private static bool SameFilter(CadClassificationFilter? left, CadClassificationFilter? right)
    {
        if (left is null || left.IsEmpty)
            return right is null || right.IsEmpty;
        if (right is null || right.IsEmpty)
            return false;
        return left.IncludeSpaceNames.SequenceEqual(right.IncludeSpaceNames, StringComparer.OrdinalIgnoreCase)
               && left.IncludeLayerNames.SequenceEqual(right.IncludeLayerNames, StringComparer.OrdinalIgnoreCase)
               && left.IncludeTags.SequenceEqual(right.IncludeTags, StringComparer.OrdinalIgnoreCase);
    }

    private void OnAxisChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppress)
            return;
        if (sender is ComboBox combo && combo.SelectedItem is null)
            return;
        if (ReferenceEquals(sender, _spaceFilter)
            && SelectedAxis(_spaceFilter, "All spaces") is { } spaceName)
        {
            var space = _session.Document.Entities.FirstOrDefault(entity =>
                string.Equals(entity.Kind, "space", StringComparison.OrdinalIgnoreCase)
                && string.Equals(entity.Name, spaceName, StringComparison.OrdinalIgnoreCase));
            if (space is not null)
            {
                _session.SelectEntities([space.Id]);
                EntitiesSelected?.Invoke([space.Id]);
                _session.Notify();
            }
        }

        Refresh();
    }

    private TreeViewItem? ToItem(CadHierarchyNode node, string filter, HashSet<Guid>? allowed, bool expand, int depth)
    {
        var children = node.Children
            .Select(child => ToItem(child, filter, allowed, expand, depth + 1))
            .Where(child => child is not null)
            .Cast<TreeViewItem>()
            .ToList();
        var entity = EntityOf(node);
        var displayName = DisplayName(node);
        var matchesFilter = filter.Length == 0
            || node.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
            || displayName.Contains(filter, StringComparison.OrdinalIgnoreCase)
            || node.Id.Contains(filter, StringComparison.OrdinalIgnoreCase)
            || (entity is not null && entity.Kind.Contains(filter, StringComparison.OrdinalIgnoreCase));
        var matchesAxis = allowed is null
            || node.EntityIds.Any(allowed.Contains)
            || (node.EntityId is { } id && allowed.Contains(id));
        if ((!matchesFilter || !matchesAxis) && children.Count == 0)
            return null;

        var count = node.EntityIds.Count;
        var label = count > 1 && node.Kind is not "entity" and not "part"
            ? $"{displayName}  ({count})"
            : EntityLabel(node, entity);
        var header = BuildHeader(node, label, entity);
        var item = new TreeViewItem
        {
            Header = header,
            Tag = node,
            IsExpanded = expand || depth == 0 || filter.Length > 0,
            ContextMenu = BuildContextMenu(node),
        };
        foreach (var child in children)
            item.Items.Add(child);
        return item;
    }

    private Control BuildHeader(CadHierarchyNode node, string label, CadEntity? entity)
    {
        var visible = NodeVisible(node);
        var mixed = NodeMixed(node);
        var operand = entity is not null && _consumed.Contains(entity.Id);
        var dot = new Button
        {
            Width = 14,
            Height = 14,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 6, 0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Content = new Border
            {
                Width = 9,
                Height = 9,
                CornerRadius = new CornerRadius(5),
                Background = mixed
                    ? new SolidColorBrush(Color.FromRgb(180, 150, 70))
                    : visible
                        ? new SolidColorBrush(Color.FromRgb(90, 190, 120))
                        : new SolidColorBrush(Color.FromRgb(70, 74, 82)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(160, 168, 180)),
                BorderThickness = new Thickness(1),
            },
        };
        ToolTip.SetTip(dot, visible ? "Hide" : "Show");
        dot.Click += (_, e) =>
        {
            ToggleVisible(node);
            e.Handled = true;
        };

        var text = new TextBlock
        {
            Text = label,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(Color.FromRgb(220, 226, 234)),
            Opacity = !visible ? 0.45 : operand ? 0.62 : 1,
        };
        var row = new DockPanel();
        DockPanel.SetDock(dot, Dock.Left);
        row.Children.Add(dot);
        row.Children.Add(text);
        row.DoubleTapped += (_, _) => BeginRename(node);
        if (operand)
            ToolTip.SetTip(row, "Consumed by a later feature. Select it to edit the source solid.");
        return row;
    }

    private CadEntity? EntityOf(CadHierarchyNode node) =>
        node.EntityId is { } id
            ? _session.Document.Entities.FirstOrDefault(entity => entity.Id == id)
            : null;

    private string EntityLabel(CadHierarchyNode node, CadEntity? entity)
    {
        if (entity is null || node.Kind is not "entity" and not "part")
            return DisplayName(node);
        var consumed = _consumed.Contains(entity.Id);
        return consumed
            ? $"{node.Name}  ·  {entity.Kind}  ·  operand"
            : $"{node.Name}  ·  {entity.Kind}";
    }

    private ContextMenu BuildContextMenu(CadHierarchyNode node)
    {
        var menu = new ContextMenu();
        menu.Items.Add(Menu("Isolate", () => RunOnNode(node, CadSessionActionIds.IsolateSubgraph)));
        menu.Items.Add(Menu("Frame", () =>
        {
            SelectNode(node);
            SessionService?.Execute(new CadCommandDto { ActionId = CadSessionActionIds.FrameSelection });
        }));
        menu.Items.Add(Menu(NodeVisible(node) ? "Hide" : "Show", () => ToggleVisible(node)));
        menu.Items.Add(Menu("Render selection", () =>
        {
            SelectNode(node);
            SessionService?.Execute(new CadCommandDto
            {
                ActionId = CadSessionActionIds.RenderStill,
                Kind = "software",
                Realization = "selection",
                Mode = "iso",
                Path = Path.Combine(Path.GetTempPath(), "cad-selection-still.png"),
            });
        }));
        menu.Items.Add(Menu("Rename", () => BeginRename(node)));
        menu.Items.Add(Menu("Delete", () =>
        {
            SelectNode(node);
            SessionService?.Execute(new CadCommandDto { ActionId = CadSessionActionIds.DeleteSelection });
        }));
        return menu;
    }

    private static MenuItem Menu(string header, Action action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => action();
        return item;
    }

    private void RunOnNode(CadHierarchyNode node, string actionId)
    {
        SelectNode(node);
        SessionService?.Execute(new CadCommandDto { ActionId = actionId, Mode = "local" });
    }

    private void ToggleVisible(CadHierarchyNode node)
    {
        var ids = NodeIds(node);
        if (ids.Count == 0)
            return;
        var hide = NodeVisible(node);
        SessionService?.Execute(new CadCommandDto
        {
            ActionId = hide ? CadSessionActionIds.Hide : CadSessionActionIds.Show,
            MemberIds = ids.ToArray(),
        });
    }

    private void BeginRename(CadHierarchyNode node)
    {
        SelectNode(node);
        RenameRequested?.Invoke();
    }

    private void SelectNode(CadHierarchyNode node)
    {
        var ids = NodeIds(node);
        if (ids.Count == 0)
            return;
        if (_session.SelectedIds.Count == ids.Count && ids.All(id => _session.SelectedIds.Contains(id)))
            return;
        _session.SelectEntities(ids);
        EntitiesSelected?.Invoke(ids);
        _session.Notify();
    }

    private bool NodeVisible(CadHierarchyNode node)
    {
        var ids = NodeIds(node);
        if (ids.Count == 0)
            return true;
        return ids.Any(id =>
        {
            var entity = _session.Document.Entities.FirstOrDefault(candidate => candidate.Id == id);
            return entity is null || entity.Visible;
        });
    }

    private bool NodeMixed(CadHierarchyNode node)
    {
        var ids = NodeIds(node);
        if (ids.Count <= 1)
            return false;
        var anyVisible = false;
        var anyHidden = false;
        foreach (var id in ids)
        {
            var entity = _session.Document.Entities.FirstOrDefault(candidate => candidate.Id == id);
            if (entity is null)
                continue;
            if (entity.Visible)
                anyVisible = true;
            else
                anyHidden = true;
            if (anyVisible && anyHidden)
                return true;
        }

        return false;
    }

    private static List<Guid> NodeIds(CadHierarchyNode node) =>
        node.EntityIds.Count > 0
            ? [.. node.EntityIds]
            : node.EntityId is { } id ? [id] : [];

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppress)
            return;
        if (_tree.SelectedItem is not TreeViewItem { Tag: CadHierarchyNode node })
            return;
        SelectNode(node);
    }

    private void SelectByEntity(Guid id)
    {
        foreach (var item in _roots)
        {
            if (Find(item, id) is { } hit)
            {
                item.IsExpanded = true;
                hit.IsSelected = true;
                _tree.SelectedItem = hit;
                hit.BringIntoView();
                return;
            }
        }
    }

    private static string DisplayName(CadHierarchyNode node) =>
        node.Name.Equals("Unplaced", StringComparison.OrdinalIgnoreCase) ? "Objects" : node.Name;

    private static TreeViewItem? Find(TreeViewItem item, Guid id)
    {
        if (item.Tag is CadHierarchyNode { EntityId: { } entityId } && entityId == id)
            return item;
        foreach (var child in item.Items)
        {
            if (child is TreeViewItem nested && Find(nested, id) is { } hit)
                return hit;
        }

        return null;
    }

    private static ComboBox AxisCombo(string allLabel) => new()
    {
        HorizontalAlignment = HorizontalAlignment.Stretch,
        ItemsSource = new[] { allLabel },
        SelectedIndex = 0,
    };

    private static Control AxisRow(string label, ComboBox combo)
    {
        var row = new DockPanel();
        var text = new TextBlock
        {
            Text = label,
            Width = 44,
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 11,
            Opacity = 0.7,
        };
        DockPanel.SetDock(text, Dock.Left);
        row.Children.Add(text);
        row.Children.Add(combo);
        return row;
    }

    private static string? SelectedAxis(ComboBox combo, string allLabel) =>
        combo.SelectedItem is string value && !string.Equals(value, allLabel, StringComparison.Ordinal)
            ? value
            : null;
}
