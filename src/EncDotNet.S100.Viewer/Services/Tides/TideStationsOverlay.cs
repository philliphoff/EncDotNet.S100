using EncDotNet.S100.DataModel;
using EncDotNet.S100.Viewer.Services.Depth;

namespace EncDotNet.S100.Viewer.Services.Tides;

/// <summary>
/// Binds the <see cref="TideStationSource"/> and <see cref="CurrentStationSource"/>
/// to the map viewport, the view time and the loaded S-104 and S-111 (tide
/// predictions design D4, D5, D16). Whether each runs is its live feed's
/// (data source design note D8, slice 7d): its Datasets entry turns it on and off.
/// </summary>
/// <remarks>
/// <para>
/// While a source is on and the clock is Live it's refreshed every minute, so
/// the glyphs follow the tide.
/// </para>
/// <para>
/// With the map split, the sources also get every map's own viewport, so each
/// pane draws the stations in its own view, not the active pane's (#1836).
/// </para>
/// </remarks>
internal sealed class TideStationsOverlay : IDisposable
{
    /// <summary>The debounce between a viewport change and the refresh when given a live notifier.</summary>
    public static readonly TimeSpan ViewportDebounce = DebouncedMapViewportNotifier.DefaultDelay;

    private readonly IMapViewportNotifier? _notifier;
    private readonly IMapViewportSet? _maps;
    private readonly ViewportDebouncer<MapViewportSnapshot>? _debouncer;
    private readonly IViewTime _viewTime;
    private readonly IWaterLevelCatalog _waterLevel;
    private readonly Func<IReadOnlyList<EncDotNet.S100.Datasets.Pipelines.Catalog.LoadedDataset>> _datasets;
    private readonly ITimer _tick;
    private bool _attached;
    private volatile bool _disposed;

