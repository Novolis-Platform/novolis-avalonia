using Avalonia.Controls;

namespace Novolis.Avalonia.Render;

/// <summary>Host callbacks for the shared studio renderer.</summary>
public interface IStudioRenderHost
{
    Window Owner { get; }

    StudioRenderSettings Settings { get; }

    string SettingsPath { get; }

    string RenderFolder { get; }

    IReadOnlyList<string> CameraNames { get; }

    Task PrepareFrameAsync(int frame, CancellationToken cancellation = default);

    Task<string> RenderCurrentAsync(CancellationToken cancellation = default);

    Task SavePreviewAsync();

    void SetStatus(string message);

    void FlashError(string message);
}
