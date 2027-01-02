using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Threading;
using Novolis.Avalonia.Modeling.Services;
using Novolis.Avalonia.Modeling.Session;

namespace Novolis.Avalonia.Modeling.Ui;

/// <summary>OpenGL Lambert shaded preview for the Render popup (uses scene lights + ambient).</summary>
public sealed class SceneShadedGlControl : OpenGlControlBase
{
    private readonly SceneSessionService _session;
    private readonly SceneViewportCamera _camera;
    private readonly SceneRenderSettings _settings;
    private readonly ViewportFrameMeter? _meter;
    private readonly Stopwatch _sw = new();
    private ISceneShadedGlGpu? _gpu;
    private string? _glError;
    private bool _glReady;
    private bool _dirty = true;
    private bool _meshDirty = true;
    private int _lastMeshGeneration = -1;
    private string? _capturePath;
    private int _frameToken;
    private int _captureToken;
    private TaskCompletionSource<bool>? _captureTcs;
    private TaskCompletionSource<(byte[] Rgba, int Width, int Height)?>? _rgbaTcs;
    private byte[]? _lastRgba;
    private int _lastFrameWidth;
    private int _lastFrameHeight;
    private int _captureWidth;
    private int _captureHeight;
    private readonly object _captureGate = new();
    private Point? _last;
    private bool _orbiting;
    private bool _panning;
    private Size _lastBounds;

    public SceneShadedGlControl(
        SceneSessionService session,
        SceneViewportCamera? camera = null,
        ViewportFrameMeter? meter = null)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _camera = camera ?? new SceneViewportCamera(session) { FollowDocumentCamera = false };
        _camera.Orbit.MaxDistance = 400f;
        _camera.Orbit.MinPitch = -MathF.PI * 0.49f;
        _settings = session.RenderSettings;
        _meter = meter;
        Focusable = true;
        ClipToBounds = true;

