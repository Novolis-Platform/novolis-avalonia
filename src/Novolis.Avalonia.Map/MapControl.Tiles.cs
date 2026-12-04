using Avalonia.Threading;
using Novolis.IO.Maps;

namespace Novolis.Avalonia.Map;

public sealed partial class MapControl
{
    const int MaximumConcurrentTileRequests = 6;

    readonly MapTileCache<MapTile> _tiles = new();
    readonly SemaphoreSlim _tileRequestGate = new(MaximumConcurrentTileRequests);
    CancellationTokenSource? _tileRefreshCancellation;
    long _tileRefreshGeneration;
    bool _isAttached;
    bool _tileRefreshQueued;
    bool _suspendTileRefresh;
    bool _tilesStale;

    void InitializeTileLifecycle()
    {
        AttachedToVisualTree += (_, _) =>
        {
            _isAttached = true;
            QueueTileRefresh();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            _isAttached = false;
            StopInertia();
            ClearTiles();
        };
        SizeChanged += (_, _) => QueueTileRefresh();
    }

    /// <summary>Requests an immediate tile refresh after a provider or network failure.</summary>
    public void RetryTiles()
    {
        ErrorMessage = null;
        QueueTileRefresh(immediate: true);
    }

    /// <summary>Returns the tile keys visible in the current viewport.</summary>
    public IReadOnlyList<MapTileKey> GetVisibleTileKeys()
    {
        PerformanceCounters.RecordVisibleTileCalculation();
        return CreateTransform().GetVisibleTileKeys();
    }

    /// <summary>Replaces decoded tiles held by the control.</summary>
    public void SetTiles(IEnumerable<MapTile> tiles)
    {
        ArgumentNullException.ThrowIfNull(tiles);
        DisposeTiles();
        foreach (var tile in tiles)
        {
            PerformanceCounters.RecordDecodedTileCreated();
            StoreTile(tile);
        }
        TrimTiles(GetVisibleTileKeys());
        HasStaleTiles = _tiles.Values.Any(tile => tile.IsStale);
        InvalidateMapVisual();
    }

    /// <summary>Removes all decoded tiles.</summary>
    public void ClearTiles()
    {
        Interlocked.Increment(ref _tileRefreshGeneration);
        _tileRefreshCancellation?.Cancel();
        DisposeTiles();
        _tilesStale = false;
        HasStaleTiles = false;
        InvalidateMapVisual();
    }

    void DisposeTiles()
    {
        foreach (var tile in _tiles.Values)
            DisposeTile(tile, stored: true);
        _tiles.Clear();
    }

    void DisposeTile(MapTile? tile, bool stored = false)
    {
        if (tile?.Image is IDisposable disposable)
        {
            disposable.Dispose();
            PerformanceCounters.RecordDecodedTileDisposed();
            if (stored)
                PerformanceCounters.RecordDecodedTileRemoved();
        }
    }

    /// <summary>Loads currently visible tiles from the configured provider.</summary>
    public async Task RefreshTilesAsync(CancellationToken cancellationToken = default)
    {
        var source = TileSource;
        if (source is null)
            return;

        var generation = Interlocked.Increment(ref _tileRefreshGeneration);
        IsLoading = true;
        ErrorMessage = null;
        using var refreshCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var previousCancellation = Interlocked.Exchange(
            ref _tileRefreshCancellation,
            refreshCancellation);
        previousCancellation?.Cancel();

        var visibleKeys = GetVisibleTileKeys();
        var pending = visibleKeys
            .Where(key => !_tiles.TryGetValue(key, out var tile) || tile.IsStale)
            .Select(key => LoadTileAsync(source, key, refreshCancellation.Token))
            .ToList();
        var failed = 0;

        try
        {
            while (pending.Count > 0)
            {
                refreshCancellation.Token.ThrowIfCancellationRequested();
                var completed = await Task.WhenAny(pending);
                pending.Remove(completed);
                var result = await completed;
                if (refreshCancellation.Token.IsCancellationRequested
                    || !IsCurrentTileRefresh(source, generation))
                {
                    DisposeTile(result.Tile);
                    return;
                }

                if (result.Tile is null)
                {
                    if (result.Failed)
                        failed++;
                    continue;
                }

                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (refreshCancellation.Token.IsCancellationRequested
                        || !IsCurrentTileRefresh(source, generation))
                    {
                        DisposeTile(result.Tile);
                        return;
                    }

                    StoreTile(result.Tile);
                    HasStaleTiles = _tiles.Values.Any(tile => tile.IsStale);
                    InvalidateMapVisual();
                });
            }

