using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Novolis.Avalonia.Cad.Commands;
using Novolis.Avalonia.Cad.Core;
using Novolis.Avalonia.Cad.Services;
using Novolis.Avalonia.Cad.Session;
using Novolis.Cad.Primitives;
using Novolis.Simulation.View;
using Novolis.Cad.Evaluation;
using Novolis.Cad.Query;

namespace Novolis.Avalonia.Cad.Ui;

/// <summary>
/// Pure Avalonia 3D drafting viewport (no Raylib): perspective wireframe, box grid,
/// snap-to-grid, grip point edit, and axis-locked moves. Drawing plane is <c>Y = DrawElevation</c>.
/// </summary>
public sealed class CadDraft3DViewport : Panel
{
    private readonly CadDocumentSession _session;
    private readonly CadEditorSettings _settings;
    private readonly CadCommandDispatcher _dispatcher;
    private readonly CadCommandBus _bus;
    private readonly CadToolController _tools;

    private readonly OrbitCameraRig[] _paneOrbits =
    [
        CreateOrbit(),
        CreateOrbit(),
        CreateOrbit(),
        CreateOrbit(),
    ];
    private CadDraft3DLayout _layout = CadDraft3DLayout.Single;
    private int _activePane;
    private OrbitCameraRig _orbit => _paneOrbits[_layout == CadDraft3DLayout.Quad ? _activePane : 0];

    private CadDocument? _fittedDocument;
    private CadDocument? _gridBoundsDocument;
    private float _gridElev;
    private bool _gridElevDirty = true;
    private Size _arrangedSize;
    private bool _pendingFit = true;
    private float _lastFrameRadius = 5f;
    private bool _orbiting;
    private bool _panning;
    private bool _cameraRefreshQueued;
    private bool _moving;
    private bool _marking;
    private Point _lastPointer;
    private Point _movePointerStart;
    private Point _markStart;
    private Point _markEnd;
    private Vector3 _moveStartHit;
    private Vector3 _moveApplied;
    private EntityGeometrySnapshot? _moveBefore;
    private GripKind? _activeGrip;
    private CadEntity? _gripEntity;
    private Guid? _hoverId;
    private CadComponentPick? _hoverComponent;
    private CadMoveAxis _hoverAxis;
    private CadMoveAxis _moveAxis;
    private readonly List<Guid> _moveRootIds = [];
    private bool _movingComponents;
    private CadComponentEditState? _componentEdit;
    private readonly HashSet<Guid> _findingIds = [];
    private readonly CadDraft3DShadePainter _shade = new();
    private readonly CadDraft3DPicker _picker = new();
    private readonly CadDraft3DGlControl _glView = new();
    private readonly Image _shadeView = new()
    {
        IsHitTestVisible = false,
        Stretch = Stretch.Fill,
        HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Stretch,
        VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Stretch,
    };
    private readonly CadDraft3DPaintLayer _backLayer;
    private readonly CadDraft3DPaintLayer _frontLayer;
    private readonly CadDraft3DDisplayChip[] _displayChips;
    private readonly CadDraft3DDisplayMenu _displayMenu = new();
    private readonly CadDraftDisplayMode?[] _paneDisplay = new CadDraftDisplayMode?[4];
    private string _displayChipIdPrefix = "cad.draft3d.display";

    public CadSessionService? SessionService { get; set; }

    public void SetDisplayChipIdPrefix(string prefix)
    {
        _displayChipIdPrefix = prefix;
        foreach (var chip in _displayChips)
            chip.SetIdPrefix(prefix);
        _displayMenu.SetIdPrefix(prefix);
    }

    private const float PickPixels = 14f;

    private static readonly IBrush CanvasBrush = new SolidColorBrush(Color.FromRgb(18, 22, 28));
    private static readonly IPen GridFloorPen = new Pen(new SolidColorBrush(Color.FromArgb(70, 120, 150, 170)), 1);
    private static readonly IPen GridMajorPen = new Pen(new SolidColorBrush(Color.FromArgb(110, 140, 170, 190)), 1.2);
    private static readonly IPen GridVertPen = new Pen(new SolidColorBrush(Color.FromArgb(45, 100, 130, 150)), 1);
    private static readonly IPen SketchPen = new Pen(new SolidColorBrush(Color.FromRgb(190, 210, 230)), 1.4);
    private static readonly IPen SolidPen = new Pen(new SolidColorBrush(Color.FromRgb(140, 170, 190)), 1.5);
    private static readonly IPen SelectedPen = new Pen(new SolidColorBrush(Color.FromRgb(255, 200, 90)), 2.2);
    private static readonly IPen FindingPen = new Pen(new SolidColorBrush(Color.FromRgb(232, 84, 84)), 2.4);
    private static readonly IPen HoverPen = new Pen(new SolidColorBrush(Color.FromRgb(120, 190, 255)), 2.0);
    private static readonly IPen LevelPen = new Pen(
        new SolidColorBrush(Color.FromArgb(160, 255, 180, 70)),
        1.5,
        dashStyle: new DashStyle([4.0, 3.0], 0));
    private static readonly IBrush GripFill = new SolidColorBrush(Color.FromRgb(32, 40, 48));
    private static readonly IPen GripPen = new Pen(new SolidColorBrush(Color.FromRgb(255, 210, 90)), 1.6);
    private static readonly IBrush HudBrush = new SolidColorBrush(Color.FromRgb(210, 220, 230));

    public CadDraft3DViewport(
        CadDocumentSession session,
        CadEditorSettings settings,
        CadCommandDispatcher dispatcher,
        CadCommandBus bus,
        CadToolController tools)
    {
        _session = session;
        _settings = settings;
        _dispatcher = dispatcher;
        _bus = bus;
        _tools = tools;
        Focusable = true;
        ClipToBounds = true;
        Background = Brushes.Transparent;
        _backLayer = new CadDraft3DPaintLayer(PaintBack);
        _frontLayer = new CadDraft3DPaintLayer(PaintFront);
        Children.Add(_backLayer);
        Children.Add(_glView);
        Children.Add(_shadeView);
        Children.Add(_frontLayer);
        _displayChips =
        [
            CreateDisplayChip(0),
            CreateDisplayChip(1),
            CreateDisplayChip(2),
            CreateDisplayChip(3),
        ];
        foreach (var chip in _displayChips)
            Children.Add(chip);
        _displayMenu.ModeChosen += ApplyPaneDisplay;
        Children.Add(_displayMenu);
        _glView.Failed += () => Dispatcher.UIThread.Post(RefreshView);

        _session.Changed += () =>
        {
            if (!_session.LastChangeWasSelection)
            {
                _shade.Invalidate();
                _picker.Invalidate();
                _glView.InvalidateScene();
                _gridElevDirty = true;
            }

            RefreshView();
        };
        _tools.Changed += () => RefreshView();
        _dispatcher.ToolChanged += () => RefreshView();
        _dispatcher.ElevationChanged += () => RefreshView();
        if (CadDraft3DLayoutParser.TryParse(_settings.Settings.Draft3DLayout, out var layout)
            && layout == CadDraft3DLayout.Quad)
            EnterQuadLayout();
    }

    private static OrbitCameraRig CreateOrbit() => new()
    {
        Target = new Vector3(0f, 0.5f, 0f),
        Distance = 22f,
        MinDistance = 0.02f,
        MaxDistance = 500f,
        MinPitch = -1.45f,
        Yaw = 0.85f,
        Pitch = 0.48f,
        FieldOfViewDegrees = 50f,
        SmoothRate = 0f,
    };

    private void RefreshView()
    {
        UpdateShade();
        SyncDisplayChips();
        _backLayer.InvalidateVisual();
        _frontLayer.InvalidateVisual();
        InvalidateVisual();
    }

    private void UpdateShade()
    {
        var size = Bounds.Size;
        if (size.Width < 2 || size.Height < 2)
            return;

        EnsureFitted();
        if (VisiblePanes(size).All(pane => EffectiveDisplay(pane) == CadDraftDisplayMode.Wire))
        {
            if (_shadeView.IsVisible)
                _shadeView.IsVisible = false;
            if (_glView.IsVisible)
                _glView.IsVisible = false;
            return;
        }

        var elev = _settings.Settings.DrawElevation;
        var gridElev = GridElevation();
        if (_glView.LastError is null)
        {
            if (_shadeView.IsVisible)
                _shadeView.IsVisible = false;
            if (!_glView.IsVisible)
                _glView.IsVisible = true;
            var panes = _layout == CadDraft3DLayout.Quad ? BuildGlPanes(size) : null;
            var eye = _orbit.BuildEyePosition();
            var vp = BuildViewProjection(eye, _orbit.Target, ActiveViewSize);
            var glDisplay = EffectiveDisplay();
            var rebuildSimple = panes is null
                ? CadDraftDisplay.SimpleLook(glDisplay)
                : panes.All(pane => pane.Simple);
            var rebuildEdges = panes is null
                ? CadDraftDisplay.DrawEdges(glDisplay)
                : panes.Any(pane => pane.DrawEdges);
            var rebuildFill = panes is null
                ? CadDraftDisplay.FillCanvas(glDisplay)
                : panes.Any(pane => pane.FillCanvas);
            var rebuildLight = panes is null
                ? CadDraftDisplay.LightEdges(glDisplay)
                : panes.Any(pane => pane.LightEdges);
            _glView.Present(
                _session.Document,
                entity => IsShownAtLevel(entity, elev),
                id => _session.IsSelected(id),
                _hoverId,
                id => _findingIds.Contains(id),
                vp,
                _session.SliceTopY,
                fillCanvas: rebuildFill,
                drawEdges: rebuildEdges,
                lightEdges: rebuildLight,
                simpleLook: rebuildSimple,
                gridElev: gridElev,
                gridStep: _settings.Settings.GridStep,
                orbitDistance: _orbit.Distance,
                panes: panes);
            return;
        }

        if (_glView.IsVisible)
            _glView.IsVisible = false;
        if (_layout == CadDraft3DLayout.Quad)
        {
            if (_shadeView.IsVisible)
                _shadeView.IsVisible = false;
            return;
        }

        var display = EffectiveDisplay();
        var singleEye = _orbit.BuildEyePosition();
        var singleVp = BuildViewProjection(singleEye, _orbit.Target, size);
        var bitmap = _shade.Draw(
            singleVp,
            size,
            singleEye,
            _session.Document,
            entity => IsShownAtLevel(entity, elev),
            id => _session.IsSelected(id),
            id => id == _hoverId,
            fillCanvas: CadDraftDisplay.FillCanvas(display),
            drawEdges: CadDraftDisplay.DrawEdges(display),
            lightEdges: CadDraftDisplay.LightEdges(display),
            clipY: _session.SliceTopY,
            finding: id => _findingIds.Contains(id),
            simpleLook: CadDraftDisplay.SimpleLook(display),
            pixelScale: size.Width >= 640
                && (CameraInteracting || _session.Document.Entities.Count > 1500 || _shade.ShadedPartCount > 1500)
                ? 0.5f
                : 1f,
            triangleStride: CameraInteracting
                && (_session.Document.Entities.Count > 1500 || _shade.ShadedPartCount > 1500)
                ? 2
                : 1);
        if (!ReferenceEquals(_shadeView.Source, bitmap))
            _shadeView.Source = bitmap;
        else
            _shadeView.InvalidateVisual();
        if (!_shadeView.IsVisible)
            _shadeView.IsVisible = true;
    }

