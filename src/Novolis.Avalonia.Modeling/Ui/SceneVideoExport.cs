using Novolis.Agent.Core;
using Novolis.Avalonia.Modeling.Services;
using Novolis.Avalonia.Modeling.Session;
using Novolis.Modeling;

namespace Novolis.Avalonia.Modeling.Ui;

/// <summary>Renders the scene timeline through the shaded viewport and writes an MP4.</summary>
public static class SceneVideoExport
{
    public static async Task<string> ExportAsync(
        SceneEditorSurface surface,
        SceneSessionService session,
        string path,
        int fps = 24)
    {
        ArgumentNullException.ThrowIfNull(surface);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        fps = System.Math.Max(1, fps);

        var duration = System.Math.Max(session.Document.Duration, SceneTimeEvaluator.Duration(session.Document));
        if (duration <= 0f)
            duration = 1f;
        var frames = System.Math.Max(1, (int)System.Math.Ceiling(duration * fps));
        var restoreTime = session.CurrentTime;
        surface.SetShadedPreview(true);
        if (session.Document.ActiveCameraId is not null)
            surface.Viewport.Camera.ApplyActiveCameraFromDocument();

        SceneVideoEncoder? encoder = null;
        try
        {
            for (var i = 0; i < frames; i++)
            {
                var time = frames == 1 ? 0f : duration * i / (frames - 1);
                session.Execute(new AgentCommand
                {
                    ActionId = SceneSessionActionIds.SetTime,
                    Distance = time,
                });
                surface.Viewport.RequestPresent();
                await Task.Delay(40).ConfigureAwait(true);
                var capture = await surface.Viewport.CaptureRgbaAsync().ConfigureAwait(true);
                if (capture is null)
                    throw new InvalidOperationException("Shaded viewport capture failed.");

                encoder ??= new SceneVideoEncoder(path, capture.Value.Width, capture.Value.Height, fps);
                encoder.Write(capture.Value.Rgba);
            }

            encoder?.Finish();
            return path;
        }
        finally
        {
            encoder?.Dispose();
            session.Execute(new AgentCommand
            {
                ActionId = SceneSessionActionIds.SetTime,
                Distance = restoreTime,
            });
        }
    }
}
