using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Navigation;

namespace EncDotNet.S100.Viewer.Services.Depth;

/// <summary>The mariner's water level adjustment setting, as the adjustment service reads it.</summary>
internal interface IWaterLevelAdjustmentSettings
{
    /// <summary>Off, or at the Timeline's view time.</summary>
    WaterLevelAdjustmentMode WaterLevelAdjustment { get; }

    /// <summary>The "Apply anyway when datum is not declared" override.</summary>
    bool WaterLevelApplyUndeclaredDatum { get; }

    /// <summary>
    /// Whether harmonic tide predictions are used where there's no S-104
    /// (tide predictions design D1). A source, not an adjustment mode: it
    /// feeds the Depth card and the route check with adjustment off too.
    /// </summary>
    bool UseTidePredictions { get; }

    /// <summary>Raised after either setting changes.</summary>
    event Action? WaterLevelAdjustmentChanged;
}

/// <summary>
/// The water level each map should add to its depths, and the hand-back once
/// that map has drawn it (split map step 3 §2.5).
/// </summary>
/// <remarks>
/// A <c>map</c> of <see langword="null"/> stands for the active map, or for
/// "the map" while none is open.
/// </remarks>
internal interface IDepthAdjustmentRequests
{
    /// <summary>The maps with a request of their own: every open map, in no particular order.</summary>
    IReadOnlyList<MapViewId> Maps { get; }

    /// <summary>The adjustment <paramref name="map"/> should draw, or <see langword="null"/> for charted depths.</summary>
    /// <param name="map">The map; <see langword="null"/> for the active map.</param>
    /// <returns>The adjustment.</returns>
    IDepthAdjustment? Requested(MapViewId? map);

    /// <summary>
    /// Raised with the map whose <see cref="Requested"/> changed, or
    /// <see langword="null"/> while no map is open.
    /// </summary>
    event EventHandler<MapViewId?>? RequestChanged;

    /// <summary>
    /// Records that <paramref name="map"/> has drawn <paramref name="adjustment"/>,
    /// one of the requests it was given. A request older than the latest still
    /// counts while it is newer than what the map last drew.
    /// </summary>
    /// <param name="map">The map; <see langword="null"/> for the active map.</param>
    /// <param name="adjustment">The adjustment drawn.</param>
    void MarkApplied(MapViewId? map, IDepthAdjustment? adjustment);
}

/// <summary>
/// The loaded S-104 water level, and tide predictions where they're on, as
/// the route check and the pick report read it.
/// </summary>
internal interface IWaterLevelCatalog
{
    /// <summary>The water level of the loaded datasets, or <see langword="null"/> when none is loaded.</summary>
    IWaterLevelSource? WaterLevel { get; }

    /// <summary>Changes whenever the loaded datasets or the tide-prediction source change, so an adjustment built from them can be told apart.</summary>
    string Key { get; }

    /// <summary>Raised when the loaded datasets or the tide-prediction source change.</summary>
    event EventHandler? Changed;
}

/// <summary>
/// <see cref="IWaterLevelCatalog"/> over the viewer's dataset catalog and the
/// route check's source cache, so the chart, the pick report and the route
/// check read one water-level model.
/// </summary>
internal sealed class ViewerWaterLevelCatalog : IWaterLevelCatalog, IDisposable
{
    private readonly ViewerDatasetCatalog _catalog;
    private readonly RouteCheckSourceCache _sources;
    private long _generation;

