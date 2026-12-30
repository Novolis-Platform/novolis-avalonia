using Avalonia.Controls;

namespace Novolis.Avalonia.Render;

/// <summary>Shared render actions: settings, Picture Viewer, auto-save, and frame range.</summary>
public sealed class StudioRenderSession
{
    readonly IStudioRenderHost _host;
    readonly StudioRenderIds _ids;
    readonly List<string> _history = [];
    StudioPictureViewerWindow? _viewer;

    public StudioRenderSession(IStudioRenderHost host, StudioRenderIds ids)
    {
        _host = host;
        _ids = ids;
    }

    public IReadOnlyList<string> History => _history;

    public async Task OpenSettingsAsync()
    {
        if (await StudioRenderSettingsDialog.ShowAsync(_host.Owner, _host.Settings, _host.SettingsPath, _ids, _host.CameraNames))
            _host.SetStatus($"Render engine {_host.Settings.Engine}, {_host.Settings.Width}×{_host.Settings.Height}.");
    }

    public async Task RenderToPictureViewerAsync()
    {
        _host.Settings.Normalize();
        try
        {
            if (_host.Settings.FrameMode == "all")
                await RenderRangeAsync();
            else
                await RenderOneAsync();
        }
        catch (Exception ex)
        {
            _host.FlashError(ex.Message);
        }
    }

    public void ShowPictureViewer(string path)
    {
        Remember(path);
        if (_viewer is { IsVisible: true })
        {
            _viewer.AddHistory(path);
            _viewer.Activate();
            return;
        }

        _viewer = new StudioPictureViewerWindow(path, _host.Settings, _ids, _history);
        _viewer.Closed += (_, _) => _viewer = null;
        _viewer.Show(_host.Owner);
    }

    async Task RenderRangeAsync()
    {
        string? last = null;
        for (var frame = _host.Settings.FrameStart; frame <= _host.Settings.FrameEnd; frame++)
        {
            _host.SetStatus($"Rendering frame {frame}…");
            last = await RenderFrameAsync(frame);
        }

        if (last is not null)
            Finish(last);
    }

    async Task RenderOneAsync()
    {
        _host.SetStatus($"Rendering {_host.Settings.Engine} current view…");
        var path = await RenderFrameAsync(_host.Settings.FrameStart);
        Finish(path);
    }

    async Task<string> RenderFrameAsync(int frame)
    {
        await _host.PrepareFrameAsync(frame);
        var path = await _host.RenderCurrentAsync();
        if (_host.Settings.AutoSave)
            path = AutoSave(path, frame);
        Remember(path);
        return path;
    }

    void Finish(string path)
    {
        ShowPictureViewer(path);
        _host.SetStatus($"Rendered {path}");
    }

    string AutoSave(string source, int frame)
    {
        var folder = string.IsNullOrWhiteSpace(_host.Settings.SavePath)
            ? _host.RenderFolder
            : _host.Settings.SavePath;
        var dest = Path.Combine(
            folder,
            $"render-{DateTime.Now:yyyyMMdd-HHmmss}-f{frame:0000}{StudioRenderImage.Extension(_host.Settings.Format)}");
        return StudioRenderImage.CopyAs(source, dest, _host.Settings.Format);
    }

    void Remember(string path)
    {
        if (_history.Contains(path))
            return;
        _history.Insert(0, path);
        if (_history.Count > 32)
            _history.RemoveAt(_history.Count - 1);
    }
}
