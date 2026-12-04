using Avalonia;
using Avalonia.Input;
using Avalonia.Threading;
using Novolis.IO.Maps;
using Novolis.Math.Geometry;

namespace Novolis.Avalonia.Map;

public sealed partial class MapControl
{
    readonly Dictionary<int, Point> _contacts = new();
    readonly Dictionary<int, IPointer> _pointers = new();
    int? _panPointerId;
    int? _drawingPointerId;
    Point _panOrigin;
    bool _panFromTouch;
    bool _isPanning;
    bool _isPinching;
    long _lastMoveTicks;
    Vector _panVelocity;
    double _pinchStartDistance;
    MapViewport _pinchStartViewport;
    GeoCoordinate _pinchAnchor;
    DispatcherTimer? _inertiaTimer;
    Vector _inertiaVelocity;
    long _lastTapTicks;
    Point _lastTapPoint;

    void ZoomFromCenter(double delta) => ZoomAt(
        new Point(Bounds.Width / 2, Bounds.Height / 2),
        Viewport.Zoom + delta);

    /// <summary>Zooms around a screen point while retaining the geographic anchor.</summary>
    public void ZoomAt(Point screen, double zoom)
    {
        var transform = CreateTransform();
        var clampedZoom = global::System.Math.Clamp(
            zoom,
            MapViewport.MinimumZoom,
            MapViewport.MaximumZoom);
        var anchor = transform.ScreenToGeo(screen);
        var next = new MapViewport(Viewport.Center, clampedZoom);
        var center = MapViewportTransform.CenterForAnchor(
            next,
            transform.Width,
            transform.Height,
            anchor,
            screen);
        Viewport = new MapViewport(center, clampedZoom);
    }

    /// <inheritdoc />
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (!IsMapContact(e))
            return;

        if (InteractionOptions.EnableDrawing
            && IsDrawing)
        {
            var drawingPosition = e.GetPosition(this);
            var coordinate = CreateTransform().ScreenToGeo(drawingPosition);
            Focus();
            e.PreventGestureRecognition();
            e.Handled = true;
            if (IsTwoPointDrawing)
            {
                _drawingPointerId = e.Pointer.Id;
                e.Pointer.Capture(this);
            }

            AddDrawingPoint(coordinate);
            return;
        }

        StopInertia();
        var position = e.GetPosition(this);
        _contacts[e.Pointer.Id] = position;
        _pointers[e.Pointer.Id] = e.Pointer;
        var touch = IsTouch(e);

        if (touch && _contacts.Count >= 2)
        {
            OwnTwoFingerGesture(e);
            BeginPinch();
            return;
        }

        if (touch)
        {
            e.PreventGestureRecognition();
            e.Pointer.Capture(this);
            e.Handled = true;
            _panPointerId = e.Pointer.Id;
            _panOrigin = position;
            _panFromTouch = true;
            _isPanning = false;
            _panVelocity = default;
            _lastMoveTicks = Environment.TickCount64;
            return;
        }

