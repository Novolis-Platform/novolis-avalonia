using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Novolis.Avalonia.Cad.Commands;
using Novolis.Avalonia.Cad.Core;
using Novolis.Cad.Primitives;
using Novolis.Avalonia.Cad.Services;
using Novolis.Avalonia.Cad.Session;
using System.Numerics;
using Novolis.Cad.Evaluation;
using Novolis.Cad.Query;

namespace Novolis.Avalonia.Cad.Ui;

/// <summary>Plan-view (XZ) drafting canvas with pan, zoom, grid, snap, grips, and hit-test.</summary>
public sealed class CadDraftViewport : Control
{
    private readonly CadDocumentSession _session;
    private readonly CadEditorSettings _settings;
    private readonly CadCommandDispatcher _dispatcher;
    private readonly CadCommandBus _bus;
    private readonly CadToolController _tools;
    private readonly IBrush _canvasBrush = new SolidColorBrush(Color.FromRgb(24, 26, 30));
    private readonly Dictionary<Guid, Vector3[]> _splineCache = [];
    private readonly Dictionary<uint, SolidColorBrush> _brushCache = [];
    private readonly Dictionary<(uint Color, int Thickness10), Pen> _penCache = [];
    private static readonly Pen ScaleBarPen = new(new SolidColorBrush(Color.FromRgb(200, 205, 215)), 1.5);
    private static readonly Pen GripPen = new(new SolidColorBrush(Color.FromRgb(255, 210, 90)), 1.5);
    private static readonly IBrush GripFill = new SolidColorBrush(Color.FromRgb(40, 40, 45));
    private static readonly IBrush SelectedMarker = new SolidColorBrush(Color.FromRgb(255, 190, 90));
    private static readonly IBrush SolidMarkerBrush = new SolidColorBrush(Color.FromRgb(180, 130, 60));
    private static readonly Pen SolidPen = CreateSolidFootprintPen(selected: false, dimmed: false);
    private static readonly Pen SolidSelectedPen = CreateSolidFootprintPen(selected: true, dimmed: false);
    private static readonly Pen SolidDimPen = CreateSolidFootprintPen(selected: false, dimmed: true);
    private static readonly Pen SolidDimSelectedPen = CreateSolidFootprintPen(selected: true, dimmed: true);
    private static readonly Pen HoverPen = new(new SolidColorBrush(Color.FromRgb(120, 190, 255)), 2.1);

    private double _scale = 40;
    private double _originX;
    private double _originZ;
    private CadDocument? _fittedDocument;
    private bool _pendingFit = true;
    private bool _panning;
    private bool _panRefreshQueued;
    private Point _lastPointer;
    private Point? _hoverScreen;
    private Guid? _hoverId;

    private GripKind? _activeGrip;
    private EntityGeometrySnapshot? _gripBefore;
    private CadEntity? _gripEntity;
    private bool _marking;
    private bool _moving;
    private Point _markStart;
    private Point _markEnd;
    private Point _movePointerStart;
    private Vector3 _moveApplied;
    private CadMoveAxis _hoverAxis;
    private CadMoveAxis _moveAxis;
    private readonly List<Guid> _moveRootIds = [];

    public CadDraftViewport(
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

        _session.Changed += () =>
        {
            if (!_session.LastChangeWasSelection)
            {
                _splineCache.Clear();
                _brushCache.Clear();
                _penCache.Clear();
            }
            InvalidateVisual();
        };
        _tools.Changed += () => InvalidateVisual();
        _dispatcher.ToolChanged += () => InvalidateVisual();
    }

    public double PixelsPerMeter => _scale;

    public event Action? ViewChanged;

    /// <summary>
    /// Optional filter for left-clicks in world XZ. Return true to consume the click
    /// (skip CAD select / draw tools). Used by host PLAN authoring.
    /// </summary>
    public Func<Vector3, bool>? WorldClickFilter { get; set; }

    public CadSessionService? SessionService { get; set; }

    public void Fit() => Fit(invalidate: true);

    private void Fit(bool invalidate)
    {
        if (Bounds.Width < 2 || Bounds.Height < 2)
        {
            _pendingFit = true;
            return;
        }

        if (TryVisiblePlanBounds(out var min, out var max))
        {
            var center = (min + max) * 0.5f;
            var dx = max.X - min.X;
            var dz = max.Z - min.Z;
            var radius = System.Math.Max(0.5f, MathF.Sqrt(dx * dx + dz * dz) * 0.5f);
            FramePlan(center, radius, invalidate);
        }
        else
        {
            var bounds = EntityBounds.Compute(_session.Document);
            FramePlan(new Vector3(bounds.Center.X, 0f, bounds.Center.Z), PlanRadius(bounds), invalidate);
        }

        _fittedDocument = _session.Document;
        _pendingFit = false;
    }

    public void Frame(CadEntity entity)
    {
        if (!TryFramePoints(entity, out var min, out var max))
        {
            Fit();
            return;
        }

        var center = (min + max) * 0.5f;
        var radius = PlanRadius(min, max);
        FramePlan(center, radius, invalidate: true);
        _fittedDocument = _session.Document;
        _pendingFit = false;
    }

