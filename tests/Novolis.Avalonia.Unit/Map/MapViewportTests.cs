using Avalonia;
using Avalonia.Media;
using Novolis.Avalonia.Map;
using Novolis.IO.Maps;
using Novolis.Math.Geometry;

namespace Novolis.Avalonia.Unit.Map;

public sealed class MapViewportTests
{
    [Test]
    public async Task Geographic_and_screen_coordinates_round_trip()
    {
        var center = new GeoCoordinate(58.14623, 7.99517);
        var transform = new MapViewportTransform(
            new MapViewport(center, 12),
            800,
            600);

        var point = new GeoCoordinate(58.15, 8.01);
        var centerScreen = transform.GeoToScreen(center);
        var screen = transform.GeoToScreen(point);
        var roundTrip = transform.ScreenToGeo(screen);

        await Assert.That(centerScreen.X).IsEqualTo(400d).Within(1e-9);
        await Assert.That(centerScreen.Y).IsEqualTo(300d).Within(1e-9);
        await Assert.That(roundTrip.Latitude).IsEqualTo(point.Latitude).Within(1e-9);
        await Assert.That(roundTrip.Longitude).IsEqualTo(point.Longitude).Within(1e-9);
    }

    [Test]
    public async Task Longitude_wrap_keeps_antimeridian_points_nearby()
    {
        var transform = new MapViewportTransform(
            new MapViewport(new GeoCoordinate(0, 179.9), 8),
            800,
            600);

        var screen = transform.GeoToScreen(new GeoCoordinate(0, -179.9));

        await Assert.That(screen.X).IsLessThan(500);
        await Assert.That(screen.X).IsGreaterThan(300);
    }

    [Test]
    public async Task Zoom_anchor_preserves_the_geographic_point_under_the_pointer()
    {
        var initial = new MapViewport(new GeoCoordinate(58.14623, 7.99517), 10);
        var transform = new MapViewportTransform(initial, 800, 600);
        var pointer = new Point(675, 184);
        var anchor = transform.ScreenToGeo(pointer);
        var zoomed = new MapViewport(initial.Center, 14);
        var center = MapViewportTransform.CenterForAnchor(
            zoomed,
            transform.Width,
            transform.Height,
            anchor,
            pointer);
        var zoomedTransform = new MapViewportTransform(
            new MapViewport(center, 14),
            800,
            600);
        var result = zoomedTransform.GeoToScreen(anchor);

        await Assert.That(result.X).IsEqualTo(pointer.X).Within(1e-6);
        await Assert.That(result.Y).IsEqualTo(pointer.Y).Within(1e-6);
    }

    [Test]
    public async Task Visible_tiles_normalize_wrapped_x_and_clip_y()
    {
        var key = new MapTileKey(3, -1, 2);
        var transform = new MapViewportTransform(
            new MapViewport(new GeoCoordinate(0, 179), 3),
            512,
            512);
        var visible = transform.GetVisibleTileKeys();

        await Assert.That(key.X).IsEqualTo(7);
        await Assert.That(visible).IsNotEmpty();
        await Assert.That(visible.All(tile => tile.Zoom == 3 && tile.Y is >= 0 and < 8)).IsTrue();
    }

    [Test]
    public async Task Map_control_accepts_viewport_and_selection_state()
    {
        var map = new MapControl();
        var point = new GeoCoordinate(58.14623, 7.99517);

        map.SetViewport(point, 14);
        map.SelectedCoordinate = point;

        await Assert.That(map.Viewport.Center).IsEqualTo(point);
        await Assert.That(map.Viewport.Zoom).IsEqualTo(14d);
        await Assert.That(map.SelectedCoordinate).IsEqualTo(point);
    }

    [Test]
    public async Task Map_control_exposes_reusable_track_and_status_state()
    {
        var map = new MapControl();
        var first = new GeoCoordinate(58.14, 7.99);
        var second = new GeoCoordinate(58.15, 8.01);

        map.Tracks = [new MapTrackOverlay("day", [first, second], "Day samples")];
        map.ErrorMessage = "Tiles unavailable";

        await Assert.That(map.Tracks).Count().IsEqualTo(1);
        await Assert.That(map.Tracks![0].Points).Count().IsEqualTo(2);
        await Assert.That(map.ErrorMessage).IsEqualTo("Tiles unavailable");
    }

