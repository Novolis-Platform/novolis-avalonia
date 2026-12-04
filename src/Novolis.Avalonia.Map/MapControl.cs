using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Novolis.IO.Maps;
using Novolis.Math.Geometry;

namespace Novolis.Avalonia.Map;

/// <summary>
/// Provider-neutral geographic map control with pan, zoom, selection, markers, circles, tiles, and attribution.
/// </summary>
public sealed partial class MapControl : Control
{
    readonly MapDrawingSession _drawing = new();
    bool _settingSelection;

    /// <summary>Viewport state.</summary>
    public static readonly StyledProperty<MapViewport> ViewportProperty =
        AvaloniaProperty.Register<MapControl, MapViewport>(
            nameof(Viewport),
            new MapViewport(new GeoCoordinate(0, 0), 2));

    /// <summary>Markers rendered over the map.</summary>
    public static readonly StyledProperty<IReadOnlyList<MapMarker>?> MarkersProperty =
        AvaloniaProperty.Register<MapControl, IReadOnlyList<MapMarker>?>(nameof(Markers));

    /// <summary>Circles rendered over the map.</summary>
    public static readonly StyledProperty<IReadOnlyList<MapCircleOverlay>?> CirclesProperty =
        AvaloniaProperty.Register<MapControl, IReadOnlyList<MapCircleOverlay>?>(nameof(Circles));

    /// <summary>Connected geographic tracks rendered below markers.</summary>
    public static readonly StyledProperty<IReadOnlyList<MapTrackOverlay>?> TracksProperty =
        AvaloniaProperty.Register<MapControl, IReadOnlyList<MapTrackOverlay>?>(nameof(Tracks));

    /// <summary>Polygon overlays rendered over the map.</summary>
    public static readonly StyledProperty<IReadOnlyList<MapPolygonOverlay>?> PolygonsProperty =
        AvaloniaProperty.Register<MapControl, IReadOnlyList<MapPolygonOverlay>?>(nameof(Polygons));

    /// <summary>Selected geographic coordinate, if any.</summary>
    public static readonly StyledProperty<GeoCoordinate?> SelectedCoordinateProperty =
        AvaloniaProperty.Register<MapControl, GeoCoordinate?>(nameof(SelectedCoordinate));

    /// <summary>Optional provider attribution shown in the lower-left corner.</summary>
    public static readonly StyledProperty<string?> AttributionProperty =
        AvaloniaProperty.Register<MapControl, string?>(nameof(Attribution));

    /// <summary>Optional asynchronous tile provider.</summary>
    public static readonly StyledProperty<IMapTileSource?> TileSourceProperty =
        AvaloniaProperty.Register<MapControl, IMapTileSource?>(nameof(TileSource));

