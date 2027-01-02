using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Novolis.Agent.Core;
using Novolis.Avalonia.GraphicalProfile;
using Novolis.Avalonia.Modeling.Session;
using Novolis.Modeling;
using Profile = Novolis.Avalonia.GraphicalProfile.GraphicalProfile;

namespace Novolis.Avalonia.Modeling.Ui;

/// <summary>
/// Cinema 4D-style Object Manager: hierarchy, search, kind filter, visibility,
/// rename, isolate, grouping, and drag-drop reparent.
/// </summary>
public sealed class ObjectManagerControl : UserControl
{
    private const int ChildPageSize = 80;

    private readonly SceneSessionService _session;
    private readonly bool _staging;
    private readonly TreeView _tree;
    private readonly TextBox _filter;
    private readonly ComboBox _kind;
    private readonly TextBlock _count;
    private readonly ObservableCollection<TreeViewItem> _roots = [];
    private readonly HashSet<Guid> _expanded = [];
    private readonly DispatcherTimer _filterDelay = new() { Interval = TimeSpan.FromMilliseconds(140) };
    private bool _suppress;
    private Guid? _dragId;
    private PointerPressedEventArgs? _press;
    private Point _pressPoint;
    private string _activeFilter = "";
    private string _activeKind = "All";

    public ObjectManagerControl(SceneSessionService session, bool staging = false)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _staging = staging;

        _filter = new TextBox
        {
            PlaceholderText = "Find objects",
            FontSize = 12,
            MinHeight = 24,
            Margin = new Thickness(6, 4, 6, 4),
            Name = "scene.objectManager.find",
        };
        _kind = new ComboBox
        {
            FontSize = 12,
            MinHeight = 24,
            Margin = new Thickness(6, 0, 6, 4),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Name = "scene.objectManager.kind",
            ItemsSource = new[] { "All", "Objects", "Groups", "Meshes", "Materials", "Lights", "Cameras" },
            SelectedIndex = 0,
        };
        _count = new TextBlock
        {
            FontSize = 11,
            Margin = new Thickness(8, 4, 8, 6),
            Name = "scene.objectManager.count",
        };
        GraphicalProfileBinding.Bind(_count, TextBlock.ForegroundProperty, Profile.MutedResourceKey);

        _tree = new TreeView
        {
            SelectionMode = SelectionMode.Multiple,
            ItemsSource = _roots,
            Name = "scene.objectManager",
            MinHeight = 160,
        };
        GraphicalProfileBinding.Bind(_tree, TreeView.ForegroundProperty, Profile.TextResourceKey);
        DragDrop.SetAllowDrop(_tree, true);

        var title = new TextBlock
        {
            Text = "Objects",
            FontWeight = FontWeight.SemiBold,
            FontSize = 13,
            Margin = new Thickness(8, 8, 8, 2),
        };
        GraphicalProfileBinding.Bind(title, TextBlock.ForegroundProperty, Profile.TextResourceKey);

        var top = new StackPanel { Children = { title, _filter, _kind } };
        var layout = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(_count, Dock.Bottom);
        layout.Children.Add(top);
        layout.Children.Add(_count);
        layout.Children.Add(_tree);
        Content = layout;
        GraphicalProfileBinding.Bind(this, BackgroundProperty, Profile.SurfaceResourceKey);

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
        _kind.SelectionChanged += (_, _) =>
        {
            if (!_suppress)
                Refresh();
        };
        _tree.SelectionChanged += OnSelectionChanged;
        _tree.AddHandler(DragDrop.DragOverEvent, OnDragOver);
        _tree.AddHandler(DragDrop.DropEvent, OnDrop);
        KeyDown += OnKeyDown;
        Focusable = true;