    [Test]
    public async Task Map_control_overlay_models_preserve_labels_and_styling()
    {
        var first = new GeoCoordinate(58.14, 7.99);
        var second = new GeoCoordinate(58.15, 8.01);
        var map = new MapControl
        {
            Circles =
            [
                new MapCircleOverlay(
                    "area",
                    new GeoCircle(first, 200),
                    "Area",
                    Color.FromRgb(255, 0, 0)),
            ],
            Tracks =
            [
                new MapTrackOverlay(
                    "route",
                    [first, second],
                    "Route",
                    Color.FromRgb(0, 0, 255),
                    Color.FromRgb(0, 255, 0)),
            ],
            Polygons =
            [
                new MapPolygonOverlay(
                    "zone",
                    [first, second, new GeoCoordinate(58.16, 8.02)],
                    "Zone",
                    Color.FromRgb(128, 0, 128),
                    Color.FromRgb(255, 255, 0)),
            ],
        };

        await Assert.That(map.Circles![0].Label).IsEqualTo("Area");
        await Assert.That(map.Tracks![0].Label).IsEqualTo("Route");
        await Assert.That(map.Tracks[0].FromInk).IsNotNull();
        await Assert.That(map.Tracks[0].ToInk).IsNotNull();
        await Assert.That(map.Polygons![0].Label).IsEqualTo("Zone");
        await Assert.That(map.Polygons[0].Fill).IsNotNull();
    }

    [Test]
    public async Task Fit_to_content_centers_and_clamps_the_viewport()
    {
        var map = new MapControl();
        map.Measure(new Size(800, 600));
        map.Arrange(new Rect(0, 0, 800, 600));
        var first = new GeoCoordinate(58.14, 7.99);
        var second = new GeoCoordinate(58.15, 8.01);

        map.FitToContent([first, second]);

        await Assert.That(map.Viewport.Center.Latitude).IsEqualTo(58.145d).Within(1e-9);
        await Assert.That(map.Viewport.Center.Longitude).IsEqualTo(8d).Within(1e-9);
        await Assert.That(map.Viewport.Zoom).IsGreaterThan(MapViewport.MinimumZoom);
        await Assert.That(map.Viewport.Zoom).IsLessThan(MapViewport.MaximumZoom);
    }

    [Test]
    public async Task Fit_to_content_uses_the_short_antimeridian_span()
    {
        var map = new MapControl();
        map.Measure(new Size(800, 600));
        map.Arrange(new Rect(0, 0, 800, 600));

        map.FitToContent(
        [
            new GeoCoordinate(10, 179.8),
            new GeoCoordinate(10.2, -179.8),
        ]);

        await Assert.That(global::System.Math.Abs(map.Viewport.Center.Longitude))
            .IsGreaterThan(179);
        await Assert.That(map.Viewport.Zoom).IsGreaterThan(4);
    }

    [Test]
    public async Task Fit_to_content_handles_a_single_point_and_padding()
    {
        var map = new MapControl();
        map.Measure(new Size(800, 600));
        map.Arrange(new Rect(0, 0, 800, 600));
        var point = new GeoCoordinate(58.14623, 7.99517);

        map.FitToContent([point], paddingPixels: 160);

        await Assert.That(map.Viewport.Center).IsEqualTo(point);
        await Assert.That(map.Viewport.Zoom).IsGreaterThan(1);
        await Assert.That(map.Viewport.Zoom).IsLessThanOrEqualTo(MapViewport.MaximumZoom);
    }

    [Test]
    public async Task Fit_to_content_reduces_zoom_for_a_wider_geographic_extent()
    {
        var map = new MapControl();
        map.Measure(new Size(800, 600));
        map.Arrange(new Rect(0, 0, 800, 600));

        map.FitToContent(
        [
            new GeoCoordinate(-70, -30),
            new GeoCoordinate(70, 30),
        ]);

        await Assert.That(map.Viewport.Zoom).IsLessThan(2);
    }

