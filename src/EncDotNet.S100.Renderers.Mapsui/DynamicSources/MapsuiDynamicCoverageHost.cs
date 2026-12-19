using EncDotNet.S100.DynamicSources;

namespace EncDotNet.S100.Renderers.Mapsui.DynamicSources;

/// <summary>
/// Reusable Mapsui host that attaches <see cref="IDynamicCoverageSource"/>
/// instances as incremental dirty-tile <see cref="MapsuiDynamicCoverageLayer"/>
/// layers, coalescing high-rate sensor bursts (for example 5–10 Hz sonar pings)
/// onto the map thread without triggering full dataset re-renders.
/// </summary>
/// <remarks>
/// When constructed with an <see cref="IS100DynamicCoveragePlaneHost"/> (such
/// as <see cref="MapsuiDatasetLayerSession"/>), each coverage layer is placed
/// on its declared <see cref="DynamicCoverageMetadata.Plane"/> (default
/// <see cref="EncDotNet.S100.Interoperability.S98DisplayPlane.Bathymetry"/>,
/// priority <c>100</c> — above static S-102 and strictly below
/// <see cref="EncDotNet.S100.Interoperability.S98DisplayPlane.BaseChartOver"/>)
/// without triggering S-98 <c>R-101-102-B</c> suppression. When constructed
/// with an <see cref="IS100MapLayerHost"/>, layers attach to the overlay
/// band directly.
/// </remarks>
public sealed class MapsuiDynamicCoverageHost : IDisposable
{
    private readonly IS100DynamicCoveragePlaneHost? _planeHost;
    private readonly IS100MapLayerHost? _overlayHost;
    private readonly Action<Action> _marshal;
    private readonly Action? _requestRedraw;
    private readonly TimeSpan _coalesceWindow;
    private readonly Lock _lock = new();
    private readonly Dictionary<string, Registration> _byId = new(StringComparer.Ordinal);
    private bool _disposed;

    /// <summary>
    /// Creates a dynamic coverage host targeting an S-98 plane-aware host
    /// (such as <see cref="MapsuiDatasetLayerSession"/>).
    /// </summary>
    /// <param name="planeHost">Target S-98 plane host.</param>
    /// <param name="marshal">
    /// Optional marshal onto the map/UI thread. Defaults to synchronous inline
    /// execution (ideal for headless and unit-test hosts).
    /// </param>
    /// <param name="coalesceWindow">
    /// Minimum interval between incremental tile-batch flushes per source.
    /// Defaults to 100 ms (10 Hz cap). Pass <see cref="TimeSpan.Zero"/> for
    /// immediate synchronous flushes in tests.
    /// </param>
    /// <param name="requestRedraw">Optional callback invoked after tiles are updated on the map thread.</param>
    public MapsuiDynamicCoverageHost(
        IS100DynamicCoveragePlaneHost planeHost,
        Action<Action>? marshal = null,
        TimeSpan? coalesceWindow = null,
        Action? requestRedraw = null)
    {
        ArgumentNullException.ThrowIfNull(planeHost);
        _planeHost = planeHost;
        _marshal = marshal ?? (static action => action());
        _coalesceWindow = coalesceWindow ?? TimeSpan.FromMilliseconds(100);
        _requestRedraw = requestRedraw;
    }

    /// <summary>
    /// Creates a dynamic coverage host targeting a standalone
    /// <see cref="IS100MapLayerHost"/> (such as <see cref="MapsuiLayerBands"/>).
    /// </summary>
    /// <param name="overlayHost">Target overlay band host.</param>
    /// <param name="marshal">Optional marshal onto the map/UI thread.</param>
    /// <param name="coalesceWindow">Minimum interval between incremental tile-batch flushes per source.</param>
    /// <param name="requestRedraw">Optional callback invoked after tiles are updated.</param>
    public MapsuiDynamicCoverageHost(
        IS100MapLayerHost overlayHost,
        Action<Action>? marshal = null,
        TimeSpan? coalesceWindow = null,
        Action? requestRedraw = null)
    {
        ArgumentNullException.ThrowIfNull(overlayHost);
        _overlayHost = overlayHost;
        _marshal = marshal ?? (static action => action());
        _coalesceWindow = coalesceWindow ?? TimeSpan.FromMilliseconds(100);
        _requestRedraw = requestRedraw;
    }

