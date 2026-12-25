using Avalonia.Controls;
using Avalonia.Layout;
using Novolis.Avalonia.Cad.Core;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Ui;

/// <summary>Shared scene hierarchy tree for all workspaces.</summary>
public sealed class CadSceneTree : UserControl
{
    private readonly CadDocumentSession _session;
    private readonly TreeView _tree = new()
    {
        SelectionMode = SelectionMode.Single,
    };
    private readonly TextBox _filter = new()
    {
        PlaceholderText = "Filter assemblies, spaces, parts",
        Margin = new global::Avalonia.Thickness(4, 4, 4, 2),
    };
    private CadWorkspace _workspace = CadWorkspace.Cad;
    private bool _suppress;
    private CadHierarchyNode? _model;

    public CadSceneTree(CadDocumentSession session)
    {
        _session = session;
        var layout = new DockPanel();
        DockPanel.SetDock(_filter, Dock.Top);
        layout.Children.Add(_filter);
        layout.Children.Add(_tree);
        Content = layout;
        _filter.TextChanged += (_, _) => Refresh();
        _tree.SelectionChanged += OnSelectionChanged;
        _session.Changed += Refresh;
        Refresh();
    }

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

    public void Refresh()
    {
        _suppress = true;
        try
        {
            var filter = _filter.Text?.Trim() ?? "";
            _model = CadDocumentHierarchy.Build(_session.Document);
            var expand = filter.Length > 0 || _session.Document.Entities.Count <= 80;
            _tree.ItemsSource = _model.Children
                .Select(child => ToItem(child, filter, expand, depth: 0))
                .Where(item => item is not null)
                .Cast<TreeViewItem>()
                .ToList();
            if (_session.SelectedId is { } sid)
                SelectByEntity(sid);
        }
        finally
        {
            _suppress = false;
        }
    }

    private TreeViewItem? ToItem(CadHierarchyNode node, string filter, bool expand, int depth)
    {
        var children = node.Children
            .Select(child => ToItem(child, filter, expand, depth + 1))
            .Where(child => child is not null)
            .Cast<TreeViewItem>()
            .ToList();
        var matches = filter.Length == 0
            || node.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
            || node.Id.Contains(filter, StringComparison.OrdinalIgnoreCase);
        if (!matches && children.Count == 0)
            return null;

        var count = node.EntityIds.Count;
        var header = count > 1 && node.Kind is not "entity" and not "part"
            ? $"{Glyph(node.Kind)} {node.Name}  ({count})"
            : $"{Glyph(node.Kind)} {node.Name}";
        var item = new TreeViewItem
        {
            Header = header,
            Tag = node,
            IsExpanded = expand || depth == 0 || filter.Length > 0,
        };
        foreach (var child in children)
            item.Items.Add(child);
        return item;
    }

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppress)
            return;
        if (_tree.SelectedItem is not TreeViewItem { Tag: CadHierarchyNode node })
            return;

        var ids = node.EntityIds.Count > 0
            ? node.EntityIds
            : node.EntityId is { } id ? [id] : [];
        if (ids.Count == 0)
            return;

        _session.SelectEntities(ids);
        EntitiesSelected?.Invoke(ids);
        _session.Notify();
    }

    private void SelectByEntity(Guid id)
    {
        foreach (var obj in _tree.Items)
        {
            if (obj is TreeViewItem item && Find(item, id) is { } hit)
            {
                hit.IsSelected = true;
                return;
            }
        }
    }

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

    private static string Glyph(string kind) => kind switch
    {
        "assembly" => "▢",
        "space" => "▣",
        "layer" => "▤",
        "part" or "entity" => "◆",
        _ => "•",
    };
}