            if (refreshCancellation.Token.IsCancellationRequested
                || !IsCurrentTileRefresh(source, generation))
                return;

            TrimTiles(visibleKeys);
            HasStaleTiles = visibleKeys.Any(
                key => _tiles.TryGetValue(key, out var tile) && tile.IsStale);
            if (failed > 0)
            {
                var loaded = visibleKeys.Count(key => _tiles.ContainsKey(key));
                ErrorMessage = loaded > 0
                    ? $"{failed} map tile{(failed == 1 ? string.Empty : "s")} unavailable. Retry."
                    : "Map tiles are unavailable. Check the connection and retry.";
            }
        }
        catch (OperationCanceledException) when (
            refreshCancellation.IsCancellationRequested
            || !IsCurrentTileRefresh(source, generation))
        {
            PerformanceCounters.RecordRefreshCancellation();
            // A newer viewport, source, or host lifecycle superseded this refresh.
        }
        catch (Exception exception) when (IsCurrentTileRefresh(source, generation))
        {
            ErrorMessage = $"Map tiles are unavailable: {exception.Message}";
        }
        finally
        {
            if (ReferenceEquals(_tileRefreshCancellation, refreshCancellation))
            {
                _tileRefreshCancellation = null;
                IsLoading = false;
                InvalidateMapVisual();
            }
        }
    }

    readonly record struct TileLoadResult(MapTile? Tile, bool Failed);

    bool IsCurrentTileRefresh(IMapTileSource source, long generation) =>
        ReferenceEquals(source, TileSource)
        && Volatile.Read(ref _tileRefreshGeneration) == generation;

    void StoreTile(MapTile tile)
    {
        var replacingSameImage = _tiles.TryGetValue(tile.Key, out var previous)
            && ReferenceEquals(previous.Image, tile.Image);
        if (!replacingSameImage && previous is not null)
            DisposeTile(previous, stored: true);

        _tiles.Store(tile.Key, tile);
        if (!replacingSameImage)
            PerformanceCounters.RecordDecodedTileStored();
    }

    void TrimTiles(IReadOnlyCollection<MapTileKey> visibleKeys)
    {
        foreach (var evicted in _tiles.Trim(visibleKeys))
        {
            DisposeTile(evicted.Value, stored: true);
            PerformanceCounters.RecordCacheEviction();
        }
    }

    async Task<TileLoadResult> LoadTileAsync(
        IMapTileSource source,
        MapTileKey key,
        CancellationToken cancellationToken)
    {
        await _tileRequestGate.WaitAsync(cancellationToken);
        PerformanceCounters.RecordTileRequestStarted(key);
        try
        {
            var tile = await source.GetTileAsync(key, cancellationToken);
            if (tile is not null)
                PerformanceCounters.RecordDecodedTileCreated();
            if (cancellationToken.IsCancellationRequested)
            {
                DisposeTile(tile);
                return new TileLoadResult(null, Failed: false);
            }

            return new TileLoadResult(tile, Failed: tile is null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new TileLoadResult(null, Failed: false);
        }
        catch
        {
            return new TileLoadResult(null, Failed: true);
        }
        finally
        {
            PerformanceCounters.RecordTileRequestCompleted(key);
            _tileRequestGate.Release();
        }
    }

    void OnTileViewportChanged()
    {
        if (_suspendTileRefresh)
        {
            _tilesStale = true;
            return;
        }

        QueueTileRefresh();
    }

    void SuspendTileRefresh() => _suspendTileRefresh = true;

    void ResumeTileRefresh()
    {
        _suspendTileRefresh = false;
        if (!_tilesStale)
            return;

        _tilesStale = false;
        QueueTileRefresh();
    }

    void QueueTileRefresh(bool immediate = false)
    {
        if (!_isAttached || _tileRefreshQueued)
            return;

        _tileRefreshQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _tileRefreshQueued = false;
            _ = RefreshTilesSafelyAsync();
        }, immediate ? DispatcherPriority.Input : DispatcherPriority.Background);
    }

    async Task RefreshTilesSafelyAsync()
    {
        try
        {
            await RefreshTilesAsync();
        }
        catch (OperationCanceledException)
        {
            // A newer viewport or size invalidated this request.
        }
    }
}