    [Test]
    public async Task Dragging_right_moves_the_center_coordinate_right_on_screen()
    {
        var center = new GeoCoordinate(58.14623, 7.99517);
        var start = new MapViewport(center, 14);
        var transform = new MapViewportTransform(start, 800, 600);

        var shifted = new MapViewportTransform(transform.Translate(new Vector(120, -40)), 800, 600);
        var screen = shifted.GeoToScreen(center);

        await Assert.That(screen.X).IsEqualTo(520d).Within(1e-6);
        await Assert.That(screen.Y).IsEqualTo(260d).Within(1e-6);
        await Assert.That(shifted.Viewport.Zoom).IsEqualTo(14d);
    }

    [Test]
    public async Task Pinch_doubles_distance_and_keeps_the_anchor_under_the_fingers()
    {
        var center = new GeoCoordinate(58.14623, 7.99517);
        var start = new MapViewport(center, 10);
        var before = new MapViewportTransform(start, 800, 600);
        var midpoint = new Point(540, 220);
        var anchor = before.ScreenToGeo(midpoint);

        var pinched = MapViewportTransform.Pinch(
            start,
            800,
            600,
            anchor,
            new Point(560, 250),
            startDistance: 100,
            distance: 200);
        var after = new MapViewportTransform(pinched, 800, 600);
        var screen = after.GeoToScreen(anchor);

        await Assert.That(pinched.Zoom).IsEqualTo(11d).Within(1e-9);
        await Assert.That(screen.X).IsEqualTo(560d).Within(1e-6);
        await Assert.That(screen.Y).IsEqualTo(250d).Within(1e-6);
    }

    [Test]
    public async Task Two_finger_pan_follows_the_midpoint_without_changing_zoom()
    {
        var center = new GeoCoordinate(58.14623, 7.99517);
        var start = new MapViewport(center, 12);
        var before = new MapViewportTransform(start, 800, 600);
        var startMidpoint = new Point(400, 300);
        var anchor = before.ScreenToGeo(startMidpoint);

        var panned = MapViewportTransform.Pinch(
            start,
            800,
            600,
            anchor,
            new Point(470, 260),
            startDistance: 140,
            distance: 140);
        var after = new MapViewportTransform(panned, 800, 600);
        var screen = after.GeoToScreen(anchor);

        await Assert.That(panned.Zoom).IsEqualTo(12d);
        await Assert.That(screen.X).IsEqualTo(470d).Within(1e-6);
        await Assert.That(screen.Y).IsEqualTo(260d).Within(1e-6);
    }

    [Test]
    public async Task Map_control_refreshes_exactly_the_current_visible_tile_set()
    {
        var map = new MapControl();
        map.Measure(new Size(512, 512));
        map.Arrange(new Rect(0, 0, 512, 512));
        var source = new RecordingTileSource
        {
            Handler = (_, _) => ValueTask.FromResult<MapTile?>(null),
        };
        map.TileSource = source;

        await map.RefreshTilesAsync();

        await Assert.That(source.Requests).IsEquivalentTo(map.GetVisibleTileKeys());
        await Assert.That(map.ErrorMessage).IsNotNull();
    }

