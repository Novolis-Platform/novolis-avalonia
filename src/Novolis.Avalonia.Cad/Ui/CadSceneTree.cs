using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Novolis.Avalonia.Cad.Core;
using Novolis.Avalonia.Cad.Session;
using Novolis.Avalonia.GraphicalProfile;
using Profile = Novolis.Avalonia.GraphicalProfile.GraphicalProfile;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Ui;

/// <summary>
/// Object Manager: ownership hierarchy, with space, layer, and tag as independent filters.
/// </summary>
public sealed class CadSceneTree : UserControl
{
    private readonly CadDocumentSession _session;
    private readonly CadSceneTreeSelection _queuedSelection;
    private readonly TreeView _tree = new()
    {
        SelectionMode = SelectionMode.Multiple,
    };
    private readonly TextBox _filter = new()
    {
        PlaceholderText = "Find objects",
        FontSize = 11,
        MinHeight = 22,
        Margin = new Thickness(2, 2, 2, 2),
        Name = "cad.studio.sceneTree.find",
    };
    private readonly Button _spaceHit = new()
    {
        IsVisible = false,
        FontSize = 11,
        MinHeight = 22,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        Margin = new Thickness(2, 0, 2, 2),
        Name = "cad.studio.sceneTree.isolateSpace",
    };
    private readonly AutoCompleteBox _spaceFilter = AxisBox("Spaces", "Type a space");
    private readonly AutoCompleteBox _layerFilter = AxisBox("Layers", "Type a layer");
    private readonly AutoCompleteBox _tagFilter = AxisBox("Tags", "Type a tag");
    private CadWorkspace _workspace = CadWorkspace.Cad;
    private bool _suppress;
    private bool _refreshing;
    private CadHierarchyNode? _model;
    private HashSet<Guid> _consumed = [];
    private Dictionary<Guid, CadEntity> _byId = [];
    private readonly ObservableCollection<TreeViewItem> _roots = [];
    private readonly Dictionary<TreeViewItem, int> _shown = [];
    private readonly Dictionary<TreeViewItem, int> _depth = [];
    private readonly Dictionary<CadHierarchyNode, bool> _visibleCache = [];
    private int? _structureKey;
    private CadDocument? _structureDocument;
    private int _structureEntityCount;
    private string? _structureModified;
    private string _structureRegistry = "";
    private int _structureInstanceCount;
    private string _structureFilter = "";
    private string _structureSpace = "";
    private string _structureLayer = "";
    private string _structureTag = "";
    private CadWorkspace _structureWorkspace;
    private string _activeFilter = "";
    private HashSet<Guid>? _allowed;
    private bool _expandMatches;
    private readonly DispatcherTimer _filterDelay = new() { Interval = TimeSpan.FromMilliseconds(160) };
    private readonly Grid _axes;
    private readonly Button _clearFilters = Tool("Clear", "cad.studio.sceneTree.clearFilters");
    private readonly Button _groupBtn = Tool("Group", "cad.studio.sceneTree.group");
    private readonly Button _ungroupBtn = Tool("Ungroup", "cad.studio.sceneTree.ungroup");
    private readonly Button _outBtn = Tool("Move out", "cad.studio.sceneTree.out");
    private readonly Button _upBtn = Tool("Up", "cad.studio.sceneTree.up");
    private readonly Button _downBtn = Tool("Down", "cad.studio.sceneTree.down");
    private readonly Button _branchBtn = Tool("Branch", "cad.studio.sceneTree.branch");
    private readonly Button _branchUp = Tool("↑", "cad.studio.sceneTree.branchUp");
    private readonly TextBlock _branchPath = new()
    {
        FontSize = 11,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(4, 0, 4, 0),
        Name = "cad.studio.sceneTree.branchPath",
    };
    private readonly DockPanel _branchBar = new() { IsVisible = false, Margin = new Thickness(2, 0, 2, 2) };
    private Guid? _branchId;
    private Guid? _dragId;
    private PointerPressedEventArgs? _press;
    private Point _pressPoint;
    private TreeViewItem? _dropItem;
    private const int ChildPageSize = 64;

    internal static bool DefaultExpanded(int depth, bool expandMatches, int matchingChildren) =>
        depth == 0 || (expandMatches && matchingChildren is > 0 and <= ChildPageSize);

    internal static int StructureFingerprint(CadDocument document)
    {
        var hash = new HashCode();
        hash.Add(document.Entities.Count);
        if (document.Properties is not null
            && document.Properties.TryGetValue(CadSemanticRegistry.DocumentPropertyKey, out var registry))
            hash.Add(registry.GetRawText());
        foreach (var instance in document.Instances ?? [])
        {
            hash.Add(instance.Id);
            hash.Add(instance.Name);
            hash.Add(instance.DefinitionId);
        }

        return hash.ToHashCode();
    }

