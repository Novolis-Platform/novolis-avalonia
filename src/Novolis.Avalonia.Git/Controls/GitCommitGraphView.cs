using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Novolis.IO.Git;
using ScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility;

namespace Novolis.Avalonia.Git;

/// <summary>Lane commit graph + message list bound to <see cref="CommitGraphModel"/>.</summary>
public sealed class GitCommitGraphView : UserControl
{
    const double RowH = 28;
    const double LaneW = 16;
    const double Pad = 10;

    readonly Canvas _canvas = new() { Width = 120 };
    readonly ListBox _list = new() { SelectionMode = SelectionMode.Single };
    readonly TextBlock _empty = new()
    {
        Text = "Select a repository.",
        Margin = new Thickness(16),
        Opacity = 0.75,
        Foreground = Brushes.WhiteSmoke,
    };
    readonly Grid _root = new();

    /// <summary>Commit selected.</summary>
    public event EventHandler<CommitSelectedEventArgs>? CommitSelected;

    /// <summary>Creates the view.</summary>
    public GitCommitGraphView()
    {
        GitChromeUi.BindTextList(_list, static (CommitRow r) => r.ToString());
        _list.SelectionChanged += (_, _) =>
        {
            var node = (_list.SelectedItem as CommitRow)?.Node;
            CommitSelected?.Invoke(this, new CommitSelectedEventArgs(node));
        };

        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Stretch;
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("88,*"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        var scrollCanvas = new ScrollViewer
        {
            Content = _canvas,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        _list.HorizontalAlignment = HorizontalAlignment.Stretch;
        _list.VerticalAlignment = VerticalAlignment.Stretch;
        Grid.SetColumn(scrollCanvas, 0);
        Grid.SetColumn(_list, 1);
        grid.Children.Add(scrollCanvas);
        grid.Children.Add(_list);

        _root.Children.Add(_empty);
        _root.Children.Add(grid);
        grid.IsVisible = false;
        Content = _root;
    }

    /// <summary>Binds graph model.</summary>
    public void SetGraph(CommitGraphModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        _empty.IsVisible = false;
        var grid = (Grid)_root.Children[1];
        grid.IsVisible = true;
        _list.ItemsSource = model.Nodes.Select(n => new CommitRow(n, TipLabels(n, model))).ToList();
        GitCommitGraphPainter.Paint(_canvas, model, RowH, LaneW, Pad);
        if (_list.ItemCount > 0)
            _list.SelectedIndex = 0;
    }

    /// <summary>Shows placeholder instead of graph.</summary>
    public void ShowPlaceholder(string message)
    {
        _empty.Text = message;
        _empty.IsVisible = true;
        ((Grid)_root.Children[1]).IsVisible = false;
        _list.ItemsSource = null;
        _canvas.Children.Clear();
    }

    static string TipLabels(CommitNode n, CommitGraphModel model)
    {
        var tips = model.TipRefs
            .Where(t => t.Sha is not null
                        && (n.Sha.StartsWith(t.Sha, StringComparison.OrdinalIgnoreCase)
                            || t.Sha.StartsWith(n.ShortSha, StringComparison.OrdinalIgnoreCase)))
            .Select(t => t.Name)
            .ToArray();
        return tips.Length == 0 ? "" : " " + string.Join(' ', tips.Select(t => $"[{t}]"));
    }

    sealed class CommitRow
    {
        public CommitRow(CommitNode node, string tips)
        {
            Node = node;
            Tips = tips;
        }

        public CommitNode Node { get; }
        public string Tips { get; }
        public override string ToString() => $"{Node.ShortSha}  {Node.Subject}{Tips}";
    }
}