        Focus();
        e.PreventGestureRecognition();
        e.Pointer.Capture(this);
        e.Handled = true;
        _panPointerId = e.Pointer.Id;
        _panOrigin = position;
        _panFromTouch = false;
        _isPanning = false;
        _panVelocity = default;
        _lastMoveTicks = Environment.TickCount64;
    }

    /// <inheritdoc />
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_drawingPointerId == e.Pointer.Id
            && IsTwoPointDrawing
            && DrawingPoints.Count > 0)
        {
            AddDrawingPoint(CreateTransform().ScreenToGeo(e.GetPosition(this)));
            e.Handled = true;
            return;
        }

        if (!_contacts.ContainsKey(e.Pointer.Id))
            return;

        var current = e.GetPosition(this);
        var previous = _contacts[e.Pointer.Id];
        _contacts[e.Pointer.Id] = current;

        if (_contacts.Count >= 2)
        {
            if (!_isPinching)
                BeginPinch();
            OwnTwoFingerGesture(e);
            ApplyPinch();
            return;
        }

        if (_panPointerId != e.Pointer.Id)
            return;

        var delta = current - previous;
        if (!_isPanning)
        {
            var movedX = current.X - _panOrigin.X;
            var movedY = current.Y - _panOrigin.Y;
            if (movedX * movedX + movedY * movedY < 36)
            {
                e.Handled = true;
                return;
            }

            _isPanning = true;
            SuspendTileRefresh();
        }

        var now = Environment.TickCount64;
        var elapsed = now - _lastMoveTicks;
        if (elapsed is > 0 and < 80)
            _panVelocity = delta / (elapsed / 1000d);
        else
            _panVelocity = default;

        _lastMoveTicks = now;
        TranslateBy(delta);
        e.Handled = true;
    }

    /// <inheritdoc />
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (_drawingPointerId == e.Pointer.Id)
        {
            _drawingPointerId = null;
            if (IsTwoPointDrawing && DrawingPoints.Count > 0)
                _drawing.AddPoint(CreateTransform().ScreenToGeo(e.GetPosition(this)), out _);

            e.Pointer.Capture(null);
            CompleteDrawing();
            e.Handled = true;
            return;
        }

        if (!_contacts.Remove(e.Pointer.Id))
            return;

        _pointers.Remove(e.Pointer.Id);
        var point = e.GetPosition(this);
        e.Pointer.Capture(null);

        if (_isPinching)
        {
            e.PreventGestureRecognition();
            e.Handled = true;
            if (_contacts.Count >= 2)
                return;

            _isPinching = false;
            if (_contacts.Count == 1)
            {
                var remaining = _contacts.Keys.First();
                _panPointerId = remaining;
                _panOrigin = _contacts[remaining];
                _panFromTouch = true;
                _isPanning = false;
                _panVelocity = default;
                _lastMoveTicks = Environment.TickCount64;
            }
            FinishGesture();
            return;
        }

        if (_panFromTouch)
        {
            if (_panPointerId != e.Pointer.Id)
                return;

            var movedX = point.X - _panOrigin.X;
            var movedY = point.Y - _panOrigin.Y;
            _panPointerId = null;
            _panFromTouch = false;
            if (_isPanning)
            {
                e.Handled = true;
                BeginInertia(_panVelocity);
                return;
            }

            if (movedX * movedX + movedY * movedY < 576)
                SelectAt(point);
            FinishGesture();
            return;
        }

        e.Handled = true;
        if (_panPointerId != e.Pointer.Id)
            return;

        _panPointerId = null;
        if (_isPanning)
        {
            BeginInertia(_panVelocity);
            return;
        }

        SelectAt(point);
        FinishGesture();
    }

    /// <inheritdoc />
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        if (_drawingPointerId == e.Pointer.Id)
        {
            _drawingPointerId = null;
            CancelDrawing();
            return;
        }

        if (!_contacts.Remove(e.Pointer.Id))
            return;

        _pointers.Remove(e.Pointer.Id);
        if (_panPointerId == e.Pointer.Id)
            _panPointerId = null;

        if (_contacts.Count < 2)
            _isPinching = false;

        if (_contacts.Count == 0)
        {
            StopInertia();
            FinishGesture();
        }
    }

    /// <inheritdoc />
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        var delta = e.Delta.Y;
        if (global::System.Math.Abs(delta) < 0.01)
            return;

        var zoomDelta = global::System.Math.Abs(delta) >= 1
            ? global::System.Math.Sign(delta) * 0.5
            : delta * 0.35;
        ZoomAt(e.GetPosition(this), Viewport.Zoom + zoomDelta);
        e.Handled = true;
    }

    /// <inheritdoc />
    protected override void OnKeyDown(KeyEventArgs e)
    {
        MapKeyboardCommand? command = e.Key switch
        {
            Key.C when e.KeyModifiers.HasFlag(KeyModifiers.Control) =>
                e.KeyModifiers.HasFlag(KeyModifiers.Shift)
                    ? MapKeyboardCommand.CopyJson
                    : MapKeyboardCommand.CopyCoordinate,
            Key.Escape => MapKeyboardCommand.CancelDrawing,
            Key.Enter => MapKeyboardCommand.CompleteDrawing,
            Key.Delete or Key.Back => MapKeyboardCommand.EraseSelectedOverlay,
            Key.Add or Key.OemPlus => MapKeyboardCommand.ZoomIn,
            Key.Subtract or Key.OemMinus => MapKeyboardCommand.ZoomOut,
            Key.Left => MapKeyboardCommand.PanLeft,
            Key.Right => MapKeyboardCommand.PanRight,
            Key.Up => MapKeyboardCommand.PanUp,
            Key.Down => MapKeyboardCommand.PanDown,
            _ => null,
        };
        if (command is not { } mapped)
            return;

        var plan = MapKeyboardPlan.Interpret(mapped, InteractionOptions, IsDrawing);
        switch (plan.Action)
        {
            case MapKeyboardAction.CopyCoordinate:
                _ = CopySelectedCoordinateAsync();
                break;
            case MapKeyboardAction.CopyJson:
                _ = CopySelectedJsonAsync();
                break;
            case MapKeyboardAction.CancelDrawing:
                CancelDrawing();
                break;
            case MapKeyboardAction.CompleteDrawing when IsDrawing:
                CompleteDrawing();
                break;
            case MapKeyboardAction.EraseSelectedOverlay:
                if (!RequestEraseSelectedOverlay())
                    return;
                break;
            case MapKeyboardAction.Zoom:
                ZoomFromCenter(plan.ZoomDelta);
                break;
            case MapKeyboardAction.Pan:
                // Arrow keys move the camera; public pan commands translate the map.
                TranslateBy(new Vector(-plan.PanX, -plan.PanY));
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    bool IsTwoPointDrawing => ActiveDrawingKind is GeoDrawingKind.Circle or GeoDrawingKind.Rectangle;

    static bool IsTouch(PointerEventArgs e) =>
        e.Pointer.Type is PointerType.Touch or PointerType.Pen;

    void OwnTwoFingerGesture(PointerEventArgs e)
    {
        e.PreventGestureRecognition();
        foreach (var pointer in _pointers.Values)
            pointer.Capture(this);
        e.Handled = true;
        Focus();
    }

    bool IsMapContact(PointerEventArgs e)
    {
        if (e.Pointer.Type is PointerType.Touch or PointerType.Pen)
            return true;

        return e.GetCurrentPoint(this).Properties.IsLeftButtonPressed;
    }

    void BeginPinch()
    {
        if (!TryPinchPoints(out var first, out var second))
            return;

        _isPinching = true;
        _isPanning = false;
        SuspendTileRefresh();
        _pinchStartViewport = Viewport;
        _pinchStartDistance = global::System.Math.Max(1, Distance(first, second));
        _pinchAnchor = CreateTransform().ScreenToGeo(Midpoint(first, second));
    }

    void ApplyPinch()
    {
        if (!TryPinchPoints(out var first, out var second))
            return;

        Viewport = MapViewportTransform.Pinch(
            _pinchStartViewport,
            global::System.Math.Max(1, Bounds.Width),
            global::System.Math.Max(1, Bounds.Height),
            _pinchAnchor,
            Midpoint(first, second),
            _pinchStartDistance,
            Distance(first, second));
    }

    void TranslateBy(Vector screenDelta)
    {
        if (screenDelta.X == 0 && screenDelta.Y == 0)
            return;

        Viewport = CreateTransform().Translate(screenDelta);
    }

    void SelectAt(Point point)
    {
        var now = Environment.TickCount64;
        if (now - _lastTapTicks is > 0 and < 280
            && Distance(point, _lastTapPoint) < 28)
        {
            _lastTapTicks = 0;
            ZoomAt(point, Viewport.Zoom + 1);
            return;
        }

        _lastTapTicks = now;
        _lastTapPoint = point;
        var transform = CreateTransform();
        var hit = HitTestOverlay(point, transform);
        if (hit is { } overlay)
        {
            SelectOverlay(overlay.Key);
            return;
        }

        var selected = transform.ScreenToGeo(point);
        SelectCoordinate(selected);
    }

    void BeginInertia(Vector pixelsPerSecond)
    {
        if (pixelsPerSecond.Length < 140)
        {
            FinishGesture();
            return;
        }

        _inertiaVelocity = pixelsPerSecond;
        _inertiaTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _inertiaTimer.Tick += OnInertiaTick;
        _inertiaTimer.Start();
    }

    void OnInertiaTick(object? sender, EventArgs e)
    {
        TranslateBy(_inertiaVelocity * 0.016);
        _inertiaVelocity *= 0.9;
        if (_inertiaVelocity.Length >= 24)
            return;

        StopInertia();
        FinishGesture();
    }

    void StopInertia()
    {
        if (_inertiaTimer is null)
            return;

        _inertiaTimer.Stop();
        _inertiaTimer.Tick -= OnInertiaTick;
        _inertiaTimer = null;
        _inertiaVelocity = default;
    }

    void FinishGesture()
    {
        if (_contacts.Count > 0 || _inertiaTimer is not null)
            return;

        _isPanning = false;
        _isPinching = false;
        ResumeTileRefresh();
    }

    bool TryPinchPoints(out Point first, out Point second)
    {
        first = default;
        second = default;
        if (_contacts.Count < 2)
            return false;

        using var enumerator = _contacts.Values.GetEnumerator();
        if (!enumerator.MoveNext())
            return false;

        first = enumerator.Current;
        if (!enumerator.MoveNext())
            return false;

        second = enumerator.Current;
        return true;
    }

    static double Distance(Point first, Point second)
    {
        var deltaX = first.X - second.X;
        var deltaY = first.Y - second.Y;
        return global::System.Math.Sqrt(deltaX * deltaX + deltaY * deltaY);
    }

    static Point Midpoint(Point first, Point second) =>
        new((first.X + second.X) / 2, (first.Y + second.Y) / 2);

    readonly record struct OverlayHit(MapOverlayKey Key);

    OverlayHit? HitTestOverlay(Point point, MapViewportTransform transform)
    {
        var marker = HitTestMarker(point, transform);
        if (marker is not null)
            return new OverlayHit(MarkerKey(marker));

        var track = HitTestTrack(point, transform);
        if (track is not null)
            return new OverlayHit(new MapOverlayKey(MapOverlayKind.Track, track.Id));

        var polygon = HitTestPolygon(point, transform);
        if (polygon is not null)
            return new OverlayHit(new MapOverlayKey(MapOverlayKind.Polygon, polygon.Id));

        var circle = HitTestCircle(point, transform);
        return circle is null
            ? null
            : new OverlayHit(new MapOverlayKey(MapOverlayKind.Circle, circle.Id));
    }

    MapMarker? HitTestMarker(Point point, MapViewportTransform transform)
    {
        if (Markers is not { Count: > 0 })
            return null;

        for (var index = Markers.Count - 1; index >= 0; index--)
        {
            var marker = Markers[index];
            var screen = transform.GeoToScreen(marker.Position);
            var radius = double.IsFinite(marker.RadiusPixels)
                ? global::System.Math.Max(2, marker.RadiusPixels)
                : 6;
            var hitRadius = radius + 8;
            var deltaX = screen.X - point.X;
            var deltaY = screen.Y - point.Y;
            if (deltaX * deltaX + deltaY * deltaY <= hitRadius * hitRadius)
                return marker;
        }

        return null;
    }

    MapTrackOverlay? HitTestTrack(Point point, MapViewportTransform transform)
    {
        if (Tracks is not { Count: > 0 })
            return null;

        for (var itemIndex = Tracks.Count - 1; itemIndex >= 0; itemIndex--)
        {
            var track = Tracks[itemIndex];
            if (track.Points.Count < 2)
                continue;

            var pixels = WebMercatorTiles.GeoPathToPixels(
                Viewport.Center,
                Viewport.Zoom,
                transform.Width,
                transform.Height,
                track.Points);
            for (var index = 1; index < pixels.Count; index++)
            {
                if (DistanceToSegmentSquared(
                        point.X,
                        point.Y,
                        pixels[index - 1].X,
                        pixels[index - 1].Y,
                        pixels[index].X,
                        pixels[index].Y) <= 100)
                {
                    return track;
                }
            }
        }

        return null;
    }

    MapPolygonOverlay? HitTestPolygon(Point point, MapViewportTransform transform)
    {
        if (Polygons is not { Count: > 0 })
            return null;

        for (var itemIndex = Polygons.Count - 1; itemIndex >= 0; itemIndex--)
        {
            var polygon = Polygons[itemIndex];
            if (polygon.Points.Count < 3)
                continue;

            var pixels = WebMercatorTiles.GeoPathToPixels(
                Viewport.Center,
                Viewport.Zoom,
                transform.Width,
                transform.Height,
                polygon.Points);
            if (ContainsPoint(pixels, point.X, point.Y))
                return polygon;
        }

        return null;
    }

    MapCircleOverlay? HitTestCircle(Point point, MapViewportTransform transform)
    {
        if (Circles is not { Count: > 0 })
            return null;

        for (var index = Circles.Count - 1; index >= 0; index--)
        {
            var circle = Circles[index];
            var center = transform.GeoToScreen(circle.Circle.Center);
            var radius = CircleRadiusPixels(circle.Circle, transform);
            var deltaX = center.X - point.X;
            var deltaY = center.Y - point.Y;
            if (deltaX * deltaX + deltaY * deltaY <= (radius + 8) * (radius + 8))
                return circle;
        }

        return null;
    }

    static double CircleRadiusPixels(GeoCircle circle, MapViewportTransform transform)
    {
        var latitudeRadians = circle.Center.Latitude
            * global::System.Math.PI
            / 180d;
        var metersPerPixel = 2
            * global::System.Math.PI
            * GeoDistance.MeanEarthRadiusMeters
            * global::System.Math.Max(0.01, global::System.Math.Cos(latitudeRadians))
            / transform.WorldPixels;
        return circle.RadiusMeters / metersPerPixel;
    }

    static bool ContainsPoint(
        IReadOnlyList<(double X, double Y)> polygon,
        double x,
        double y)
    {
        var inside = false;
        for (var index = 0; index < polygon.Count; index++)
        {
            var previous = (index + polygon.Count - 1) % polygon.Count;
            var currentPoint = polygon[index];
            var previousPoint = polygon[previous];
            if ((currentPoint.Y > y) == (previousPoint.Y > y))
                continue;

            var crossingX = (previousPoint.X - currentPoint.X)
                * (y - currentPoint.Y)
                / (previousPoint.Y - currentPoint.Y)
                + currentPoint.X;
            if (x < crossingX)
                inside = !inside;
        }

        return inside;
    }

    static double DistanceToSegmentSquared(
        double x,
        double y,
        double startX,
        double startY,
        double endX,
        double endY)
    {
        var deltaX = endX - startX;
        var deltaY = endY - startY;
        var lengthSquared = deltaX * deltaX + deltaY * deltaY;
        if (lengthSquared <= double.Epsilon)
        {
            var pointDeltaX = x - startX;
            var pointDeltaY = y - startY;
            return pointDeltaX * pointDeltaX + pointDeltaY * pointDeltaY;
        }

        var fraction = global::System.Math.Clamp(
            ((x - startX) * deltaX + (y - startY) * deltaY) / lengthSquared,
            0,
            1);
        var closestX = startX + fraction * deltaX;
        var closestY = startY + fraction * deltaY;
        var closestDeltaX = x - closestX;
        var closestDeltaY = y - closestY;
        return closestDeltaX * closestDeltaX + closestDeltaY * closestDeltaY;
    }
}
