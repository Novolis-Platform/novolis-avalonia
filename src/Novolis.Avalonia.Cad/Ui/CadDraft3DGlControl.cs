using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Ui;

/// <summary>Native Avalonia OpenGL Draft 3D shaded viewport.</summary>
/// <remarks>
/// Do not put native GPU backend types on this class. Loading the backend before Avalonia finishes
/// <see cref="OpenGlControlBase"/> context setup prevents <see cref="OnOpenGlInit"/> from running.
/// </remarks>
internal sealed class CadDraft3DGlControl : OpenGlControlBase
{
    private CadDraft3DGlGpu? _gpu;
    private string? _glError;
    private bool _glReady;
    private bool _dirty = true;
    private bool _sceneDirty = true;
    private byte[]? _lastRgba;
    private int _lastFrameWidth;
    private int _lastFrameHeight;
    private readonly object _captureGate = new();
    private CadDocument? _document;
    private Func<CadEntity, bool>? _visible;
    private Func<Guid, bool>? _selected;
    private Func<Guid, bool>? _finding;
    private Guid? _hoverId;
    private Matrix4x4 _viewProjection = Matrix4x4.Identity;
    private float? _clipY;
    private bool _fillCanvas;
    private bool _drawEdges;
    private bool _lightEdges;
    private bool _simpleLook;
    private float _gridElev;
    private float _gridStep = 0.5f;
    private float _orbitDistance = 22f;
    private CadDraft3DGlPane[]? _panes;

    public CadDraft3DGlControl()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
    }

    public bool IsReady => _glReady && _gpu is not null && _glError is null;

    public string? LastError => _glError;

    public event Action? Failed;

    public void InvalidateScene()
    {
        _sceneDirty = true;
        _gpu?.Invalidate();
        RequestPresent();
    }

    public void Present(
        CadDocument document,
        Func<CadEntity, bool> visible,
        Func<Guid, bool> selected,
        Guid? hoverId,
        Func<Guid, bool>? finding,
        Matrix4x4 viewProjection,
        float? clipY,
        bool fillCanvas,
        bool drawEdges,
        bool lightEdges,
        bool simpleLook,
        float gridElev,
        float gridStep,
        float orbitDistance,
        CadDraft3DGlPane[]? panes = null)
    {
        _document = document;
        _visible = visible;
        _selected = selected;
        _hoverId = hoverId;
        _finding = finding;
        _viewProjection = viewProjection;
        _clipY = clipY;
        _fillCanvas = fillCanvas;
        _drawEdges = drawEdges;
        _lightEdges = lightEdges;
        _simpleLook = simpleLook;
        _gridElev = gridElev;
        _gridStep = gridStep;
        _orbitDistance = orbitDistance;
        _panes = panes;
        RequestPresent();
    }

    public void RequestPresent()
    {
        _dirty = true;
        if (_glReady)
            RequestNextFrameRendering();
    }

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

    protected override void OnOpenGlInit(GlInterface gl)
    {
        try
        {
            _gpu = CadDraft3DGlBootstrap.Create(gl);
            _glError = null;
            _glReady = true;
            _dirty = true;
            _sceneDirty = true;
            RequestNextFrameRendering();
        }
        catch (Exception ex)
        {
            _glReady = false;
            _glError = ex.Message;
            Failed?.Invoke();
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
        if (_gpu is null || _document is null || _visible is null || _selected is null)
            return;
        if (!_dirty)
            return;

        _dirty = false;
        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        var w = System.Math.Max(1, (int)System.Math.Round(Bounds.Width * scale));
        var h = System.Math.Max(1, (int)System.Math.Round(Bounds.Height * scale));
        var rebuild = _sceneDirty;
        _sceneDirty = false;
        try
        {
            _gpu.Render(
                _document,
                _visible,
                _selected,
                _hoverId,
                _finding,
                _viewProjection,
                framebuffer,
                w,
                h,
                _clipY,
                _fillCanvas,
                _drawEdges,
                _lightEdges,
                _simpleLook,
                rebuild,
                _gridElev,
                _gridStep,
                _orbitDistance,
                ScalePanes(_panes, scale, w, h));
            RememberFrame(w, h);
        }
        catch (Exception ex)
        {
            _glError = ex.Message;
            _glReady = false;
            Failed?.Invoke();
        }
    }

    private static CadDraft3DGlPane[]? ScalePanes(CadDraft3DGlPane[]? panes, double scale, int framebufferWidth, int framebufferHeight)
    {
        if (panes is null || panes.Length == 0)
            return null;

        var scaled = new CadDraft3DGlPane[panes.Length];
        for (var i = 0; i < panes.Length; i++)
        {
            var pane = panes[i];
            var x = (int)System.Math.Round(pane.X * scale);
            var yTop = (int)System.Math.Round(pane.Y * scale);
            var width = System.Math.Max(1, (int)System.Math.Round(pane.Width * scale));
            var height = System.Math.Max(1, (int)System.Math.Round(pane.Height * scale));
            var y = framebufferHeight - yTop - height;
            scaled[i] = pane with { X = x, Y = y, Width = width, Height = height };
        }

        return scaled;
    }

    private void RememberFrame(int w, int h)
    {
        if (_gpu is null || w < 2 || h < 2)
            return;
        var rgba = new byte[w * h * 4];
        _gpu.ReadRgba(rgba, w, h);
        var flipped = new byte[rgba.Length];
        var stride = w * 4;
        for (var y = 0; y < h; y++)
            Buffer.BlockCopy(rgba, y * stride, flipped, (h - 1 - y) * stride, stride);

        lock (_captureGate)
        {
            _lastRgba = flipped;
            _lastFrameWidth = w;
            _lastFrameHeight = h;
        }
    }

    private static byte[] EncodePng(byte[] rgba, int w, int h)
    {
        using var bmp = new WriteableBitmap(
            new PixelSize(w, h),
            new global::Avalonia.Vector(96, 96),
            global::Avalonia.Platform.PixelFormat.Rgba8888,
            global::Avalonia.Platform.AlphaFormat.Opaque);
        using (var fb = bmp.Lock())
            System.Runtime.InteropServices.Marshal.Copy(rgba, 0, fb.Address, rgba.Length);

        using var stream = new MemoryStream();
        bmp.Save(stream, PngBitmapEncoderOptions.Default);
        return stream.ToArray();
    }
}
