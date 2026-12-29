using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Novolis.Visual.Assets;
using Novolis.Visual.Definitions;
using Novolis.Visual.Materials;
using Novolis.Visual.Presets;
using Novolis.Avalonia.GraphicalProfile;
using Profile = Novolis.Avalonia.GraphicalProfile.GraphicalProfile;
using ProfileBinding = Novolis.Avalonia.GraphicalProfile.GraphicalProfileBinding;

namespace Novolis.Avalonia.AssetStudio;

/// <summary>
/// Searchable Material/Asset/Template/Node browser inspired by mature node
/// authoring tools.
/// </summary>
public sealed class AssetStudioMaterialBrowserPanel : AssetStudioPanel
{
    private readonly TextBox _search;
    private readonly ComboBox _scope;
    private readonly ListBox _items;
    private VisualNodeCatalog _nodes = VisualNodeCatalog.CreateDefault();
    private MaterialCatalog _materials = new();
    private IReadOnlyList<AssetRecipe> _assets = [];
    private VisualPresetCatalog _presets = VisualPresetCatalog.CreateDefault();
    private IReadOnlyList<AssetStudioBrowserEntry> _entries = [];
    private IReadOnlyList<AssetStudioBrowserEntry> _recent = [];

    public AssetStudioMaterialBrowserPanel()
        : base(
            "Material Browser",
            CreateContent(out var search, out var scope, out var items),
            "assetstudio.panel.browser")
    {
        _search = search;
        _scope = scope;
        _items = items;
        _search.TextChanged += (_, _) => Refresh();
        _scope.SelectionChanged += (_, _) => Refresh();
        _items.SelectionChanged += (_, _) =>
        {
            if (_items.SelectedItem is AssetStudioBrowserEntry entry)
            {
                EntrySelected?.Invoke(this, entry);
            }
        };
        Refresh();
    }

    public event EventHandler<AssetStudioBrowserEntry>? EntrySelected;

    public ListBox ItemsControl => _items;

    public IReadOnlyList<AssetStudioBrowserEntry> Entries => _entries;

