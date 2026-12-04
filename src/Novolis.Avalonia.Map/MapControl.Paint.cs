using Avalonia;
using Avalonia.Media;
using Novolis.IO.Maps;
using Novolis.Math.Geometry;

namespace Novolis.Avalonia.Map;

public sealed partial class MapControl
{
    static readonly IBrush DefaultBackgroundBrush = new SolidColorBrush(Color.Parse("#e7eef2"));
    static readonly IBrush DefaultGridBrush = new SolidColorBrush(Color.FromArgb(48, 75, 105, 120));
    static readonly IBrush DefaultMarkerBrush = new SolidColorBrush(Color.Parse("#0f6b78"));
    static readonly IBrush DefaultSelectedMarkerBrush = new SolidColorBrush(Color.Parse("#c77b30"));
    static readonly IBrush DefaultSelectedBrush = new SolidColorBrush(Color.Parse("#d28b38"));
    static readonly IBrush DefaultLabelBrush = new SolidColorBrush(Color.Parse("#18333d"));
    static readonly IBrush DefaultAttributionBackground = new SolidColorBrush(Color.FromArgb(210, 245, 248, 249));
    static readonly IPen DefaultCirclePen = new Pen(new SolidColorBrush(Color.Parse("#c77b30")), 2);
    static readonly IBrush DefaultCircleFill = new SolidColorBrush(Color.FromArgb(40, 199, 123, 48));
    static readonly IPen DefaultSelectedPen = new Pen(new SolidColorBrush(Color.Parse("#f4c37a")), 2);
    static readonly IPen DefaultTrackPen = new Pen(new SolidColorBrush(Color.Parse("#0f6b78")), 3);

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        base.Render(context);

        var bounds = new Rect(Bounds.Size);
        context.FillRectangle(BackgroundBrush, bounds);
        var transform = CreateTransform();