    /// <summary>
    /// Registers <paramref name="source"/>, attaches its
    /// <see cref="MapsuiDynamicCoverageLayer"/>, and subscribes to incremental
    /// dirty-tile updates. Dispose the returned handle to unregister.
    /// </summary>
    /// <param name="source">The dynamic coverage source.</param>
    /// <param name="renderOptions">Optional initial rendering options.</param>
    /// <returns>An <see cref="IDisposable"/> handle that unregisters and detaches the layer.</returns>
    public IDisposable Register(
        IDynamicCoverageSource source,
        DynamicCoverageRenderOptions? renderOptions = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var layer = new MapsuiDynamicCoverageLayer(source, renderOptions);
        var registration = new Registration(source, layer, this);

        lock (_lock)
        {
            if (_byId.ContainsKey(source.Id))
            {
                layer.Dispose();
                throw new InvalidOperationException(
                    $"A dynamic coverage source with id '{source.Id}' is already registered.");
            }

            _byId[source.Id] = registration;
        }

        var metadata = source.Metadata;
        _marshal(() =>
        {
            if (_planeHost is not null)
            {
                _planeHost.AddDynamicCoverageLayer(layer, metadata.Plane, metadata.WithinPlanePriority);
            }
            else
            {
                _overlayHost?.AddOverlayLayer(layer);
            }

            // Paint any tiles already accumulated before registration.
            var initialKeys = source.ActiveTileKeys;
            if (initialKeys.Count > 0)
            {
                layer.ApplyUpdates(initialKeys, []);
                _requestRedraw?.Invoke();
            }
        });

        source.Changed += registration.OnSourceChanged;
        return new UnregisterHandle(this, source.Id);
    }

    /// <summary>
    /// Returns the backing <see cref="MapsuiDynamicCoverageLayer"/> for
    /// <paramref name="sourceId"/>, or <see langword="null"/> if not registered.
    /// </summary>
    /// <param name="sourceId">The source identifier.</param>
    public MapsuiDynamicCoverageLayer? GetLayer(string sourceId)
    {
        ArgumentNullException.ThrowIfNull(sourceId);
        lock (_lock)
        {
            return _byId.TryGetValue(sourceId, out var reg) ? reg.Layer : null;
        }
    }

    /// <summary>
    /// Updates render options (for example palette, display mode, or safety
    /// contour) for a registered source and repaints its cached tiles.
    /// </summary>
    /// <param name="sourceId">The registered source identifier.</param>
    /// <param name="options">New rendering options.</param>
    public void UpdateRenderOptions(string sourceId, DynamicCoverageRenderOptions options)
    {
        ArgumentNullException.ThrowIfNull(sourceId);
        ArgumentNullException.ThrowIfNull(options);

        Registration? reg;
        lock (_lock)
        {
            _byId.TryGetValue(sourceId, out reg);
        }

        if (reg is null)
        {
            return;
        }

        _marshal(() =>
        {
            if (reg.IsDisposed)
            {
                return;
            }

            reg.Layer.UpdateRenderOptions(options);
            _requestRedraw?.Invoke();
        });
    }

    /// <summary>
    /// Toggles visibility for a registered coverage layer.
    /// </summary>
    /// <param name="sourceId">The registered source identifier.</param>
    /// <param name="visible"><see langword="true"/> to show the layer; <see langword="false"/> to hide it.</param>
    public void SetVisible(string sourceId, bool visible)
    {
        ArgumentNullException.ThrowIfNull(sourceId);

        Registration? reg;
        lock (_lock)
        {
            _byId.TryGetValue(sourceId, out reg);
        }

        if (reg is null)
        {
            return;
        }

        _marshal(() =>
        {
            if (reg.IsDisposed)
            {
                return;
            }

            reg.Layer.Enabled = visible;
            _requestRedraw?.Invoke();
        });
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Registration[] registrations;
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            registrations = [.. _byId.Values];
            _byId.Clear();
        }