    public void Frame(IReadOnlyList<Guid> ids)
    {
        if (!TryFramePoints(ids, out var min, out var max))
        {
            Fit();
            return;
        }

        var center = (min + max) * 0.5f;
        var radius = PlanRadius(min, max);
        FramePlan(center, radius, invalidate: true);
        _fittedDocument = _session.Document;
        _pendingFit = false;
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
        var members = ids.ToHashSet();
        foreach (var entity in _session.Document.Entities)
        {
            if (!members.Contains(entity.Id) || !TryFramePoints(entity, out var emin, out var emax))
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

    private bool TryVisiblePlanBounds(out Vector3 min, out Vector3 max)
    {
        min = new Vector3(float.MaxValue);
        max = new Vector3(float.MinValue);
        var any = false;
        foreach (var entity in _session.Document.Entities)
        {
            if (!IsEntityVisible(entity))
                continue;
            if (_settings.Settings.IsolateLevel && !IsOnLevel(entity))
                continue;
            if (!TryFramePoints(entity, out var emin, out var emax))
                continue;
            min = Vector3.Min(min, emin);
            max = Vector3.Max(max, emax);
            any = true;
        }

        return any;
    }

    private static float PlanRadius(Vector3 min, Vector3 max)
    {
        var dx = max.X - min.X;
        var dz = max.Z - min.Z;
        return System.Math.Max(1.2f, MathF.Sqrt(dx * dx + dz * dz) * 0.65f);
    }

    private static float PlanRadius((Vector3 Center, float Radius) bounds) =>
        System.Math.Max(1.2f, bounds.Radius);

    private void FramePlan(Vector3 center, float radius, bool invalidate)
    {
        if (radius < 0.01f)
            radius = 5f;
        var w = System.Math.Max(1, Bounds.Width);
        var h = System.Math.Max(1, Bounds.Height);
        _scale = System.Math.Min(w, h) / (radius * 2.5);
        _scale = System.Math.Clamp(_scale, 0.2, 800);
        _originX = center.X;
        _originZ = center.Z;
        if (!invalidate)
            return;
        InvalidateVisual();
        ViewChanged?.Invoke();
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

    public void ZoomBy(double factor)
    {
        var center = new Point(Bounds.Width * 0.5, Bounds.Height * 0.5);
        var before = ScreenToWorld(center);
        _scale = System.Math.Clamp(_scale * factor, 0.2, 800);
        var after = ScreenToWorld(center);
        _originX += before.X - after.X;
        _originZ += before.Z - after.Z;
        InvalidateVisual();
        ViewChanged?.Invoke();
    }

    public void PanByPixels(double dx, double dy)
    {
        _originX -= dx / _scale;
        _originZ -= dy / _scale;
        InvalidateVisual();
        ViewChanged?.Invoke();
    }

    public void ResetView()
    {
        _originX = 0;
        _originZ = 0;
        _scale = 40;
        InvalidateVisual();
        ViewChanged?.Invoke();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var p = e.GetPosition(this);
        var props = e.GetCurrentPoint(this).Properties;
        if (props.IsMiddleButtonPressed || (props.IsLeftButtonPressed && e.KeyModifiers.HasFlag(KeyModifiers.Alt)))
        {
            _panning = true;
            _lastPointer = p;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (props.IsRightButtonPressed)
        {
            var world = Snap(ScreenToWorld(p));
            var hit = HitTest(world);
            CadViewportMenu.Open(this, CadViewportMenu.Build(_session, SessionService, hit?.Id));
            e.Handled = true;
            return;
        }

        if (props.IsLeftButtonPressed)
        {
            var world = Snap(ScreenToWorld(p));
            if (WorldClickFilter?.Invoke(world) == true)
            {
                e.Handled = true;
                return;
            }

            if (_dispatcher.ActiveTool == CadToolKind.Select)
            {
                if (TryBeginGrip(world))
                {
                    e.Pointer.Capture(this);
                    e.Handled = true;
                    return;
                }

                _marking = true;
                _markStart = p;
                _markEnd = p;
                e.Pointer.Capture(this);
            }
            else if (_dispatcher.ActiveTool == CadToolKind.Move)
            {
                HandlePlanMovePress(e, p, world);
            }
            else
            {
                _tools.OnClick(world, (float)_scale);
            }

            e.Handled = true;
        }
    }

    private void ApplyPick(Guid? id, KeyModifiers modifiers)
    {
        if (id is null)
        {
            if (!modifiers.HasFlag(KeyModifiers.Control) && !modifiers.HasFlag(KeyModifiers.Shift))
                _session.SetSelection(null);
            return;
        }

        if (modifiers.HasFlag(KeyModifiers.Control))
        {
            if (_session.IsSelected(id.Value))
            {
                var remaining = _session.SelectedIds.Where(selected => selected != id.Value).ToList();
                _session.SelectEntities(remaining);
            }
            else
                _session.SetSelection(id, additive: true);
            return;
        }

        _session.SetSelection(id, additive: modifiers.HasFlag(KeyModifiers.Shift));
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        _hoverScreen = p;
        if (_panning)
        {
            var dx = p.X - _lastPointer.X;
            var dy = p.Y - _lastPointer.Y;
            _originX -= dx / _scale;
            _originZ -= dy / _scale;
            _lastPointer = p;
            QueuePanRefresh();
            e.Handled = true;
            return;
        }

        if (_activeGrip is not null && _gripEntity is not null)
        {
            ApplyGrip(Snap(ScreenToWorld(p)));
            _session.Notify();
            e.Handled = true;
            return;
        }

        if (_marking)
        {
            _markEnd = p;
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        if (_moving)
        {
            ApplyPlanLiveMove(p);
            e.Handled = true;
            return;
        }

        if (_panning)
            return;

        var world = Snap(ScreenToWorld(p));
        _tools.OnHover(world);
        var hover = _dispatcher.ActiveTool is CadToolKind.Select or CadToolKind.Move ? HitTest(world)?.Id : null;
        var axis = _dispatcher.ActiveTool == CadToolKind.Move && TryPlanSelectionOrigin(out var origin)
            ? CadMoveGizmo.HitPlan(p, origin)
            : CadMoveAxis.None;
        if (hover == _hoverId && _hoverAxis == axis)
            return;
        _hoverId = hover;
        _hoverAxis = axis;
        InvalidateVisual();
    }

    private void QueuePanRefresh()
    {
        if (_panRefreshQueued)
            return;
        _panRefreshQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _panRefreshQueued = false;
            InvalidateVisual();
            ViewChanged?.Invoke();
        }, DispatcherPriority.Render);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_panning)
        {
            _panning = false;
            e.Pointer.Capture(null);
            e.Handled = true;
            return;
        }

        if (_marking)
        {
            FinishPlanMarking(e);
            _marking = false;
            e.Pointer.Capture(null);
            e.Handled = true;
            return;
        }

        if (_moving)
        {
            FinishPlanMove();
            _moving = false;
            _moveAxis = CadMoveAxis.None;
            _moveApplied = Vector3.Zero;
            _moveRootIds.Clear();
            e.Pointer.Capture(null);
            e.Handled = true;
            return;
        }

        if (_activeGrip is not null && _gripEntity is not null && _gripBefore is not null)
        {
            var after = EntityGeometrySnapshot.Capture(_gripEntity);
            _bus.Execute(new MutateEntityGeometryCommand(_gripEntity.Id, _gripBefore, after));
            _activeGrip = null;
            _gripBefore = null;
            _gripEntity = null;
            e.Pointer.Capture(null);
            e.Handled = true;
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var factor = e.Delta.Y > 0 ? 1.1 : 0.9;
        var before = ScreenToWorld(e.GetPosition(this));
        _scale = System.Math.Clamp(_scale * factor, 0.2, 800);
        var after = ScreenToWorld(e.GetPosition(this));
        _originX += before.X - after.X;
        _originZ += before.Z - after.Z;
        InvalidateVisual();
        ViewChanged?.Invoke();
        e.Handled = true;
    }

    public override void Render(DrawingContext context)
    {
        EnsureFitted();
        var rect = new Rect(Bounds.Size);
        context.FillRectangle(_canvasBrush, rect);
        DrawGrid(context);
        foreach (var entity in _session.Document.Entities)
        {
            if (!IsEntityVisible(entity))
                continue;
            if (_settings.Settings.IsolateLevel && !IsOnLevel(entity))
                continue;

            DrawEntity(context, entity, IsSelected(entity), dimmed: false, hover: entity.Id == _hoverId && !IsSelected(entity));
        }

        _tools.DrawPreview(context, WorldToScreen, _scale);
        DrawGrips(context);
        DrawPlanMoveGizmo(context);
        DrawPlanMarquee(context);
        DrawScaleBar(context);
        DrawLevelBadge(context);
        CadViewportOrientationHud.DrawPlan(context, Bounds.Size);

        if (_hoverScreen is { } hp)
        {
            var w = Snap(ScreenToWorld(hp));
            var unit = _settings.Settings.DisplayUnit;
            var elev = CadUnits.FormatLength(_settings.Settings.DrawElevation, unit);
            var label =
                $"{CadUnits.ToDisplay(w.X, unit):0.##}, {CadUnits.ToDisplay(w.Z, unit):0.##} {CadUnits.Abbreviation(unit)}  ·  L={elev}";
            context.DrawText(
                new FormattedText(
                    label,
                    System.Globalization.CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight,
                    new Typeface("Segoe UI"),
                    11,
                    Brushes.LightGray),
                new Point(8, Bounds.Height - 22));
        }
    }

    private void DrawLevelBadge(DrawingContext context)
    {
        var unit = _settings.Settings.DisplayUnit;
        var text = CadVec.LooksLikeStackedDocument(_session.Document)
            ? $"Level {CadDocumentHierarchy.LevelIndexFromElevation(_session.Document, _settings.Settings.DrawElevation)}  ({CadUnits.FormatLength(_settings.Settings.DrawElevation, unit)})"
            : $"Level {CadUnits.FormatLength(_settings.Settings.DrawElevation, unit)}";
        context.DrawText(
            new FormattedText(
                text,
                System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface("Segoe UI"),
                12,
                new SolidColorBrush(Color.FromRgb(180, 200, 230))),
            new Point(Bounds.Width - 160, 10));
    }

    private void DrawScaleBar(DrawingContext context)
    {
        if (_scale <= 0 || Bounds.Width < 80)
            return;

        var unit = _settings.Settings.DisplayUnit;
        var metersPerPixel = 1.0 / _scale;
        var (meters, label) = CadUnits.NiceScaleBar(metersPerPixel, unit);
        var barPx = meters * _scale;
        if (barPx < 24 || barPx > Bounds.Width * 0.45)
            return;

        var y = Bounds.Height - 40;
        var x1 = 12.0;
        var x2 = x1 + barPx;
        var pen = ScaleBarPen;
        context.DrawLine(pen, new Point(x1, y), new Point(x2, y));
        context.DrawLine(pen, new Point(x1, y - 5), new Point(x1, y + 5));
        context.DrawLine(pen, new Point(x2, y - 5), new Point(x2, y + 5));
        context.DrawText(
            new FormattedText(
                label,
                System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface("Segoe UI"),
                11,
                Brushes.LightGray),
            new Point(x1, y - 20));
    }

    private void DrawGrid(DrawingContext context) =>
        CadDraftPlanGridPainter.Draw(
            context,
            Bounds.Width,
            Bounds.Height,
            _settings.Settings.GridStep,
            ScreenToWorld,
            WorldToScreen);

    private void DrawEntity(DrawingContext context, CadEntity entity, bool selected, bool dimmed, bool hover = false)
    {
        var alpha = dimmed ? 0.28f : selected || hover ? 1f : 0.9f;
        var color = hover
            ? HoverPen.Brush!
            : CachedBrush(entity.Color ?? entity.Style?.Color, alpha);
        var pen = hover && !selected ? HoverPen : CachedPen(color, selected ? 2.5 : 1.5);
        switch (entity.Kind.ToLowerInvariant())
        {
            case "line" when entity.A is not null && entity.B is not null:
                DrawPlanLineEntity(context, pen, entity);
                break;
            case "circle" when entity.Center is not null:
                DrawPlanCircleEntity(context, pen, entity);
                break;
            case "rect" when entity.A is not null && entity.B is not null:
                DrawRectFootprint(context, pen, CadVec.To(entity.A), CadVec.To(entity.B));
                break;
            case "spline" when entity.ControlPoints is { Count: >= 2 } && entity.Knots is not null:
                DrawPlanSplineEntity(context, pen, entity);
                break;
            case "polyline" when entity.Points is { Count: >= 2 }:
                DrawPlanPolylineEntity(context, pen, entity);
                break;
            case "arc" when entity.Center is not null:
                DrawPlanArcEntity(context, pen, entity);
                break;
            case "box" when CadBoxGeometry.TryGetBox(entity, out var boxCenter, out var he):
                DrawPlanBoxEntity(context, selected, dimmed, boxCenter, he);
                break;
            case "wall" when entity.A is not null && entity.B is not null:
                DrawPlanWallEntity(context, color, selected, entity);
                break;
            case "space" when entity.Points is { Count: >= 2 }:
                DrawPlanSpaceEntity(context, pen, entity, dimmed);
                break;
            case "opening":
                DrawPlanOpeningEntity(context, pen, entity, alpha, selected);
                break;
            case "cylinder" or "cone" or "tube" when entity.Center is not null:
                DrawPlanRadialSolidEntity(context, entity, selected, dimmed);
                break;
            case "sphere" when entity.Center is not null:
                DrawPlanRadialSolidEntity(context, entity, selected, dimmed);
                break;
            case "wedge" when entity.Center is not null:
                DrawPlanWedgeEntity(context, selected, dimmed, entity);
                break;
            default:
                DrawPlanFallbackEntity(context, pen, entity);
                break;
        }
    }

    private void DrawPlanFallbackEntity(DrawingContext context, IPen pen, CadEntity entity)
    {
        var points = CadVec.EnumerateWorldPoints(entity).ToArray();
        if (points.Length == 0)
            return;

        var min = points[0];
        var max = points[0];
        for (var i = 1; i < points.Length; i++)
        {
            min = Vector3.Min(min, points[i]);
            max = Vector3.Max(max, points[i]);
        }

        DrawRectFootprint(
            context,
            pen,
            new Vector3(min.X, 0, min.Z),
            new Vector3(max.X, 0, max.Z));
    }

    private bool IsSelected(CadEntity entity) =>
        _session.IsSelected(entity.Id);

    private void DrawPlanLineEntity(DrawingContext context, IPen pen, CadEntity entity) =>
        context.DrawLine(pen, WorldToScreen(CadVec.To(entity.A!)), WorldToScreen(CadVec.To(entity.B!)));

    private void DrawPlanCircleEntity(DrawingContext context, IPen pen, CadEntity entity)
    {
        var c = WorldToScreen(CadVec.To(entity.Center!));
        var r = entity.Radius * _scale;
        context.DrawEllipse(null, pen, c, r, r);
    }

    private void DrawPlanPolylineEntity(DrawingContext context, IPen pen, CadEntity entity)
    {
        var pts = entity.Points!;
        for (var i = 1; i < pts.Count; i++)
            context.DrawLine(pen, WorldToScreen(CadVec.To(pts[i - 1])), WorldToScreen(CadVec.To(pts[i])));
        if (entity.Closed && pts.Count >= 3)
            context.DrawLine(pen, WorldToScreen(CadVec.To(pts[^1])), WorldToScreen(CadVec.To(pts[0])));
    }

    private void DrawPlanArcEntity(DrawingContext context, IPen pen, CadEntity entity)
    {
        var samples = CadVec.EnumerateWorldPoints(entity).ToArray();
        for (var i = 1; i < samples.Length; i++)
            context.DrawLine(pen, WorldToScreen(samples[i - 1]), WorldToScreen(samples[i]));
    }

    private void DrawPlanSplineEntity(DrawingContext context, IPen pen, CadEntity entity)
    {
        var degree = entity.Degree <= 0 ? 3 : entity.Degree;
        var cps = entity.ControlPoints!.Select(p => CadVec.To(p)).ToArray();
        if (!_splineCache.TryGetValue(entity.Id, out var samples))
        {
            samples = Novolis.Math.Geometry.NurbsCurve.Tessellate(degree, cps, entity.Knots!, entity.Weights, 64);
            _splineCache[entity.Id] = samples;
        }
        for (var i = 1; i < samples.Length; i++)
            context.DrawLine(pen, WorldToScreen(samples[i - 1]), WorldToScreen(samples[i]));
    }

    private void DrawPlanBoxEntity(DrawingContext context, bool selected, bool dimmed, Vector3 boxCenter, Vector3 he)
    {
        var solidPen = SolidFootprintPen(selected, dimmed);
        DrawRectFootprint(
            context,
            solidPen,
            new Vector3(boxCenter.X - System.Math.Abs(he.X), 0, boxCenter.Z - System.Math.Abs(he.Z)),
            new Vector3(boxCenter.X + System.Math.Abs(he.X), 0, boxCenter.Z + System.Math.Abs(he.Z)));
        DrawSolidMarker(context, WorldToScreen(boxCenter), selected);
    }

    private void DrawPlanWallEntity(DrawingContext context, IBrush color, bool selected, CadEntity entity)
    {
        var a = CadVec.To(entity.A!);
        var b = CadVec.To(entity.B!);
        var wallPen = new Pen(color, selected ? 3.5 : System.Math.Max(1.5, entity.Thickness * _scale * 0.5));
        context.DrawLine(wallPen, WorldToScreen(a), WorldToScreen(b));
    }

    private void DrawPlanSpaceEntity(DrawingContext context, IPen pen, CadEntity entity, bool dimmed)
    {
        var pts = entity.Points!;
        if (entity.Color is { Length: >= 3 })
        {
            var geo = new StreamGeometry();
            using (var gctx = geo.Open())
            {
                gctx.BeginFigure(WorldToScreen(CadVec.To(pts[0])), isFilled: true);
                for (var i = 1; i < pts.Count; i++)
                    gctx.LineTo(WorldToScreen(CadVec.To(pts[i])));
                gctx.EndFigure(isClosed: true);
            }

            context.DrawGeometry(CachedBrush(entity.Color, dimmed ? 0.12f : 0.32f), null, geo);
        }

        for (var i = 0; i < pts.Count; i++)
        {
            var a = WorldToScreen(CadVec.To(pts[i]));
            var b = WorldToScreen(CadVec.To(pts[(i + 1) % pts.Count]));
            context.DrawLine(pen, a, b);
        }
    }

    private void DrawPlanOpeningEntity(DrawingContext context, IPen pen, CadEntity entity, float alpha, bool selected)
    {
        var ring = entity.Footprint ?? entity.Points;
        if (ring is { Count: >= 2 })
        {
            var openPen = CachedPen(CachedBrush([0.85f, 0.7f, 0.35f], alpha), selected ? 2.5 : 1.5);
            for (var i = 0; i < ring.Count; i++)
            {
                var a = WorldToScreen(CadVec.To(ring[i]));
                var b = WorldToScreen(CadVec.To(ring[(i + 1) % ring.Count]));
                context.DrawLine(openPen, a, b);
            }
        }
        else if (entity.A is not null && entity.B is not null)
            context.DrawLine(pen, WorldToScreen(CadVec.To(entity.A)), WorldToScreen(CadVec.To(entity.B)));
    }

    private void DrawPlanRadialSolidEntity(DrawingContext context, CadEntity entity, bool selected, bool dimmed)
    {
        var c = WorldToScreen(CadVec.To(entity.Center!));
        var r = entity.Radius * _scale;
        context.DrawEllipse(null, SolidFootprintPen(selected, dimmed), c, r, r);
        DrawSolidMarker(context, c, selected);
    }

    private void DrawPlanWedgeEntity(DrawingContext context, bool selected, bool dimmed, CadEntity entity)
    {
        var center = CadVec.To(entity.Center!);
        var hx = entity.HalfExtents is { Length: >= 1 } ? entity.HalfExtents[0] : 0.5f;
        var hz = entity.HalfExtents is { Length: >= 3 } ? entity.HalfExtents[2] : hx;
        DrawRectFootprint(
            context,
            SolidFootprintPen(selected, dimmed),
            new Vector3(center.X - hx, 0, center.Z - hz),
            new Vector3(center.X + hx, 0, center.Z + hz));
        DrawSolidMarker(context, WorldToScreen(center), selected);
    }

    private void DrawGrips(DrawingContext context)
    {
        if (_dispatcher.ActiveTool != CadToolKind.Select)
            return;
        var selected = _session.SelectedEntity;
        if (selected is null || !IsEntityVisible(selected))
            return;

        foreach (var grip in EnumerateGrips(selected))
        {
            var s = WorldToScreen(grip.World);
            context.DrawRectangle(GripFill, GripPen, new Rect(s.X - 5, s.Y - 5, 10, 10));
        }
    }

    private bool TryBeginGrip(Vector3 world)
    {
        var selected = _session.SelectedEntity;
        if (selected is null || !IsEntityVisible(selected))
            return false;

        var thresh = (float)(10 / _scale);
        foreach (var grip in EnumerateGrips(selected))
        {
            var d = Vector3.Distance(
                new Vector3(world.X, 0, world.Z),
                new Vector3(grip.World.X, 0, grip.World.Z));
            if (d <= thresh)
            {
                _activeGrip = grip.Kind;
                _gripEntity = selected;
                _gripBefore = EntityGeometrySnapshot.Capture(selected);
                return true;
            }
        }

        return false;
    }

    private void ApplyGrip(Vector3 world)
    {
        if (_gripEntity is null || _activeGrip is null)
            return;

        switch (_gripEntity.Kind.ToLowerInvariant())
        {
            case "line":
                ApplyPlanLineGrip(_gripEntity, _activeGrip.Value, world);
                break;
            case "box" when _gripEntity.Center is not null && _gripEntity.HalfExtents is { Length: >= 3 }:
                ApplyPlanBoxGrip(_gripEntity, _activeGrip.Value, world);
                break;
            case "circle" when _gripEntity.Center is not null && _activeGrip == GripKind.CircleRadius:
                ApplyPlanCircleRadiusGrip(_gripEntity, world);
                break;
            case "rect" when _gripEntity.A is not null && _gripEntity.B is not null:
                ApplyPlanRectGrip(_gripEntity, _activeGrip.Value, world);
                break;
        }
    }

    private static void ApplyPlanLineGrip(CadEntity entity, GripKind grip, Vector3 world)
    {
        if (grip == GripKind.LineA)
            entity.A = CadVec.Plan(world.X, world.Z, CadVec.To(entity.A!).Y);
        else if (grip == GripKind.LineB)
            entity.B = CadVec.Plan(world.X, world.Z, CadVec.To(entity.B!).Y);
    }

    private static void ApplyPlanRectGrip(CadEntity entity, GripKind grip, Vector3 world)
    {
        var a = CadVec.To(entity.A!);
        if (grip == GripKind.RectA)
            entity.A = CadVec.Plan(world.X, world.Z, a.Y);
        else if (grip == GripKind.RectB)
            entity.B = CadVec.Plan(world.X, world.Z, a.Y);
    }

    private static void ApplyPlanCircleRadiusGrip(CadEntity entity, Vector3 world)
    {
        var c = CadVec.To(entity.Center!);
        entity.Radius = System.Math.Max(0.05f, Vector3.Distance(
            new Vector3(c.X, 0, c.Z),
            new Vector3(world.X, 0, world.Z)));
    }

    private static void ApplyPlanBoxGrip(CadEntity entity, GripKind grip, Vector3 world)
    {
        switch (grip)
        {
            case GripKind.BoxMinX:
                ResizePlanBoxAxisX(entity, world, min: true);
                break;
            case GripKind.BoxMaxX:
                ResizePlanBoxAxisX(entity, world, min: false);
                break;
            case GripKind.BoxMinZ:
                ResizePlanBoxAxisZ(entity, world, min: true);
                break;
            case GripKind.BoxMaxZ:
                ResizePlanBoxAxisZ(entity, world, min: false);
                break;
        }
    }

    private static void ResizePlanBoxAxisX(CadEntity entity, Vector3 world, bool min) =>
        CadBoxAxisResizer.ResizeX(entity, world, min);

    private static void ResizePlanBoxAxisZ(CadEntity entity, Vector3 world, bool min) =>
        CadBoxAxisResizer.ResizeZ(entity, world, min);

    private static IEnumerable<(GripKind Kind, Vector3 World)> EnumerateGrips(CadEntity entity)
    {
        switch (entity.Kind.ToLowerInvariant())
        {
            case "line" when entity.A is not null && entity.B is not null:
                yield return (GripKind.LineA, CadVec.To(entity.A));
                yield return (GripKind.LineB, CadVec.To(entity.B));
                break;
            case "box" when entity.Center is not null && entity.HalfExtents is { Length: >= 3 }:
            {
                var c = CadVec.To(entity.Center);
                var hx = entity.HalfExtents[0];
                var hz = entity.HalfExtents[2];
                yield return (GripKind.BoxMinX, new Vector3(c.X - hx, c.Y, c.Z));
                yield return (GripKind.BoxMaxX, new Vector3(c.X + hx, c.Y, c.Z));
                yield return (GripKind.BoxMinZ, new Vector3(c.X, c.Y, c.Z - hz));
                yield return (GripKind.BoxMaxZ, new Vector3(c.X, c.Y, c.Z + hz));
                break;
            }
            case "circle" when entity.Center is not null:
            {
                var c = CadVec.To(entity.Center);
                yield return (GripKind.CircleRadius, c + new Vector3(entity.Radius, 0, 0));
                break;
            }
            case "rect" when entity.A is not null && entity.B is not null:
                yield return (GripKind.RectA, CadVec.To(entity.A));
                yield return (GripKind.RectB, CadVec.To(entity.B));
                break;
        }
    }

    private void DrawRectFootprint(DrawingContext context, IPen pen, Vector3 a, Vector3 b)
    {
        var p0 = WorldToScreen(a);
        var p1 = WorldToScreen(new Vector3(b.X, 0, a.Z));
        var p2 = WorldToScreen(b);
        var p3 = WorldToScreen(new Vector3(a.X, 0, b.Z));
        context.DrawLine(pen, p0, p1);
        context.DrawLine(pen, p1, p2);
        context.DrawLine(pen, p2, p3);
        context.DrawLine(pen, p3, p0);
    }

    private static Pen SolidFootprintPen(bool selected, bool dimmed = false) =>
        (selected, dimmed) switch
        {
            (true, true) => SolidDimSelectedPen,
            (false, true) => SolidDimPen,
            (true, false) => SolidSelectedPen,
            _ => SolidPen,
        };

    private static Pen CreateSolidFootprintPen(bool selected, bool dimmed)
    {
        var a = dimmed ? (byte)70 : (byte)255;
        return new Pen(new SolidColorBrush(Color.FromArgb(
            a,
            (byte)(selected ? 255 : 210),
            (byte)(selected ? 170 : 140),
            70)), selected ? 2 : 1.5)
        {
            DashStyle = new DashStyle([4.0, 3.0], 0),
        };
    }

    private void DrawSolidMarker(DrawingContext context, Point center, bool selected) =>
        context.DrawEllipse(selected ? SelectedMarker : SolidMarkerBrush, null, center, 3, 3);

    private bool IsOnLevel(CadEntity entity) =>
        CadVec.MatchesLevel(entity, _settings.Settings.DrawElevation, _settings.Settings.LevelTolerance);

    private bool IsEntityVisible(CadEntity entity) =>
        CadViewVisibility.IsShown(_session, entity);

    private CadEntity? HitTest(Vector3 world)
    {
        var thresh = (float)(8 / _scale);
        CadEntity? best = null;
        var bestDist = float.MaxValue;
        foreach (var entity in _session.Document.Entities)
        {
            if (!IsEntityVisible(entity))
                continue;
            if (_settings.Settings.IsolateLevel && !IsOnLevel(entity))
                continue;

            var d = DistanceToEntity(entity, world);
            if (d < thresh && d < bestDist)
            {
                bestDist = d;
                best = entity;
            }
        }

        return best;
    }

    private static float DistanceToEntity(CadEntity entity, Vector3 p)
    {
        return entity.Kind.ToLowerInvariant() switch
        {
            "line" when entity.A is not null && entity.B is not null =>
                DistPointSegment(p, CadVec.To(entity.A), CadVec.To(entity.B)),
            "circle" when entity.Center is not null =>
                System.Math.Abs(Vector3.Distance(
                    new Vector3(p.X, 0, p.Z),
                    new Vector3(CadVec.To(entity.Center).X, 0, CadVec.To(entity.Center).Z)) - entity.Radius),
            "rect" when entity.A is not null && entity.B is not null =>
                DistToRect(p, CadVec.To(entity.A), CadVec.To(entity.B)),
            "spline" or "polyline" or "arc" => CadVec.EnumerateWorldPoints(entity)
                .Select(s => Vector3.Distance(new Vector3(p.X, 0, p.Z), new Vector3(s.X, 0, s.Z)))
                .DefaultIfEmpty(float.MaxValue)
                .Min(),
            "box" or "wedge" when CadBoxGeometry.TryGetBox(entity, out var boxCenter, out var he) =>
                DistToBoxFootprint(p, boxCenter, CadVec.From(he)),
            "wall" when entity.A is not null && entity.B is not null =>
                DistPointSegment(p, CadVec.To(entity.A), CadVec.To(entity.B)),
            "space" when entity.Points is { Count: >= 2 } =>
                DistToPolygon(p, entity.Points),
            "opening" => DistToOpening(entity, p),
            "cylinder" or "cone" or "sphere" or "tube" when entity.Center is not null =>
                System.Math.Abs(Vector3.Distance(
                    new Vector3(p.X, 0, p.Z),
                    new Vector3(CadVec.To(entity.Center).X, 0, CadVec.To(entity.Center).Z)) - entity.Radius),
            _ => float.MaxValue,
        };
    }

    private static float DistToOpening(CadEntity entity, Vector3 p)
    {
        var ring = entity.Footprint ?? entity.Points;
        return ring is { Count: >= 2 } ? DistToPolygon(p, ring) : float.MaxValue;
    }

    private static float DistToBoxFootprint(Vector3 p, Vector3 center, float[]? halfExtents)
    {
        var hx = halfExtents is { Length: >= 1 } ? halfExtents[0] : 0.5f;
        var hz = halfExtents is { Length: >= 3 } ? halfExtents[2] : hx;
        return DistToRect(
            p,
            new Vector3(center.X - hx, 0, center.Z - hz),
            new Vector3(center.X + hx, 0, center.Z + hz));
    }

    private static float DistToPolygon(Vector3 p, IReadOnlyList<float[]> ring)
    {
        var best = float.MaxValue;
        for (var i = 0; i < ring.Count; i++)
        {
            var a = CadVec.To(ring[i]);
            var b = CadVec.To(ring[(i + 1) % ring.Count]);
            best = System.Math.Min(best, DistPointSegment(p, a, b));
        }

        return best;
    }

    private static float DistToRect(Vector3 p, Vector3 a, Vector3 b)
    {
        var c0 = a;
        var c1 = new Vector3(b.X, 0, a.Z);
        var c2 = b;
        var c3 = new Vector3(a.X, 0, b.Z);
        return System.Math.Min(
            System.Math.Min(DistPointSegment(p, c0, c1), DistPointSegment(p, c1, c2)),
            System.Math.Min(DistPointSegment(p, c2, c3), DistPointSegment(p, c3, c0)));
    }

    private static float DistPointSegment(Vector3 p, Vector3 a, Vector3 b)
    {
        var ab = b - a;
        var t = ab.LengthSquared() < 1e-8f ? 0f : Vector3.Dot(p - a, ab) / ab.LengthSquared();
        t = System.Math.Clamp(t, 0f, 1f);
        return Vector3.Distance(
            new Vector3(p.X, 0, p.Z),
            new Vector3((a + ab * t).X, 0, (a + ab * t).Z));
    }

    private Vector3 Snap(Vector3 p)
    {
        if (!_settings.Settings.SnapToGrid)
            return new Vector3(p.X, _settings.Settings.DrawElevation, p.Z);
        var step = System.Math.Max(0.01f, _settings.Settings.GridStep);
        return new Vector3(
            MathF.Round(p.X / step) * step,
            _settings.Settings.DrawElevation,
            MathF.Round(p.Z / step) * step);
    }

    private Vector3 ScreenToWorld(Point screen)
    {
        var x = (screen.X - Bounds.Width * 0.5) / _scale + _originX;
        var z = (screen.Y - Bounds.Height * 0.5) / _scale + _originZ;
        return new Vector3((float)x, _settings.Settings.DrawElevation, (float)z);
    }

    private void HandlePlanMovePress(PointerPressedEventArgs e, Point p, Vector3 world)
    {
        if (TryPlanSelectionOrigin(out var origin))
        {
            var axis = CadMoveGizmo.HitPlan(p, origin);
            if (axis != CadMoveAxis.None)
            {
                BeginPlanMove(e, p, axis);
                return;
            }
        }

        var hit = HitTest(world);
        if (hit is null)
            return;
        ApplyPick(hit.Id, e.KeyModifiers);
        BeginPlanMove(e, p, CadMoveAxis.None);
    }

    private void BeginPlanMove(PointerPressedEventArgs e, Point p, CadMoveAxis axis)
    {
        _moving = true;
        _moveAxis = axis;
        _moveApplied = Vector3.Zero;
        _moveRootIds.Clear();
        _moveRootIds.AddRange(_session.SelectedIds);
        _movePointerStart = p;
        e.Pointer.Capture(this);
    }

    private void ApplyPlanLiveMove(Point screen)
    {
        Vector3 wanted;
        if (_moveAxis is CadMoveAxis.X or CadMoveAxis.Z)
        {
            var dx = (float)((screen.X - _movePointerStart.X) / _scale);
            var dz = (float)((screen.Y - _movePointerStart.Y) / _scale);
            wanted = _moveAxis == CadMoveAxis.X ? new Vector3(dx, 0, 0) : new Vector3(0, 0, dz);
        }
        else
        {
            var start = ScreenToWorld(_movePointerStart);
            var now = Snap(ScreenToWorld(screen));
            wanted = new Vector3(now.X - start.X, 0, now.Z - start.Z);
        }

        if (_settings.Settings.SnapToGrid)
        {
            var step = MathF.Max(0.001f, _settings.Settings.GridStep);
            wanted = new Vector3(
                MathF.Round(wanted.X / step) * step,
                0,
                MathF.Round(wanted.Z / step) * step);
        }

        var delta = wanted - _moveApplied;
        if (delta == Vector3.Zero)
            return;
        CadQuery.TranslateGraphs(_session.Document, _moveRootIds, delta.X, delta.Y, delta.Z);
        _moveApplied = wanted;
        _session.Notify();
        InvalidateVisual();
    }

    private void FinishPlanMove()
    {
        if (_moveRootIds.Count == 0 || _moveApplied == Vector3.Zero)
            return;
        CadQuery.TranslateGraphs(_session.Document, _moveRootIds, -_moveApplied.X, -_moveApplied.Y, -_moveApplied.Z);
        _bus.Execute(new MoveEntitiesCommand(_moveRootIds, _moveApplied.X, _moveApplied.Y, _moveApplied.Z));
    }

    private void FinishPlanMarking(PointerReleasedEventArgs e)
    {
        if (Point.Distance(_markStart, _markEnd) >= 4)
        {
            ApplyPlanMarquee(e.KeyModifiers);
            return;
        }

        var hit = HitTest(Snap(ScreenToWorld(_markStart)));
        ApplyPick(hit?.Id, e.KeyModifiers);
    }

    private void ApplyPlanMarquee(KeyModifiers modifiers)
    {
        var rect = new Rect(_markStart, _markEnd);
        var hits = new List<Guid>();
        foreach (var entity in _session.Document.Entities)
        {
            if (!IsEntityVisible(entity))
                continue;
            if (!CadQuery.TryBounds(_session.Document, entity, out var bounds))
                continue;
            var a = WorldToScreen(bounds.Min);
            var b = WorldToScreen(bounds.Max);
            var box = new Rect(
                new Point(System.Math.Min(a.X, b.X), System.Math.Min(a.Y, b.Y)),
                new Point(System.Math.Max(a.X, b.X), System.Math.Max(a.Y, b.Y)));
            if (rect.Intersects(box))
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

    private void DrawPlanMoveGizmo(DrawingContext context)
    {
        if (_dispatcher.ActiveTool != CadToolKind.Move || !TryPlanSelectionOrigin(out var origin))
            return;
        CadMoveGizmo.DrawPlan(context, origin, _hoverAxis);
    }

    private void DrawPlanMarquee(DrawingContext context)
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

    private bool TryPlanSelectionOrigin(out Point origin)
    {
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
        origin = WorldToScreen((min + max) * 0.5f);
        return true;
    }

    private Point WorldToScreen(Vector3 world) =>
        new(
            (world.X - _originX) * _scale + Bounds.Width * 0.5,
            (world.Z - _originZ) * _scale + Bounds.Height * 0.5);

    private IBrush CachedBrush(float[]? rgb, float a)
    {
        var r = (byte)System.Math.Clamp((int)((rgb is { Length: > 0 } ? rgb[0] : 0.85f) * 255), 0, 255);
        var g = (byte)System.Math.Clamp((int)((rgb is { Length: > 1 } ? rgb[1] : 0.85f) * 255), 0, 255);
        var b = (byte)System.Math.Clamp((int)((rgb is { Length: > 2 } ? rgb[2] : 0.9f) * 255), 0, 255);
        var key = ((uint)(byte)(a * 255) << 24) | ((uint)r << 16) | ((uint)g << 8) | b;
        if (_brushCache.TryGetValue(key, out var brush))
            return brush;
        brush = new SolidColorBrush(Color.FromArgb((byte)(a * 255), r, g, b));
        _brushCache[key] = brush;
        return brush;
    }

    private Pen CachedPen(IBrush brush, double thickness)
    {
        var color = brush is ISolidColorBrush solid
            ? ((uint)solid.Color.A << 24) | ((uint)solid.Color.R << 16) | ((uint)solid.Color.G << 8) | solid.Color.B
            : 0u;
        var key = (color, (int)System.Math.Round(thickness * 10));
        if (_penCache.TryGetValue(key, out var pen))
            return pen;
        pen = new Pen(brush, thickness);
        _penCache[key] = pen;
        return pen;
    }

    private enum GripKind
    {
        LineA,
        LineB,
        BoxMinX,
        BoxMaxX,
        BoxMinZ,
        BoxMaxZ,
        CircleRadius,
        RectA,
        RectB,
    }
}