    [Test]
    public async Task Map_control_source_replacement_discards_the_superseded_refresh()
    {
        var firstStarted = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var first = new RecordingTileSource
        {
            Handler = async (_, cancellationToken) =>
            {
                firstStarted.TrySetResult(true);
                await releaseFirst.Task.WaitAsync(cancellationToken);
                return (MapTile?)null;
            },
        };
        var second = new RecordingTileSource
        {
            Handler = (_, _) => ValueTask.FromResult<MapTile?>(null),
        };
        var map = new MapControl();
        map.Measure(new Size(512, 512));
        map.Arrange(new Rect(0, 0, 512, 512));
        map.TileSource = first;

        var firstRefresh = map.RefreshTilesAsync();
        await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));

        map.TileSource = second;
        releaseFirst.TrySetResult(true);
        await map.RefreshTilesAsync();
        await firstRefresh;

        await Assert.That(second.Requests).IsEquivalentTo(map.GetVisibleTileKeys());
        await Assert.That(map.TileSource).IsSameReferenceAs(second);
    }

    [Test]
    public async Task Map_control_opt_in_drawing_and_copy_return_developer_data()
    {
        var first = new GeoCoordinate(58.14, 7.99);
        var second = new GeoCoordinate(58.15, 8.01);
        var map = new MapControl
        {
            InteractionOptions = new MapInteractionOptions
            {
                EnableDrawing = true,
                EnableClipboardShortcuts = true,
            },
        };
        GeoDrawing? completed = null;
        string? copied = null;
        map.DrawingCompleted += drawing => completed = drawing;
        map.ClipboardWriter = (text, _) =>
        {
            copied = text;
            return Task.CompletedTask;
        };

        await Assert.That(map.BeginDrawing(GeoDrawingKind.Polyline)).IsTrue();
        await Assert.That(map.AddDrawingPoint(first)).IsTrue();
        await Assert.That(map.AddDrawingPoint(second)).IsTrue();
        await Assert.That(map.CompleteDrawing()).IsNotNull();
        await Assert.That(completed!.LengthMeters).IsGreaterThan(1_000d);

        map.Markers =
        [
            new MapMarker(
                "office",
                first,
                "Office",
                Metadata: new Dictionary<string, string> { ["kind"] = "poi" }),
        ];
        map.SelectedCoordinate = first;
        await Assert.That(await map.CopySelectedCoordinateAsync()).IsTrue();
        await Assert.That(copied).IsEqualTo("58.140000, 7.990000");
        await Assert.That(await map.CopySelectedJsonAsync()).IsTrue();
        await Assert.That(copied).Contains("\"id\": \"office\"");
    }

    [Test]
    public async Task Map_control_keyboard_commands_are_disabled_until_opted_in()
    {
        var point = new GeoCoordinate(58.14, 7.99);
        var map = new MapControl { SelectedCoordinate = point };
        map.Measure(new Size(512, 512));
        map.Arrange(new Rect(0, 0, 512, 512));
        var initialViewport = map.Viewport;
        var copyAttempts = 0;
        map.ClipboardWriter = (_, _) =>
        {
            copyAttempts++;
            return Task.CompletedTask;
        };

        await Assert.That(await map.ExecuteKeyboardCommandAsync(MapKeyboardCommand.CopyCoordinate))
            .IsFalse();
        await Assert.That(await map.ExecuteKeyboardCommandAsync(MapKeyboardCommand.ZoomIn))
            .IsFalse();
        await Assert.That(await map.ExecuteKeyboardCommandAsync(MapKeyboardCommand.PanLeft))
            .IsFalse();
        await Assert.That(await map.ExecuteKeyboardCommandAsync(MapKeyboardCommand.CompleteDrawing))
            .IsFalse();
        await Assert.That(await map.ExecuteKeyboardCommandAsync(MapKeyboardCommand.CancelDrawing))
            .IsFalse();
        await Assert.That(copyAttempts).IsEqualTo(0);
        await Assert.That(map.Viewport).IsEqualTo(initialViewport);

        map.InteractionOptions = new MapInteractionOptions
        {
            EnableClipboardShortcuts = true,
            EnableKeyboardNavigation = true,
            EnableDrawing = true,
        };
        await Assert.That(await map.ExecuteKeyboardCommandAsync(MapKeyboardCommand.CopyCoordinate))
            .IsTrue();
        await Assert.That(await map.ExecuteKeyboardCommandAsync(MapKeyboardCommand.ZoomIn))
            .IsTrue();
        await Assert.That(map.Viewport.Zoom).IsGreaterThan(initialViewport.Zoom);

        var expectedPan = map.CreateTransform().Translate(new Vector(80, 0));
        await Assert.That(await map.ExecuteKeyboardCommandAsync(MapKeyboardCommand.PanLeft))
            .IsTrue();
        await Assert.That(map.Viewport).IsEqualTo(expectedPan);
    }

    [Test]
    public async Task Map_control_copy_returns_false_for_clipboard_failure_and_preserves_cancellation()
    {
        var map = new MapControl
        {
            SelectedCoordinate = new GeoCoordinate(58.14, 7.99),
            ClipboardWriter = (_, _) =>
                Task.FromException(new InvalidOperationException("clipboard unavailable")),
        };

        await Assert.That(await map.CopySelectedCoordinateAsync()).IsFalse();

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.That(async () =>
                await map.CopySelectedCoordinateAsync(cancellation.Token))
            .Throws<OperationCanceledException>();
    }

    [Test]
    public async Task Map_control_selection_retains_marker_payload_and_does_not_repeat_state_events()
    {
        var point = new GeoCoordinate(58.14, 7.99);
        var marker = new MapMarker(
            "office",
            point,
            "Office",
            Metadata: new Dictionary<string, string> { ["kind"] = "poi" },
            Tag: "payload");
        var map = new MapControl { Markers = [marker] };
        var selectionChanges = 0;
        map.SelectionChanged += () => selectionChanges++;

        map.SelectedCoordinate = point;
        map.SelectedCoordinate = point;

        await Assert.That(map.SelectedMarker).IsEqualTo(marker);
        await Assert.That(map.SelectedMarker!.Metadata!["kind"]).IsEqualTo("poi");
        await Assert.That(map.SelectedMarker.Tag).IsEqualTo("payload");
        await Assert.That(selectionChanges).IsEqualTo(1);
    }

    [Test]
    public async Task Map_control_circle_drawing_uses_the_latest_edge_preview()
    {
        var center = new GeoCoordinate(58.14, 7.99);
        var firstEdge = new GeoCoordinate(58.15, 8.01);
        var latestEdge = new GeoCoordinate(58.16, 8.03);
        var map = new MapControl
        {
            InteractionOptions = new MapInteractionOptions { EnableDrawing = true },
        };

        await Assert.That(map.BeginDrawing(GeoDrawingKind.Circle)).IsTrue();
        await Assert.That(map.AddDrawingPoint(center)).IsTrue();
        await Assert.That(map.AddDrawingPoint(firstEdge)).IsTrue();
        await Assert.That(map.AddDrawingPoint(latestEdge)).IsTrue();

        var drawing = map.CompleteDrawing();
        await Assert.That(drawing).IsNotNull();
        await Assert.That(drawing!.Points).Count().IsEqualTo(2);
        await Assert.That(drawing.Points[1]).IsEqualTo(latestEdge);
    }

    [Test]
    public async Task Map_control_point_drawing_publishes_one_completion_after_clearing_the_draft()
    {
        var point = new GeoCoordinate(58.14, 7.99);
        var map = new MapControl
        {
            InteractionOptions = new MapInteractionOptions { EnableDrawing = true },
        };
        var completions = new List<(GeoDrawing Drawing, bool Active, int DraftPoints)>();
        map.DrawingCompleted += drawing =>
            completions.Add((drawing, map.IsDrawing, map.DrawingPoints.Count));

        await Assert.That(map.BeginDrawing(GeoDrawingKind.Point)).IsTrue();
        await Assert.That(map.AddDrawingPoint(point)).IsTrue();
        await Assert.That(map.CompleteDrawing()).IsNull();
        await Assert.That(completions).Count().IsEqualTo(1);
        await Assert.That(completions[0].Drawing.Points[0]).IsEqualTo(point);
        await Assert.That(completions[0].Active).IsFalse();
        await Assert.That(completions[0].DraftPoints).IsEqualTo(0);
    }

    [Test]
    public async Task Map_control_selects_type_qualified_overlays_and_requests_host_erasure()
    {
        var marker = new MapMarker(
            "shared",
            new GeoCoordinate(58.14, 7.99),
            "Marker");
        var circle = new MapCircleOverlay(
            "shared",
            new GeoCircle(new GeoCoordinate(58.15, 8.01), 300),
            "Circle");
        var map = new MapControl
        {
            Markers = [marker],
            Circles = [circle],
        };
        MapOverlayKey? eraseRequest = null;
        map.OverlayEraseRequested += key => eraseRequest = key;

        await Assert.That(map.SelectOverlay(
                new MapOverlayKey(MapOverlayKind.Circle, "shared")))
            .IsTrue();
        await Assert.That(map.SelectedOverlay)
            .IsEqualTo(new MapOverlayKey(MapOverlayKind.Circle, "shared"));
        await Assert.That(map.SelectedMarker).IsNull();
        await Assert.That(map.SelectedCoordinate).IsEqualTo(circle.Circle.Center);

        await Assert.That(map.RequestEraseSelectedOverlay()).IsTrue();
        await Assert.That(eraseRequest)
            .IsEqualTo(new MapOverlayKey(MapOverlayKind.Circle, "shared"));

        map.Circles = [];
        await Assert.That(map.SelectedOverlay).IsNull();
        await Assert.That(map.SelectedCoordinate).IsNull();
    }

    [Test]
    public async Task Map_control_selects_path_anchors_and_clears_an_empty_overlay()
    {
        var first = new GeoCoordinate(58.14, 7.99);
        var middle = new GeoCoordinate(58.15, 8.01);
        var last = new GeoCoordinate(58.16, 8.03);
        var map = new MapControl
        {
            Tracks = [new MapTrackOverlay("route", [first, middle, last])],
            Polygons = [new MapPolygonOverlay("zone", [first, middle, last])],
        };
        var track = new MapOverlayKey(MapOverlayKind.Track, "route");
        var polygon = new MapOverlayKey(MapOverlayKind.Polygon, "zone");

        await Assert.That(map.SelectOverlay(track)).IsTrue();
        await Assert.That(map.SelectedCoordinate).IsEqualTo(middle);
        await Assert.That(map.SelectOverlay(polygon)).IsTrue();
        await Assert.That(map.SelectedCoordinate).IsEqualTo(first);

        map.Polygons = [new MapPolygonOverlay("zone", [])];
        await Assert.That(map.SelectedCoordinate).IsNull();
        await Assert.That(map.SelectedOverlay).IsNull();
        await Assert.That(map.SelectOverlay(polygon)).IsFalse();
    }

    [Test]
    public async Task Map_control_rectangle_drawing_and_keyboard_erase_are_opt_in()
    {
        var first = new GeoCoordinate(58.14, 7.99);
        var opposite = new GeoCoordinate(58.16, 8.03);
        var marker = new MapMarker("office", first);
        var map = new MapControl
        {
            Markers = [marker],
            InteractionOptions = new MapInteractionOptions
            {
                EnableDrawing = true,
                EnableOverlayErasure = true,
            },
        };
        MapOverlayKey? eraseRequest = null;
        map.OverlayEraseRequested += key => eraseRequest = key;

        await Assert.That(map.BeginDrawing(GeoDrawingKind.Rectangle)).IsTrue();
        await Assert.That(map.ActiveDrawingKind).IsEqualTo(GeoDrawingKind.Rectangle);
        await Assert.That(map.AddDrawingPoint(first)).IsTrue();
        await Assert.That(map.AddDrawingPoint(opposite)).IsTrue();
        var drawing = map.CompleteDrawing();

        await Assert.That(drawing).IsNotNull();
        await Assert.That(drawing!.Statistics.VertexCount).IsEqualTo(4);
        await Assert.That(map.ActiveDrawingKind).IsNull();

        map.SelectMarker(marker);
        await Assert.That(await map.ExecuteKeyboardCommandAsync(
                MapKeyboardCommand.EraseSelectedOverlay))
            .IsTrue();
        await Assert.That(eraseRequest)
            .IsEqualTo(new MapOverlayKey(MapOverlayKind.Marker, "office"));
    }

    sealed class RecordingTileSource : IMapTileSource
    {
        public List<MapTileKey> Requests { get; } = [];

        public Func<MapTileKey, CancellationToken, ValueTask<MapTile?>>? Handler { get; init; }

        public ValueTask<MapTile?> GetTileAsync(
            MapTileKey key,
            CancellationToken cancellationToken = default)
        {
            lock (Requests)
                Requests.Add(key);
            return Handler is null
                ? ValueTask.FromResult<MapTile?>(null)
                : Handler(key, cancellationToken);
        }
    }
}