    public void SetFindingMarks(IEnumerable<Guid>? ids)
    {
        _findingIds.Clear();
        if (ids is not null)
        {
            foreach (var id in ids)
                _findingIds.Add(id);
        }

        RefreshView();
    }

    public void Refresh()
    {
        _shade.Invalidate();
        _glView.InvalidateScene();
        RefreshView();
    }

    public void RefreshAfterVisibilityChange() => Refresh();

    /// <summary>
    /// PNG of the live Draft 3D view. <c>RenderTargetBitmap</c> cannot see the Silk framebuffer,
    /// so shaded captures composite the last GL frame under the front overlay.
    /// </summary>
    public bool TryCapturePng(string path)
    {
        try
        {
            UpdateLayout();
            var w = System.Math.Max(1, (int)System.Math.Ceiling(Bounds.Width));
            var h = System.Math.Max(1, (int)System.Math.Ceiling(Bounds.Height));
            if (w < 2 || h < 2)
                return false;

            using var bitmap = new RenderTargetBitmap(new PixelSize(w, h), new global::Avalonia.Vector(96, 96));
            bitmap.Render(this);
            if (_glView.IsVisible && _glView.TryGetLastFramePng() is { Length: > 0 } glPng)
            {
                using var context = bitmap.CreateDrawingContext(false);
                var origin = _glView.TranslatePoint(new Point(0, 0), this) ?? default;
                using (var stream = new MemoryStream(glPng))
                using (var image = new Bitmap(stream))
                {
                    context.DrawImage(
                        image,
                        new Rect(0, 0, image.PixelSize.Width, image.PixelSize.Height),
                        new Rect(origin.X, origin.Y, _glView.Bounds.Width, _glView.Bounds.Height));
                }

                var frontW = System.Math.Max(1, (int)System.Math.Ceiling(_frontLayer.Bounds.Width));
                var frontH = System.Math.Max(1, (int)System.Math.Ceiling(_frontLayer.Bounds.Height));
                using var front = new RenderTargetBitmap(new PixelSize(frontW, frontH), new global::Avalonia.Vector(96, 96));
                front.Render(_frontLayer);
                var frontOrigin = _frontLayer.TranslatePoint(new Point(0, 0), this) ?? default;
                context.DrawImage(
                    front,
                    new Rect(0, 0, front.PixelSize.Width, front.PixelSize.Height),
                    new Rect(frontOrigin.X, frontOrigin.Y, _frontLayer.Bounds.Width, _frontLayer.Bounds.Height));
            }

            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);
            using var output = File.Create(path);
            bitmap.Save(output, PngBitmapEncoderOptions.Default);
            return output.Length > 32;
        }
        catch
        {
            return false;
        }
    }

    private bool CameraInteracting => _orbiting || _panning;

    private void QueueCameraRefresh()
    {
        if (_cameraRefreshQueued)
            return;
        _cameraRefreshQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _cameraRefreshQueued = false;
            RefreshView();
            ViewChanged?.Invoke();
        }, DispatcherPriority.Render);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children)
            child.Measure(availableSize);
        return availableSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var rect = new Rect(finalSize);
        foreach (var child in Children)
        {
            if (child is CadDraft3DDisplayChip or CadDraft3DDisplayMenu)
                continue;
            child.Arrange(rect);
        }

        SyncDisplayChips();
        ArrangeDisplayChips(finalSize);
        ArrangeDisplayMenu(finalSize);
        if (finalSize != _arrangedSize)
        {
            _arrangedSize = finalSize;
            UpdateShade();
        }

        return finalSize;
    }

    public OrbitCameraRig Orbit => _orbit;

    public event Action? ViewChanged;

    public void Fit() => Fit(invalidate: true);

    private void Fit(bool invalidate)
    {
        if (Bounds.Width < 2 || Bounds.Height < 2)
        {
            _pendingFit = true;
            return;
        }

        var (center, radius) = EntityBounds.Compute(_session.Document);
        FrameOrbit(center, radius, invalidate);
        _fittedDocument = _session.Document;
        _pendingFit = false;
        _lastFrameRadius = radius;
    }

    public void Frame(CadEntity entity)
    {
        if (!TryFramePoints(entity, out var min, out var max))
        {
            Fit();
            return;
        }

        var radius = System.Math.Max(0.02f, (max - min).Length() * 0.5f);
        FrameOrbit((min + max) * 0.5f, radius, invalidate: true);
        _fittedDocument = _session.Document;
        _pendingFit = false;
        _lastFrameRadius = radius;
    }

    public void Frame(IReadOnlyList<Guid> ids)
    {
        if (!TryFramePoints(ids, out var min, out var max))
        {
            Fit();
            return;
        }

        var radius = System.Math.Max(0.02f, (max - min).Length() * 0.5f);
        FrameOrbit((min + max) * 0.5f, radius, invalidate: true);
        _fittedDocument = _session.Document;
        _pendingFit = false;
        _lastFrameRadius = radius;
    }

    private bool TryFramePoints(CadEntity entity, out Vector3 min, out Vector3 max)
    {
        var points = CadVec.EnumerateWorldPoints(entity).ToArray();
        if (points.Length > 0)
        {
            min = points[0];
            max = points[0];
            for (var i = 1; i < points.Length; i++)
            {
                min = Vector3.Min(min, points[i]);
                max = Vector3.Max(max, points[i]);
            }

            return true;
        }

        if (CadQuery.TryBounds(_session.Document, entity, out var bounds))
        {
            min = bounds.Min;
            max = bounds.Max;
            return true;
        }

        min = default;
        max = default;
        return false;
    }

    private bool TryFramePoints(IReadOnlyList<Guid> ids, out Vector3 min, out Vector3 max)
    {
        min = default;
        max = default;
        var any = false;
        foreach (var id in ids)
        {
            var entity = _session.Document.Entities.FirstOrDefault(item => item.Id == id);
            if (entity is null || !TryFramePoints(entity, out var emin, out var emax))
                continue;
            if (!any)
            {
                min = emin;
                max = emax;
                any = true;
                continue;
            }

            min = Vector3.Min(min, emin);
            max = Vector3.Max(max, emax);
        }

        return any;
    }

    private void FrameOrbit(Vector3 center, float radius, bool invalidate)
    {
        var target = center + new Vector3(0, MathF.Max(0.002f, radius * 0.12f), 0);
        foreach (var orbit in _paneOrbits)
        {
            orbit.SnapTarget(target);
            orbit.Distance = CadDraft3DFrameCamera.DistanceFor(radius, orbit.MinDistance, orbit.MaxDistance);
            CadDraft3DFrameCamera.UnstickFromThinSolids(orbit, _session.Document, radius);
        }

        if (!invalidate)
            return;
        RefreshView();
        ViewChanged?.Invoke();
    }

    private float GridElevation()
    {
        if (!_gridElevDirty && ReferenceEquals(_gridBoundsDocument, _session.Document))
            return _gridElev;

        _gridElev = CadDraft3DGridElevation.ForDocument(_session.Document);
        _gridBoundsDocument = _session.Document;
        _gridElevDirty = false;
        return _gridElev;
    }

    private void EnsureFitted()
    {
        if (!_pendingFit && ReferenceEquals(_fittedDocument, _session.Document))
            return;
        if (Bounds.Width < 2 || Bounds.Height < 2)
        {
            _pendingFit = true;
            return;
        }

        Fit(invalidate: false);
    }

    public void OrbitDrag(float dx, float dy)
    {
        _orbit.AddLookDelta(dx * 0.008f, -dy * 0.008f);
        NotifyCameraMoved();
    }

    public void Pan(float dx, float dy)
    {
        var eye = _orbit.BuildEyePosition();
        var forward = Vector3.Normalize(_orbit.Target - eye);
        var right = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, forward));
        var up = Vector3.Normalize(Vector3.Cross(forward, right));
        var scale = _orbit.Distance * 0.0025f;
        _orbit.Target -= right * dx * scale + up * dy * scale;
        _orbit.SnapTarget(_orbit.Target);
        NotifyCameraMoved();
    }

    public void Zoom(float wheelDelta)
    {
        _orbit.AdjustDistance(-wheelDelta * MathF.Max(0.4f, _orbit.Distance * 0.08f));
        NotifyCameraMoved();
    }

    private void NotifyCameraMoved()
    {
        if (CameraInteracting)
        {
            QueueCameraRefresh();
            return;
        }

        RefreshView();
        ViewChanged?.Invoke();
    }

    public void SetOrbit(float yaw, float pitch)
    {
        _orbit.Yaw = yaw;
        _orbit.Pitch = pitch;
        RefreshView();
        ViewChanged?.Invoke();
    }

    public void ApplyWalkCamera(CadWalkCamera walk)
    {
        CadPreviewCamera.ApplyWalkToOrbit(_orbit, walk);
        RefreshView();
        ViewChanged?.Invoke();
    }

    public void SetFieldOfView(float degrees)
    {
        if (degrees > 1f)
        {
            foreach (var orbit in _paneOrbits)
                orbit.FieldOfViewDegrees = degrees;
        }
        RefreshView();
        ViewChanged?.Invoke();
    }

    public void SetStandardView(CadStandardView view)
    {
        ApplyStandardView(_orbit, view);
        CadDraft3DFrameCamera.UnstickFromThinSolids(_orbit, _session.Document, _lastFrameRadius);
        RefreshView();
        ViewChanged?.Invoke();
    }

    public CadDraft3DLayout CurrentLayout() => _layout;

    public void SetDraft3DLayout(CadDraft3DLayout layout)
    {
        if (layout == CadDraft3DLayout.Quad)
            EnterQuadLayout();
        else
            LeaveQuadLayout();
        _settings.Settings.Draft3DLayout = CadDraft3DLayoutParser.ToStorage(_layout);
        _settings.Save();
        RefreshView();
        ViewChanged?.Invoke();
    }

    public void ToggleDraft3DLayout() =>
        SetDraft3DLayout(_layout == CadDraft3DLayout.Quad ? CadDraft3DLayout.Single : CadDraft3DLayout.Quad);

    public static bool TryParseStandardView(string? text, out CadStandardView view)
    {
        view = CadStandardView.Iso;
        if (string.IsNullOrWhiteSpace(text))
            return false;
        return Enum.TryParse(text.Trim(), ignoreCase: true, out view);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.Source is CadDraft3DDisplayChip or CadDraft3DDisplayMenu or Button
            && (_displayMenu.IsVisible || e.Source is CadDraft3DDisplayChip))
        {
            e.Handled = true;
            return;
        }

        if (_displayMenu.IsVisible)
            _displayMenu.Hide();

        Focus();
        var p = MapPointer(e.GetPosition(this), activate: true);
        var props = e.GetCurrentPoint(this).Properties;
        if (e.ClickCount == 2
            && _layout == CadDraft3DLayout.Quad
            && props.IsLeftButtonPressed
            && !e.KeyModifiers.HasFlag(KeyModifiers.Alt))
        {
            LeaveQuadLayout();
            _settings.Settings.Draft3DLayout = CadDraft3DLayoutParser.ToStorage(_layout);
            _settings.Save();
            RefreshView();
            ViewChanged?.Invoke();
            e.Handled = true;
            return;
        }

        if (TryBeginOrbitOrPanOnPress(e, p, props))
            return;

        if (props.IsRightButtonPressed)
        {
            var eye = _orbit.BuildEyePosition();
            var vp = BuildViewProjection(eye, _orbit.Target, ActiveViewSize);
            var hit = HitTestScreen(p, vp);
            CadViewportMenu.Open(this, CadViewportMenu.Build(_session, SessionService, hit?.Id));
            e.Handled = true;
            return;
        }

        if (!props.IsLeftButtonPressed)
            return;

        if (_dispatcher.ActiveTool == CadToolKind.Select)
        {
            HandleSelectToolPress(e, p);
            return;
        }

        if (_dispatcher.ActiveTool == CadToolKind.Move)
        {
            HandleMoveToolPress(e, p);
            return;
        }

        HandleDraftToolPress(e, p);
    }

    private bool TryBeginOrbitOrPanOnPress(PointerPressedEventArgs e, Point p, PointerPointProperties props)
    {
        var alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (!props.IsMiddleButtonPressed && !(props.IsLeftButtonPressed && alt))
            return false;

        if (shift && props.IsMiddleButtonPressed)
            _panning = true;
        else
            _orbiting = true;
        _lastPointer = p;
        e.Pointer.Capture(this);
        e.Handled = true;
        return true;
    }

    private void HandleSelectToolPress(PointerPressedEventArgs e, Point p)
    {
        var eye = _orbit.BuildEyePosition();
        var vp = BuildViewProjection(eye, _orbit.Target, ActiveViewSize);
        if (TryBeginGrip(p, vp))
        {
            e.Pointer.Capture(this);
            RefreshView();
            e.Handled = true;
            return;
        }

        _marking = true;
        _markStart = p;
        _markEnd = p;
        e.Pointer.Capture(this);
        RefreshView();
        e.Handled = true;
    }

    private void HandleMoveToolPress(PointerPressedEventArgs e, Point p)
    {
        var eye = _orbit.BuildEyePosition();
        var vp = BuildViewProjection(eye, _orbit.Target, ActiveViewSize);
        if (IsComponentMode())
        {
            if (CadComponentEdit.HasSelection(_session) && TrySelectionOrigin(out var componentOrigin))
            {
                var componentAxis = CadMoveGizmo.Hit3D(p, vp, ActiveViewSize, componentOrigin, ProjectOrNull);
                if (componentAxis != CadMoveAxis.None)
                {
                    BeginMoveSelection(e, p, componentAxis);
                    return;
                }
            }

            var component = HitComponent(p, vp);
            if (component is not null)
            {
                _session.SetComponents(
                    [component],
                    additive: e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Shift));
                BeginMoveSelection(e, p, CadMoveAxis.None);
                return;
            }

            RefreshView();
            e.Handled = true;
            return;
        }

        if (TrySelectionOrigin(out var origin))
        {
            var axis = CadMoveGizmo.Hit3D(p, vp, ActiveViewSize, origin, ProjectOrNull);
            if (axis != CadMoveAxis.None)
            {
                BeginMoveSelection(e, p, axis);
                return;
            }
        }

        var entity = HitTestScreen(p, vp);
        if (entity is not null)
        {
            ApplyPick(entity.Id, e.KeyModifiers);
            BeginMoveSelection(e, p, CadMoveAxis.None);
            return;
        }

        RefreshView();
        e.Handled = true;
    }

    private void BeginMoveSelection(PointerPressedEventArgs e, Point p, CadMoveAxis axis)
    {
        _moving = true;
        _moveAxis = axis;
        _moveApplied = Vector3.Zero;
        _moveRootIds.Clear();
        _movingComponents = false;
        _componentEdit = null;
        if (IsComponentMode())
        {
            if (!CadComponentEdit.TryBegin(_session, out var state, out _))
            {
                _moving = false;
                e.Handled = true;
                return;
            }

            _movingComponents = true;
            _componentEdit = state;
        }
        else
            _moveRootIds.AddRange(_session.SelectedIds);
        _movePointerStart = p;
        _lastPointer = p;
        TryHitElevation(p, out _moveStartHit);
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    private void HandleDraftToolPress(PointerPressedEventArgs e, Point p)
    {
        if (!TryHitElevation(p, out var hit))
        {
            e.Handled = true;
            return;
        }

        _tools.OnClick(SnapPlanar(hit), pixelsPerMeter: EstimatePixelsPerMeterAt(hit));
        RefreshView();
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = MapPointer(e.GetPosition(this), activate: !IsPointerBusy());
        if (_orbiting)
        {
            OrbitDrag((float)(p.X - _lastPointer.X), (float)(p.Y - _lastPointer.Y));
            _lastPointer = p;
            e.Handled = true;
            return;
        }

        if (_panning)
        {
            Pan((float)(p.X - _lastPointer.X), (float)(p.Y - _lastPointer.Y));
            _lastPointer = p;
            e.Handled = true;
            return;
        }

        if (_activeGrip is not null && _gripEntity is not null && _moveBefore is not null)
        {
            ApplyGripDrag(p);
            RefreshView();
            e.Handled = true;
            return;
        }

        if (_marking)
        {
            _markEnd = p;
            RefreshView();
            e.Handled = true;
            return;
        }

        if (_moving)
        {
            ApplyLiveMove(ComputeMoveDelta(p));
            RefreshView();
            e.Handled = true;
            return;
        }

        if (_dispatcher.ActiveTool != CadToolKind.Select && TryHitElevation(p, out var hover))
        {
            _tools.OnHover(SnapPlanar(hover));
            RefreshView();
            return;
        }

        if (_dispatcher.ActiveTool is CadToolKind.Select or CadToolKind.Move)
        {
            var eye = _orbit.BuildEyePosition();
            var vp = BuildViewProjection(eye, _orbit.Target, ActiveViewSize);
            var hoverId = HitTestScreen(p, vp)?.Id;
            var hoverComponent = IsComponentMode() ? HitComponent(p, vp) : null;
            var axis = _dispatcher.ActiveTool == CadToolKind.Move && TrySelectionOrigin(out var origin)
                ? CadMoveGizmo.Hit3D(p, vp, ActiveViewSize, origin, ProjectOrNull)
                : CadMoveAxis.None;
            if (hoverId == _hoverId && axis == _hoverAxis && SameComponent(hoverComponent, _hoverComponent))
                return;
            _hoverId = hoverId;
            _hoverComponent = hoverComponent;
            _hoverAxis = axis;
            RefreshView();
        }
    }

    private void ApplyPick(Guid id, KeyModifiers modifiers)
    {
        if (modifiers.HasFlag(KeyModifiers.Control))
        {
            if (_session.IsSelected(id))
            {
                var remaining = _session.SelectedIds.Where(selected => selected != id).ToList();
                _session.SelectEntities(remaining);
            }
            else
                _session.SetSelection(id, additive: true);
            return;
        }

        _session.SetSelection(id, additive: modifiers.HasFlag(KeyModifiers.Shift));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_marking)
            FinishMarking(e);
        else if (_moving)
            FinishMove();
        else if (_activeGrip is not null && _moveBefore is not null)
        {
            var entity = _gripEntity;
            if (entity is not null)
            {
                var after = EntityGeometrySnapshot.Capture(entity);
                _moveBefore.ApplyTo(entity);
                _bus.Execute(new MutateEntityGeometryCommand(entity.Id, _moveBefore, after));
            }
        }

        var restoreCamera = _orbiting || _panning;
        _orbiting = false;
        _panning = false;
        _moving = false;
        _marking = false;
        _moveBefore = null;
        _moveAxis = CadMoveAxis.None;
        _moveApplied = Vector3.Zero;
        _moveRootIds.Clear();
        _movingComponents = false;
        _componentEdit = null;
        _activeGrip = null;
        _gripEntity = null;
        e.Pointer.Capture(null);
        e.Handled = true;
        if (restoreCamera)
            RefreshView();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        MapPointer(e.GetPosition(this), activate: true);
        Zoom((float)e.Delta.Y);
        e.Handled = true;
    }

    private void PaintBack(DrawingContext context)
    {
        var size = Bounds.Size;
        if (size.Width < 2 || size.Height < 2)
            return;

        context.FillRectangle(CanvasBrush, new Rect(size));
        foreach (var pane in VisiblePanes(size))
        {
            using (context.PushClip(new Rect(pane.X, pane.Y, pane.Width, pane.Height)))
            using (context.PushTransform(Matrix.CreateTranslation(pane.X, pane.Y)))
                PaintBackPane(context, pane);
        }
    }

    private void PaintBackPane(DrawingContext context, CadDraft3DPane pane)
    {
        var size = new Size(pane.Width, pane.Height);
        var orbit = OrbitForPane(pane.Index);
        var eye = orbit.BuildEyePosition();
        var vp = BuildViewProjection(eye, orbit.Target, size, orbit);
        var gridElev = GridElevation();

        float? modelHalf = null;
        if (CadQuery.TryBounds(_session.Document, out var documentBounds))
        {
            var span = documentBounds.Size;
            modelHalf = MathF.Max(span.X, span.Z) * 0.5f;
        }

        var gridExtent = CadDraft3DBoxGridExtent.Compute(orbit.Distance, _settings.Settings.GridStep, modelHalf);
        CadDraft3DBoxGridPainter.Draw(
            context, vp, size, gridElev, gridExtent, _settings.Settings.GridStep,
            GridFloorPen, GridMajorPen, GridVertPen,
            volume: EffectiveDisplay(pane) == CadDraftDisplayMode.Wire);
        DrawLevelPlane(context, vp, size, gridElev);
    }

    private void PaintFront(DrawingContext context)
    {
        var size = Bounds.Size;
        if (size.Width < 2 || size.Height < 2)
            return;

        foreach (var pane in VisiblePanes(size))
        {
            using (context.PushClip(new Rect(pane.X, pane.Y, pane.Width, pane.Height)))
            using (context.PushTransform(Matrix.CreateTranslation(pane.X, pane.Y)))
                PaintFrontPane(context, pane);
            if (_layout == CadDraft3DLayout.Quad)
                DrawPaneChrome(context, pane);
        }
    }

    private void PaintFrontPane(DrawingContext context, CadDraft3DPane pane)
    {
        var size = new Size(pane.Width, pane.Height);
        var orbit = OrbitForPane(pane.Index);
        var eye = orbit.BuildEyePosition();
        var vp = BuildViewProjection(eye, orbit.Target, size, orbit);
        var elev = _settings.Settings.DrawElevation;
        DrawVisibleEntities(context, vp, size, eye, elev, EffectiveDisplay(pane));
        CadViewportOrientationHud.DrawDraft3D(context, vp, size, orbit.Target, orbit.Yaw, orbit.Pitch);
        if (pane.Index == ActivePaneIndex)
        {
            DrawComponents(context, vp, size);
            DrawGrips(context, vp, size);
            DrawMoveGizmo(context, vp, size);
            DrawMarquee(context);
            DrawHud(context, size);
        }
    }


    private void DrawVisibleEntities(
        DrawingContext context,
        Matrix4x4 vp,
        Size size,
        Vector3 eye,
        float elev,
        CadDraftDisplayMode display)
    {
        var wires = display == CadDraftDisplayMode.Wire
            || (_layout == CadDraft3DLayout.Quad && _glView.LastError is not null);
        foreach (var entity in _session.Document.Entities)
        {
            if (!entity.Visible || !IsShownAtLevel(entity, elev))
                continue;
            var selected = _session.IsSelected(entity.Id);
            var marked = _findingIds.Contains(entity.Id);
            if (display == CadDraftDisplayMode.Hidden && (IsSolid(entity) || CadEntityTessellatorHasMesh(entity)))
                continue;
            if (!wires && (IsSolid(entity) || CadEntityTessellatorHasMesh(entity)) && !marked)
                continue;
            if (!wires && !selected && !marked && !IsDraftCurve(entity))
                continue;
            var hover = entity.Id == _hoverId && !selected;
            var pen = marked ? FindingPen : selected ? SelectedPen : hover ? HoverPen : IsSolid(entity) ? SolidPen : SketchPen;
            DrawEntity(context, vp, size, entity, pen);
        }
    }

    private bool IsShownAtLevel(CadEntity entity, float elev)
    {
        _ = elev;
        return IsEntityVisible(entity);
    }

    private void DrawLevelPlane(DrawingContext context, Matrix4x4 vp, Size size, float elev)
    {
        var e = MathF.Max(2f, _settings.Settings.GridStep * 4f);
        DrawWorldLine(context, vp, size, new Vector3(-e, elev, -e), new Vector3(e, elev, -e), LevelPen);
        DrawWorldLine(context, vp, size, new Vector3(e, elev, -e), new Vector3(e, elev, e), LevelPen);
        DrawWorldLine(context, vp, size, new Vector3(e, elev, e), new Vector3(-e, elev, e), LevelPen);
        DrawWorldLine(context, vp, size, new Vector3(-e, elev, e), new Vector3(-e, elev, -e), LevelPen);
    }

    private void DrawGrips(DrawingContext context, Matrix4x4 vp, Size size)
    {
        if (_dispatcher.ActiveTool != CadToolKind.Select)
            return;
        if (_session.SelectionMode is CadSelectionMode.Face or CadSelectionMode.Edge or CadSelectionMode.Vertex)
            return;
        var selected = _session.SelectedEntity;
        if (selected is null || !IsEntityVisible(selected))
            return;

        foreach (var (_, world) in EnumerateGrips(selected))
        {
            if (!TryProject(vp, size, world, out var s))
                continue;
            context.DrawRectangle(GripFill, GripPen, new Rect(s.X - 5, s.Y - 5, 10, 10));
        }
    }

    private void DrawEntity(DrawingContext context, Matrix4x4 vp, Size size, CadEntity entity, IPen pen)
    {
        switch (entity.Kind.ToLowerInvariant())
        {
            case "line" or "wall" or "dimension" when entity.A is not null && entity.B is not null:
                DrawLineWallDimensionEntity(context, vp, size, entity, pen);
                break;
            case "rect" when entity.A is not null && entity.B is not null:
                DrawRectEntity(context, vp, size, entity, pen);
                break;
            case "circle" when entity.Center is not null:
                DrawCircleEntity(context, vp, size, entity, pen);
                break;
            case "arc" or "polyline" or "spline":
                DrawEntityPolylineFallback(context, vp, size, entity, pen);
                break;
            case "box" when CadBoxGeometry.TryGetBox(entity, out _, out _):
                CadDraft3DBoxWirePainter.Draw(context, vp, size, entity, pen);
                break;
            case "sphere" when entity.Center is not null:
                DrawSphereEntity(context, vp, size, entity, pen);
                break;
            case "cylinder" when entity.Center is not null:
                DrawCylinderEntity(context, vp, size, entity, pen);
                break;
            default:
                DrawEntityPolylineFallback(context, vp, size, entity, pen);
                break;
        }
    }

    private static void DrawLineWallDimensionEntity(
        DrawingContext context, Matrix4x4 vp, Size size, CadEntity entity, IPen pen)
    {
        var a = CadVec.To(entity.A!);
        var b = CadVec.To(entity.B!);
        DrawWorldLine(context, vp, size, a, b, pen);
        if (!entity.Kind.Equals("wall", StringComparison.OrdinalIgnoreCase))
            return;

        var h = entity.Height > 0 ? entity.Height : 2.4f;
        var up = new Vector3(0, h, 0);
        DrawWorldLine(context, vp, size, a + up, b + up, pen);
        DrawWorldLine(context, vp, size, a, a + up, pen);
        DrawWorldLine(context, vp, size, b, b + up, pen);
    }

    private static void DrawRectEntity(DrawingContext context, Matrix4x4 vp, Size size, CadEntity entity, IPen pen)
    {
        var a = CadVec.To(entity.A!);
        var b = CadVec.To(entity.B!);
        var p0 = new Vector3(a.X, a.Y, a.Z);
        var p1 = new Vector3(b.X, a.Y, a.Z);
        var p2 = new Vector3(b.X, a.Y, b.Z);
        var p3 = new Vector3(a.X, a.Y, b.Z);
        DrawWorldLine(context, vp, size, p0, p1, pen);
        DrawWorldLine(context, vp, size, p1, p2, pen);
        DrawWorldLine(context, vp, size, p2, p3, pen);
        DrawWorldLine(context, vp, size, p3, p0, pen);
    }

    private static void DrawCircleEntity(DrawingContext context, Matrix4x4 vp, Size size, CadEntity entity, IPen pen)
    {
        var c = CadVec.To(entity.Center!);
        var r = entity.Radius;
        Vector3? prev = null;
        for (var i = 0; i <= 32; i++)
        {
            var ang = i / 32f * MathF.PI * 2f;
            var pt = c + new Vector3(MathF.Cos(ang) * r, 0, MathF.Sin(ang) * r);
            if (prev is { } prevPt)
                DrawWorldLine(context, vp, size, prevPt, pt, pen);
            prev = pt;
        }
    }


    private static void DrawSphereEntity(DrawingContext context, Matrix4x4 vp, Size size, CadEntity entity, IPen pen)
    {
        var c = CadVec.To(entity.Center!);
        var r = entity.Radius;
        DrawCircleXZ(context, vp, size, c, r, pen);
        DrawCircleXY(context, vp, size, c, r, pen);
        DrawCircleYZ(context, vp, size, c, r, pen);
    }

    private static void DrawCylinderEntity(DrawingContext context, Matrix4x4 vp, Size size, CadEntity entity, IPen pen)
    {
        var c = CadVec.To(entity.Center!);
        var r = entity.Radius;
        var h = entity.Height > 0 ? entity.Height : r * 2;
        var axis = CadCylinderAxis.Of(entity);
        CadCylinderAxis.Basis(axis, out var u, out var v);
        var bottom = c - axis * (h * 0.5f);
        var top = c + axis * (h * 0.5f);
        DrawCircleOnPlane(context, vp, size, bottom, u, v, r, pen);
        DrawCircleOnPlane(context, vp, size, top, u, v, r, pen);
        for (var i = 0; i < 4; i++)
        {
            var ang = i / 4f * MathF.PI * 2f;
            var o = (MathF.Cos(ang) * u + MathF.Sin(ang) * v) * r;
            DrawWorldLine(context, vp, size, bottom + o, top + o, pen);
        }
    }

    private static void DrawEntityPolylineFallback(
        DrawingContext context, Matrix4x4 vp, Size size, CadEntity entity, IPen pen)
    {
        var pts = CadVec.EnumerateWorldPoints(entity).ToList();
        for (var i = 1; i < pts.Count; i++)
            DrawWorldLine(context, vp, size, pts[i - 1], pts[i], pen);
        if (entity.Closed && pts.Count >= 3)
            DrawWorldLine(context, vp, size, pts[^1], pts[0], pen);
    }

    private static void DrawCircleOnPlane(
        DrawingContext context, Matrix4x4 vp, Size size, Vector3 c, Vector3 u, Vector3 v, float r, IPen pen)
    {
        Vector3? prev = null;
        for (var i = 0; i <= 24; i++)
        {
            var ang = i / 24f * MathF.PI * 2f;
            var pt = c + (MathF.Cos(ang) * u + MathF.Sin(ang) * v) * r;
            if (prev is { } p)
                DrawWorldLine(context, vp, size, p, pt, pen);
            prev = pt;
        }
    }

    private static void DrawCircleXZ(DrawingContext context, Matrix4x4 vp, Size size, Vector3 c, float r, IPen pen)
    {
        Vector3? prev = null;
        for (var i = 0; i <= 24; i++)
        {
            var ang = i / 24f * MathF.PI * 2f;
            var pt = c + new Vector3(MathF.Cos(ang) * r, 0, MathF.Sin(ang) * r);
            if (prev is { } p)
                DrawWorldLine(context, vp, size, p, pt, pen);
            prev = pt;
        }
    }

    private static void DrawCircleXY(DrawingContext context, Matrix4x4 vp, Size size, Vector3 c, float r, IPen pen)
    {
        Vector3? prev = null;
        for (var i = 0; i <= 24; i++)
        {
            var ang = i / 24f * MathF.PI * 2f;
            var pt = c + new Vector3(MathF.Cos(ang) * r, MathF.Sin(ang) * r, 0);
            if (prev is { } p)
                DrawWorldLine(context, vp, size, p, pt, pen);
            prev = pt;
        }
    }

    private static void DrawCircleYZ(DrawingContext context, Matrix4x4 vp, Size size, Vector3 c, float r, IPen pen)
    {
        Vector3? prev = null;
        for (var i = 0; i <= 24; i++)
        {
            var ang = i / 24f * MathF.PI * 2f;
            var pt = c + new Vector3(0, MathF.Cos(ang) * r, MathF.Sin(ang) * r);
            if (prev is { } p)
                DrawWorldLine(context, vp, size, p, pt, pen);
            prev = pt;
        }
    }

    private void DrawHud(DrawingContext context, Size size)
    {
        var snap = _settings.Settings.SnapToGrid ? "SNAP" : "snap off";
        var lockAxis = _settings.Settings.AxisLock.ToUpperInvariant();
        if (lockAxis is "NONE" or "")
            lockAxis = "FREE";
        else
            lockAxis = "LOCK " + lockAxis;
        var text = $"{snap}  ·  grid {_settings.Settings.GridStep:0.##} m  ·  {lockAxis}  ·  MMB orbit";
        var typeface = new Typeface("Segoe UI, Consolas, monospace");
        var formatted = new FormattedText(
            text,
            System.Globalization.CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            typeface,
            12,
            HudBrush);
        context.DrawText(formatted, new Point(78, size.Height - 20));
    }

    private void DrawMoveGizmo(DrawingContext context, Matrix4x4 vp, Size size)
    {
        if (_dispatcher.ActiveTool != CadToolKind.Move || !TrySelectionOrigin(out var origin))
            return;
        CadMoveGizmo.Draw3D(context, vp, size, origin, _hoverAxis, ProjectOrNull);
    }

    private void DrawMarquee(DrawingContext context)
    {
        if (!_marking)
            return;
        var rect = new Rect(_markStart, _markEnd);
        if (rect.Width < 3 && rect.Height < 3)
            return;
        context.DrawRectangle(
            new SolidColorBrush(Color.FromArgb(40, 120, 190, 255)),
            new Pen(new SolidColorBrush(Color.FromRgb(120, 190, 255)), 1),
            rect);
    }

    private void FinishMarking(PointerReleasedEventArgs e)
    {
        var dragged = Point.Distance(_markStart, _markEnd) >= 4;
        if (dragged)
        {
            ApplyMarquee(e.KeyModifiers);
            return;
        }

        var eye = _orbit.BuildEyePosition();
        var vp = BuildViewProjection(eye, _orbit.Target, ActiveViewSize);
        if (IsComponentMode())
        {
            var component = HitComponent(_markStart, vp);
            if (component is not null)
                _session.SetComponents([component], additive: e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            else if (!e.KeyModifiers.HasFlag(KeyModifiers.Control) && !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
                _session.SetSelection(null);
            return;
        }

        var entity = HitTestScreen(_markStart, vp);
        if (entity is not null)
            ApplyPick(entity.Id, e.KeyModifiers);
        else if (!e.KeyModifiers.HasFlag(KeyModifiers.Control) && !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            _session.SetSelection(null);
    }

    private void ApplyMarquee(KeyModifiers modifiers)
    {
        var rect = new Rect(_markStart, _markEnd);
        var eye = _orbit.BuildEyePosition();
        var vp = BuildViewProjection(eye, _orbit.Target, ActiveViewSize);
        var hits = new List<Guid>();
        foreach (var entity in _session.Document.Entities)
        {
            if (!entity.Visible || !IsEntityVisible(entity))
                continue;
            if (!CadQuery.TryBounds(_session.Document, entity, out var bounds))
                continue;
            if (BoundsHitMarquee(bounds, rect, vp, ActiveViewSize))
                hits.Add(entity.Id);
        }

        if (modifiers.HasFlag(KeyModifiers.Control) || modifiers.HasFlag(KeyModifiers.Shift))
        {
            foreach (var id in hits)
                _session.SetSelection(id, additive: true);
            return;
        }

        if (hits.Count == 0)
            _session.SetSelection(null);
        else
            _session.SelectEntities(hits);
    }

    private static bool BoundsHitMarquee(CadQueryBounds bounds, Rect rect, Matrix4x4 vp, Size size)
    {
        var min = new Point(double.PositiveInfinity, double.PositiveInfinity);
        var max = new Point(double.NegativeInfinity, double.NegativeInfinity);
        var any = false;
        foreach (var corner in BoundsCorners(bounds))
        {
            if (!TryProject(vp, size, corner, out var screen))
                continue;
            any = true;
            min = new Point(System.Math.Min(min.X, screen.X), System.Math.Min(min.Y, screen.Y));
            max = new Point(System.Math.Max(max.X, screen.X), System.Math.Max(max.Y, screen.Y));
        }

        return any && rect.Intersects(new Rect(min, max));
    }

    private static IEnumerable<Vector3> BoundsCorners(CadQueryBounds bounds)
    {
        yield return new Vector3(bounds.Min.X, bounds.Min.Y, bounds.Min.Z);
        yield return new Vector3(bounds.Max.X, bounds.Min.Y, bounds.Min.Z);
        yield return new Vector3(bounds.Min.X, bounds.Max.Y, bounds.Min.Z);
        yield return new Vector3(bounds.Max.X, bounds.Max.Y, bounds.Min.Z);
        yield return new Vector3(bounds.Min.X, bounds.Min.Y, bounds.Max.Z);
        yield return new Vector3(bounds.Max.X, bounds.Min.Y, bounds.Max.Z);
        yield return new Vector3(bounds.Min.X, bounds.Max.Y, bounds.Max.Z);
        yield return new Vector3(bounds.Max.X, bounds.Max.Y, bounds.Max.Z);
    }

    private void FinishMove()
    {
        if (_movingComponents && _componentEdit is { } edit)
        {
            var after = CadComponentEdit.Capture(_session.Document, edit);
            var afterPicks = edit.Picks.ToList();
            CadComponentEdit.Restore(_session.Document, edit.Before);
            if (_moveApplied != Vector3.Zero)
            {
                _bus.Execute(new CadMoveComponentsCommand(
                    "Move",
                    edit.Before,
                    after,
                    edit.BeforePicks,
                    afterPicks));
            }
            else
            {
                _session.SetComponents(edit.BeforePicks);
                _session.Notify();
            }

            return;
        }

        if (_moveRootIds.Count == 0 || _moveApplied == Vector3.Zero)
            return;
        CadQuery.TranslateGraphs(_session.Document, _moveRootIds, -_moveApplied.X, -_moveApplied.Y, -_moveApplied.Z);
        _bus.Execute(new MoveEntitiesCommand(_moveRootIds, _moveApplied.X, _moveApplied.Y, _moveApplied.Z));
    }

    private void ApplyLiveMove(Vector3 wanted)
    {
        var step = wanted - _moveApplied;
        if (step == Vector3.Zero)
            return;
        if (_movingComponents && _componentEdit is { } edit)
        {
            CadComponentEdit.Translate(_session.Document, edit, step);
            _session.SetComponents(edit.Picks);
            _moveApplied = wanted;
            _session.Notify();
            return;
        }

        CadQuery.TranslateGraphs(_session.Document, _moveRootIds, step.X, step.Y, step.Z);
        _moveApplied = wanted;
        _session.Notify();
    }

    private bool TrySelectionOrigin(out Vector3 origin)
    {
        if (CadComponentEdit.TryPivot(_session, out origin))
            return true;

        origin = default;
        var any = false;
        var min = Vector3.Zero;
        var max = Vector3.Zero;
        foreach (var id in _session.SelectedIds)
        {
            var entity = _session.Document.Entities.FirstOrDefault(item => item.Id == id);
            if (entity is null || !CadQuery.TryBounds(_session.Document, entity, out var bounds))
                continue;
            if (!any)
            {
                min = bounds.Min;
                max = bounds.Max;
                any = true;
                continue;
            }

            min = Vector3.Min(min, bounds.Min);
            max = Vector3.Max(max, bounds.Max);
        }

        if (!any)
            return false;
        origin = (min + max) * 0.5f;
        return true;
    }

    private static Point? ProjectOrNull(Matrix4x4 vp, Size size, Vector3 world) =>
        TryProject(vp, size, world, out var screen) ? screen : null;

    private static void DrawWorldLine(
        DrawingContext context,
        Matrix4x4 vp,
        Size size,
        Vector3 a,
        Vector3 b,
        IPen pen) =>
        CadDraft3DWorldLine.Draw(context, vp, size, a, b, pen);

    private Matrix4x4 BuildViewProjection(Vector3 eye, Vector3 target, Size size) =>
        BuildViewProjection(eye, target, size, _orbit);

    private static Matrix4x4 BuildViewProjection(Vector3 eye, Vector3 target, Size size, OrbitCameraRig orbit)
    {
        var view = CadDraft3DProjection.CreateLookAt(eye, target, Vector3.UnitY);
        var aspect = (float)(size.Width / System.Math.Max(1, size.Height));
        var proj = Matrix4x4.CreatePerspectiveFieldOfView(
            orbit.FieldOfViewDegrees * (MathF.PI / 180f),
            aspect,
            0.05f,
            2000f);
        return view * proj;
    }

    private static bool TryProject(Matrix4x4 vp, Size size, Vector3 world, out Point screen) =>
        CadDraft3DProjection.TryProject(vp, size, world, out screen);

    private bool TryHitElevation(Point screen, out Vector3 hit) =>
        CadModelPick.TryHitElevationPlane(
            _orbit.BuildEyePosition(),
            _orbit.Target,
            _orbit.FieldOfViewDegrees,
            ActiveViewSize,
            screen,
            _settings.Settings.DrawElevation,
            out hit);

    /// <summary>
    /// Axis-constrained move delta. Y lock maps screen pixels → meters (stable), not ray/plane (explosive).
    /// </summary>
    private Vector3 ComputeMoveDelta(Point screen)
    {
        if (_moveAxis != CadMoveAxis.None)
            return ComputeAxisMoveDelta(screen);

        var ppm = MathF.Max(8f, EstimatePixelsPerMeterAt(_moveStartHit));
        var lockAxis = _settings.Settings.AxisLock.Trim().ToLowerInvariant();

        if (lockAxis == "y")
        {
            var dyPixels = (float)(screen.Y - _movePointerStart.Y);
            var worldDy = -dyPixels / ppm; // screen up → world up
            if (_settings.Settings.SnapToGrid)
            {
                var step = MathF.Max(0.001f, _settings.Settings.GridStep);
                worldDy = MathF.Round(worldDy / step) * step;
            }

            return new Vector3(0, worldDy, 0);
        }

        if (!TryHitElevation(screen, out var hit))
            return Vector3.Zero;

        hit = SnapPlanar(hit);
        var delta = hit - _moveStartHit;
        var locked = lockAxis switch
        {
            "x" => new Vector3(delta.X, 0, 0),
            "z" => new Vector3(0, 0, delta.Z),
            _ => delta with { Y = 0 },
        };
        if (_moveAxis == CadMoveAxis.None)
            return locked;
        var axis = CadMoveGizmo.AxisVector(_moveAxis);
        return axis * Vector3.Dot(locked == Vector3.Zero ? delta : locked, axis);
    }

    private Vector3 ComputeAxisMoveDelta(Point screen)
    {
        if (!TrySelectionOrigin(out var origin) || _moveAxis == CadMoveAxis.None)
            return Vector3.Zero;
        var eye = _orbit.BuildEyePosition();
        var vp = BuildViewProjection(eye, _orbit.Target, ActiveViewSize);
        if (ProjectOrNull(vp, ActiveViewSize, origin) is not { } start
            || ProjectOrNull(vp, ActiveViewSize, origin + CadMoveGizmo.AxisVector(_moveAxis)) is not { } unit)
            return Vector3.Zero;
        var axis = new Vector2((float)(unit.X - start.X), (float)(unit.Y - start.Y));
        var len = axis.Length();
        if (len < 1f)
            return Vector3.Zero;
        axis /= len;
        var drag = new Vector2((float)(screen.X - _movePointerStart.X), (float)(screen.Y - _movePointerStart.Y));
        var meters = Vector2.Dot(drag, axis) / len;
        if (_settings.Settings.SnapToGrid)
        {
            var step = MathF.Max(0.001f, _settings.Settings.GridStep);
            meters = MathF.Round(meters / step) * step;
        }

        return CadMoveGizmo.AxisVector(_moveAxis) * meters;
    }

    private Vector3 SnapPlanar(Vector3 world)
    {
        var y = _settings.Settings.DrawElevation;
        if (!_settings.Settings.SnapToGrid)
            return world with { Y = y };
        var step = MathF.Max(0.001f, _settings.Settings.GridStep);
        return new Vector3(
            MathF.Round(world.X / step) * step,
            y,
            MathF.Round(world.Z / step) * step);
    }

    private bool TryBeginGrip(Point screen, Matrix4x4 vp)
    {
        var selected = _session.SelectedEntity;
        if (selected is null || !IsEntityVisible(selected))
            return false;

        var size = ActiveViewSize;
        GripKind? best = null;
        var bestDist = PickPixels;
        foreach (var (kind, world) in EnumerateGrips(selected))
        {
            if (!TryProject(vp, size, world, out var s))
                continue;
            var d = (float)Point.Distance(screen, s);
            if (d <= bestDist)
            {
                bestDist = d;
                best = kind;
            }
        }

        if (best is null)
            return false;

        _activeGrip = best;
        _gripEntity = selected;
        _moveBefore = EntityGeometrySnapshot.Capture(selected);
        _movePointerStart = screen;
        _lastPointer = screen;
        TryHitElevation(screen, out _moveStartHit);
        return true;
    }

    private void ApplyGripDrag(Point screen)
    {
        if (_gripEntity is null || _activeGrip is null || _moveBefore is null)
            return;

        _moveBefore.ApplyTo(_gripEntity);
        var lockAxis = _settings.Settings.AxisLock.Trim().ToLowerInvariant();
        Vector3 world;
        if (lockAxis == "y")
        {
            var ppm = MathF.Max(8f, EstimatePixelsPerMeterAt(_moveStartHit));
            var dyPixels = (float)(screen.Y - _movePointerStart.Y);
            var worldDy = -dyPixels / ppm;
            if (_settings.Settings.SnapToGrid)
            {
                var step = MathF.Max(0.001f, _settings.Settings.GridStep);
                worldDy = MathF.Round(worldDy / step) * step;
            }

            world = _moveStartHit + new Vector3(0, worldDy, 0);
        }
        else
        {
            if (!TryHitElevation(screen, out world))
                return;
            world = SnapPlanar(world);
            if (lockAxis == "x")
                world = new Vector3(world.X, _moveStartHit.Y, _moveStartHit.Z);
            else if (lockAxis == "z")
                world = new Vector3(_moveStartHit.X, _moveStartHit.Y, world.Z);
        }

        ApplyGripToEntity(_gripEntity, _activeGrip.Value, world);
        _session.Notify();
    }

    private static void ApplyGripToEntity(CadEntity entity, GripKind grip, Vector3 world)
    {
        switch (entity.Kind.ToLowerInvariant())
        {
            case "line" or "wall" or "dimension":
                ApplyLineWallGrip(entity, grip, world);
                break;
            case "rect" when entity.A is not null && entity.B is not null:
                ApplyRectGrip(entity, grip, world);
                break;
            case "circle" when entity.Center is not null:
                ApplyCircleGrip(entity, grip, world);
                break;
            case "box" when entity.Center is not null && entity.HalfExtents is { Length: >= 3 }:
                ApplyBoxGrip(entity, grip, world);
                break;
        }
    }

    private static void ApplyLineWallGrip(CadEntity entity, GripKind grip, Vector3 world)
    {
        if (grip == GripKind.LineA)
            entity.A = CadVec.Xyz(world.X, world.Y, world.Z);
        else if (grip == GripKind.LineB)
            entity.B = CadVec.Xyz(world.X, world.Y, world.Z);
    }

    private static void ApplyRectGrip(CadEntity entity, GripKind grip, Vector3 world)
    {
        var a = CadVec.To(entity.A!);
        if (grip == GripKind.RectA)
            entity.A = CadVec.Xyz(world.X, a.Y, world.Z);
        else if (grip == GripKind.RectB)
            entity.B = CadVec.Xyz(world.X, a.Y, world.Z);
    }

    private static void ApplyCircleGrip(CadEntity entity, GripKind grip, Vector3 world)
    {
        if (grip == GripKind.CircleRadius)
        {
            var c = CadVec.To(entity.Center!);
            entity.Radius = MathF.Max(0.05f, Vector3.Distance(
                new Vector3(world.X, 0, world.Z),
                new Vector3(c.X, 0, c.Z)));
            return;
        }

        if (grip == GripKind.CircleCenter)
            entity.Center = CadVec.Xyz(world.X, world.Y, world.Z);
    }

    private static void ApplyBoxGrip(CadEntity entity, GripKind grip, Vector3 world)
    {
        switch (grip)
        {
            case GripKind.BoxMinX:
                ResizeBoxAxisX(entity, world, min: true);
                break;
            case GripKind.BoxMaxX:
                ResizeBoxAxisX(entity, world, min: false);
                break;
            case GripKind.BoxMinZ:
                ResizeBoxAxisZ(entity, world, min: true);
                break;
            case GripKind.BoxMaxZ:
                ResizeBoxAxisZ(entity, world, min: false);
                break;
            case GripKind.BoxCenter:
                entity.Center = CadVec.Xyz(world.X, world.Y, world.Z);
                break;
        }
    }

    private static void ResizeBoxAxisX(CadEntity entity, Vector3 world, bool min) =>
        CadBoxAxisResizer.ResizeX(entity, world, min);

    private static void ResizeBoxAxisZ(CadEntity entity, Vector3 world, bool min) =>
        CadBoxAxisResizer.ResizeZ(entity, world, min);

    private bool IsComponentMode() =>
        _session.SelectionMode is CadSelectionMode.Face or CadSelectionMode.Edge or CadSelectionMode.Vertex;

    private CadComponentPick? HitComponent(Point screen, Matrix4x4 vp) =>
        _picker.HitComponent(
            _session.Document,
            entity => entity.Visible && IsEntityVisible(entity),
            _orbit.BuildEyePosition(),
            _orbit.Target,
            _orbit.FieldOfViewDegrees,
            ActiveViewSize,
            screen,
            vp,
            PickPixels,
            _session.SliceTopY,
            includeVolumes: EffectiveDisplay() == CadDraftDisplayMode.Wire,
            _session.SelectionMode);

    private static bool SameComponent(CadComponentPick? left, CadComponentPick? right) =>
        left is null && right is null
        || left is not null && right is not null && left.SameAs(right);

    private void DrawComponents(DrawingContext context, Matrix4x4 vp, Size size)
    {
        if (!IsComponentMode())
            return;
        if (_hoverComponent is { } hover)
            DrawComponent(context, vp, size, hover, hover: true);
        foreach (var pick in _session.SelectedComponents)
            DrawComponent(context, vp, size, pick, hover: false);
    }

    private void DrawComponent(DrawingContext context, Matrix4x4 vp, Size size, CadComponentPick pick, bool hover)
    {
        var fill = hover
            ? new SolidColorBrush(Color.FromArgb(50, 255, 210, 80))
            : new SolidColorBrush(Color.FromArgb(80, 80, 170, 255));
        var pen = hover
            ? new Pen(new SolidColorBrush(Color.FromRgb(255, 210, 80)), 2)
            : new Pen(new SolidColorBrush(Color.FromRgb(80, 170, 255)), 2.5);
        if (pick.Kind == CadComponentKind.Face)
        {
            foreach (var (a, b, c) in _picker.FaceTriangles(_session.Document, pick))
                DrawWorldTriangle(context, vp, size, a, b, c, fill, pen);
            return;
        }

        if (pick.Kind == CadComponentKind.Edge)
        {
            DrawWorldLine(context, vp, size, pick.Point, pick.PointB, pen);
            return;
        }

        if (!TryProject(vp, size, pick.Point, out var screen))
            return;
        context.DrawEllipse(fill, pen, screen, 5, 5);
    }

    private static void DrawWorldTriangle(
        DrawingContext context,
        Matrix4x4 vp,
        Size size,
        Vector3 a,
        Vector3 b,
        Vector3 c,
        IBrush fill,
        IPen pen)
    {
        if (!TryProject(vp, size, a, out var sa)
            || !TryProject(vp, size, b, out var sb)
            || !TryProject(vp, size, c, out var sc))
            return;
        var geometry = new StreamGeometry();
        using (var draw = geometry.Open())
        {
            draw.BeginFigure(sa, isFilled: true);
            draw.LineTo(sb);
            draw.LineTo(sc);
            draw.EndFigure(isClosed: true);
        }

        context.DrawGeometry(fill, pen, geometry);
    }

    private CadEntity? HitTestScreen(Point screen, Matrix4x4 vp) =>
        _picker.Hit(
            _session.Document,
            entity => entity.Visible && IsEntityVisible(entity),
            _orbit.BuildEyePosition(),
            _orbit.Target,
            _orbit.FieldOfViewDegrees,
            ActiveViewSize,
            screen,
            vp,
            PickPixels,
            _session.SliceTopY,
            includeVolumes: EffectiveDisplay() == CadDraftDisplayMode.Wire);

    private static IEnumerable<(GripKind Kind, Vector3 World)> EnumerateGrips(CadEntity entity)
    {
        switch (entity.Kind.ToLowerInvariant())
        {
            case "line" or "wall" or "dimension" when entity.A is not null && entity.B is not null:
                yield return (GripKind.LineA, CadVec.To(entity.A));
                yield return (GripKind.LineB, CadVec.To(entity.B));
                break;
            case "rect" when entity.A is not null && entity.B is not null:
                yield return (GripKind.RectA, CadVec.To(entity.A));
                yield return (GripKind.RectB, CadVec.To(entity.B));
                break;
            case "circle" when entity.Center is not null:
            {
                var c = CadVec.To(entity.Center);
                yield return (GripKind.CircleCenter, c);
                yield return (GripKind.CircleRadius, c + new Vector3(entity.Radius, 0, 0));
                break;
            }
            case "box" when entity.Center is not null && entity.HalfExtents is { Length: >= 3 }:
            {
                var c = CadVec.To(entity.Center);
                var hx = entity.HalfExtents[0];
                var hz = entity.HalfExtents[2];
                yield return (GripKind.BoxCenter, c);
                yield return (GripKind.BoxMinX, new Vector3(c.X - hx, c.Y, c.Z));
                yield return (GripKind.BoxMaxX, new Vector3(c.X + hx, c.Y, c.Z));
                yield return (GripKind.BoxMinZ, new Vector3(c.X, c.Y, c.Z - hz));
                yield return (GripKind.BoxMaxZ, new Vector3(c.X, c.Y, c.Z + hz));
                break;
            }
        }
    }

    private float EstimatePixelsPerMeterAt(Vector3 world)
    {
        var size = ActiveViewSize;
        if (size.Width < 1)
            return 40f;
        var eye = _orbit.BuildEyePosition();
        var vp = BuildViewProjection(eye, _orbit.Target, size);
        if (!TryProject(vp, size, world, out var a)
            || !TryProject(vp, size, world + new Vector3(1, 0, 0), out var b))
            return MathF.Max(12f, 900f / MathF.Max(1f, _orbit.Distance));
        var ppm = (float)Point.Distance(a, b);
        return ppm > 1f ? ppm : MathF.Max(12f, 900f / MathF.Max(1f, _orbit.Distance));
    }

    private float EstimatePixelsPerMeter() =>
        EstimatePixelsPerMeterAt(new Vector3(0, _settings.Settings.DrawElevation, 0));

    private bool IsEntityVisible(CadEntity entity) =>
        CadViewVisibility.IsShown(_session, entity);

    public CadDraftDisplayMode CurrentDisplayMode() =>
        CadDraftDisplayModeParser.TryParse(_settings.Settings.DisplayMode, out var mode)
            ? mode
            : CadDraftDisplayMode.Simple;

    private CadDraftDisplayMode EffectiveDisplay() =>
        EffectiveDisplay(VisiblePanes(Bounds.Size)[ActivePaneIndex]);

    private CadDraftDisplayMode EffectiveDisplay(CadDraft3DPane pane)
    {
        var orbit = OrbitForPane(pane.Index);
        return CadDraftDisplay.ForPane(
            CurrentDisplayMode(),
            _layout,
            pane.DefaultView,
            orbit.Yaw,
            orbit.Pitch,
            PaneOverride(pane.Index));
    }

    public void SetDisplayMode(CadDraftDisplayMode mode)
    {
        _settings.Settings.DisplayMode = CadDraftDisplayModeParser.ToStorage(mode);
        Array.Clear(_paneDisplay);
        RefreshView();
    }

    public void SetPaneDisplayMode(int pane, CadDraftDisplayMode mode)
    {
        if ((uint)pane >= (uint)_paneDisplay.Length)
            return;
        if (_layout == CadDraft3DLayout.Quad)
            _activePane = pane;
        _paneDisplay[_layout == CadDraft3DLayout.Quad ? pane : 0] = mode;
        RefreshView();
        ViewChanged?.Invoke();
    }

    private CadDraft3DDisplayChip CreateDisplayChip(int paneIndex)
    {
        var chip = new CadDraft3DDisplayChip(paneIndex);
        chip.OpenRequested += ToggleDisplayMenu;
        return chip;
    }

    private long _displayMenuToggleAt;

    private void ToggleDisplayMenu(int pane)
    {
        var now = Environment.TickCount64;
        if (now - _displayMenuToggleAt < 250)
            return;
        _displayMenuToggleAt = now;

        if (_displayMenu.IsVisible && _displayMenu.PaneIndex == pane)
        {
            _displayMenu.Hide();
            return;
        }

        if (_layout == CadDraft3DLayout.Quad && pane != _activePane)
            _activePane = pane;

        var panes = VisiblePanes(Bounds.Size);
        var look = pane < panes.Length ? EffectiveDisplay(panes[pane]) : CurrentDisplayMode();
        _displayMenu.Show(pane, _displayChipIdPrefix, look);
        _displayMenu.Measure(Bounds.Size);
        InvalidateArrange();
        ArrangeDisplayMenu(Bounds.Size);
    }

    private void ApplyPaneDisplay(int pane, CadDraftDisplayMode mode)
    {
        _displayMenu.Hide();
        if (SessionService is not null)
        {
            SessionService.Execute(new CadCommandDto
            {
                ActionId = CadSessionActionIds.SetDisplayMode,
                Kind = CadDraftDisplayModeParser.ToStorage(mode),
                Properties = new Dictionary<string, string>
                {
                    ["pane"] = pane.ToString(System.Globalization.CultureInfo.InvariantCulture),
                },
            });
            return;
        }

        SetPaneDisplayMode(pane, mode);
    }

    private void SyncDisplayChips()
    {
        var panes = VisiblePanes(Bounds.Size);
        for (var i = 0; i < _displayChips.Length; i++)
        {
            var chip = _displayChips[i];
            var visible = i < panes.Length && Bounds.Width >= 80 && Bounds.Height >= 64;
            chip.IsVisible = visible;
            if (visible)
                chip.SetMode(EffectiveDisplay(panes[i]));
        }
    }

    private void ArrangeDisplayChips(Size size)
    {
        var panes = VisiblePanes(size);
        for (var i = 0; i < _displayChips.Length; i++)
        {
            var chip = _displayChips[i];
            if (!chip.IsVisible || i >= panes.Length)
            {
                chip.Arrange(default);
                continue;
            }

            var pane = panes[i];
            var width = System.Math.Max(chip.DesiredSize.Width, 58);
            var height = System.Math.Max(chip.DesiredSize.Height, 20);
            chip.Arrange(new Rect(
                pane.X + pane.Width - width - 8,
                pane.Y + 6,
                width,
                height));
        }
    }

    private void ArrangeDisplayMenu(Size size)
    {
        if (!_displayMenu.IsVisible)
        {
            _displayMenu.Arrange(default);
            return;
        }

        var paneIndex = _displayMenu.PaneIndex;
        if ((uint)paneIndex >= (uint)_displayChips.Length)
        {
            _displayMenu.Hide();
            _displayMenu.Arrange(default);
            return;
        }

        var chip = _displayChips[paneIndex];
        var width = System.Math.Max(_displayMenu.DesiredSize.Width, 148);
        var height = System.Math.Max(_displayMenu.DesiredSize.Height, 132);
        var x = System.Math.Max(8, chip.Bounds.Right - width);
        var y = chip.Bounds.Bottom + 4;
        if (y + height > size.Height - 8)
            y = System.Math.Max(8, chip.Bounds.Top - height - 4);
        _displayMenu.Arrange(new Rect(x, y, width, height));
    }

    private CadDraftDisplayMode? PaneOverride(int pane) =>
        _layout == CadDraft3DLayout.Quad ? _paneDisplay[pane] : _paneDisplay[0];

    private int ActivePaneIndex => _layout == CadDraft3DLayout.Quad ? _activePane : 0;

    private Size ActiveViewSize
    {
        get
        {
            if (_layout != CadDraft3DLayout.Quad)
                return Bounds.Size;
            var pane = CadDraft3DQuadLayout.Pane(Bounds.Width, Bounds.Height, _activePane);
            return new Size(pane.Width, pane.Height);
        }
    }

    private CadDraft3DPane[] VisiblePanes(Size size) =>
        _layout == CadDraft3DLayout.Quad
            ? CadDraft3DQuadLayout.Panes(size.Width, size.Height)
            : [new CadDraft3DPane(0, 0, 0, size.Width, size.Height, CadStandardView.Iso, "Iso")];

    private OrbitCameraRig OrbitForPane(int index) =>
        _paneOrbits[_layout == CadDraft3DLayout.Quad ? index : 0];

    private bool IsPointerBusy() =>
        _orbiting || _panning || _marking || _moving || _activeGrip is not null;

    private Point MapPointer(Point screen, bool activate)
    {
        if (_layout != CadDraft3DLayout.Quad)
            return screen;

        if (activate)
        {
            var hit = CadDraft3DQuadLayout.HitIndex(Bounds.Width, Bounds.Height, screen.X, screen.Y);
            if (hit >= 0 && hit != _activePane)
            {
                _activePane = hit;
                RefreshView();
            }
        }

        var pane = CadDraft3DQuadLayout.Pane(Bounds.Width, Bounds.Height, _activePane);
        return new Point(screen.X - pane.X, screen.Y - pane.Y);
    }

    private void EnterQuadLayout()
    {
        if (_layout != CadDraft3DLayout.Quad)
        {
            var source = _paneOrbits[0];
            for (var i = 1; i < _paneOrbits.Length; i++)
                CopyOrbit(source, _paneOrbits[i]);
            ApplyStandardView(_paneOrbits[0], CadStandardView.Top);
            ApplyStandardView(_paneOrbits[1], CadStandardView.Iso);
            ApplyStandardView(_paneOrbits[2], CadStandardView.Front);
            ApplyStandardView(_paneOrbits[3], CadStandardView.Right);
            _activePane = 1;
            Array.Clear(_paneDisplay);
        }

        _layout = CadDraft3DLayout.Quad;
    }

    private void LeaveQuadLayout()
    {
        if (_layout == CadDraft3DLayout.Quad)
        {
            CopyOrbit(_paneOrbits[_activePane], _paneOrbits[0]);
            _paneDisplay[0] = _paneDisplay[_activePane];
            for (var i = 1; i < _paneDisplay.Length; i++)
                _paneDisplay[i] = null;
        }

        _activePane = 0;
        _layout = CadDraft3DLayout.Single;
    }

    private static void CopyOrbit(OrbitCameraRig from, OrbitCameraRig to)
    {
        to.SnapTarget(from.Target);
        to.Distance = from.Distance;
        to.Yaw = from.Yaw;
        to.Pitch = from.Pitch;
        to.FieldOfViewDegrees = from.FieldOfViewDegrees;
    }

    private void ApplyStandardView(OrbitCameraRig orbit, CadStandardView view)
    {
        switch (view)
        {
            case CadStandardView.Top:
                orbit.Yaw = 0f;
                orbit.Pitch = 1.45f;
                break;
            case CadStandardView.Bottom:
                orbit.Yaw = 0f;
                orbit.Pitch = -1.45f;
                break;
            case CadStandardView.Front:
                orbit.Yaw = 0f;
                orbit.Pitch = 0f;
                break;
            case CadStandardView.Back:
                orbit.Yaw = MathF.PI;
                orbit.Pitch = 0f;
                break;
            case CadStandardView.Right:
                orbit.Yaw = MathF.PI * 0.5f;
                orbit.Pitch = 0f;
                break;
            case CadStandardView.Left:
                orbit.Yaw = -MathF.PI * 0.5f;
                orbit.Pitch = 0f;
                break;
            default:
                orbit.Yaw = 0.85f;
                orbit.Pitch = 0.48f;
                break;
        }
    }

    private CadDraft3DGlPane[] BuildGlPanes(Size size)
    {
        var panes = CadDraft3DQuadLayout.Panes(size.Width, size.Height);
        var gl = new CadDraft3DGlPane[panes.Length];
        for (var i = 0; i < panes.Length; i++)
        {
            var pane = panes[i];
            var orbit = _paneOrbits[i];
            var paneSize = new Size(pane.Width, pane.Height);
            var eye = orbit.BuildEyePosition();
            var look = EffectiveDisplay(pane);
            gl[i] = new CadDraft3DGlPane(
                BuildViewProjection(eye, orbit.Target, paneSize, orbit),
                (float)pane.X,
                (float)pane.Y,
                (float)pane.Width,
                (float)pane.Height,
                orbit.Distance,
                CadDraftDisplay.SimpleLook(look),
                CadDraftDisplay.DrawEdges(look),
                CadDraftDisplay.FillCanvas(look),
                CadDraftDisplay.LightEdges(look),
                CadDraftDisplay.UsesMeshShade(look));
        }

        return gl;
    }

    private void DrawPaneChrome(DrawingContext context, CadDraft3DPane pane)
    {
        var active = pane.Index == _activePane;
        var pen = new Pen(
            new SolidColorBrush(active ? Color.FromRgb(255, 200, 90) : Color.FromArgb(140, 80, 100, 120)),
            active ? 1.6 : 1);
        context.DrawRectangle(null, pen, new Rect(pane.X + 0.5, pane.Y + 0.5, pane.Width - 1, pane.Height - 1));
    }

    private static bool CadEntityTessellatorHasMesh(CadEntity entity) =>
        entity.MeshVertices is { Count: > 0 }
        || entity.Kind.Equals("mesh", StringComparison.OrdinalIgnoreCase)
        || entity.Kind.Equals("cone", StringComparison.OrdinalIgnoreCase)
        || entity.Kind.Equals("wedge", StringComparison.OrdinalIgnoreCase)
        || entity.Kind.Equals("extrude", StringComparison.OrdinalIgnoreCase)
        || entity.Kind.Equals("revolve", StringComparison.OrdinalIgnoreCase)
        || entity.Kind.Equals("sweep", StringComparison.OrdinalIgnoreCase)
        || entity.Kind.Equals("loft", StringComparison.OrdinalIgnoreCase)
        || entity.Kind.Equals("shell", StringComparison.OrdinalIgnoreCase)
        || entity.Kind.Equals("hole", StringComparison.OrdinalIgnoreCase)
        || entity.Kind.Equals("fillet", StringComparison.OrdinalIgnoreCase)
        || entity.Kind.Equals("chamfer", StringComparison.OrdinalIgnoreCase)
        || entity.Kind.Equals("boolean", StringComparison.OrdinalIgnoreCase)
        || entity.Kind.Equals("wall", StringComparison.OrdinalIgnoreCase)
        || entity.Kind.Equals("opening", StringComparison.OrdinalIgnoreCase);

    private static bool IsDraftCurve(CadEntity entity)
    {
        var kind = entity.Kind.ToLowerInvariant();
        return kind is "line" or "circle" or "rect" or "polyline" or "spline" or "arc"
            or "sketch" or "dimension";
    }

    private static bool IsSolid(CadEntity e) =>
        e.Kind.Equals("box", StringComparison.OrdinalIgnoreCase)
        || e.Kind.Equals("sphere", StringComparison.OrdinalIgnoreCase)
        || e.Kind.Equals("cylinder", StringComparison.OrdinalIgnoreCase)
        || e.Kind.Equals("cone", StringComparison.OrdinalIgnoreCase)
        || e.Kind.Equals("wedge", StringComparison.OrdinalIgnoreCase)
        || e.Kind.Equals("mesh", StringComparison.OrdinalIgnoreCase)
        || e.Kind.Equals("wall", StringComparison.OrdinalIgnoreCase)
        || e.Kind.Equals("extrude", StringComparison.OrdinalIgnoreCase)
        || e.Kind.Equals("revolve", StringComparison.OrdinalIgnoreCase)
        || e.Kind.Equals("sweep", StringComparison.OrdinalIgnoreCase)
        || e.Kind.Equals("loft", StringComparison.OrdinalIgnoreCase)
        || e.Kind.Equals("shell", StringComparison.OrdinalIgnoreCase)
        || e.Kind.Equals("hole", StringComparison.OrdinalIgnoreCase)
        || e.Kind.Equals("fillet", StringComparison.OrdinalIgnoreCase)
        || e.Kind.Equals("chamfer", StringComparison.OrdinalIgnoreCase)
        || e.Kind.Equals("boolean", StringComparison.OrdinalIgnoreCase)
        || e.Kind.Equals("opening", StringComparison.OrdinalIgnoreCase);

    private enum GripKind
    {
        LineA,
        LineB,
        RectA,
        RectB,
        CircleCenter,
        CircleRadius,
        BoxCenter,
        BoxMinX,
        BoxMaxX,
        BoxMinZ,
        BoxMaxZ,
    }

    private sealed class CadDraft3DPaintLayer : Control
    {
        private readonly Action<DrawingContext> _paint;

        public CadDraft3DPaintLayer(Action<DrawingContext> paint)
        {
            _paint = paint;
            IsHitTestVisible = false;
            ClipToBounds = true;
        }

        public override void Render(DrawingContext context) => _paint(context);
    }
}