        DrawGrid(context, transform);
        DrawTiles(context, transform);
        DrawCircles(context, transform);
        DrawPolygons(context, transform);
        DrawTracks(context, transform);
        DrawMarkers(context, transform);
        DrawSelectedCoordinate(context, transform);
        DrawDrawingPreview(context, transform);
        DrawDrawingStatus(context);
        DrawStatus(context);
        DrawAttribution(context);
    }

    void DrawGrid(DrawingContext context, MapViewportTransform transform)
    {
        var spacing = global::System.Math.Max(
            32,
            transform.Width / global::System.Math.Pow(2, Viewport.Zoom));
        for (var x = 0d; x < transform.Width; x += spacing)
            context.DrawLine(new Pen(GridBrush, 1), new Point(x, 0), new Point(x, transform.Height));
        for (var y = 0d; y < transform.Height; y += spacing)
            context.DrawLine(new Pen(GridBrush, 1), new Point(0, y), new Point(transform.Width, y));
    }

    void DrawTiles(DrawingContext context, MapViewportTransform transform)
    {
        foreach (var key in transform.GetVisibleTileKeys())
        {
            if (!_tiles.TryGetValue(key, out var tile))
                continue;

            _tiles.Touch(key);
            var destination = transform.TileToScreenRect(tile.Key);
            if (!destination.Intersects(new Rect(0, 0, transform.Width, transform.Height)))
                continue;

            var source = new Rect(
                0,
                0,
                tile.Image.PixelSize.Width,
                tile.Image.PixelSize.Height);
            context.DrawImage(tile.Image, source, destination);
        }
    }

    void DrawCircles(DrawingContext context, MapViewportTransform transform)
    {
        if (Circles is not { Count: > 0 })
            return;

        foreach (var overlay in Circles)
        {
            var center = transform.GeoToScreen(overlay.Circle.Center);
            var latitudeRadians = overlay.Circle.Center.Latitude * global::System.Math.PI / 180d;
            var metersPerPixel = 2 * global::System.Math.PI
                * GeoDistance.MeanEarthRadiusMeters
                * global::System.Math.Max(0.01, global::System.Math.Cos(latitudeRadians))
                / transform.WorldPixels;
            var radiusPixels = overlay.Circle.RadiusMeters / metersPerPixel;
            var fill = overlay.Ink is { } ink
                ? new SolidColorBrush(Color.FromArgb(48, ink.R, ink.G, ink.B))
                : CircleFill;
            var pen = IsSelected(MapOverlayKind.Circle, overlay.Id)
                ? SelectedPen
                : overlay.Ink is { } stroke
                ? new Pen(new SolidColorBrush(stroke), 2)
                : CirclePen;
            context.DrawEllipse(fill, pen, center, radiusPixels, radiusPixels);
            DrawLabel(context, overlay.Label, center);
        }
    }

    void DrawTracks(DrawingContext context, MapViewportTransform transform)
    {
        if (Tracks is not { Count: > 0 })
            return;

        foreach (var track in Tracks)
        {
            if (track.Points.Count < 2)
                continue;

            var selected = IsSelected(MapOverlayKind.Track, track.Id);
            var pixels = WebMercatorTiles.GeoPathToPixels(
                Viewport.Center,
                Viewport.Zoom,
                transform.Width,
                transform.Height,
                track.Points);
            var segments = track.Points.Count - 1;
            for (var index = 1; index < track.Points.Count; index++)
            {
                var pen = TrackPen;
                if (track.FromInk is { } from && track.ToInk is { } to)
                {
                    var amount = segments <= 1 ? 1 : (index - 1) / (double)(segments - 1);
                    pen = new Pen(
                        new SolidColorBrush(MapInk.Lerp(from, to, amount)),
                        3,
                        lineCap: PenLineCap.Round);
                }
                else if (track.FromInk is { } solid)
                {
                    pen = new Pen(new SolidColorBrush(solid), 3, lineCap: PenLineCap.Round);
                }

                context.DrawLine(
                    selected ? SelectedPen : pen,
                    new Point(pixels[index - 1].X, pixels[index - 1].Y),
                    new Point(pixels[index].X, pixels[index].Y));
            }

            var labelPoint = pixels[pixels.Count / 2];
            DrawLabel(context, track.Label, new Point(labelPoint.X, labelPoint.Y));
        }
    }

    void DrawPolygons(DrawingContext context, MapViewportTransform transform)
    {
        if (Polygons is not { Count: > 0 })
            return;

        foreach (var polygon in Polygons)
        {
            if (polygon.Points.Count < 2)
                continue;

            var selected = IsSelected(MapOverlayKind.Polygon, polygon.Id);
            if (polygon.Fill is { } fill && polygon.Points.Count >= 3)
            {
                var points = WebMercatorTiles.GeoPathToPixels(
                        Viewport.Center,
                        Viewport.Zoom,
                        transform.Width,
                        transform.Height,
                        polygon.Points)
                    .Select(point => new Point(point.X, point.Y))
                    .ToList();
                if (points[0] != points[^1])
                    points.Add(points[0]);
                context.DrawGeometry(
                    new SolidColorBrush(fill),
                    null,
                    new PolylineGeometry(points, isFilled: true));
            }

            var pathPixels = WebMercatorTiles.GeoPathToPixels(
                Viewport.Center,
                Viewport.Zoom,
                transform.Width,
                transform.Height,
                polygon.Points);
            var pen = selected
                ? SelectedPen
                : polygon.Ink is { } ink
                ? new Pen(new SolidColorBrush(ink), 2)
                : TrackPen;
            for (var index = 1; index < polygon.Points.Count; index++)
            {
                context.DrawLine(
                    pen,
                    new Point(pathPixels[index - 1].X, pathPixels[index - 1].Y),
                    new Point(pathPixels[index].X, pathPixels[index].Y));
            }

            if (polygon.Points[0] != polygon.Points[^1])
            {
                context.DrawLine(
                    pen,
                    new Point(pathPixels[^1].X, pathPixels[^1].Y),
                    new Point(pathPixels[0].X, pathPixels[0].Y));
            }

            var labelPoint = new Point(
                pathPixels.Average(point => point.X),
                pathPixels.Average(point => point.Y));
            DrawLabel(context, polygon.Label, labelPoint);
        }
    }

    void DrawDrawingStatus(DrawingContext context)
    {
        if (!InteractionOptions.ShowMeasurementResults
            || ActiveDrawingKind is not { } kind)
        {
            return;
        }

        var text = GeoMeasurementText.ForDrawing(kind, DrawingPoints);
        var typeface = new Typeface("Segoe UI,sans-serif");
        var formatted = new FormattedText(
            text,
            System.Globalization.CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            typeface,
            12,
            LabelBrush);
        var padding = 10;
        var y = global::System.Math.Max(
            48,
            Bounds.Height - (string.IsNullOrWhiteSpace(Attribution) ? 48 : 78));
        var rect = new Rect(
            10,
            y,
            formatted.Width + padding * 2,
            formatted.Height + padding * 2);
        context.FillRectangle(AttributionBackground, rect);
        context.DrawText(formatted, new Point(10 + padding, y + padding));
    }

    void DrawDrawingPreview(
        DrawingContext context,
        MapViewportTransform transform)
    {
        var points = DrawingPoints;
        if (ActiveDrawingKind is not { } kind || points.Count == 0)
            return;

        var pen = new Pen(DefaultSelectedBrush, 3);
        if (kind == GeoDrawingKind.Circle && points.Count >= 2)
        {
            var center = transform.GeoToScreen(points[0]);
            var edge = transform.GeoToScreen(points[1]);
            var radius = Distance(center, edge);
            context.DrawEllipse(null, pen, center, radius, radius);
            return;
        }

        if (kind == GeoDrawingKind.Rectangle && points.Count >= 2)
        {
            var rectanglePoints = new GeoRectangle(
                    points[0],
                    points[1])
                .ClosedCorners;
            var rectanglePixels = WebMercatorTiles.GeoPathToPixels(
                Viewport.Center,
                Viewport.Zoom,
                transform.Width,
                transform.Height,
                rectanglePoints);
            for (var index = 1; index < rectanglePixels.Count; index++)
            {
                context.DrawLine(
                    pen,
                    new Point(rectanglePixels[index - 1].X, rectanglePixels[index - 1].Y),
                    new Point(rectanglePixels[index].X, rectanglePixels[index].Y));
            }

            return;
        }

        var pixels = WebMercatorTiles.GeoPathToPixels(
            Viewport.Center,
            Viewport.Zoom,
            transform.Width,
            transform.Height,
            points);
        for (var index = 1; index < pixels.Count; index++)
        {
            context.DrawLine(
                pen,
                new Point(pixels[index - 1].X, pixels[index - 1].Y),
                new Point(pixels[index].X, pixels[index].Y));
        }

        if (kind == GeoDrawingKind.Polygon && pixels.Count >= 3)
        {
            context.DrawLine(
                pen,
                new Point(pixels[^1].X, pixels[^1].Y),
                new Point(pixels[0].X, pixels[0].Y));
        }
    }

    void DrawLabel(DrawingContext context, string? label, Point anchor)
    {
        if (string.IsNullOrWhiteSpace(label))
            return;

        var formatted = new FormattedText(
            label,
            System.Globalization.CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            new Typeface("Segoe UI,sans-serif"),
            11,
            LabelBrush);
        context.DrawText(
            formatted,
            new Point(anchor.X + 6, anchor.Y - formatted.Height / 2));
    }

    void DrawMarkers(DrawingContext context, MapViewportTransform transform)
    {
        if (Markers is not { Count: > 0 })
            return;

        var typeface = new Typeface("Segoe UI,sans-serif");
        foreach (var marker in Markers)
        {
            var screen = transform.GeoToScreen(marker.Position);
            var radius = double.IsFinite(marker.RadiusPixels)
                ? global::System.Math.Max(2, marker.RadiusPixels)
                : 6;
            var selected = IsSelected(MapOverlayKind.Marker, marker.Id);
            var brush = marker.Ink is { } ink
                ? new SolidColorBrush(ink)
                : selected ? SelectedMarkerBrush : MarkerBrush;
            context.DrawEllipse(
                brush,
                selected ? SelectedPen : null,
                screen,
                radius,
                radius);

            if (string.IsNullOrWhiteSpace(marker.Label))
                continue;

            var formatted = new FormattedText(
                marker.Label,
                System.Globalization.CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                typeface,
                11,
                LabelBrush);
            context.DrawText(formatted, new Point(screen.X + radius + 4, screen.Y - formatted.Height / 2));
        }
    }

    void DrawSelectedCoordinate(DrawingContext context, MapViewportTransform transform)
    {
        if (SelectedCoordinate is not { } selected || SelectedOverlay is not null)
            return;

        var screen = transform.GeoToScreen(selected);
        context.DrawEllipse(null, SelectedPen, screen, 8, 8);
        context.DrawLine(
            SelectedPen,
            new Point(screen.X - 11, screen.Y),
            new Point(screen.X + 11, screen.Y));
        context.DrawLine(
            SelectedPen,
            new Point(screen.X, screen.Y - 11),
            new Point(screen.X, screen.Y + 11));
    }

    void DrawAttribution(DrawingContext context)
    {
        var attribution = string.IsNullOrWhiteSpace(Attribution)
            ? (TileSource as RasterMapTileSource)?.Attribution
            : Attribution;
        if (string.IsNullOrWhiteSpace(attribution))
            return;

        var typeface = new Typeface("Segoe UI,sans-serif");
        var formatted = new FormattedText(
            attribution,
            System.Globalization.CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            typeface,
            10,
            LabelBrush);
        var padding = 4;
        var rect = new Rect(
            0,
            Bounds.Height - formatted.Height - padding * 2,
            formatted.Width + padding * 2,
            formatted.Height + padding * 2);
        context.FillRectangle(AttributionBackground, rect);
        context.DrawText(formatted, new Point(padding, Bounds.Height - formatted.Height - padding));
    }

    void DrawStatus(DrawingContext context)
    {
        if (!IsLoading
            && string.IsNullOrWhiteSpace(ErrorMessage)
            && !HasStaleTiles)
            return;

        var text = IsLoading
            ? "Loading map…"
            : ErrorMessage ?? "Using cached map tiles";
        var typeface = new Typeface("Segoe UI,sans-serif");
        var formatted = new FormattedText(
            text,
            System.Globalization.CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            typeface,
            12,
            LabelBrush);
        var padding = 10;
        var rect = new Rect(
            10,
            10,
            formatted.Width + padding * 2,
            formatted.Height + padding * 2);
        context.FillRectangle(AttributionBackground, rect);
        context.DrawText(formatted, new Point(10 + padding, 10 + padding));
    }

    void InvalidateMapVisual()
    {
        PerformanceCounters.RecordRedrawRequest();
        InvalidateVisual();
    }
}