    /// <summary>Creates the overlay and its source.</summary>
    /// <param name="list">The station list.</param>
    /// <param name="notifier">The active map's viewport notifier (settled in production); <c>null</c> leaves the view unset.</param>
    /// <param name="viewTime">The view time.</param>
    /// <param name="waterLevel">The loaded water level, to leave out stations S-104 covers.</param>
    /// <param name="time">The clock of the minute tick.</param>
    /// <param name="timeFormat">The Local/UTC setting of the current stations' slack labels.</param>
    /// <param name="datasets">The loaded datasets, to leave out current stations S-111 covers.</param>
    /// <param name="maps">
    /// Every map's viewport (settled in production), so each pane draws its
    /// own stations; <c>null</c> for the active map's only.
    /// </param>
    public TideStationsOverlay(
        TideStationListService list,
        IMapViewportNotifier? notifier,
        IViewTime viewTime,
        IWaterLevelCatalog waterLevel,
        TimeProvider time,
        Func<TimeFormat> timeFormat,
        Func<IReadOnlyList<EncDotNet.S100.Datasets.Pipelines.Catalog.LoadedDataset>> datasets,
        IMapViewportSet? maps = null)
    {
        ArgumentNullException.ThrowIfNull(timeFormat);
        ArgumentNullException.ThrowIfNull(datasets);
        _datasets = datasets;
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(viewTime);
        ArgumentNullException.ThrowIfNull(waterLevel);
        ArgumentNullException.ThrowIfNull(time);
        _notifier = notifier;
        _maps = maps;
        if (notifier is not null and not ISettledMapViewportNotifier)
            _debouncer = new ViewportDebouncer<MapViewportSnapshot>(ViewportDebounce, time, ApplyViewport);
        _viewTime = viewTime;
        _waterLevel = waterLevel;
        Source = new TideStationSource(list, () => viewTime.Current.UtcDateTime, CoveredByS104);
        Currents = new CurrentStationSource(list, () => viewTime.Current.UtcDateTime, timeFormat, CoveredByS111);
        _viewTime.Changed += OnRefreshNeeded;
        _waterLevel.Changed += OnRefreshNeeded;
        _tick = time.CreateTimer(_ => RefreshActive(), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
    }

    /// <summary>The tide stations' source.</summary>
    public TideStationSource Source { get; }

    /// <summary>The current stations' source (D16).</summary>
    public CurrentStationSource Currents { get; }

    /// <summary>Whether the tide stations are on: their live feed is on the map and shown.</summary>
    public bool IsVisible => Source.IsActive;

    /// <summary>Whether the current stations are on.</summary>
    public bool AreCurrentsVisible => Currents.IsActive;

    /// <summary>Follows the map viewport. Idempotent.</summary>
    public void Attach()
    {
        if (_attached)
        {
            return;
        }

        _attached = true;
        if (_notifier is not null)
        {
            _notifier.ViewportChanged += OnViewportChanged;
        }

        if (_maps is not null)
        {
            _maps.ViewportsChanged += OnViewportsChanged;
        }

        if (_notifier is not null || _maps is not null)
        {
            UpdateViews(_notifier?.Current);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _debouncer?.Dispose();
        _tick.Dispose();
        _viewTime.Changed -= OnRefreshNeeded;
        _waterLevel.Changed -= OnRefreshNeeded;
        if (_notifier is not null)
        {
            _notifier.ViewportChanged -= OnViewportChanged;
        }

        if (_maps is not null)
        {
            _maps.ViewportsChanged -= OnViewportsChanged;
        }
    }

    private bool CoveredByS104(GeoPosition position, DateTime utc)
    {
        if (_waterLevel.WaterLevel is not { } source)
        {
            return false;
        }

        foreach (var series in source.Locate(position))
        {
            if (!series.Source.IsPredicted && series.Start <= utc && utc <= series.End)
            {
                return true;
            }
        }

        return false;
    }

    private void OnRefreshNeeded(object? sender, EventArgs e) => RefreshActive();

    private void RefreshActive()
    {
        if (Source.IsActive)
        {
            Source.Refresh();
        }

        if (Currents.IsActive)
        {
            Currents.Refresh();
        }
    }

    // S-111 wins where it covers a station at the view time (D16).
    private bool CoveredByS111(GeoPosition position, DateTime utc)
    {
        foreach (var dataset in _datasets())
        {
            if (string.Equals(dataset.Spec.Name, "S-111", StringComparison.OrdinalIgnoreCase)
                && dataset.Bounds is { } b
                && position.Latitude >= b.SouthLatitude && position.Latitude <= b.NorthLatitude
                && position.Longitude >= b.WestLongitude && position.Longitude <= b.EastLongitude
                && (dataset.TimeRange is not { } range || (utc >= range.Start && utc <= range.End)))
            {
                return true;
            }
        }

        return false;
    }

    private void OnViewportChanged(object? sender, MapViewportSnapshot snapshot)
    {
        if (_disposed)
        {
            return;
        }

        if (_debouncer is not null)
        {
            _debouncer.Submit(snapshot);
        }
        else
        {
            ApplyViewport(snapshot);
        }
    }

    private void ApplyViewport(MapViewportSnapshot snapshot)
    {
        if (_disposed)
        {
            return;
        }

        UpdateViews(snapshot);
    }

    // A map that isn't active moved (or one was added or removed): its pane
    // draws the stations in its new view.
    private void OnViewportsChanged(object? sender, IReadOnlyList<MapViewViewport> viewports)
    {
        if (_disposed)
        {
            return;
        }

        UpdateViews(_notifier?.Current);
    }

    private void UpdateViews(MapViewportSnapshot? active)
    {
        IReadOnlyDictionary<string, MapViewportSnapshot>? maps = null;
        if (_maps is not null)
        {
            var byId = new Dictionary<string, MapViewportSnapshot>(StringComparer.Ordinal);
            foreach (var map in _maps.Current)
            {
                byId[map.View.Value] = map.Snapshot;
            }

            maps = byId;
        }

        Source.UpdateView(active, maps);
        Currents.UpdateView(active, maps);
    }
}