    /// <summary>Creates the catalog.</summary>
    /// <param name="catalog">The viewer's loaded datasets.</param>
    /// <param name="sources">The route check's source cache.</param>
    public ViewerWaterLevelCatalog(ViewerDatasetCatalog catalog, RouteCheckSourceCache sources)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(sources);
        _catalog = catalog;
        _sources = sources;
        _catalog.Changed += OnCatalogChanged;
        _sources.Changed += OnSourcesChanged;
    }

    /// <inheritdoc />
    public IWaterLevelSource? WaterLevel => _sources.Get(_catalog.Datasets).WaterLevel;

    /// <summary>
    /// Where the loaded charts have water, land or nothing (tide predictions
    /// design D19, D23): the adjusted-area edge is clipped to it.
    /// </summary>
    public IWaterMask? WaterMask => _sources.Get(_catalog.Datasets).WaterMask;

    /// <inheritdoc />
    public string Key => Interlocked.Read(ref _generation).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <inheritdoc />
    public event EventHandler? Changed;

    /// <inheritdoc />
    public void Dispose()
    {
        _catalog.Changed -= OnCatalogChanged;
        _sources.Changed -= OnSourcesChanged;
    }

    private void OnCatalogChanged(object? sender, DatasetCatalogChangedEventArgs e) => Bump();

    // Tide predictions turned on or off: the water level changes as if the
    // loaded datasets had.
    private void OnSourcesChanged(object? sender, EventArgs e) => Bump();

    private void Bump()
    {
        Interlocked.Increment(ref _generation);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>
/// Chart-wide S-104 water level adjustment (#1132): builds the water level
/// the S-101 and S-102 layers add to their charted depths, from the mariner's
/// setting, each map's view time and the loaded S-104, and reports what the
/// drawn layers apply to the depth basis indicator.
/// </summary>
/// <remarks>
/// <para>
/// The setting is one, but each map draws at its own time (split map step 3
/// §2.5, D26): every map has its own request (<see cref="Requested"/>,
/// <see cref="RequestChanged"/>) and, once that map has re-drawn with it, its
/// own applied state (<see cref="MarkApplied"/>, <see cref="CurrentIn"/>).
/// <see cref="Current"/> is the active map's (D6), so DEPTHS follows the
/// active pane. An applied state only ever describes an adjustment a map has
/// drawn, so while the Timeline is dragged the indicator keeps the time the
/// drawn layers are for (<c>docs/design/chart-wide-water-level-adjustment.md</c> §5).
/// </para>
/// <para>
/// A map's re-draw can take many seconds, and its time may move again
/// meanwhile (#1836). Each request is numbered per map; a drawn request is
/// applied when it is newer than the one applied, even if a newer one is
/// already waiting, so the indicator moves forward with every re-draw that
/// lands and never back. <see cref="IsUpdatingIn"/> says whether the latest
/// request is still to be drawn.
/// </para>
/// <para>
/// It follows <see cref="MapTimes.Views"/> as <see cref="MapTimes"/> does: a
/// map that opens copies the active map's request and applied state (its
/// time is a copy too), a map that closes is dropped, and while no map is
/// open one request stands for "the map".
/// </para>
/// <para>
/// The water level comes from the route check's source
/// (<see cref="RouteCheckSourceCache"/>), so the chart, the pick report and
/// the route check apply the same series at a point. Use it on the UI thread.
/// </para>
/// </remarks>
internal sealed class ChartWaterLevelAdjustmentService : IWaterLevelAdjustmentState, IDepthAdjustmentRequests, IDisposable
{
    private readonly IWaterLevelAdjustmentSettings _settings;
    private readonly MapTimes _times;
    private readonly IWaterLevelCatalog _catalog;
    private readonly Dictionary<MapViewId, MapState> _maps = [];
    private MapState _detached = new();
    private bool _disposed;

    /// <summary>Creates the service and builds the first requests.</summary>
    /// <param name="settings">The mariner's setting.</param>
    /// <param name="times">Each map's view time.</param>
    /// <param name="catalog">The loaded water level.</param>
    public ChartWaterLevelAdjustmentService(
        IWaterLevelAdjustmentSettings settings,
        MapTimes times,
        IWaterLevelCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(times);
        ArgumentNullException.ThrowIfNull(catalog);
        _settings = settings;
        _times = times;
        _catalog = catalog;

        foreach (var view in times.Views.All)
            _maps[view.Id] = new MapState();

        _settings.WaterLevelAdjustmentChanged += OnSettingChanged;
        _times.TimeChanged += OnTimeChanged;
        _times.Range.RangeChanged += OnRangeChanged;
        _times.ActiveMapChanged += OnActiveMapChanged;
        _times.Views.ViewSeeding += OnViewSeeding;
        _times.Views.ViewRemoved += OnViewRemoved;
        _catalog.Changed += OnCatalogChanged;
        RebuildAll(raise: false);
    }

    /// <inheritdoc />
    public bool IsEnabled => _settings.WaterLevelAdjustment != WaterLevelAdjustmentMode.Off;

    /// <inheritdoc />
    public ChartAdjustmentState? Current => CurrentIn(null);

    /// <inheritdoc />
    public ChartAdjustmentState? CurrentIn(MapViewId? map) => Resolve(map).Current;

    /// <inheritdoc />
    public bool IsUpdatingIn(MapViewId? map)
    {
        var state = Resolve(map);
        return IsEnabled && state.Requested is not null && state.AppliedGeneration < state.RequestGeneration;
    }

    /// <inheritdoc />
    public IReadOnlyList<MapViewId> Maps => [.. _maps.Keys];

    /// <summary>
    /// The adjustment <paramref name="map"/> should draw next, or
    /// <see langword="null"/> for charted depths (adjustment off, or no S-104
    /// loaded).
    /// </summary>
    /// <param name="map">The map; <see langword="null"/> for the active map.</param>
    /// <returns>The adjustment.</returns>
    public IDepthAdjustment? Requested(MapViewId? map) => Resolve(map).Requested;

    /// <inheritdoc />
    public event EventHandler? Changed;

    /// <summary>Raised with the map whose <see cref="Requested"/> changed, so it re-draws its depths.</summary>
    public event EventHandler<MapViewId?>? RequestChanged;

    /// <summary>
    /// Records that <paramref name="map"/> has drawn <paramref name="adjustment"/>.
    /// Applied when it is one of that map's requests and newer than the one it
    /// last drew, so a re-draw that lands after the map's time moved on still
    /// moves the indicator forward, and an older one landing late never moves
    /// it back. Ignored otherwise.
    /// </summary>
    /// <param name="map">The map; <see langword="null"/> for the active map.</param>
    /// <param name="adjustment">The adjustment the map drew (a <see cref="Requested"/> it was given).</param>
    public void MarkApplied(MapViewId? map, IDepthAdjustment? adjustment)
    {
        var state = Resolve(map);
        if (_disposed)
            return;

        ChartAdjustmentState? applied;
        if (adjustment is null)
        {
            // Charted depths: only while they're still what the map should draw.
            if (state.Requested is not null)
                return;
            state.AppliedGeneration = state.RequestGeneration;
            applied = !IsEnabled
                ? null
                : new ChartAdjustmentState(_settings.WaterLevelAdjustment, null, [], [], _settings.WaterLevelApplyUndeclaredDatum);
        }
        else
        {
            var index = state.Issued.FindIndex(issued => ReferenceEquals(issued.Adjustment, adjustment));
            if (index < 0)
                return;
            var issued = state.Issued[index];
            if (issued.Generation <= state.AppliedGeneration)
                return;

            state.AppliedGeneration = issued.Generation;
            state.Issued.RemoveRange(0, index + 1);
            applied = !IsEnabled
                ? null
                : new ChartAdjustmentState(
                    _settings.WaterLevelAdjustment,
                    issued.Adjustment.Field.Basis.Start,
                    issued.Sources,
                    issued.Footprint,
                    _settings.WaterLevelApplyUndeclaredDatum)
                {
                    PredictedFootprint = issued.PredictedFootprint,
                };
        }

        // Raised even when the state is equal: IsUpdatingIn may have changed.
        state.Current = applied;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _settings.WaterLevelAdjustmentChanged -= OnSettingChanged;
        _times.TimeChanged -= OnTimeChanged;
        _times.Range.RangeChanged -= OnRangeChanged;
        _times.ActiveMapChanged -= OnActiveMapChanged;
        _times.Views.ViewSeeding -= OnViewSeeding;
        _times.Views.ViewRemoved -= OnViewRemoved;
        _catalog.Changed -= OnCatalogChanged;
    }

    private MapState Resolve(MapViewId? map)
    {
        if (map is { } id && _maps.TryGetValue(id, out var state))
            return state;
        if (_times.ActiveMap is { } active && _maps.TryGetValue(active, out var activeState))
            return activeState;
        return _maps.Count == 0 ? _detached : _maps.Values.First();
    }

    // Every map with a request of its own, or "the map" while none is open.
    private IEnumerable<(MapViewId? Map, MapState State)> States() =>
        _maps.Count == 0
            ? [(null, _detached)]
            : [.. _maps.Select(pair => ((MapViewId?)pair.Key, pair.Value))];

    private void OnSettingChanged()
    {
        RebuildAll(raise: true);

        // Turning it off is reported at once; anything else is reported when
        // the re-drawn layers land (MarkApplied).
        if (!IsEnabled)
        {
            foreach (var (_, state) in States())
                state.Current = null;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    // One map's time moved: only that map's water level changes.
    private void OnTimeChanged(object? sender, MapViewId? map)
    {
        if (!IsEnabled)
            return;
        if (map is { } id && _maps.TryGetValue(id, out var state))
            Rebuild(id, state, raise: true);
        else if (map is null && _maps.Count == 0)
            Rebuild(null, _detached, raise: true);
    }

    // The view time starting or stopping changes what every map's time reads.
    private void OnRangeChanged()
    {
        if (IsEnabled)
            RebuildAll(raise: true);
    }

    private void OnCatalogChanged(object? sender, EventArgs e) => RebuildAll(raise: true);

    // DEPTHS reads the active map's applied state (D6).
    private void OnActiveMapChanged(object? sender, EventArgs e) => Changed?.Invoke(this, EventArgs.Empty);

    // A new map starts as a copy of the map it opens from, as its time does
    // (MapTimes, which subscribed first, has already seeded that), and the
    // map is told its request before its session catches up.
    private void OnViewSeeding(object? sender, IMapViewCapabilities view)
    {
        if (_disposed)
            return;
        var source = _times.Views.Active is { } active && active.Id != view.Id && _maps.TryGetValue(active.Id, out var activeState)
            ? activeState
            : _maps.Count == 0 ? _detached : _maps.Values.First();
        var state = source.Copy();
        _maps[view.Id] = state;
        Rebuild(view.Id, state, raise: false);
        RequestChanged?.Invoke(this, view.Id);
    }

    private void OnViewRemoved(object? sender, IMapViewCapabilities view)
    {
        if (!_maps.Remove(view.Id, out var removed))
            return;
        // The last map closed: its request stands for "the map" until one opens.
        if (_maps.Count == 0)
            _detached = removed;
    }

    private void RebuildAll(bool raise)
    {
        foreach (var (map, state) in States())
            Rebuild(map, state, raise);
    }

    private void Rebuild(MapViewId? map, MapState state, bool raise)
    {
        if (_disposed)
            return;

        WaterLevelDepthAdjustment? next = null;
        if (IsEnabled && _catalog.WaterLevel is { } source && source.Datasets.Count > 0)
        {
            var field = new WaterLevelSnapshot(source, _times.CurrentOf(map).UtcDateTime);
            next = new WaterLevelDepthAdjustment(field, _settings.WaterLevelApplyUndeclaredDatum, _catalog.Key);
            state.Sources = source.Datasets;
            state.Footprint = source.Footprint;
            // Where predictions adjust, apart from S-104, for the seam (D13).
            state.PredictedFootprint = source is IFallbackWaterLevelSource fallback ? fallback.Fallback.Footprint : [];
        }
        else
        {
            state.Sources = [];
            state.Footprint = [];
            state.PredictedFootprint = [];
        }

        if (next is null && state.Requested is null)
            return;
        if (next is not null && state.Requested is not null && next.Key == state.Requested.Key)
            return;

        state.Requested = next;
        state.RequestGeneration++;
        if (next is null)
            state.Issued.Clear();
        else
            state.Issued.Add(new IssuedRequest(next, state.RequestGeneration, state.Sources, state.Footprint, state.PredictedFootprint));

        if (raise)
        {
            RequestChanged?.Invoke(this, map);
            // DEPTHS shows "updating" until the map has drawn it.
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    // One map's request and what it has drawn.
    private sealed class MapState
    {
        public WaterLevelDepthAdjustment? Requested { get; set; }

        public IReadOnlyList<WaterLevelSourceInfo> Sources { get; set; } = [];

        public IReadOnlyList<DataModel.CoverageArea> Footprint { get; set; } = [];

        public IReadOnlyList<DataModel.CoverageArea> PredictedFootprint { get; set; } = [];

        public ChartAdjustmentState? Current { get; set; }

        // Numbers each request; the applied one is the newest drawn.
        public long RequestGeneration { get; set; }

        public long AppliedGeneration { get; set; }

        // The requests not drawn yet, oldest first, with what each was built
        // from. Drawing one drops it and every older one.
        public List<IssuedRequest> Issued { get; private init; } = [];

        public MapState Copy() => new()
        {
            Requested = Requested,
            Sources = Sources,
            Footprint = Footprint,
            PredictedFootprint = PredictedFootprint,
            Current = Current,
            RequestGeneration = RequestGeneration,
            AppliedGeneration = AppliedGeneration,
            Issued = [.. Issued],
        };
    }

    private sealed record IssuedRequest(
        WaterLevelDepthAdjustment Adjustment,
        long Generation,
        IReadOnlyList<WaterLevelSourceInfo> Sources,
        IReadOnlyList<DataModel.CoverageArea> Footprint,
        IReadOnlyList<DataModel.CoverageArea> PredictedFootprint);
}