    public CadSceneTree(CadDocumentSession session)
    {
        _session = session;
        _queuedSelection = new CadSceneTreeSelection(
            () => _session.SelectedId
                ?? (_session.SelectedGroupIds.Count > 0 ? _session.SelectedGroupIds[0] : null),
            () => _session.SelectedGroupName,
            RevealEntity,
            () => _tree.SelectedItem = null);
        _axes = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*,*"),
            Margin = new Thickness(0, 0, 4, 0),
            IsVisible = true,
        };
        Grid.SetColumn(_spaceFilter, 0);
        Grid.SetColumn(_layerFilter, 1);
        Grid.SetColumn(_tagFilter, 2);
        _layerFilter.Margin = new Thickness(4, 0, 0, 0);
        _tagFilter.Margin = new Thickness(4, 0, 0, 0);
        _axes.Children.Add(_spaceFilter);
        _axes.Children.Add(_layerFilter);
        _axes.Children.Add(_tagFilter);
        var tools = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(2, 0, 2, 2),
            Children = { _groupBtn, _ungroupBtn, _outBtn, _upBtn, _downBtn, _branchBtn },
        };
        DockPanel.SetDock(_branchUp, Dock.Left);
        _branchBar.Children.Add(_branchUp);
        _branchBar.Children.Add(_branchPath);
        var filters = new DockPanel { Margin = new Thickness(2, 0, 2, 4) };
        DockPanel.SetDock(_clearFilters, Dock.Right);
        filters.Children.Add(_clearFilters);
        filters.Children.Add(_axes);
        var top = new StackPanel { Children = { _filter, _spaceHit, tools, _branchBar, filters } };
        var layout = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*"),
            ClipToBounds = true,
        };
        Grid.SetRow(top, 0);
        Grid.SetRow(_tree, 1);
        layout.Children.Add(top);
        layout.Children.Add(_tree);
        Content = layout;
        ClipToBounds = true;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Stretch;
        GraphicalProfileBinding.Bind(_tree, TreeView.ForegroundProperty, Profile.TextResourceKey);
        _tree.Name = "cad.studio.sceneTree";
        _tree.MinHeight = 0;
        _tree.ClipToBounds = true;
        _tree.HorizontalAlignment = HorizontalAlignment.Stretch;
        _tree.VerticalAlignment = VerticalAlignment.Stretch;
        DragDrop.SetAllowDrop(_tree, true);
        _tree.AddHandler(DragDrop.DragOverEvent, OnDragOver);
        _tree.AddHandler(DragDrop.DropEvent, OnDrop);
        ToolTip.SetTip(_clearFilters, "Clear space, layer, and tag filters");
        ToolTip.SetTip(_groupBtn, "Group the selection");
        ToolTip.SetTip(_ungroupBtn, "Ungroup the selected group");
        ToolTip.SetTip(_outBtn, "Move the selection out of its parent");
        ToolTip.SetTip(_upBtn, "Move the selection up among siblings");
        ToolTip.SetTip(_downBtn, "Move the selection down among siblings");
        ToolTip.SetTip(_branchBtn, "Show only this branch of the hierarchy");
        _clearFilters.Click += (_, _) => ClearAxisFilters();
        _groupBtn.Click += (_, _) => Run(CadSessionActionIds.Group);
        _ungroupBtn.Click += (_, _) => Run(CadSessionActionIds.Ungroup);
        _outBtn.Click += (_, _) => Run(CadSessionActionIds.MoveOut);
        _upBtn.Click += (_, _) => MoveSibling(before: true);
        _downBtn.Click += (_, _) => MoveSibling(before: false);
        _branchBtn.Click += (_, _) => ShowBranch();
        _branchUp.Click += (_, _) => LeaveBranch();
        _filterDelay.Tick += (_, _) =>
        {
            _filterDelay.Stop();
            Refresh();
        };
        _filter.TextChanged += (_, _) =>
        {
            _filterDelay.Stop();
            _filterDelay.Start();
        };
        _spaceHit.Click += (_, _) => IsolateMatchedSpace();
        _spaceFilter.Name = "cad.studio.sceneTree.space";
        _layerFilter.Name = "cad.studio.sceneTree.layer";
        _tagFilter.Name = "cad.studio.sceneTree.tag";
        _spaceFilter.SelectionChanged += OnAxisChanged;
        _layerFilter.SelectionChanged += OnAxisChanged;
        _tagFilter.SelectionChanged += OnAxisChanged;
        _spaceFilter.LostFocus += OnAxisLostFocus;
        _layerFilter.LostFocus += OnAxisLostFocus;
        _tagFilter.LostFocus += OnAxisLostFocus;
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

    internal Guid? SelectedTreeEntityId =>
        _tree.SelectedItem is TreeViewItem { Tag: CadHierarchyNode node } ? node.EntityId : null;

    internal void RevealSelectionNow()
    {
        _suppress = true;
        try
        {
            _queuedSelection.ApplyCurrent();
        }
        finally
        {
            _suppress = false;
        }
    }

    internal bool IsTreeExpandedTo(Guid id)
    {
        if (_model is null)
            return false;
        var path = new List<CadHierarchyNode>();
        if (!FindPath(_model, id, path))
            return false;
        var view = BranchRoot(_model);
        var start = path.FindIndex(node => ReferenceEquals(node, view));
        if (start < 0)
            return false;
        TreeViewItem? current = _roots.FirstOrDefault(root => ReferenceEquals(root.Tag, view));
        if (current is null)
            return false;
        for (var i = start; i < path.Count - 1; i++)
        {
            if (!current.IsExpanded)
                return false;
            current = FindChild(current, path[i + 1]);
            if (current is null)
                return false;
        }

        return current.Tag is CadHierarchyNode selected && selected.EntityId == id;
    }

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
            IndexEntities();
            _consumed = CadConsumedOperands.Collect(_session.Document);
            ApplyClassificationFilter();
            var typed = _filter.Text?.Trim() ?? "";
            UpdateSpaceHit(typed);
            _activeFilter = _spaceHit.IsVisible ? "" : typed;
            _allowed = FilteredIds();
            _model = CadDocumentHierarchy.Build(_session.Document);
            _expandMatches = _activeFilter.Length > 0 || _allowed is not null;
            _visibleCache.Clear();
            _shown.Clear();
            _depth.Clear();
            _roots.Clear();
            var view = BranchRoot(_model);
            UpdateBranchBar(view);
            if (ToItem(view, depth: 0) is { } root)
            {
                root.IsExpanded = true;
                _roots.Add(root);
            }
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

    private int StructureKey()
    {
        var filter = _filter.Text?.Trim() ?? "";
        var space = SelectedAxis(_spaceFilter, "Spaces") ?? "";
        var layer = SelectedAxis(_layerFilter, "Layers") ?? "";
        var tag = SelectedAxis(_tagFilter, "Tags") ?? "";
        var document = _session.Document;
        var registryText = document.Properties is not null
            && document.Properties.TryGetValue(CadSemanticRegistry.DocumentPropertyKey, out var registry)
            ? registry.GetRawText()
            : "";
        var instanceCount = document.Instances?.Count ?? 0;
        if (_structureKey is { } cached
            && ReferenceEquals(_structureDocument, document)
            && _structureEntityCount == document.Entities.Count
            && string.Equals(_structureModified, document.ModifiedAt, StringComparison.Ordinal)
            && string.Equals(_structureRegistry, registryText, StringComparison.Ordinal)
            && _structureInstanceCount == instanceCount
            && string.Equals(_structureFilter, filter, StringComparison.Ordinal)
            && string.Equals(_structureSpace, space, StringComparison.Ordinal)
            && string.Equals(_structureLayer, layer, StringComparison.Ordinal)
            && string.Equals(_structureTag, tag, StringComparison.Ordinal)
            && _structureWorkspace == _workspace)
            return cached;

        var hash = new HashCode();
        hash.Add(filter);
        hash.Add(space);
        hash.Add(layer);
        hash.Add(tag);
        hash.Add(_workspace);
        hash.Add(_branchId);
        hash.Add(document.Entities.Count);
        foreach (var entity in document.Entities)
        {
            hash.Add(entity.Id);
            hash.Add(entity.Name);
            hash.Add(entity.Kind);
            hash.Add(entity.Visible);
            hash.Add(CadEntityOwnership.ParentOf(entity));
            hash.Add(entity.Order);
        }

        hash.Add(registryText);
        foreach (var instance in document.Instances ?? [])
        {
            hash.Add(instance.Id);
            hash.Add(instance.Name);
            hash.Add(instance.DefinitionId);
        }

        foreach (var id in CadConsumedOperands.Collect(document).OrderBy(id => id))
            hash.Add(id);
        var key = hash.ToHashCode();
        _structureDocument = document;
        _structureEntityCount = document.Entities.Count;
        _structureModified = document.ModifiedAt;
        _structureRegistry = registryText;
        _structureInstanceCount = instanceCount;
        _structureFilter = filter;
        _structureSpace = space;
        _structureLayer = layer;
        _structureTag = tag;
        _structureWorkspace = _workspace;
        return key;
    }

    private void IndexEntities()
    {
        _byId = new Dictionary<Guid, CadEntity>(_session.Document.Entities.Count);
        foreach (var entity in _session.Document.Entities)
            _byId[entity.Id] = entity;
    }

    private void QueueSelect()
    {
        Dispatcher.UIThread.Post(() =>
        {
            _suppress = true;
            try
            {
                _queuedSelection.ApplyCurrent();
            }
            finally
            {
                Dispatcher.UIThread.Post(() => _suppress = false, DispatcherPriority.Background);
            }
        }, DispatcherPriority.Loaded);
    }

    private void BindAxes()
    {
        BindAxis(_spaceFilter, "Spaces", CadClassificationAxes.ManagerSpaces(_session.Document).Select(node => node.Name));
        BindAxis(_layerFilter, "Layers", CadDocumentHierarchy.Layers(_session.Document).Select(node => node.Name));
        BindAxis(_tagFilter, "Tags", CadClassificationAxes.ManagerTags(_session.Document).Select(node => node.Name));
    }

    private void ClearAxisFilters()
    {
        _spaceFilter.Text = "Spaces";
        _layerFilter.Text = "Layers";
        _tagFilter.Text = "Tags";
        Refresh();
    }

    private static void BindAxis(AutoCompleteBox box, string allLabel, IEnumerable<string> names)
    {
        var selected = SelectedAxis(box, allLabel);
        var items = new List<string> { allLabel };
        items.AddRange(names.Where(name => !string.IsNullOrWhiteSpace(name)).Distinct(StringComparer.OrdinalIgnoreCase));
        if (box.ItemsSource is not IEnumerable<string> current || !current.SequenceEqual(items, StringComparer.Ordinal))
            box.ItemsSource = items;
        var next = selected is not null && items.Contains(selected, StringComparer.OrdinalIgnoreCase) ? selected : allLabel;
        if (!string.Equals(box.Text, next, StringComparison.Ordinal))
            box.Text = next;
    }

    private HashSet<Guid>? FilteredIds()
    {
        var filter = CurrentClassification();
        return filter is null ? null : CadClassificationQuery.SelectIds(_session.Document, filter);
    }

    private CadClassificationFilter? CurrentClassification()
    {
        var space = SelectedAxis(_spaceFilter, "Spaces");
        var layer = SelectedAxis(_layerFilter, "Layers");
        var tag = SelectedAxis(_tagFilter, "Tags");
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
        ApplyAxisChange(sender);
    }

    private void OnAxisLostFocus(object? sender, RoutedEventArgs e)
    {
        if (_suppress)
            return;
        ApplyAxisChange(sender);
    }

    private void ApplyAxisChange(object? sender)
    {
        if (ReferenceEquals(sender, _spaceFilter)
            && SelectedAxis(_spaceFilter, "Spaces") is { } spaceName)
        {
            var space = _session.Document.Entities.FirstOrDefault(entity =>
                string.Equals(entity.Kind, "space", StringComparison.OrdinalIgnoreCase)
                && string.Equals(entity.Name, spaceName, StringComparison.OrdinalIgnoreCase));
            if (space is not null)
            {
                _session.SelectEntities([space.Id]);
                EntitiesSelected?.Invoke([space.Id]);
            }
        }

        Refresh();
    }

    private TreeViewItem? ToItem(CadHierarchyNode node, int depth)
    {
        if (!NodeOrDescendantVisible(node))
            return null;

        var entity = EntityOf(node);
        var displayName = DisplayName(node);
        var count = node.EntityIds.Count;
        var label = count > 1 && node.Kind is not "entity" and not "part"
            ? $"{displayName}  ({count})"
            : EntityLabel(node, entity);
        var item = new TreeViewItem
        {
            Header = BuildHeader(node, label, entity),
            Tag = node,
            Name = entity is null ? null : $"cad.studio.tree.{entity.Id:N}",
            IsExpanded = DefaultExpanded(depth, _expandMatches, MatchingChildren(node).Count),
        };
        _depth[item] = depth;
        item.ContextRequested += (_, _) => item.ContextMenu ??= BuildContextMenu(node);
        DragDrop.SetAllowDrop(item, true);
        if (entity is not null)
        {
            item.PointerPressed += (_, e) => OnRowPointerPressed(item, entity.Id, e);
            item.PointerMoved += async (_, e) => await OnRowPointerMoved(item, entity.Id, e);
        }

        if (MatchingChildren(node).Count > 0)
        {
            item.Items.Add(Placeholder());
            item.Expanded += OnItemExpanded;
            if (item.IsExpanded)
                EnsureChildren(item);
        }

        return item;
    }

    private void OnItemExpanded(object? sender, RoutedEventArgs e)
    {
        if (sender is TreeViewItem item)
            EnsureChildren(item);
    }

    private void EnsureChildren(TreeViewItem item)
    {
        if (item.Tag is not CadHierarchyNode node)
            return;
        if (item.Items.Count == 1 && item.Items[0] is TreeViewItem { Tag: PlaceholderMarker })
            item.Items.Clear();
        else if (_shown.ContainsKey(item))
            return;

        LoadPage(item, node, 0, _depth.GetValueOrDefault(item));
    }

    private void LoadPage(TreeViewItem parent, CadHierarchyNode node, int start, int depth)
    {
        var children = MatchingChildren(node);
        var end = System.Math.Min(children.Count, start + ChildPageSize);
        for (var i = start; i < end; i++)
        {
            if (ToItem(children[i], depth + 1) is { } child)
                parent.Items.Add(child);
        }

        _shown[parent] = end;
        if (end < children.Count)
            parent.Items.Add(MoreItem(node, end, children.Count - end));
    }

    private void LoadMore(TreeViewItem more)
    {
        if (more.Tag is not MoreMarker marker || more.Parent is not TreeViewItem parent)
            return;
        parent.Items.Remove(more);
        LoadPage(parent, marker.Node, marker.Start, _depth.GetValueOrDefault(parent));
    }

    private List<CadHierarchyNode> MatchingChildren(CadHierarchyNode node) =>
        node.Children.Where(NodeOrDescendantVisible).ToList();

    private bool NodeOrDescendantVisible(CadHierarchyNode node)
    {
        if (_visibleCache.TryGetValue(node, out var cached))
            return cached;

        var visible = NodeSelfVisible(node);
        if (!visible)
        {
            foreach (var child in node.Children)
            {
                if (NodeOrDescendantVisible(child))
                {
                    visible = true;
                    break;
                }
            }
        }

        _visibleCache[node] = visible;
        return visible;
    }

    private bool NodeSelfVisible(CadHierarchyNode node)
    {
        var entity = EntityOf(node);
        var displayName = DisplayName(node);
        var matchesFilter = _activeFilter.Length == 0
            || node.Name.Contains(_activeFilter, StringComparison.OrdinalIgnoreCase)
            || displayName.Contains(_activeFilter, StringComparison.OrdinalIgnoreCase)
            || node.Id.Contains(_activeFilter, StringComparison.OrdinalIgnoreCase)
            || (entity is not null && entity.Kind.Contains(_activeFilter, StringComparison.OrdinalIgnoreCase));
        var matchesAxis = _allowed is null
            || node.EntityIds.Any(_allowed.Contains)
            || (node.EntityId is { } id && _allowed.Contains(id));
        return matchesFilter && matchesAxis;
    }

    private static TreeViewItem Placeholder() => new()
    {
        Header = "",
        Tag = PlaceholderMarker.Instance,
        IsVisible = false,
    };

    private TreeViewItem MoreItem(CadHierarchyNode node, int start, int remaining)
    {
        var item = new TreeViewItem
        {
            Header = $"More ({remaining})",
            Tag = new MoreMarker(node, start),
        };
        item.PointerPressed += (_, _) => LoadMore(item);
        return item;
    }

    private sealed class PlaceholderMarker
    {
        public static readonly PlaceholderMarker Instance = new();
    }

    private sealed record MoreMarker(CadHierarchyNode Node, int Start);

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
            ToggleVisible(node);
            e.Handled = true;
        };

        var text = new TextBlock
        {
            Text = label,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = Profile.TextBrush,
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
        node.EntityId is { } id && _byId.TryGetValue(id, out var entity) ? entity : null;

    private string EntityLabel(CadHierarchyNode node, CadEntity? entity)
    {
        if (entity is null || node.Kind is not "entity" and not "part")
            return DisplayName(node);
        var consumed = _consumed.Contains(entity.Id);
        var name = DisplayName(node);
        return consumed
            ? $"{name}  ·  {entity.Kind}  ·  operand"
            : $"{name}  ·  {entity.Kind}";
    }

    private void UpdateSpaceHit(string filter)
    {
        var axis = SelectedAxis(_spaceFilter, "Spaces");
        var matches = CadDocumentHierarchy.Spaces(_session.Document)
            .Where(node =>
                axis is not null
                    ? string.Equals(node.Name, axis, StringComparison.OrdinalIgnoreCase)
                    : filter.Length >= 2 && node.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (matches.Count != 1)
        {
            _spaceHit.IsVisible = false;
            return;
        }

        _spaceHit.Content = $"Isolate space {matches[0].Name}";
        _spaceHit.Tag = matches[0].Name;
        _spaceHit.IsVisible = true;
    }

    private void IsolateMatchedSpace()
    {
        if (_spaceHit.Tag is not string name)
            return;
        var space = _session.Document.Entities.FirstOrDefault(entity =>
            string.Equals(entity.Kind, "space", StringComparison.OrdinalIgnoreCase)
            && string.Equals(entity.Name, name, StringComparison.OrdinalIgnoreCase));
        if (space is not null)
        {
            _session.SelectEntities([space.Id]);
            EntitiesSelected?.Invoke([space.Id]);
        }

        SessionService?.Execute(new CadCommandDto
        {
            ActionId = CadSessionActionIds.IsolateSpace,
            Kind = name,
            Mode = "local",
        });
    }

    private static string Readable(string name)
    {
        var text = name.Trim();
        if (text.StartsWith("outfit-", StringComparison.OrdinalIgnoreCase))
            text = text[7..];
        if (text.StartsWith("plinth-outfit-", StringComparison.OrdinalIgnoreCase))
            text = text[14..];
        var dash = text.IndexOf('-');
        if (dash > 0 && text[..dash].All(ch => char.IsUpper(ch) || char.IsDigit(ch)))
            text = text[(dash + 1)..];
        text = text.Replace('-', ' ').Replace('_', ' ');
        text = ReplaceWord(text, "deck sandwich", "plate");
        text = ReplaceWord(text, "sandwich", "plate");
        text = ReplaceWord(text, "deck", "");
        text = StripCountSuffix(text);
        return CollapseSpaces(text);
    }

    private static string StripCountSuffix(string text)
    {
        var open = text.LastIndexOf('(');
        if (open <= 0 || !text.EndsWith(')'))
            return text;
        var inner = text[(open + 1)..^1];
        return inner.All(char.IsDigit) ? text[..open].TrimEnd() : text;
    }

    private static string ReplaceWord(string text, string word, string replacement)
    {
        var start = 0;
        while (start < text.Length)
        {
            var index = text.IndexOf(word, start, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
                break;
            var before = index == 0 || !char.IsLetterOrDigit(text[index - 1]);
            var after = index + word.Length >= text.Length || !char.IsLetterOrDigit(text[index + word.Length]);
            if (before && after)
            {
                text = text[..index] + replacement + text[(index + word.Length)..];
                start = index + replacement.Length;
                continue;
            }

            start = index + word.Length;
        }

        return text;
    }

    private static string CollapseSpaces(string text)
    {
        while (text.Contains("  ", StringComparison.Ordinal))
            text = text.Replace("  ", " ", StringComparison.Ordinal);
        return text.Trim();
    }

    private ContextMenu BuildContextMenu(CadHierarchyNode node)
    {
        var menu = new ContextMenu();
        menu.Items.Add(Menu("Isolate", () => RunOnNode(node, CadSessionActionIds.IsolateSubgraph)));
        menu.Items.Add(Menu("Frame", () =>
        {
            SelectNode(node, members: node.EntityId is not null);
            SessionService?.Execute(new CadCommandDto { ActionId = CadSessionActionIds.FrameSelection });
        }));
        menu.Items.Add(Menu("Select children", () =>
        {
            SelectNode(node, members: false);
            Run(CadSessionActionIds.SelectChildren);
        }));
        menu.Items.Add(Menu("Show this branch", () =>
        {
            SelectNode(node, members: false);
            ShowBranch();
        }));
        menu.Items.Add(Menu("Group", () =>
        {
            SelectNode(node, members: node.EntityId is null);
            Run(CadSessionActionIds.Group);
        }));
        menu.Items.Add(Menu("Ungroup", () =>
        {
            SelectNode(node, members: false);
            Run(CadSessionActionIds.Ungroup);
        }));
        menu.Items.Add(Menu("Move out", () =>
        {
            SelectNode(node, members: false);
            Run(CadSessionActionIds.MoveOut);
        }));
        menu.Items.Add(Menu(NodeVisible(node) ? "Hide" : "Show", () => ToggleVisible(node)));
        menu.Items.Add(Menu("Render selection", () =>
        {
            SelectNode(node, members: true);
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
            SelectNode(node, members: true);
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
        SelectNode(node, members: node.EntityId is not null);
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
        SelectNode(node, members: false);
        RenameRequested?.Invoke();
    }

    private void SelectNode(CadHierarchyNode node, bool members)
    {
        if (!members && node.EntityId is null)
        {
            var groupIds = NodeIds(node);
            if (groupIds.Count == 0)
                return;
            if (string.Equals(_session.SelectedGroupName, DisplayName(node), StringComparison.Ordinal)
                && _session.SelectedGroupIds.Count == groupIds.Count)
                return;
            _session.SelectGroup(DisplayName(node), groupIds);
            EntitiesSelected?.Invoke([]);
            SessionService?.Execute(new CadCommandDto { ActionId = CadSessionActionIds.FrameSelection });
            return;
        }

        var ids = members ? NodeIds(node) : ClickIds(node);
        if (ids.Count == 0)
            return;
        if (_session.SelectedIds.Count == ids.Count && ids.All(_session.IsSelected))
            return;
        _session.SelectEntities(ids);
        EntitiesSelected?.Invoke(ids);
    }

    private static List<Guid> ClickIds(CadHierarchyNode node) =>
        node.EntityId is { } id ? [id] : [];

    private bool NodeVisible(CadHierarchyNode node)
    {
        var ids = NodeIds(node);
        if (ids.Count == 0)
            return true;
        return ids.Any(id =>
        {
            return !_byId.TryGetValue(id, out var entity) || entity.Visible;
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
            if (!_byId.TryGetValue(id, out var entity))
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
        if (_tree.SelectedItem is TreeViewItem { Tag: MoreMarker })
        {
            if (_tree.SelectedItem is TreeViewItem more)
                LoadMore(more);
            return;
        }

        var nodes = _tree.SelectedItems?
            .OfType<TreeViewItem>()
            .Select(item => item.Tag)
            .OfType<CadHierarchyNode>()
            .ToList() ?? [];
        if (nodes.Count == 0)
            return;
        if (nodes.Count == 1)
        {
            SelectNode(nodes[0], members: false);
            return;
        }

        var ids = nodes.SelectMany(ClickIds).Distinct().ToList();
        if (ids.Count == 0)
            return;
        _session.SelectEntities(ids);
        EntitiesSelected?.Invoke(ids);
    }

    private void RevealEntity(Guid id)
    {
        if (_model is null)
            return;

        if (_branchId is { } branchId)
        {
            var branch = FindNode(_model, branchId) ?? _model;
            if (!ContainsEntity(branch, id))
            {
                _branchId = null;
                _structureKey = null;
                Refresh();
                return;
            }
        }

        var path = new List<CadHierarchyNode>();
        if (!FindPath(_model, id, path))
            return;

        var view = BranchRoot(_model);
        var start = path.FindIndex(node => ReferenceEquals(node, view));
        if (start < 0)
            return;

        TreeViewItem? current = null;
        foreach (var root in _roots)
        {
            if (ReferenceEquals(root.Tag, view))
            {
                current = root;
                break;
            }
        }

        if (current is null)
            return;

        for (var i = start; i < path.Count; i++)
        {
            if (!ReferenceEquals(current.Tag, path[i]))
                return;
            if (i == path.Count - 1)
                break;

            current.IsExpanded = true;
            EnsureChildren(current);
            var next = FindChild(current, path[i + 1]);
            if (next is null)
                return;
            current = next;
        }

        current.IsSelected = true;
        _tree.SelectedItem = current;
        current.BringIntoView();
        Dispatcher.UIThread.Post(current.BringIntoView, DispatcherPriority.Loaded);
    }

    private static bool ContainsEntity(CadHierarchyNode node, Guid id) =>
        node.EntityId == id || node.EntityIds.Contains(id) || node.Children.Any(child => ContainsEntity(child, id));

    private static bool FindPath(CadHierarchyNode node, Guid id, List<CadHierarchyNode> path)
    {
        path.Add(node);
        if (node.EntityId == id)
            return true;
        foreach (var child in node.Children)
        {
            if (FindPath(child, id, path))
                return true;
        }

        if (node.EntityId is null && node.Children.Count == 0 && node.EntityIds.Contains(id))
            return true;

        path.RemoveAt(path.Count - 1);
        return false;
    }

    private TreeViewItem? FindChild(TreeViewItem parent, CadHierarchyNode node)
    {
        foreach (var child in parent.Items)
        {
            if (child is TreeViewItem item && ReferenceEquals(item.Tag, node))
                return item;
        }

        if (parent.Items.OfType<TreeViewItem>().LastOrDefault()?.Tag is MoreMarker)
        {
            var more = parent.Items.OfType<TreeViewItem>().Last();
            LoadMore(more);
            return FindChild(parent, node);
        }

        return null;
    }

    private static string DisplayName(CadHierarchyNode node) =>
        node.Kind is "document" or "assembly" or "part" or "group"
            ? node.Name
            : Readable(node.Name);

    private static AutoCompleteBox AxisBox(string allLabel, string watermark) => new()
    {
        HorizontalAlignment = HorizontalAlignment.Stretch,
        FontSize = 11,
        MinHeight = 22,
        FilterMode = AutoCompleteFilterMode.Contains,
        MinimumPrefixLength = 0,
        PlaceholderText = watermark,
        ItemsSource = new[] { allLabel },
        Text = allLabel,
    };

    private static string? SelectedAxis(AutoCompleteBox box, string allLabel)
    {
        var value = box.SelectedItem as string ?? box.Text?.Trim();
        if (string.IsNullOrWhiteSpace(value) || string.Equals(value, allLabel, StringComparison.OrdinalIgnoreCase))
            return null;
        return value;
    }

    private static Button Tool(string label, string name) => new()
    {
        Content = label,
        FontSize = 11,
        MinHeight = 22,
        Padding = new Thickness(6, 1),
        Margin = new Thickness(1),
        Name = name,
    };

    private void Run(string actionId) =>
        SessionService?.Execute(new CadCommandDto { ActionId = actionId });

    private void MoveSibling(bool before)
    {
        if (_session.SelectedId is not { } id)
            return;
        var entity = _session.Document.Entities.FirstOrDefault(candidate => candidate.Id == id);
        if (entity is null)
            return;
        var siblings = CadHierarchyEdit.Siblings(_session.Document, CadEntityOwnership.ParentOf(entity));
        var index = siblings.ToList().FindIndex(candidate => candidate.Id == id);
        if (index < 0)
            return;
        if (before)
        {
            if (index == 0)
                return;
            SessionService?.Execute(new CadCommandDto
            {
                ActionId = CadSessionActionIds.Reorder,
                MemberIds = [id],
                TargetId = siblings[index - 1].Id,
                Mode = "before",
            });
            return;
        }

        if (index + 1 >= siblings.Count)
            return;
        SessionService?.Execute(new CadCommandDto
        {
            ActionId = CadSessionActionIds.Reorder,
            MemberIds = [id],
            TargetId = siblings[index + 1].Id,
            Mode = "after",
        });
    }

    private void ShowBranch()
    {
        if (_session.SelectedId is not { } id)
            return;
        _branchId = id;
        _structureKey = null;
        Refresh();
    }

    private void LeaveBranch()
    {
        if (_branchId is not { } id)
            return;
        var entity = _session.Document.Entities.FirstOrDefault(candidate => candidate.Id == id);
        _branchId = entity is null ? null : CadEntityOwnership.ParentOf(entity);
        _structureKey = null;
        Refresh();
    }

    private CadHierarchyNode BranchRoot(CadHierarchyNode model)
    {
        if (_branchId is not { } id)
            return model;
        return FindNode(model, id) ?? model;
    }

    private void UpdateBranchBar(CadHierarchyNode view)
    {
        _branchBar.IsVisible = _branchId is not null;
        _branchPath.Text = _branchId is null ? "" : DisplayName(view);
    }

    private static CadHierarchyNode? FindNode(CadHierarchyNode node, Guid id)
    {
        if (node.EntityId == id)
            return node;
        foreach (var child in node.Children)
        {
            if (FindNode(child, id) is { } match)
                return match;
        }

        return null;
    }

    private void OnRowPointerPressed(TreeViewItem item, Guid id, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(item).Properties.IsLeftButtonPressed)
            return;
        _dragId = id;
        _press = e;
        _pressPoint = e.GetPosition(item);
    }

    private async Task OnRowPointerMoved(TreeViewItem item, Guid id, PointerEventArgs e)
    {
        if (_dragId != id || _press is null || !e.GetCurrentPoint(item).Properties.IsLeftButtonPressed)
            return;
        var point = e.GetPosition(item);
        if (System.Math.Abs(point.X - _pressPoint.X) < 4 && System.Math.Abs(point.Y - _pressPoint.Y) < 4)
            return;
        var data = new DataTransfer();
        data.Add(DataTransferItem.CreateText(id.ToString()));
        var press = _press;
        _press = null;
        await DragDrop.DoDragDropAsync(press, data, DragDropEffects.Move);
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = _dragId is null ? DragDropEffects.None : DragDropEffects.Move;
        HighlightDrop(FindDropItem(e.Source as Control), e);
        e.Handled = true;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        ClearDropHighlight();
        var source = _dragId;
        if (source is null && e.DataTransfer.TryGetText() is { } text && Guid.TryParse(text, out var parsed))
            source = parsed;
        _dragId = null;
        if (source is not { } moving)
            return;

        var targetItem = FindDropItem(e.Source as Control);
        var target = targetItem?.Tag as CadHierarchyNode;
        var ids = _session.SelectedIds.Contains(moving) && _session.SelectedIds.Count > 1
            ? _session.SelectedIds.ToArray()
            : [moving];
        if (target is null || target.Kind is "document" || target.EntityId is null)
        {
            SessionService?.Execute(new CadCommandDto
            {
                ActionId = CadSessionActionIds.Reparent,
                MemberIds = ids,
                Mode = "root",
            });
            e.Handled = true;
            return;
        }

        if (target.EntityId == moving)
            return;

        var mode = DropMode(targetItem!, e);
        if (mode == "child")
        {
            SessionService?.Execute(new CadCommandDto
            {
                ActionId = CadSessionActionIds.Reparent,
                MemberIds = ids,
                TargetId = target.EntityId,
            });
        }
        else
        {
            SessionService?.Execute(new CadCommandDto
            {
                ActionId = CadSessionActionIds.Reorder,
                MemberIds = ids,
                TargetId = target.EntityId,
                Mode = mode,
            });
        }

        e.Handled = true;
    }

    private static string DropMode(TreeViewItem item, DragEventArgs e)
    {
        var y = e.GetPosition(item).Y;
        var height = System.Math.Max(item.Bounds.Height, 1);
        if (y < height * 0.28)
            return "before";
        if (y > height * 0.72)
            return "after";
        return "child";
    }

    private void HighlightDrop(TreeViewItem? item, DragEventArgs e)
    {
        if (ReferenceEquals(_dropItem, item))
        {
            if (item is not null)
                PaintDrop(item, DropMode(item, e));
            return;
        }

        ClearDropHighlight();
        _dropItem = item;
        if (item is not null)
            PaintDrop(item, DropMode(item, e));
    }

    private static void PaintDrop(TreeViewItem item, string mode)
    {
        item.Background = mode == "child" ? Profile.AccentBrush : Profile.SurfaceBrush;
        item.BorderBrush = Profile.AccentBrush;
        item.BorderThickness = mode == "before"
            ? new Thickness(0, 2, 0, 0)
            : mode == "after"
                ? new Thickness(0, 0, 0, 2)
                : new Thickness(1);
    }

    private void ClearDropHighlight()
    {
        if (_dropItem is null)
            return;
        _dropItem.Background = Brushes.Transparent;
        _dropItem.BorderThickness = new Thickness(0);
        _dropItem = null;
    }

    private static TreeViewItem? FindDropItem(Control? source)
    {
        var current = source;
        while (current is not null)
        {
            if (current is TreeViewItem item)
                return item;
            current = current.Parent as Control;
        }

        return null;
    }
}

internal sealed class CadSceneTreeSelection(
    Func<Guid?> selectedId,
    Func<string?> selectedGroupName,
    Action<Guid> reveal,
    Action clear)
{
    public void ApplyCurrent()
    {
        if (selectedId() is { } id)
            reveal(id);
        else if (selectedGroupName() is null)
            clear();
    }
}