        _session.DocumentChanged += Refresh;
        Refresh();
    }

    public void Refresh()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(Refresh);
            return;
        }

        if (_session.IsTimeTick)
            return;

        _suppress = true;
        try
        {
            CaptureExpanded(_roots);
            _activeFilter = _filter.Text?.Trim() ?? "";
            _activeKind = _kind.SelectedItem as string ?? "All";
            _roots.Clear();

            var roots = _session.Document.Roots().ToList();
            if (roots.Count == 0 && _session.Document.Nodes.Count > 0)
                roots = _session.Document.Nodes.ToList();

            foreach (var node in roots.OrderBy(SortKey).ThenBy(node => node.Name, StringComparer.OrdinalIgnoreCase))
            {
                if (ToItem(node, depth: 0) is { } item)
                    _roots.Add(item);
            }

            PromoteOrphans();
            _count.Text = $"{_session.Document.Nodes.Count} objects";
            if (_session.Document.SelectionId is { } selected)
                SelectInTree(selected);
        }
        finally
        {
            Dispatcher.UIThread.Post(() => _suppress = false, DispatcherPriority.Background);
        }
    }

    private void PromoteOrphans()
    {
        foreach (var node in _session.Document.Nodes)
        {
            if (ContainsId(_roots, node.Id) || !Matches(node))
                continue;
            if (node.ParentId is { } parent && _session.Document.Find(parent) is not null)
                continue;
            if (ToItem(node, depth: 0) is { } item)
                _roots.Add(item);
        }
    }

    private TreeViewItem? ToItem(SceneNode node, int depth)
    {
        if (!NodeOrDescendantMatches(node))
            return null;

        var children = MatchingChildren(node);
        var item = new TreeViewItem
        {
            Header = ObjectManagerRow.Build(_session.Document, node, ToggleVisible, BeginRename),
            Tag = node.Id,
            IsExpanded = ShouldExpand(node, depth, children.Count),
        };
        item.ContextMenu = BuildMenu(node);
        item.PointerPressed += (_, e) => OnRowPointerPressed(item, node.Id, e);
        item.PointerMoved += async (_, e) => await OnRowPointerMoved(item, node.Id, e);
        DragDrop.SetAllowDrop(item, true);

        if (item.IsExpanded)
            FillChildren(item, children, shown: 0, depth);
        else if (children.Count > 0)
            item.Items.Add(Placeholder());

        item.Expanded += (_, _) =>
        {
            _expanded.Add(node.Id);
            if (item.Items.Count == 1 && item.Items[0] is TreeViewItem { Tag: PlaceholderMarker })
            {
                item.Items.Clear();
                FillChildren(item, MatchingChildren(node), shown: 0, depth);
            }
        };
        item.Collapsed += (_, _) => _expanded.Remove(node.Id);
        return item;
    }

    private void FillChildren(TreeViewItem parent, IReadOnlyList<SceneNode> children, int shown, int depth)
    {
        var end = System.Math.Min(children.Count, shown + ChildPageSize);
        for (var i = shown; i < end; i++)
        {
            if (ToItem(children[i], depth + 1) is { } child)
                parent.Items.Add(child);
        }

        var remaining = children.Count - end;
        if (remaining > 0)
            parent.Items.Add(MoreItem(parent, children, end, remaining, depth));
    }

    private TreeViewItem MoreItem(TreeViewItem parent, IReadOnlyList<SceneNode> children, int start, int remaining, int depth)
    {
        var item = new TreeViewItem
        {
            Header = $"More ({remaining})",
            Tag = new MoreMarker(start),
        };
        item.PointerPressed += (_, _) =>
        {
            parent.Items.Remove(item);
            FillChildren(parent, children, start, depth);
        };
        return item;
    }

    private static TreeViewItem Placeholder() => new()
    {
        Header = "",
        Tag = PlaceholderMarker.Instance,
        IsVisible = false,
    };

    private bool ShouldExpand(SceneNode node, int depth, int childCount)
    {
        if (_activeFilter.Length > 0)
            return true;
        if (_expanded.Contains(node.Id))
            return true;
        if (_staging)
        {
            if (IsStageInternal(node) || _session.Document.FindModel(node.Id) is not null)
                return false;
            return depth == 0 && childCount > 0;
        }

        return depth <= 1 && childCount > 0;
    }

    private List<SceneNode> MatchingChildren(SceneNode node)
    {
        return _session.Document.ChildrenOf(node.Id)
            .Where(NodeOrDescendantMatches)
            .OrderBy(SortKey)
            .ThenBy(child => child.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private bool NodeOrDescendantMatches(SceneNode node)
    {
        if (Matches(node))
            return true;
        return _session.Document.ChildrenOf(node.Id).Any(NodeOrDescendantMatches);
    }

    private bool Matches(SceneNode node)
    {
        if (!MatchesKind(node))
            return false;
        if (_activeFilter.Length == 0)
            return true;
        return node.Name.Contains(_activeFilter, StringComparison.OrdinalIgnoreCase)
               || ObjectManagerRow.KindLabel(node).Contains(_activeFilter, StringComparison.OrdinalIgnoreCase)
               || node.Id.ToString("N").Contains(_activeFilter, StringComparison.OrdinalIgnoreCase);
    }

    private bool MatchesKind(SceneNode node) => _activeKind switch
    {
        "Objects" => node is MeshNode or GroupNode or GeneratorNode or ModifierNode or NullNode or EffectorNode or SplineNode,
        "Groups" => node is GroupNode,
        "Meshes" => node is MeshNode,
        "Materials" => node is MaterialNode,
        "Lights" => node is LightNode,
        "Cameras" => node is CameraNode,
        _ => true,
    };

    private static int SortKey(SceneNode node) => node switch
    {
        GroupNode group when group.Name is "Materials" => 80,
        GroupNode group when group.Name is "Lights" => 81,
        GroupNode group when group.Name is "Cameras" => 82,
        GroupNode => 0,
        MeshNode => 10,
        GeneratorNode => 20,
        EffectorNode => 21,
        SplineNode => 22,
        ModifierNode => 30,
        MaterialNode => 40,
        LightNode => 50,
        CameraNode => 60,
        _ => 70,
    };

    private ContextMenu BuildMenu(SceneNode node)
    {
        var menu = new ContextMenu();
        menu.Items.Add(MenuItem("Hide", () => SetVisible(node, false)));
        menu.Items.Add(MenuItem("Show", () => SetVisible(node, true)));
        menu.Items.Add(MenuItem("Isolate", () => Isolate(node)));
        menu.Items.Add(MenuItem("Show all", ShowAll));
        if (!_staging || !IsStageInternal(node))
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuItem("Rename", () => BeginRename(node)));
            menu.Items.Add(MenuItem("Group", () => GroupSelection(node)));
            menu.Items.Add(MenuItem("Delete", DeleteSelection));
        }

        return menu;
    }

    private static MenuItem MenuItem(string header, Action action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => action();
        return item;
    }

    private void ToggleVisible(SceneNode node) => SetVisible(node, !node.Visible);

    private void SetVisible(SceneNode node, bool visible)
    {
        _session.Execute(new AgentCommand
        {
            ActionId = SceneSessionActionIds.SetVisible,
            NodeId = node.Id.ToString(),
            Params = { ["visible"] = visible ? "true" : "false" },
        });
    }

    private void Isolate(SceneNode node)
    {
        _session.Execute(new AgentCommand
        {
            ActionId = SceneSessionActionIds.Isolate,
            NodeId = node.Id.ToString(),
        });
    }

    private void ShowAll()
    {
        _session.Execute(new AgentCommand { ActionId = SceneSessionActionIds.ShowAll });
    }

    private void GroupSelection(SceneNode node)
    {
        _session.Execute(new AgentCommand
        {
            ActionId = SceneSessionActionIds.Select,
            NodeId = node.Id.ToString(),
        });
        _session.Execute(new AgentCommand { ActionId = SceneSessionActionIds.AddGroup });
    }

    private void DeleteSelection()
    {
        _session.Execute(new AgentCommand { ActionId = SceneSessionActionIds.Delete });
    }

    private void BeginRename(SceneNode node)
    {
        var box = new TextBox
        {
            Text = node.Name,
            FontSize = 12,
            MinHeight = 22,
        };
        var dialog = new Window
        {
            Title = "Rename",
            Width = 320,
            Height = 120,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(12),
                Spacing = 8,
                Children =
                {
                    box,
                    new Button
                    {
                        Content = "Rename",
                        HorizontalAlignment = HorizontalAlignment.Right,
                    },
                },
            },
        };
        if (dialog.Content is StackPanel panel && panel.Children[1] is Button ok)
        {
            ok.Click += (_, _) =>
            {
                _session.Execute(new AgentCommand
                {
                    ActionId = SceneSessionActionIds.Rename,
                    NodeId = node.Id.ToString(),
                    Name = box.Text,
                });
                dialog.Close();
            };
        }

        if (VisualRoot is Window owner)
            _ = dialog.ShowDialog(owner);
        else
            dialog.Show();
        box.Focus();
    }

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppress)
            return;
        if (_tree.SelectedItem is TreeViewItem { Tag: Guid id })
        {
            _session.Execute(new AgentCommand
            {
                ActionId = SceneSessionActionIds.Select,
                NodeId = id.ToString(),
            });
        }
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
        e.Handled = true;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        var source = _dragId;
        if (source is null && e.DataTransfer.TryGetText() is { } text && Guid.TryParse(text, out var parsed))
            source = parsed;
        if (source is not { } moving)
            return;
        var target = FindDropTarget(e.Source as Control);
        if (target is null || target == moving)
            return;
        _session.Execute(new AgentCommand
        {
            ActionId = SceneSessionActionIds.Reparent,
            NodeId = moving.ToString(),
            ParentId = target.Value.ToString(),
        });
        _dragId = null;
        e.Handled = true;
    }

    private Guid? FindDropTarget(Control? source)
    {
        var current = source;
        while (current is not null)
        {
            if (current is TreeViewItem { Tag: Guid id })
                return id;
            current = current.Parent as Control;
        }

        return _tree.SelectedItem is TreeViewItem { Tag: Guid selected } ? selected : null;
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete)
        {
            DeleteSelection();
            e.Handled = true;
        }
        else if (e.Key == Key.F2 && _session.Document.SelectionId is { } id && _session.Document.Find(id) is { } node)
        {
            if (!_staging || !IsStageInternal(node))
                BeginRename(node);
            e.Handled = true;
        }
        else if (e.Key == Key.H && e.KeyModifiers.HasFlag(KeyModifiers.Control)
                 && _session.Document.SelectionId is { } hideId
                 && _session.Document.Find(hideId) is { } hideNode)
        {
            ToggleVisible(hideNode);
            e.Handled = true;
        }
    }

    private void SelectInTree(Guid id)
    {
        if (FindItem(_roots, id) is not { } match)
            return;
        ExpandAncestors(match);
        _tree.SelectedItem = match;
        match.BringIntoView();
    }

    private static void ExpandAncestors(TreeViewItem item)
    {
        var current = item.Parent as Control;
        while (current is not null)
        {
            if (current is TreeViewItem parent)
                parent.IsExpanded = true;
            current = current.Parent as Control;
        }
    }

    private static TreeViewItem? FindItem(IEnumerable<TreeViewItem> items, Guid id)
    {
        foreach (var item in items)
        {
            if (item.Tag is Guid rowId && rowId == id)
                return item;
            if (FindItem(item.Items.OfType<TreeViewItem>(), id) is { } hit)
                return hit;
        }

        return null;
    }

    private static bool ContainsId(IEnumerable<TreeViewItem> items, Guid id) => FindItem(items, id) is not null;

    private bool IsStageInternal(SceneNode node)
    {
        var model = _session.Document.FindModelForNode(node.Id);
        return model is not null && node.Id != model.GroupId;
    }

    private void CaptureExpanded(IEnumerable<TreeViewItem> items)
    {
        foreach (var item in items)
        {
            if (item.Tag is Guid id)
            {
                if (item.IsExpanded)
                    _expanded.Add(id);
                else
                    _expanded.Remove(id);
            }

            CaptureExpanded(item.Items.OfType<TreeViewItem>());
        }
    }

    private sealed class PlaceholderMarker
    {
        public static readonly PlaceholderMarker Instance = new();
    }

    private sealed record MoreMarker(int Start);
}