        _session.DocumentChanged += () =>
        {
            // Mesh VBO rebuild is expensive — only when mesh generation advances (not time/world or light tweaks).
            if (_session.Evaluator.MeshGeneration != _lastMeshGeneration)
                _meshDirty = true;
            RequestPresent();
        };
        _settings.Changed += RequestPresent;
        _camera.Changed += RequestPresent;
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && IsVisible)
                RequestPresent();
        };

        PointerPressed += OnPressed;
        PointerMoved += OnMoved;
        PointerReleased += OnReleased;
        PointerWheelChanged += (_, e) =>
        {
            _camera.Zoom((float)e.Delta.Y);
            e.Handled = true;
        };
    }

    public SceneViewportCamera Camera => _camera;
    public string? LastError => _glError;

    /// <summary>
    /// Latest PNG of the GL framebuffer (for agent screenshots — <c>RenderTargetBitmap</c> cannot see OpenGL).
    /// </summary>
    public byte[]? TryGetLastFramePng()
    {
        lock (_captureGate)
        {
            if (_lastRgba is null || _lastFrameWidth < 2 || _lastFrameHeight < 2)
                return null;
            return EncodePng(_lastRgba, _lastFrameWidth, _lastFrameHeight);
        }
    }

    public void Fit() => _camera.Fit();

    public void RequestPresent()
    {
        if (!IsVisible)
            return;
        _dirty = true;
        if (_glReady)
            RequestNextFrameRendering();
    }

    public async Task<bool> CapturePngAsync(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _captureTcs?.TrySetResult(false);
        _captureToken = _frameToken + 1;
        _capturePath = path;
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _captureTcs = tcs;
        RequestPresent();
        _ = Task.Delay(30000).ContinueWith(
            _ =>
            {
                if (ReferenceEquals(_captureTcs, tcs))
                {
                    _capturePath = null;
                    _captureTcs = null;
                }

                tcs.TrySetResult(false);
            },
            TaskScheduler.Default);
        return await tcs.Task.ConfigureAwait(false);
    }

    public Task<(byte[] Rgba, int Width, int Height)?> CaptureRgbaAsync() =>
        CaptureRgbaAsync(0, 0);

    public async Task<(byte[] Rgba, int Width, int Height)?> CaptureRgbaAsync(int width, int height)
    {
        _rgbaTcs?.TrySetResult(null);
        _captureWidth = width;
        _captureHeight = height;
        var tcs = new TaskCompletionSource<(byte[] Rgba, int Width, int Height)?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _rgbaTcs = tcs;
        RequestPresent();
        _ = Task.Delay(30000).ContinueWith(
            _ =>
            {
                if (ReferenceEquals(_rgbaTcs, tcs))
                    _rgbaTcs = null;
                tcs.TrySetResult(null);
            },
            TaskScheduler.Default);
        return await tcs.Task.ConfigureAwait(false);
    }

    protected override void OnOpenGlInit(GlInterface gl)
    {
        try
        {
            _gpu = SceneShadedGlBootstrap.Create(gl);
            _glError = null;
            _glReady = true;
            _dirty = true;
            _meshDirty = true;
            RequestNextFrameRendering();
        }
        catch (Exception ex)
        {
            _glReady = false;
            _glError = ex.Message;
            Debug.WriteLine($"SceneShadedGlControl init failed: {ex}");
        }
    }

    protected override void OnOpenGlLost()
    {
        _glReady = false;
        _gpu?.Dispose();
        _gpu = null;
        base.OnOpenGlLost();
    }

    protected override void OnOpenGlDeinit(GlInterface gl)
    {
        _glReady = false;
        _gpu?.Dispose();
        _gpu = null;
    }

    protected override void OnOpenGlRender(GlInterface gl, int framebuffer)
    {
        if (_gpu is null)
            return;

        if (!IsVisible)
            return;

        var frameToken = ++_frameToken;
        _camera.SyncActiveCamera();
        if (!_dirty && !_camera.CameraInteracting && _capturePath is null && _rgbaTcs is null
            && !(_gpu?.MeshUploadPending ?? false))
            return;

        _dirty = false;
        _sw.Restart();
        if (Bounds.Width != _lastBounds.Width || Bounds.Height != _lastBounds.Height)
        {
            _lastBounds = Bounds.Size;
            _dirty = true;
        }

        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        var w = System.Math.Max(1, (int)System.Math.Round(Bounds.Width * scale));
        var h = System.Math.Max(1, (int)System.Math.Round(Bounds.Height * scale));

        var rebuild = _meshDirty || _session.Evaluator.MeshGeneration != _lastMeshGeneration;
        if (rebuild)
        {
            _meshDirty = false;
            _lastMeshGeneration = _session.Evaluator.MeshGeneration;
        }
        try
        {
            if (_rgbaTcs is not null && _captureWidth >= 2 && _captureHeight >= 2)
            {
                var captured = _gpu.CaptureRgba(_session, _camera, _settings, _captureWidth, _captureHeight, rebuild);
                lock (_captureGate)
                {
                    _lastRgba = captured;
                    _lastFrameWidth = _captureWidth;
                    _lastFrameHeight = _captureHeight;
                }

                _gpu.Render(_session, _camera, _settings, framebuffer, w, h, rebuildMesh: false);
                if (_gpu.MeshUploadPending)
                    RequestNextFrameRendering();
            }
            else
            {
                _gpu.Render(_session, _camera, _settings, framebuffer, w, h, rebuild);
                if (_gpu.MeshUploadPending)
                    RequestNextFrameRendering();
                if (_rgbaTcs is not null && !_gpu.MeshUploadPending)
                    RememberFrame(w, h);
            }
        }
        catch (Exception ex)
        {
            _glError = ex.Message;
            Debug.WriteLine($"SceneShadedGlControl render failed: {ex}");
        }

        if (_capturePath is not null && (frameToken < _captureToken || (_gpu?.MeshUploadPending ?? false)))
            RequestNextFrameRendering();

        if (_capturePath is not null && frameToken >= _captureToken && !(_gpu?.MeshUploadPending ?? false))
        {
            var path = _capturePath;
            _capturePath = null;
            var tcs = _captureTcs;
            _captureTcs = null;
            var ok = false;
            try
            {
                ok = WritePng(path, w, h);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Shaded PNG capture failed: {ex}");
            }

            tcs?.TrySetResult(ok);
        }

        _sw.Stop();
        _meter?.Record(_sw.Elapsed.TotalMilliseconds, _camera.CameraInteracting);

        if (_rgbaTcs is not null && (_gpu?.MeshUploadPending ?? false))
            RequestNextFrameRendering();

        if (_rgbaTcs is not null && !(_gpu?.MeshUploadPending ?? false))
        {
            var rgbaTcs = _rgbaTcs;
            _rgbaTcs = null;
            byte[]? rgba;
            lock (_captureGate)
                rgba = _lastRgba;
            var captured = rgba is null ? null : ((byte[] Rgba, int Width, int Height)?)(rgba, _lastFrameWidth, _lastFrameHeight);
            rgbaTcs.TrySetResult(captured);
        }
    }

    private bool WritePng(string path, int w, int h)
    {
        var png = TryEncodePng(w, h);
        if (png is null)
            return false;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, png);
        return png.Length > 32;
    }

    private void RememberFrame(int w, int h)
    {
        var rgba = ReadFlippedRgba(w, h);
        if (rgba is null)
            return;
        lock (_captureGate)
        {
            _lastRgba = rgba;
            _lastFrameWidth = w;
            _lastFrameHeight = h;
        }
    }

    private byte[]? TryEncodePng(int w, int h)
    {
        var rgba = ReadFlippedRgba(w, h);
        return rgba is null ? null : EncodePng(rgba, w, h);
    }

    private byte[]? ReadFlippedRgba(int w, int h)
    {
        if (_gpu is null || w < 2 || h < 2)
            return null;
        var rgba = new byte[w * h * 4];
        _gpu.ReadRgba(rgba, w, h);
        var flipped = new byte[rgba.Length];
        var stride = w * 4;
        for (var y = 0; y < h; y++)
            Buffer.BlockCopy(rgba, y * stride, flipped, (h - 1 - y) * stride, stride);
        return flipped;
    }

    private static byte[] EncodePng(byte[] rgba, int w, int h)
    {
        using var bmp = new WriteableBitmap(
            new PixelSize(w, h),
            new Vector(96, 96),
            global::Avalonia.Platform.PixelFormat.Rgba8888,
            global::Avalonia.Platform.AlphaFormat.Opaque);
        using (var fb = bmp.Lock())
            System.Runtime.InteropServices.Marshal.Copy(rgba, 0, fb.Address, rgba.Length);

        using var stream = new MemoryStream();
        bmp.Save(stream, PngBitmapEncoderOptions.Default);
        return stream.ToArray();
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        Focus();
        var pt = e.GetCurrentPoint(this);
        _last = e.GetPosition(this);
        if (pt.Properties.IsMiddleButtonPressed && e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            _panning = true;
            _orbiting = false;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (pt.Properties.IsMiddleButtonPressed || pt.Properties.IsLeftButtonPressed || pt.Properties.IsRightButtonPressed)
        {
            _orbiting = true;
            _panning = false;
            e.Pointer.Capture(this);
            e.Handled = true;
        }
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if ((!_orbiting && !_panning) || _last is null) return;
        var pos = e.GetPosition(this);
        var dx = (float)(pos.X - _last.Value.X);
        var dy = (float)(pos.Y - _last.Value.Y);
        _last = pos;
        if (_panning)
            _camera.Pan(dx, dy);
        else
            _camera.OrbitDrag(dx, dy);
        e.Handled = true;
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_orbiting && !_panning) return;
        _orbiting = false;
        _panning = false;
        _last = null;
        e.Pointer.Capture(null);
        e.Handled = true;
    }
}
