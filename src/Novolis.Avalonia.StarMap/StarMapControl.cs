using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Novolis.IO.Maps;

namespace Novolis.Avalonia.StarMap;

/// <summary>Pan/zoom star field with optional route edges and path highlight.</summary>
public sealed class StarMapControl : Control
{
    static readonly IBrush DefaultFieldBrush = new SolidColorBrush(Color.Parse("#0b1020"));
    static readonly IBrush DefaultStarBrush = new SolidColorBrush(Color.Parse("#e8e8e8"));
    static readonly IBrush DefaultSelectedBrush = new SolidColorBrush(Color.Parse("#ffd166"));
    static readonly IBrush DefaultRouteHubBrush = new SolidColorBrush(Color.Parse("#6ecf8e"));
    static readonly IBrush DefaultShipBrush = new SolidColorBrush(Color.Parse("#ff6b35"));
    static readonly IBrush DefaultGridBrush = new SolidColorBrush(Color.FromArgb(28, 212, 160, 23));
    static readonly IPen DefaultEdgePen = new Pen(new SolidColorBrush(Color.Parse("#3a4a66")), 1.2);
    static readonly IPen DefaultRoutePen = new Pen(new SolidColorBrush(Color.Parse("#ffd166")), 2.6);
    static readonly IPen DefaultShipRingPen = new Pen(new SolidColorBrush(Color.Parse("#ffb088")), 1.5);
    static readonly IBrush DefaultLabelBrush = new SolidColorBrush(Color.Parse("#c8d0dc"));

    static readonly Dictionary<string, IPen> DefaultBandPens = new(StringComparer.OrdinalIgnoreCase)
    {
        ["primary"] = new Pen(new SolidColorBrush(Color.Parse("#5b8def")), 1.6),
        ["secondary"] = new Pen(new SolidColorBrush(Color.Parse("#6a7a94")), 1.1),
        ["danger"] = new Pen(new SolidColorBrush(Color.Parse("#e06c75")), 1.4),
        ["trade"] = new Pen(new SolidColorBrush(Color.Parse("#c9a227")), 1.4),
    };

    Point? _lastPointer;
    double _offsetX;
    double _offsetY;
    double _scale = 8;
    IReadOnlyDictionary<string, ProjectedScenePoint>? _projectedScenePoints;

    /// <summary>Chart field fill (game UIs may warm this without forking render).</summary>
    public IBrush FieldBrush { get; set; } = DefaultFieldBrush;

    /// <summary>Star fill brush.</summary>
    public IBrush StarBrush { get; set; } = DefaultStarBrush;

    /// <summary>Selected star fill.</summary>
    public IBrush SelectedBrush { get; set; } = DefaultSelectedBrush;

    /// <summary>Route hub fill.</summary>
    public IBrush RouteHubBrush { get; set; } = DefaultRouteHubBrush;

    /// <summary>Ship marker fill.</summary>
    public IBrush ShipBrush { get; set; } = DefaultShipBrush;

    /// <summary>Label foreground.</summary>
    public IBrush LabelBrush { get; set; } = DefaultLabelBrush;

    /// <summary>Screen or world grid brush.</summary>
    public IBrush GridBrush { get; set; } = DefaultGridBrush;

    /// <summary>Default network edge pen.</summary>
    public IPen EdgePen { get; set; } = DefaultEdgePen;

    /// <summary>Highlighted route pen.</summary>
    public IPen RoutePen { get; set; } = DefaultRoutePen;

    /// <summary>Ship marker ring pen.</summary>
    public IPen ShipRingPen { get; set; } = DefaultShipRingPen;

    /// <summary>Optional BandTag → pen map (merged over defaults).</summary>
    public IReadOnlyDictionary<string, IPen>? BandPens { get; set; }

    /// <summary>Faint chart grid behind stars.</summary>
    public bool ShowChartGrid { get; set; }

    /// <summary>When true with <see cref="ShowChartGrid"/>, grid is in world units (uses <see cref="WorldGridStep"/>).</summary>
    public bool WorldSpaceGrid { get; set; }

    /// <summary>World-unit grid step when <see cref="WorldSpaceGrid"/> is on.</summary>
    public double WorldGridStep { get; set; } = 10;

    /// <summary>Draw <see cref="StarMapPoint.Label"/> beside stars.</summary>
    public bool ShowLabels { get; set; } = true;

    /// <summary>Hit-test radius in screen pixels (squared compare uses this value).</summary>
    public double HitRadius { get; set; } = 8;

    /// <summary>Stars to draw.</summary>
    public static readonly StyledProperty<IReadOnlyList<StarMapPoint>?> PointsProperty =
        AvaloniaProperty.Register<StarMapControl, IReadOnlyList<StarMapPoint>?>(nameof(Points));