        foreach (var reg in registrations)
        {
            Detach(reg);
        }
    }

    private void Unregister(string sourceId)
    {
        Registration? reg;
        lock (_lock)
        {
            if (!_byId.Remove(sourceId, out reg))
            {
                return;
            }
        }

        Detach(reg);
    }

    private void Detach(Registration reg)
    {
        reg.Source.Changed -= reg.OnSourceChanged;
        reg.MarkDisposed();

        _marshal(() =>
        {
            if (_planeHost is not null)
            {
                _planeHost.RemoveDynamicCoverageLayer(reg.Layer);
            }
            else
            {
                _overlayHost?.RemoveOverlayLayer(reg.Layer);
            }

            reg.Layer.Dispose();
            _requestRedraw?.Invoke();
        });
    }

    private sealed class UnregisterHandle : IDisposable
    {
        private readonly MapsuiDynamicCoverageHost _host;
        private readonly string _sourceId;
        private int _disposed;

        public UnregisterHandle(MapsuiDynamicCoverageHost host, string sourceId)
        {
            _host = host;
            _sourceId = sourceId;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                _host.Unregister(_sourceId);
            }
        }
    }

    private sealed class Registration
    {
        private readonly MapsuiDynamicCoverageHost _host;
        private readonly Lock _pendingLock = new();
        private readonly HashSet<DynamicCoverageTileKey> _pendingDirty = [];
        private readonly HashSet<DynamicCoverageTileKey> _pendingEvicted = [];
        private Timer? _timer;
        private DateTime _lastFlushUtc = DateTime.MinValue;
        private bool _flushScheduled;
        private bool _pendingReset;
        private volatile bool _disposed;

        public Registration(
            IDynamicCoverageSource source,
            MapsuiDynamicCoverageLayer layer,
            MapsuiDynamicCoverageHost host)
        {
            Source = source;
            Layer = layer;
            _host = host;
        }

        public IDynamicCoverageSource Source { get; }

        public MapsuiDynamicCoverageLayer Layer { get; }

        public bool IsDisposed => _disposed;

        public void MarkDisposed()
        {
            _disposed = true;
            lock (_pendingLock)
            {
                _timer?.Dispose();
                _timer = null;
                _pendingDirty.Clear();
                _pendingEvicted.Clear();
            }
        }

        public void OnSourceChanged(object? sender, DynamicCoverageChangedEventArgs e)
        {
            if (_disposed)
            {
                return;
            }

            if (_host._coalesceWindow <= TimeSpan.Zero)
            {
                DispatchImmediate(e);
                return;
            }

            bool flushNow = false;
            lock (_pendingLock)
            {
                if (_disposed)
                {
                    return;
                }

                if (e.Kind == DynamicSourceChangeKind.Reset)
                {
                    _pendingReset = true;
                    _pendingDirty.Clear();
                    foreach (var evicted in e.EvictedTiles)
                    {
                        _pendingEvicted.Add(evicted);
                    }
                }
                else
                {
                    foreach (var evicted in e.EvictedTiles)
                    {
                        _pendingDirty.Remove(evicted);
                        _pendingEvicted.Add(evicted);
                    }

                    foreach (var dirty in e.DirtyTiles)
                    {
                        _pendingEvicted.Remove(dirty);
                        _pendingDirty.Add(dirty);
                    }
                }

                var now = DateTime.UtcNow;
                var elapsed = now - _lastFlushUtc;
                if (!_flushScheduled && elapsed >= _host._coalesceWindow)
                {
                    _lastFlushUtc = now;
                    flushNow = true;
                }
                else if (!_flushScheduled)
                {
                    _flushScheduled = true;
                    var delay = _host._coalesceWindow - elapsed;
                    if (delay < TimeSpan.Zero)
                    {
                        delay = TimeSpan.Zero;
                    }

                    _timer ??= new Timer(OnTimerElapsed, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                    _timer.Change(delay, Timeout.InfiniteTimeSpan);
                }
            }

            if (flushNow)
            {
                FlushPending();
            }
        }

        private void OnTimerElapsed(object? state)
        {
            lock (_pendingLock)
            {
                _flushScheduled = false;
                _lastFlushUtc = DateTime.UtcNow;
            }

            FlushPending();
        }

        private void DispatchImmediate(DynamicCoverageChangedEventArgs e)
        {
            _host._marshal(() =>
            {
                if (_disposed)
                {
                    return;
                }

                if (e.Kind == DynamicSourceChangeKind.Reset)
                {
                    Layer.InvalidateAllTiles();
                }
                else
                {
                    Layer.ApplyUpdates(e.DirtyTiles, e.EvictedTiles);
                }

                _host._requestRedraw?.Invoke();
            });
        }

        private void FlushPending()
        {
            DynamicCoverageTileKey[] dirty;
            DynamicCoverageTileKey[] evicted;
            bool reset;

            lock (_pendingLock)
            {
                if (_disposed)
                {
                    return;
                }

                reset = _pendingReset;
                _pendingReset = false;
                dirty = _pendingDirty.Count > 0 ? [.. _pendingDirty] : [];
                evicted = _pendingEvicted.Count > 0 ? [.. _pendingEvicted] : [];
                _pendingDirty.Clear();
                _pendingEvicted.Clear();
            }

            if (!reset && dirty.Length == 0 && evicted.Length == 0)
            {
                return;
            }

            _host._marshal(() =>
            {
                if (_disposed)
                {
                    return;
                }

                if (reset)
                {
                    Layer.InvalidateAllTiles();
                }
                else
                {
                    Layer.ApplyUpdates(dirty, evicted);
                }

                _host._requestRedraw?.Invoke();
            });
        }
    }
}
