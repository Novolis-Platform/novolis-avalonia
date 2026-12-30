using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.Media;
using Novolis.Avalonia.Agent;
using Profile = Novolis.Avalonia.GraphicalProfile.GraphicalProfile;

namespace Novolis.Avalonia.Render;

/// <summary>Cinema 4D-style Picture Viewer with zoom, history, and save.</summary>
public sealed class StudioPictureViewerWindow : Window
{
    readonly StudioRenderIds _ids;
    readonly StudioRenderSettings _settings;
    readonly List<string> _history;
    readonly ListBox _historyList;
    readonly DockPanel _body;
    readonly TextBlock _status;
    StudioPictureViewer? _viewer;
    string _path;

    public StudioPictureViewerWindow(string path, StudioRenderSettings settings, StudioRenderIds ids, IReadOnlyList<string>? history = null)
    {
        _ids = ids;
        _settings = settings;
        _path = path;
        _history = history is null ? [path] : [..history];
        if (!_history.Contains(path))
            _history.Insert(0, path);

        Title = "Picture Viewer";
        Width = 1280;
        Height = 800;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Opened += (_, _) => PlaceBesideOwner();
        Background = Profile.BackgroundBrush;
        AgentProperties.SetId(this, ids.Viewer);

        _historyList = new ListBox
        {
            Width = 220,
            ItemsSource = HistoryLabels(),
        };
        AgentProperties.SetId(_historyList, ids.History);
        _historyList.SelectionChanged += (_, _) => ShowSelectedHistory();

        _status = new TextBlock
        {
            Text = path,
            Margin = new Thickness(8, 8, 8, 0),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        };

        _body = new DockPanel();
        var save = new Button
        {
            Content = "Save As…",
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(8),
        };
        AgentProperties.SetId(save, ids.SaveAs);
        var close = new Button
        {
            Content = "Close",
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(8),
        };
        AgentProperties.SetId(close, ids.Close);
        save.Click += async (_, _) => await SaveAsAsync();
        close.Click += (_, _) => Close();

        var bar = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(save, Dock.Right);
        DockPanel.SetDock(close, Dock.Right);
        bar.Children.Add(save);
        bar.Children.Add(close);
        bar.Children.Add(_status);

        var layout = new DockPanel();
        DockPanel.SetDock(bar, Dock.Bottom);
        DockPanel.SetDock(_historyList, Dock.Left);
        layout.Children.Add(bar);
        layout.Children.Add(_historyList);
        layout.Children.Add(_body);
        Content = layout;
        ShowPath(path);
        Closed += (_, _) => _viewer?.Dispose();
    }

    public IReadOnlyList<string> History => _history;

    public void AddHistory(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || _history.Contains(path))
            return;
        _history.Insert(0, path);
        _historyList.ItemsSource = HistoryLabels();
        ShowPath(path);
    }

    void ShowSelectedHistory()
    {
        if (_historyList.SelectedIndex < 0 || _historyList.SelectedIndex >= _history.Count)
            return;
        ShowPath(_history[_historyList.SelectedIndex]);
    }

    void ShowPath(string path)
    {
        _path = path;
        _viewer?.Dispose();
        _viewer = new StudioPictureViewer(path, _ids);
        var pane = new DockPanel();
        DockPanel.SetDock(_viewer.Toolbar, Dock.Bottom);
        pane.Children.Add(_viewer.Toolbar);
        pane.Children.Add(_viewer);
        _body.Children.Clear();
        _body.Children.Add(pane);
        _status.Text = $"{path}  {_viewer.PixelWidth}×{_viewer.PixelHeight}";
        var index = _history.IndexOf(path);
        if (index >= 0)
            _historyList.SelectedIndex = index;
    }

    async Task SaveAsAsync()
    {
        var format = StudioRenderSettings.NormalizeFormat(_settings.Format);
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save render",
            SuggestedFileName = Path.GetFileNameWithoutExtension(_path) + StudioRenderImage.Extension(format),
            DefaultExtension = format == "jpeg" ? "jpg" : "png",
            FileTypeChoices =
            [
                new FilePickerFileType("PNG image") { Patterns = ["*.png"] },
                new FilePickerFileType("JPEG image") { Patterns = ["*.jpg", "*.jpeg"] },
            ],
        });
        var dest = file?.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(dest))
            return;
        var destFormat = dest.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
            || dest.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)
            ? "jpeg"
            : "png";
        StudioRenderImage.CopyAs(_path, dest, destFormat);
        _status.Text = dest;
    }

    List<string> HistoryLabels() =>
        _history.Select(path => Path.GetFileName(path)).ToList();

    void PlaceBesideOwner()
    {
        if (Owner is not Window owner)
            return;
        var screen = Screens.ScreenFromWindow(owner) ?? Screens.Primary;
        if (screen is null)
            return;
        var work = screen.WorkingArea;
        var x = owner.Position.X + (int)owner.Bounds.Width + 16;
        if (x + (int)Width > work.X + work.Width)
            x = owner.Position.X - (int)Width - 16;
        if (x < work.X)
            x = work.X + Math.Max(0, work.Width - (int)Width);
        var y = Math.Clamp(owner.Position.Y, work.Y, work.Y + Math.Max(0, work.Height - (int)Height));
        Position = new PixelPoint(x, y);
    }
}