    /// <summary>Route edges to draw (full network).</summary>
    public static readonly StyledProperty<IReadOnlyList<StarMapEdge>?> EdgesProperty =
        AvaloniaProperty.Register<StarMapControl, IReadOnlyList<StarMapEdge>?>(nameof(Edges));

    /// <summary>Highlighted path edges (drawn on top of the network).</summary>
    public static readonly StyledProperty<IReadOnlyList<StarMapEdge>?> HighlightedEdgesProperty =
        AvaloniaProperty.Register<StarMapControl, IReadOnlyList<StarMapEdge>?>(nameof(HighlightedEdges));

    /// <summary>Selected star id.</summary>
    public static readonly StyledProperty<string?> SelectedIdProperty =
        AvaloniaProperty.Register<StarMapControl, string?>(nameof(SelectedId));

    /// <summary>Ship world X (map units).</summary>
    public static readonly StyledProperty<double> ShipWorldXProperty =
        AvaloniaProperty.Register<StarMapControl, double>(nameof(ShipWorldX));

    /// <summary>Ship world Y (map units).</summary>
    public static readonly StyledProperty<double> ShipWorldYProperty =
        AvaloniaProperty.Register<StarMapControl, double>(nameof(ShipWorldY));

    /// <summary>Whether to draw the ship marker.</summary>
    public static readonly StyledProperty<bool> ShipVisibleProperty =
        AvaloniaProperty.Register<StarMapControl, bool>(nameof(ShipVisible));

    static StarMapControl()
    {
        AffectsRender<StarMapControl>(
            PointsProperty, EdgesProperty, HighlightedEdgesProperty, SelectedIdProperty,
            ShipWorldXProperty, ShipWorldYProperty, ShipVisibleProperty);
        PointsProperty.Changed.AddClassHandler<StarMapControl>(
            (control, _) => control._projectedScenePoints = null);
    }

    /// <summary>Creates the control.</summary>
    public StarMapControl()
    {
        Focusable = true;
        ClipToBounds = true;
    }