    /// <summary>Whether visible tiles are currently being loaded.</summary>
    public static readonly StyledProperty<bool> IsLoadingProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(IsLoading));

    /// <summary>Recoverable provider error displayed over the map.</summary>
    public static readonly StyledProperty<string?> ErrorMessageProperty =
        AvaloniaProperty.Register<MapControl, string?>(nameof(ErrorMessage));

    /// <summary>Whether one or more visible tiles came from a stale cache fallback.</summary>
    public static readonly StyledProperty<bool> HasStaleTilesProperty =
        AvaloniaProperty.Register<MapControl, bool>(nameof(HasStaleTiles));

    static MapControl()
    {
        AffectsRender<MapControl>(
            ViewportProperty,
            MarkersProperty,
            CirclesProperty,
            TracksProperty,
            PolygonsProperty,
            SelectedCoordinateProperty,
            AttributionProperty,
            TileSourceProperty,
            IsLoadingProperty,
            ErrorMessageProperty,
            HasStaleTilesProperty);
    }

    /// <summary>Creates a map control.</summary>
    public MapControl()
    {
        ClipToBounds = true;
        Focusable = true;
        SetValue(AutomationProperties.NameProperty, "Map");
        InitializeTileLifecycle();
    }

    /// <summary>Map background used underneath raster tiles.</summary>
    public IBrush BackgroundBrush { get; set; } = DefaultBackgroundBrush;

    /// <summary>Faint grid shown when no tile covers a portion of the viewport.</summary>
    public IBrush GridBrush { get; set; } = DefaultGridBrush;

    /// <summary>Default marker brush.</summary>
    public IBrush MarkerBrush { get; set; } = DefaultMarkerBrush;

    /// <summary>Brush for the selected marker.</summary>
    public IBrush SelectedMarkerBrush { get; set; } = DefaultSelectedMarkerBrush;

    /// <summary>Label foreground.</summary>
    public IBrush LabelBrush { get; set; } = DefaultLabelBrush;

    /// <summary>Circle outline pen.</summary>
    public IPen CirclePen { get; set; } = DefaultCirclePen;

    /// <summary>Circle fill brush.</summary>
    public IBrush CircleFill { get; set; } = DefaultCircleFill;

    /// <summary>Selected coordinate outline pen.</summary>
    public IPen SelectedPen { get; set; } = DefaultSelectedPen;

    /// <summary>Attribution background brush.</summary>
    public IBrush AttributionBackground { get; set; } = DefaultAttributionBackground;

    /// <summary>Pen used for geographic tracks.</summary>
    public IPen TrackPen { get; set; } = DefaultTrackPen;

    /// <summary>Viewport state.</summary>
    public MapViewport Viewport
    {
        get => GetValue(ViewportProperty);
        set => SetValue(ViewportProperty, value);
    }

    /// <summary>Markers rendered over the map.</summary>
    public IReadOnlyList<MapMarker>? Markers
    {
        get => GetValue(MarkersProperty);
        set => SetValue(MarkersProperty, value);
    }

    /// <summary>Circles rendered over the map.</summary>
    public IReadOnlyList<MapCircleOverlay>? Circles
    {
        get => GetValue(CirclesProperty);
        set => SetValue(CirclesProperty, value);
    }

    /// <summary>Connected geographic tracks.</summary>
    public IReadOnlyList<MapTrackOverlay>? Tracks
    {
        get => GetValue(TracksProperty);
        set => SetValue(TracksProperty, value);
    }

    /// <summary>Polygon overlays rendered over the map.</summary>
    public IReadOnlyList<MapPolygonOverlay>? Polygons
    {
        get => GetValue(PolygonsProperty);
        set => SetValue(PolygonsProperty, value);
    }

    /// <summary>Selected geographic coordinate.</summary>
    public GeoCoordinate? SelectedCoordinate
    {
        get => GetValue(SelectedCoordinateProperty);
        set => SetValue(SelectedCoordinateProperty, value);
    }

    /// <summary>Provider attribution.</summary>
    public string? Attribution
    {
        get => GetValue(AttributionProperty);
        set => SetValue(AttributionProperty, value);
    }

    /// <summary>Optional tile source.</summary>
    public IMapTileSource? TileSource
    {
        get => GetValue(TileSourceProperty);
        set => SetValue(TileSourceProperty, value);
    }

    /// <summary>Whether visible tiles are loading.</summary>
    public bool IsLoading
    {
        get => GetValue(IsLoadingProperty);
        private set => SetValue(IsLoadingProperty, value);
    }

    /// <summary>Recoverable map provider error.</summary>
    public string? ErrorMessage
    {
        get => GetValue(ErrorMessageProperty);
        set => SetValue(ErrorMessageProperty, value);
    }

    /// <summary>Whether a visible tile is being shown from an older cache entry.</summary>
    public bool HasStaleTiles
    {
        get => GetValue(HasStaleTilesProperty);
        private set => SetValue(HasStaleTilesProperty, value);
    }

    /// <summary>Raised when the user selects a geographic coordinate.</summary>
    public event Action<GeoCoordinate>? PointSelected;

    /// <summary>Raised when the user selects a marker.</summary>
    public event Action<MapMarker>? MarkerSelected;

    /// <summary>Raised when a drawing session is completed.</summary>
    public event Action<GeoDrawing>? DrawingCompleted;

    /// <summary>Raised when the selected marker or coordinate changes.</summary>
    public event Action? SelectionChanged;

    /// <summary>Raised when the selected overlay changes, including a clear selection.</summary>
    public event Action<MapOverlayKey?>? OverlaySelectionChanged;

    /// <summary>Raised when a selectable overlay is chosen by the user or host.</summary>
    public event Action<MapOverlayKey>? OverlaySelected;

    /// <summary>Requests that the host remove a selected overlay from its source collection.</summary>
    public event Action<MapOverlayKey>? OverlayEraseRequested;

    /// <summary>Optional capabilities enabled by the host.</summary>
    public MapInteractionOptions InteractionOptions { get; set; } =
        MapInteractionOptions.Disabled;

    /// <summary>Optional host-provided clipboard writer used by tests or product policy.</summary>
    public Func<string, CancellationToken, Task>? ClipboardWriter { get; set; }

    /// <summary>Deterministic work and resource counters for diagnostics and tests.</summary>
    public MapPerformanceCounters PerformanceCounters { get; } = new();

    /// <summary>Currently selected marker, if the selected coordinate came from one.</summary>
    public MapMarker? SelectedMarker { get; private set; }

    /// <summary>Currently selected typed overlay, when selection came from an overlay.</summary>
    public MapOverlayKey? SelectedOverlay { get; private set; }

    /// <summary>Active drawing mode, or null when the map is not drawing.</summary>
    public GeoDrawingKind? ActiveDrawingKind => _drawing.Kind;

    /// <summary>Selects a coordinate as a user-facing map interaction.</summary>
    public void SelectCoordinate(GeoCoordinate coordinate)
    {
        var marker = Markers?.FirstOrDefault(item => item.Position == coordinate);
        ApplyInteractionSelection(
            coordinate,
            marker,
            marker is null ? null : MarkerKey(marker));
    }

    /// <summary>Selects a marker and retains its metadata and host tag.</summary>
    public void SelectMarker(MapMarker marker)
    {
        ArgumentNullException.ThrowIfNull(marker);
        ApplyInteractionSelection(marker.Position, marker, MarkerKey(marker));
    }

    /// <summary>Selects a host-owned overlay by type-qualified identity.</summary>
    public bool SelectOverlay(MapOverlayKey key)
    {
        if (!TryResolveOverlay(key, out var coordinate, out var marker))
        {
            ClearSelection();
            return false;
        }

        ApplyInteractionSelection(coordinate, marker, key);
        return true;
    }

    /// <summary>Clears any selected coordinate and overlay.</summary>
    public void ClearSelection() => SetSelection(null, null, null);

    /// <summary>Requests removal of the selected overlay without mutating host collections.</summary>
    public bool RequestEraseSelectedOverlay()
    {
        if (SelectedOverlay is not { } key)
            return false;

        OverlayEraseRequested?.Invoke(key);
        return true;
    }

    /// <summary>Whether a host-started geographic drawing session is active.</summary>
    public bool IsDrawing => _drawing.Kind is not null;

    /// <summary>Vertices collected by the active drawing session.</summary>
    public IReadOnlyList<GeoCoordinate> DrawingPoints => _drawing.Points;

    /// <summary>Sets the viewport center and zoom.</summary>
    public void SetViewport(GeoCoordinate center, double zoom) =>
        Viewport = new MapViewport(center, zoom);

    /// <summary>Copies the selected coordinate using the configured host clipboard.</summary>
    public Task<bool> CopySelectedCoordinateAsync(
        CancellationToken cancellationToken = default) =>
        CopySelectionAsync(
            SelectedMarker is { } marker
                ? GeoCoordinateText.Format(marker.Position)
                : SelectedCoordinate is { } coordinate
                    ? GeoCoordinateText.Format(coordinate)
                    : null,
            cancellationToken);

    /// <summary>Copies the selected coordinate and marker identity as JSON.</summary>
    public Task<bool> CopySelectedJsonAsync(
        CancellationToken cancellationToken = default) =>
        CopySelectionAsync(
            SelectedCoordinate is not { } coordinate
                ? null
                : GeoCoordinateText.ToJson(
                    coordinate,
                    SelectedMarker?.Id,
                    SelectedMarker?.Label,
                    SelectedMarker?.Metadata),
            cancellationToken);

    /// <summary>Executes a host-mapped keyboard command.</summary>
    public async Task<bool> ExecuteKeyboardCommandAsync(
        MapKeyboardCommand command,
        CancellationToken cancellationToken = default)
    {
        var plan = MapKeyboardPlan.Interpret(command, InteractionOptions, IsDrawing);
        switch (plan.Action)
        {
            case MapKeyboardAction.CopyCoordinate:
                return await CopySelectedCoordinateAsync(cancellationToken);
            case MapKeyboardAction.CopyJson:
                return await CopySelectedJsonAsync(cancellationToken);
            case MapKeyboardAction.Zoom:
                ZoomFromCenter(plan.ZoomDelta);
                return true;
            case MapKeyboardAction.Pan:
                Viewport = CreateTransform().Translate(new Vector(plan.PanX, plan.PanY));
                return true;
            case MapKeyboardAction.CompleteDrawing:
                return CompleteDrawing() is not null;
            case MapKeyboardAction.CancelDrawing:
                CancelDrawing();
                return true;
            case MapKeyboardAction.EraseSelectedOverlay:
                return RequestEraseSelectedOverlay();
            default:
                return false;
        }
    }

    /// <summary>Starts a host-enabled geographic drawing session.</summary>
    public bool BeginDrawing(GeoDrawingKind kind)
    {
        if (!InteractionOptions.EnableDrawing)
            return false;

        _drawing.Begin(kind);
        InvalidateMapVisual();
        return true;
    }

    /// <summary>Adds a vertex to the active drawing session.</summary>
    public bool AddDrawingPoint(GeoCoordinate coordinate)
    {
        if (!_drawing.AddPoint(coordinate, out var completed))
            return false;

        InvalidateMapVisual();
        if (completed is not null)
            PublishDrawingCompleted(completed);
        return true;
    }

    /// <summary>Completes the active drawing and raises <see cref="DrawingCompleted"/>.</summary>
    public GeoDrawing? CompleteDrawing()
    {
        var drawing = _drawing.Complete();
        if (drawing is not null)
            PublishDrawingCompleted(drawing);
        return drawing;
    }

    /// <summary>Cancels the active drawing without raising completion.</summary>
    public void CancelDrawing()
    {
        if (_drawing.Cancel())
            InvalidateMapVisual();
    }

    /// <summary>Requests a redraw after a host mutates an overlay collection in place.</summary>
    public void RequestRender() => InvalidateMapVisual();

    /// <summary>Zooms around the center by one accessible step.</summary>
    public void ZoomIn() => ZoomFromCenter(1);

    /// <summary>Zooms around the center by one accessible step.</summary>
    public void ZoomOut() => ZoomFromCenter(-1);

    /// <summary>Fits the supplied coordinates with a small viewport margin.</summary>
    public void FitToContent(
        IEnumerable<GeoCoordinate> coordinates,
        double paddingPixels = 48)
    {
        ArgumentNullException.ThrowIfNull(coordinates);
        var points = coordinates.ToArray();
        if (points.Length == 0 || Bounds.Width <= 0 || Bounds.Height <= 0)
            return;

        var minLatitude = points.Min(point => point.Latitude);
        var maxLatitude = points.Max(point => point.Latitude);
        var (centerLongitude, longitudeSpan) = LongitudeFrame(points);
        var center = new GeoCoordinate(
            (minLatitude + maxLatitude) / 2,
            centerLongitude);
        var latitudeSpan = global::System.Math.Max(0.00001, maxLatitude - minLatitude);
        var usableWidth = global::System.Math.Max(64, Bounds.Width - paddingPixels * 2);
        var usableHeight = global::System.Math.Max(64, Bounds.Height - paddingPixels * 2);
        var zoomByLongitude = global::System.Math.Log(
            usableWidth * 360 / (MapViewportTransform.TileSizePixels * longitudeSpan),
            2);
        var zoomByLatitude = global::System.Math.Log(
            usableHeight * 170 / (MapViewportTransform.TileSizePixels * latitudeSpan),
            2);
        SetViewport(
            center,
            global::System.Math.Clamp(
                global::System.Math.Min(zoomByLongitude, zoomByLatitude),
                MapViewport.MinimumZoom,
                MapViewport.MaximumZoom));
    }

    static (double Center, double Span) LongitudeFrame(IReadOnlyList<GeoCoordinate> points)
    {
        var longitudes = points
            .Select(point => point.Longitude < 0 ? point.Longitude + 360 : point.Longitude)
            .OrderBy(longitude => longitude)
            .ToArray();
        if (longitudes.Length == 1)
            return (NormalizeLongitude(longitudes[0]), 0.00001);

        var largestGap = -1d;
        var largestGapIndex = 0;
        for (var index = 0; index < longitudes.Length; index++)
        {
            var next = index + 1 < longitudes.Length
                ? longitudes[index + 1]
                : longitudes[0] + 360;
            var gap = next - longitudes[index];
            if (gap > largestGap)
            {
                largestGap = gap;
                largestGapIndex = index;
            }
        }

        var start = longitudes[(largestGapIndex + 1) % longitudes.Length];
        var span = global::System.Math.Clamp(360 - largestGap, 0.00001, 360);
        return (NormalizeLongitude(start + span / 2), span);
    }

    static double NormalizeLongitude(double longitude)
    {
        var normalized = longitude % 360;
        if (normalized > 180)
            normalized -= 360;
        if (normalized < -180)
            normalized += 360;
        return normalized;
    }

    /// <summary>Returns the current screen/geographic transform.</summary>
    public MapViewportTransform CreateTransform() =>
        new(
            Viewport,
            global::System.Math.Max(1, Bounds.Width),
            global::System.Math.Max(1, Bounds.Height));

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TileSourceProperty)
        {
            ClearTiles();
            QueueTileRefresh();
            return;
        }

        if (change.Property == SelectedCoordinateProperty)
        {
            if (!_settingSelection)
                ReconcileCoordinateSelection(change.GetOldValue<GeoCoordinate?>());
            return;
        }

        if (change.Property == MarkersProperty
            || change.Property == CirclesProperty
            || change.Property == TracksProperty
            || change.Property == PolygonsProperty)
        {
            ReconcileOverlaySelection();
            return;
        }

        if (change.Property == ViewportProperty)
            OnTileViewportChanged();
    }

    void PublishDrawingCompleted(GeoDrawing drawing)
    {
        InvalidateMapVisual();
        DrawingCompleted?.Invoke(drawing);
    }

    async Task<bool> CopySelectionAsync(
        string? text,
        CancellationToken cancellationToken)
    {
        if (text is null)
            return false;

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            if (ClipboardWriter is not null)
            {
                await ClipboardWriter(text, cancellationToken);
                return true;
            }

            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard is null)
                return false;

            await clipboard.SetTextAsync(text);
            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }

    void ApplyInteractionSelection(
        GeoCoordinate coordinate,
        MapMarker? marker,
        MapOverlayKey? overlay)
    {
        var previousOverlay = SelectedOverlay;
        SetSelection(coordinate, marker, overlay);

        if (marker is not null)
            MarkerSelected?.Invoke(marker);
        PointSelected?.Invoke(coordinate);
        if (overlay is { } selected
            && previousOverlay != selected)
        {
            OverlaySelected?.Invoke(selected);
        }
    }

    bool SetSelection(
        GeoCoordinate? coordinate,
        MapMarker? marker,
        MapOverlayKey? overlay)
    {
        var selectionChanged = SelectedCoordinate != coordinate
            || SelectedOverlay != overlay;
        var overlayChanged = SelectedOverlay != overlay;
        _settingSelection = true;
        try
        {
            SetValue(SelectedCoordinateProperty, coordinate);
        }
        finally
        {
            _settingSelection = false;
        }

        SelectedMarker = marker;
        SelectedOverlay = overlay;
        InvalidateMapVisual();
        if (overlayChanged)
            OverlaySelectionChanged?.Invoke(overlay);
        if (selectionChanged)
            SelectionChanged?.Invoke();
        return selectionChanged;
    }

    void ReconcileCoordinateSelection(GeoCoordinate? oldCoordinate)
    {
        var marker = SelectedCoordinate is { } coordinate
            ? Markers?.FirstOrDefault(item => item.Position == coordinate)
            : null;
        MapOverlayKey? overlay = marker is null ? null : MarkerKey(marker);
        var overlayChanged = SelectedOverlay != overlay;
        SelectedMarker = marker;
        SelectedOverlay = overlay;
        InvalidateMapVisual();
        if (overlayChanged)
            OverlaySelectionChanged?.Invoke(overlay);
        if (oldCoordinate != SelectedCoordinate || overlayChanged)
            SelectionChanged?.Invoke();
    }

    void ReconcileOverlaySelection()
    {
        if (SelectedOverlay is { } key)
        {
            if (TryResolveOverlay(key, out var coordinate, out var resolvedMarker))
                SetSelection(coordinate, resolvedMarker, key);
            else
                ClearSelection();
            return;
        }

        var marker = SelectedCoordinate is { } selected
            ? Markers?.FirstOrDefault(item => item.Position == selected)
            : null;
        SetSelection(
            SelectedCoordinate,
            marker,
            marker is null ? null : MarkerKey(marker));
    }

    bool TryResolveOverlay(
        MapOverlayKey key,
        out GeoCoordinate coordinate,
        out MapMarker? marker) =>
        MapOverlayCatalog.TryResolve(key, Markers, Circles, Tracks, Polygons, out coordinate, out marker);

    static MapOverlayKey MarkerKey(MapMarker marker) =>
        new(MapOverlayKind.Marker, marker.Id);

    bool IsSelected(MapOverlayKind kind, string id) =>
        SelectedOverlay == new MapOverlayKey(kind, id);
}
