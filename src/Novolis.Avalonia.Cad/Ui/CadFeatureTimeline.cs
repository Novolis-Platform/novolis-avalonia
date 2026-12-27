using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Novolis.Avalonia.Cad.Core;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Ui;

/// <summary>History features in document order. Selecting a row selects that feature.</summary>
public sealed class CadFeatureTimeline : UserControl
{
    private readonly CadDocumentSession _session;
    private readonly ListBox _list = new()
    {
        FontSize = 11,
        MinHeight = 72,
        MaxHeight = 140,
        Name = "cad.studio.features.list",
    };
    private bool _suppress;

    public CadFeatureTimeline(CadDocumentSession session)
    {
        _session = session;
        var title = new TextBlock
        {
            Text = "Features",
            FontSize = 11,
            Opacity = 0.7,
            Margin = new Thickness(2, 4, 2, 2),
        };
        var layout = new DockPanel();
        DockPanel.SetDock(title, Dock.Top);
        layout.Children.Add(title);
        layout.Children.Add(_list);
        Content = layout;
        IsVisible = false;
        _list.SelectionChanged += OnSelectionChanged;
        _session.Changed += Refresh;
        Refresh();
    }

    public event Action<Guid>? FeatureSelected;

    public void Refresh()
    {
        _suppress = true;
        try
        {
            var items = _session.Document.Entities
                .Where(entity => CadFeatureKinds.IsGenerator(entity.Kind) || CadFeatureKinds.IsSketch(entity.Kind))
                .Select(entity => new FeatureRow(entity.Id, Label(entity)))
                .ToList();
            _list.ItemsSource = items;
            var selected = items.FindIndex(item => _session.IsSelected(item.Id));
            _list.SelectedIndex = selected;
            IsVisible = items.Count > 0;
        }
        finally
        {
            _suppress = false;
        }
    }

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppress || _list.SelectedItem is not FeatureRow row)
            return;
        _session.SelectEntities([row.Id]);
        FeatureSelected?.Invoke(row.Id);
    }

    private static string Label(CadEntity entity)
    {
        var name = string.IsNullOrWhiteSpace(entity.Name) ? entity.Kind : entity.Name;
        return $"{name}  ·  {entity.Kind}";
    }

    private sealed record FeatureRow(Guid Id, string Label)
    {
        public override string ToString() => Label;
    }
}