    /// <summary>Recent modules/documents are supplied by the host session.</summary>
    public void SetRecent(IEnumerable<AssetStudioBrowserEntry>? entries)
    {
        _recent = (entries ?? [])
            .OrderBy(entry => entry.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        Refresh();
    }

    public void SetScope(string scope)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);
        _scope.SelectedItem = scope;
        Refresh();
    }

    public bool SelectEntry(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        var index = Array.FindIndex(
            _entries.ToArray(),
            entry => string.Equals(entry.Id, id, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            return false;
        }

        _items.SelectedIndex = index;
        _items.ScrollIntoView(index);
        return true;
    }

    public void SetCatalogs(
        VisualNodeCatalog? nodes = null,
        MaterialCatalog? materials = null,
        VisualPresetCatalog? presets = null,
        IEnumerable<AssetRecipe>? assets = null)
    {
        _nodes = nodes ?? VisualNodeCatalog.CreateDefault();
        _materials = materials ?? new MaterialCatalog();
        _assets = (assets ?? [])
            .OrderBy(asset => asset.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(asset => asset.AssetId, StringComparer.Ordinal)
            .ToArray();
        _presets = presets ?? VisualPresetCatalog.CreateDefault();
        Refresh();
    }

    private void Refresh()
    {
        var query = _search.Text?.Trim();
        var entries = _presets.Search(query)
            .Select(
                preset =>
                    new AssetStudioBrowserEntry(
                        "Template",
                        preset.Id,
                        preset.DisplayName,
                        preset.Description))
            .Concat(
                _assets
                    .Where(
                        asset => string.IsNullOrWhiteSpace(query) ||
                                 asset.DisplayName.Contains(
                                     query!,
                                     StringComparison.OrdinalIgnoreCase) ||
                                 asset.AssetId.Contains(
                                     query!,
                                     StringComparison.OrdinalIgnoreCase) ||
                                 asset.Tags.Any(
                                     tag => tag.Contains(
                                         query!,
                                         StringComparison.OrdinalIgnoreCase)))
                    .Select(
                        asset =>
                            new AssetStudioBrowserEntry(
                                "Asset",
                                asset.AssetId,
                                asset.DisplayName,
                                string.Join(", ", asset.Tags))))
            .Concat(
                _materials.Search(query)
                    .Select(CreateMaterialEntry))
            .Concat(
                _nodes.Search(query)
                    .Select(
                        node =>
                            new AssetStudioBrowserEntry(
                                "Node",
                                node.TypeId,
                                node.DisplayName,
                                node.Editor.Description ?? node.Category.ToString())))
            .OrderBy(entry => entry.Kind switch
            {
                "Material" => 0,
                "Coating" => 1,
                "Stock" => 2,
                "Template" => 3,
                "Asset" => 4,
                "Node" => 5,
                _ => 6,
            })
            .ThenBy(entry => entry.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var scope = _scope.SelectedItem as string ?? "All";
        var selectedId = (_items.SelectedItem as AssetStudioBrowserEntry)?.Id;
        _entries = entries
            .Where(entry => scope switch
            {
                "Looks" => entry.Kind is "Stock" or "Coating" or "Material",
                "Stocks" => entry.Kind == "Stock",
                "Coatings" => entry.Kind == "Coating",
                "Nodes" => entry.Kind == "Node",
                "Materials" => entry.Kind is "Material" or "Stock" or "Coating",
                "Assets" => entry.Kind == "Asset",
                "Modules" => entry.Kind is "Material" or "Stock" or "Coating" or "Asset",
                "Presets" => entry.Kind == "Template",
                "Recent" => _recent.Contains(entry),
                _ => true,
            })
            .Concat(
                scope == "Recent"
                    ? _recent
                    : [])
            .DistinctBy(entry => (entry.Kind, entry.Id))
            .ToArray();
        _items.ItemsSource = _entries;
        var restore = selectedId is null
            ? -1
            : Array.FindIndex(
                _entries.ToArray(),
                entry => string.Equals(
                    entry.Id,
                    selectedId,
                    StringComparison.OrdinalIgnoreCase));
        _items.SelectedIndex = restore >= 0
            ? restore
            : _entries.Count == 0 ? -1 : 0;
        if (_items.SelectedIndex >= 0)
        {
            _items.ScrollIntoView(_items.SelectedIndex);
        }
    }

    private static AssetStudioBrowserEntry CreateMaterialEntry(MaterialGraph material)
    {
        var kind = material.Tags.Contains("coating", StringComparer.OrdinalIgnoreCase)
            ? "Coating"
            : material.Tags.Contains("stock", StringComparer.OrdinalIgnoreCase)
                ? "Stock"
                : "Material";
        var surface = material.Layers
            .Select(layer => layer.Finish?.Surface)
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
        return new AssetStudioBrowserEntry(
            kind,
            material.MaterialId,
            material.DisplayName,
            surface ?? string.Join(", ", material.Tags));
    }

    private static Control CreateContent(
        out TextBox search,
        out ComboBox scope,
        out ListBox items)
    {
        search = new TextBox
        {
            PlaceholderText = "Search stocks, coatings, and nodes…",
            Margin = new Thickness(0, 0, 0, 8),
        };
        ProfileBinding.Bind(
            search,
            TextBox.BackgroundProperty,
            Profile.RaisedResourceKey);
        ProfileBinding.Bind(
            search,
            TextBox.ForegroundProperty,
            Profile.TextResourceKey);
        ProfileBinding.Bind(
            search,
            TextBox.BorderBrushProperty,
            Profile.BorderResourceKey);
        search.SetValue(
            AutomationProperties.NameProperty,
            "Search material and asset browser");
        search.SetValue(
            AutomationProperties.AutomationIdProperty,
            "assetstudio.browser.search");

        scope = new ComboBox
        {
            ItemsSource = new[]
            {
                "All",
                "Looks",
                "Stocks",
                "Coatings",
                "Materials",
                "Nodes",
                "Recent",
            },
            SelectedIndex = 0,
            Margin = new Thickness(0, 0, 0, 8),
        };
        scope.SetValue(
            AutomationProperties.NameProperty,
            "Asset Studio browser scope");
        scope.SetValue(
            AutomationProperties.AutomationIdProperty,
            "assetstudio.browser.scope");
        ProfileBinding.Bind(
            scope,
            ComboBox.BackgroundProperty,
            Profile.RaisedResourceKey);
        ProfileBinding.Bind(
            scope,
            ComboBox.ForegroundProperty,
            Profile.TextResourceKey);

        items = new ListBox
        {
            SelectionMode = SelectionMode.Single,
            MinHeight = 220,
        };
        items.SetValue(
            AutomationProperties.NameProperty,
            "Material and asset browser entries");
        items.SetValue(
            AutomationProperties.AutomationIdProperty,
            "assetstudio.browser.items");
        items.ItemTemplate = new FuncDataTemplate<AssetStudioBrowserEntry>(
            (entry, _) =>
            {
                var title = new TextBlock
                {
                    Text = $"{entry.Kind} · {entry.DisplayName}",
                    FontWeight = FontWeight.SemiBold,
                };
                ProfileBinding.Bind(
                    title,
                    TextBlock.ForegroundProperty,
                    Profile.TextResourceKey);
                var details = new TextBlock
                {
                    Text = entry.Description,
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 11,
                };
                ProfileBinding.Bind(
                    details,
                    TextBlock.ForegroundProperty,
                    Profile.MutedResourceKey);
                return new StackPanel
                {
                    Margin = new Thickness(6, 4),
                    Children = { title, details },
                };
            },
            supportsRecycling: true);

        DockPanel.SetDock(search, Dock.Top);
        DockPanel.SetDock(scope, Dock.Top);
        return new DockPanel
        {
            Children =
            {
                search,
                scope,
                new ScrollViewer
                {
                    Content = items,
                    VerticalScrollBarVisibility =
                        global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                },
            },
        };
    }
}