    /// <summary>Stars to draw.</summary>
    public IReadOnlyList<StarMapPoint>? Points
    {
        get => GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    /// <summary>Route edges.</summary>
    public IReadOnlyList<StarMapEdge>? Edges
    {
        get => GetValue(EdgesProperty);
        set => SetValue(EdgesProperty, value);
    }

    /// <summary>Highlighted path edges.</summary>
    public IReadOnlyList<StarMapEdge>? HighlightedEdges
    {
        get => GetValue(HighlightedEdgesProperty);
        set => SetValue(HighlightedEdgesProperty, value);
    }

    /// <summary>Selected star id.</summary>
    public string? SelectedId
    {
        get => GetValue(SelectedIdProperty);
        set => SetValue(SelectedIdProperty, value);
    }

    /// <summary>Ship world X.</summary>
    public double ShipWorldX
    {
        get => GetValue(ShipWorldXProperty);
        set => SetValue(ShipWorldXProperty, value);
    }

    /// <summary>Ship world Y.</summary>
    public double ShipWorldY
    {
        get => GetValue(ShipWorldYProperty);
        set => SetValue(ShipWorldYProperty, value);
    }

    /// <summary>Draw you-are-here ship marker.</summary>
    public bool ShipVisible
    {
        get => GetValue(ShipVisibleProperty);
        set => SetValue(ShipVisibleProperty, value);
    }

    /// <summary>Current zoom scale (world → screen).</summary>
    public double Scale => _scale;

    /// <summary>Current camera center in world coordinates.</summary>
    public double WorldCenterX => _scale <= 0 ? 0 : -_offsetX / _scale;

    /// <summary>Current camera center in world coordinates.</summary>
    public double WorldCenterY => _scale <= 0 ? 0 : _offsetY / _scale;

    /// <summary>Raised when pan, zoom, fit, or an explicit camera change moves the view.</summary>
    public event EventHandler? CameraChanged;

    /// <summary>Raised when the user selects a star.</summary>
    public event Action<string>? StarSelected;

    /// <summary>Raised with the edge id when a route line is clicked.</summary>
    public event Action<string>? EdgeSelected;

    string? _selectedEdgeId;

    /// <summary>Selected route line, when the edge has an id.</summary>
    public string? SelectedEdgeId
    {
        get => _selectedEdgeId;
        set
        {
            if (string.Equals(_selectedEdgeId, value, StringComparison.Ordinal))
                return;
            _selectedEdgeId = value;
            InvalidateVisual();
        }
    }

    /// <summary>
    /// Raised when a projected-scene point is selected, retaining its neutral
    /// metadata and source payload for the host.
    /// </summary>
    public event Action<ProjectedScenePoint>? ProjectedPointSelected;

    /// <summary>
    /// Selected provider-neutral scene point when <see cref="SetProjectedScene"/>
    /// populated this control; otherwise null.
    /// </summary>
    public ProjectedScenePoint? SelectedProjectedPoint =>
        SelectedId is { } id
        && _projectedScenePoints?.TryGetValue(id, out var point) == true
            ? point
            : null;

    /// <summary>Sets points and edges and invalidates.</summary>
    public void SetMap(IReadOnlyList<StarMapPoint> points, IReadOnlyList<StarMapEdge>? edges = null)
    {
        _projectedScenePoints = null;
        Points = points;
        Edges = edges;
        InvalidateVisual();
    }

    /// <summary>
    /// Adapts provider-neutral projected scene points without making this
    /// Avalonia control depend on an Astro catalog package.
    /// </summary>
    public void SetProjectedScene(
        IReadOnlyList<ProjectedScenePoint> points,
        IReadOnlyList<StarMapEdge>? edges = null)
    {
        ArgumentNullException.ThrowIfNull(points);
        var sourcePoints = new Dictionary<string, ProjectedScenePoint>(
            StringComparer.Ordinal);
        SetMap(
            points.Select(point =>
            {
                sourcePoints[point.Id] = point;
                return new StarMapPoint
                {
                    Id = point.Id,
                    Label = point.Label,
                    X = point.X,
                    Y = point.Y,
                    Radius = point.RadiusPixels,
                };
            }).ToArray(),
            edges);
        _projectedScenePoints = sourcePoints;
    }

    /// <summary>Sets or clears the highlighted route path.</summary>
    public void SetRoute(IReadOnlyList<StarMapEdge>? routeEdges)
    {
        HighlightedEdges = routeEdges is { Count: > 0 } ? routeEdges : null;
        InvalidateVisual();
    }

    /// <summary>Sets the you-are-here ship marker in world map units.</summary>
    public void SetShipMarker(double worldX, double worldY, bool visible = true)
    {
        ShipWorldX = worldX;
        ShipWorldY = worldY;
        ShipVisible = visible;
        InvalidateVisual();
    }

    /// <summary>Centers and scales so all points (and optional padding) fit the viewport.</summary>
    public void FitToPoints(double paddingFraction = 0.08, double minScale = 0.5, double maxScale = 200)
    {
        if (Points is not { Count: > 0 } points || Bounds.Width <= 0 || Bounds.Height <= 0)
            return;

        var minX = points.Min(p => p.X);
        var maxX = points.Max(p => p.X);
        var minY = points.Min(p => p.Y);
        var maxY = points.Max(p => p.Y);
        var spanX = global::System.Math.Max(maxX - minX, 1e-6);
        var spanY = global::System.Math.Max(maxY - minY, 1e-6);
        var pad = global::System.Math.Clamp(paddingFraction, 0, 0.4);
        var usableW = Bounds.Width * (1 - 2 * pad);
        var usableH = Bounds.Height * (1 - 2 * pad);
        _scale = global::System.Math.Clamp(
            global::System.Math.Min(usableW / spanX, usableH / spanY),
            minScale,
            maxScale);
        var cx = (minX + maxX) / 2;
        var cy = (minY + maxY) / 2;
        _offsetX = -cx * _scale;
        _offsetY = cy * _scale;
        InvalidateVisual();
        CameraChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Sets camera center (world) and scale explicitly.</summary>
    public void SetCamera(double worldCenterX, double worldCenterY, double scale)
    {
        _scale = global::System.Math.Clamp(scale, 0.5, 200);
        _offsetX = -worldCenterX * _scale;
        _offsetY = worldCenterY * _scale;
        InvalidateVisual();
        CameraChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Zooms around the current camera center.</summary>
    public void ZoomBy(double factor)
    {
        if (!double.IsFinite(factor) || factor <= 0)
            return;

        _scale = global::System.Math.Clamp(_scale * factor, 0.5, 200);
        InvalidateVisual();
        CameraChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc />
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        var delta = e.Delta.Y;
        var factor = delta > 0 ? 1.1 : 1 / 1.1;
        _scale = global::System.Math.Clamp(_scale * factor, 0.5, 200);
        InvalidateVisual();
        CameraChanged?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }

    /// <inheritdoc />
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var pt = e.GetPosition(this);
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            var hit = HitTest(pt);
            if (hit is not null)
            {
                SelectedEdgeId = null;
                SelectedId = hit;
                StarSelected?.Invoke(hit);
                if (_projectedScenePoints?.TryGetValue(hit, out var projected) == true)
                    ProjectedPointSelected?.Invoke(projected);
                InvalidateVisual();
                e.Handled = true;
                return;
            }

            var edge = HitEdge(pt);
            if (edge is not null)
            {
                SelectedId = null;
                SelectedEdgeId = edge;
                EdgeSelected?.Invoke(edge);
                InvalidateVisual();
                e.Handled = true;
                return;
            }

            _lastPointer = pt;
            e.Pointer.Capture(this);
            e.Handled = true;
        }
    }

    /// <inheritdoc />
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_lastPointer is { } last && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            var pt = e.GetPosition(this);
            _offsetX += pt.X - last.X;
            _offsetY += pt.Y - last.Y;
            _lastPointer = pt;
            InvalidateVisual();
            CameraChanged?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        }
    }

    /// <inheritdoc />
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        _lastPointer = null;
        e.Pointer.Capture(null);
    }

    string? HitTest(Point screen)
    {
        if (Points is null)
            return null;
        var r2 = HitRadius * HitRadius;
        foreach (var p in Points)
        {
            var s = WorldToScreen(p.X, p.Y);
            var dx = s.X - screen.X;
            var dy = s.Y - screen.Y;
            if (dx * dx + dy * dy <= r2)
                return p.Id;
        }

        return null;
    }

    Point WorldToScreen(double x, double y) =>
        new(Bounds.Width / 2 + x * _scale + _offsetX, Bounds.Height / 2 - y * _scale + _offsetY);

    IPen PenForBand(string? bandTag)
    {
        if (string.IsNullOrWhiteSpace(bandTag))
            return EdgePen;
        if (BandPens is not null && BandPens.TryGetValue(bandTag, out var custom))
            return custom;
        if (DefaultBandPens.TryGetValue(bandTag, out var builtIn))
            return builtIn;
        return EdgePen;
    }

    void DrawEdge(DrawingContext context, Dictionary<string, StarMapPoint> byId, StarMapEdge edge, IPen fallback)
    {
        if (!byId.TryGetValue(edge.FromId, out var from) || !byId.TryGetValue(edge.ToId, out var to))
            return;
        var ends = EdgeEnds(edge, WorldToScreen(from.X, from.Y), WorldToScreen(to.X, to.Y));
        var selected = edge.Id is not null && string.Equals(edge.Id, SelectedEdgeId, StringComparison.Ordinal);
        var width = edge.Width > 0 ? edge.Width : 2.2;
        if (selected)
            width += 1.2;
        if (edge.FromColor is { } start && edge.ToColor is { } end)
            DrawGradient(context, ends.A, ends.B, start, end, width);
        else
            context.DrawLine(new Pen(fallback.Brush, width), ends.A, ends.B);
    }

    string? HitEdge(Point screen)
    {
        string? best = null;
        var bestDistance = 8d;
        void Consider(IReadOnlyList<StarMapEdge>? edges)
        {
            if (edges is null || Points is null)
                return;
            foreach (var edge in edges)
            {
                if (string.IsNullOrWhiteSpace(edge.Id))
                    continue;
                var from = Points.FirstOrDefault(point => string.Equals(point.Id, edge.FromId, StringComparison.OrdinalIgnoreCase));
                var to = Points.FirstOrDefault(point => string.Equals(point.Id, edge.ToId, StringComparison.OrdinalIgnoreCase));
                if (from is null || to is null)
                    continue;
                var ends = EdgeEnds(edge, WorldToScreen(from.X, from.Y), WorldToScreen(to.X, to.Y));
                var distance = DistanceToSegment(screen, ends.A, ends.B);
                if (distance > bestDistance)
                    continue;
                bestDistance = distance;
                best = edge.Id;
            }
        }

        Consider(Edges);
        Consider(HighlightedEdges);
        return best;
    }

    static (Point A, Point B) EdgeEnds(StarMapEdge edge, Point from, Point to)
    {
        if (global::System.Math.Abs(edge.Lane) < 0.001)
            return (from, to);
        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        var length = global::System.Math.Sqrt((dx * dx) + (dy * dy));
        if (length < 0.001)
            return (from, to);
        var shift = edge.Lane * 6;
        var ox = -dy / length * shift;
        var oy = dx / length * shift;
        return (new Point(from.X + ox, from.Y + oy), new Point(to.X + ox, to.Y + oy));
    }

    static void DrawGradient(DrawingContext context, Point from, Point to, Color start, Color end, double thickness)
    {
        const int steps = 8;
        for (var step = 0; step < steps; step++)
        {
            var t0 = step / (double)steps;
            var t1 = (step + 1) / (double)steps;
            var color = Mix(start, end, (t0 + t1) / 2);
            context.DrawLine(new Pen(new SolidColorBrush(color), thickness), At(from, to, t0), At(from, to, t1));
        }
    }

    static Point At(Point from, Point to, double t) =>
        new(from.X + ((to.X - from.X) * t), from.Y + ((to.Y - from.Y) * t));

    static Color Mix(Color from, Color to, double t) =>
        Color.FromRgb(
            (byte)(from.R + ((to.R - from.R) * t)),
            (byte)(from.G + ((to.G - from.G) * t)),
            (byte)(from.B + ((to.B - from.B) * t)));

    static double DistanceToSegment(Point point, Point from, Point to)
    {
        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        var length = (dx * dx) + (dy * dy);
        if (length < 1e-6)
            return global::System.Math.Sqrt(global::System.Math.Pow(point.X - from.X, 2) + global::System.Math.Pow(point.Y - from.Y, 2));
        var t = global::System.Math.Clamp((((point.X - from.X) * dx) + ((point.Y - from.Y) * dy)) / length, 0, 1);
        var x = from.X + (t * dx);
        var y = from.Y + (t * dy);
        return global::System.Math.Sqrt(global::System.Math.Pow(point.X - x, 2) + global::System.Math.Pow(point.Y - y, 2));
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.FillRectangle(FieldBrush, new Rect(Bounds.Size));

        if (ShowChartGrid && Bounds.Width > 0 && Bounds.Height > 0)
            DrawGrid(context);

        var points = Points;
        if (points is null || points.Count == 0)
            return;

        var byId = points.ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);
        var routeHubs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (HighlightedEdges is { Count: > 0 } route)
        {
            foreach (var edge in route)
            {
                routeHubs.Add(edge.FromId);
                routeHubs.Add(edge.ToId);
            }
        }

        if (Edges is { Count: > 0 })
        {
            foreach (var edge in Edges)
                DrawEdge(context, byId, edge, PenForBand(edge.BandTag));
        }

        if (HighlightedEdges is { Count: > 0 })
        {
            foreach (var edge in HighlightedEdges)
                DrawEdge(context, byId, edge, RoutePen);
        }

        var typeface = new Typeface("Segoe UI,sans-serif");
        foreach (var p in points)
        {
            var s = WorldToScreen(p.X, p.Y);
            var selected = string.Equals(p.Id, SelectedId, StringComparison.OrdinalIgnoreCase);
            var onRoute = routeHubs.Contains(p.Id);
            var brush = selected ? SelectedBrush : onRoute ? RouteHubBrush : p.Brush ?? StarBrush;
            var r = p.Radius ?? (selected ? 5.0 : onRoute ? 4.0 : 3.0);
            context.DrawEllipse(brush, null, s, r, r);

            if (ShowLabels && !string.IsNullOrWhiteSpace(p.Label))
            {
                var ft = new FormattedText(
                    p.Label,
                    System.Globalization.CultureInfo.CurrentUICulture,
                    FlowDirection.LeftToRight,
                    typeface,
                    11,
                    LabelBrush);
                context.DrawText(ft, new Point(s.X + r + 3, s.Y - ft.Height / 2));
            }
        }

        if (ShipVisible)
        {
            var shipScreen = WorldToScreen(ShipWorldX, ShipWorldY);
            context.DrawEllipse(null, ShipRingPen, shipScreen, 8, 8);
            context.DrawEllipse(ShipBrush, null, shipScreen, 4.5, 4.5);
        }
    }

    void DrawGrid(DrawingContext context)
    {
        if (WorldSpaceGrid && WorldGridStep > 0 && _scale > 0)
        {
            var stepPx = WorldGridStep * _scale;
            if (stepPx < 8)
                return;
            var origin = WorldToScreen(0, 0);
            for (var x = origin.X % stepPx; x < Bounds.Width; x += stepPx)
                context.FillRectangle(GridBrush, new Rect(x, 0, 1, Bounds.Height));
            for (var y = origin.Y % stepPx; y < Bounds.Height; y += stepPx)
                context.FillRectangle(GridBrush, new Rect(0, y, Bounds.Width, 1));
            return;
        }

        const double step = 48;
        for (var x = 0.0; x < Bounds.Width; x += step)
            context.FillRectangle(GridBrush, new Rect(x, 0, 1, Bounds.Height));
        for (var y = 0.0; y < Bounds.Height; y += step)
            context.FillRectangle(GridBrush, new Rect(0, y, Bounds.Width, 1));
    }
}
