using System.Runtime.CompilerServices;
using EncDotNet.S100.Collections;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Services.Depth;

/// <summary>
/// Owns the current <see cref="DepthBasis"/> (#1191): what the depths on the
/// chart are relative to. Recomputes it when a dataset loads, is removed or
/// changes Active, when the view time moves, when a footprint changes, when
/// chart adjustment (#1132) changes, and when the map calls
/// <see cref="Invalidate"/> on a viewport change (as it updates the overscale
/// indication); a burst of changes is coalesced into one recompute on the next
/// UI frame.
/// </summary>
/// <remarks>
/// A chart cell's datum is read from its <c>SoundingDatum</c> areas, which
/// can mean indexing the cell's features, so it is read off the UI thread
/// once per processor and cached; the basis is recomputed when it arrives.
/// </remarks>
internal sealed class DepthBasisService : IDisposable
{
    private readonly IDatasetLoaderService _loader;
    private readonly IMapViewportNotifier? _viewport;
    private readonly IViewTime _viewTime;
    private readonly Func<MapViewId, DateTimeOffset> _timeOf;
    private readonly IWaterLevelAdjustmentState _adjustment;
    private readonly ITimelineMapScope? _scope;
    private readonly Action<Action> _post;
    private readonly Func<Func<int?>, Task<int?>> _readDatum;
    private readonly Tides.ITidePredictionsInView _predictions;
    private readonly ConditionalWeakTable<IChartDepthCell, DatumSlot> _cellDatums = new();
    private bool _pending;
    private bool _disposed;

    /// <summary>Creates the service and subscribes to its inputs.</summary>
    /// <param name="loader">The loaded datasets.</param>
    /// <param name="viewport">The map view, read at each recompute; null in hosts without a map.</param>
    /// <param name="viewTime">The active map's view time.</param>
    /// <param name="timeOf">A map's own view time, for <see cref="EvaluateFor"/> (split map step 3 §2.5).</param>
    /// <param name="adjustment">Chart water level adjustment; <see cref="NoWaterLevelAdjustment"/> until #1132.</param>
    /// <param name="scope">Raises when a dataset's footprint changes; optional.</param>
    /// <param name="post">Schedules the coalesced recompute (the app passes <see cref="UiThread.PostBackground"/>).</param>
    /// <param name="readDatum">Runs a chart cell's datum read (the app passes <see cref="Task.Run{TResult}(Func{TResult})"/>).</param>
    /// <param name="predictions">Tide predictions in the view (tide predictions design D2, D9, D15).</param>
    public DepthBasisService(
        IDatasetLoaderService loader,
        IMapViewportNotifier? viewport,
        IViewTime viewTime,
        Func<MapViewId, DateTimeOffset> timeOf,
        IWaterLevelAdjustmentState adjustment,
        ITimelineMapScope? scope,
        Action<Action> post,
        Func<Func<int?>, Task<int?>> readDatum,
        Tides.ITidePredictionsInView predictions)
    {
        ArgumentNullException.ThrowIfNull(predictions);
        ArgumentNullException.ThrowIfNull(loader);
        ArgumentNullException.ThrowIfNull(viewTime);
        ArgumentNullException.ThrowIfNull(timeOf);
        ArgumentNullException.ThrowIfNull(adjustment);
        ArgumentNullException.ThrowIfNull(post);
        ArgumentNullException.ThrowIfNull(readDatum);
        _loader = loader;
        _viewport = viewport;
        _viewTime = viewTime;
        _timeOf = timeOf;
        _adjustment = adjustment;
        _scope = scope;
        _post = post;
        _readDatum = readDatum;
        _predictions = predictions;
        _predictions.Changed += OnInputChanged;

        _loader.DatasetLoaded += OnDatasetChanged;
        _loader.DatasetRemoved += OnDatasetChanged;
        _loader.ActiveChanged += OnActiveChanged;
        _loader.LayerStackChanged += Invalidate;
        _viewTime.Changed += OnInputChanged;
        _adjustment.Changed += OnInputChanged;
        if (_scope is not null)
            _scope.Changed += Invalidate;
    }

    /// <summary>The current basis; <see cref="DepthBasis.Hidden"/> until the first recompute.</summary>
    public DepthBasis Current { get; private set; } = DepthBasis.Hidden;

    /// <summary>True when an active S-104 dataset is loaded, whether or not it meets the view.</summary>
    public bool WaterLevelLoaded { get; private set; }

    /// <summary>Raised on the UI thread after each recompute.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Schedules a recompute on the next UI frame. Calls before it runs
    /// collapse into one. The map calls it on each viewport change, next to
    /// the overscale indication.
    /// </summary>
    public void Invalidate()
    {
        if (_disposed || _pending)
            return;
        _pending = true;
        _post(() =>
        {
            _pending = false;
            if (!_disposed)
                Refresh();
        });
    }

    /// <summary>Recomputes the basis now and raises <see cref="Changed"/>.</summary>
    public void Refresh()
    {
        Current = Evaluate(
            _viewport?.Current,
            _viewTime.Current,
            _adjustment.IsEnabled ? _adjustment.Current : null,
            _adjustment.IsUpdatingIn(null),
            out var waterLevelLoaded);
        WaterLevelLoaded = waterLevelLoaded;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Computes the basis over another map's view, at that map's own time and
    /// with the water level adjustment that map draws, as MCP
    /// <c>get_depth_basis</c> with a map asks (split map step 2 §2.7, step 3
    /// §2.5), without changing <see cref="Current"/>. Call on the UI thread.
    /// </summary>
    /// <param name="map">The map.</param>
    /// <param name="viewport">The map's view, or null before it's laid out.</param>
    /// <returns>The basis over that view.</returns>
    public DepthBasis EvaluateFor(MapViewId map, MapViewportSnapshot? viewport) =>
        Evaluate(viewport, _timeOf(map), _adjustment.IsEnabled ? _adjustment.CurrentIn(map) : null, _adjustment.IsUpdatingIn(map), out _);

    private DepthBasis Evaluate(
        MapViewportSnapshot? viewport,
        DateTimeOffset viewTime,
        ChartAdjustmentState? adjustment,
        bool updating,
        out bool waterLevelLoaded)
    {
        var view = TimelineMapScope.ViewOf(viewport);
        var datasets = new List<DepthBasisDataset>();
        waterLevelLoaded = false;
        using (var processors = _loader.AcquireProcessors())
        {
            foreach (var (entry, processor) in processors)
            {
                if (Describe(entry, processor, view) is not { } dataset)
                    continue;
                datasets.Add(dataset);
                waterLevelLoaded |= dataset.Active && dataset.WaterLevelKind is not null;
            }
        }

        var basis = DepthBasisEvaluator.Evaluate(new DepthBasisInputs(
            datasets,
            view,
            viewTime,
            adjustment,
            _predictions.For(view)));

        // Only an adjusted chart says it's catching up to a newer water level.
        return updating && basis.Kind == DepthBasisKind.Adjusted ? basis with { Updating = true } : basis;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _loader.DatasetLoaded -= OnDatasetChanged;
        _loader.DatasetRemoved -= OnDatasetChanged;
        _loader.ActiveChanged -= OnActiveChanged;
        _loader.LayerStackChanged -= Invalidate;
        _viewTime.Changed -= OnInputChanged;
        _adjustment.Changed -= OnInputChanged;
        _predictions.Changed -= OnInputChanged;
        if (_scope is not null)
            _scope.Changed -= Invalidate;
    }

    private DepthBasisDataset? Describe(DatasetEntry entry, IDatasetProcessor processor, GeoBounds? view)
    {
        var active = _loader.GetActive(entry.Id.Value);
        var footprint = TimelineMapScope.FootprintOf(entry);
        switch (processor)
        {
            case S102DatasetProcessor s102:
                return new DepthBasisDataset(entry.DisplayName, entry.ProductSpec, active, footprint, s102.VerticalDatum);

            case IChartDepthCell cell:
                return new DepthBasisDataset(entry.DisplayName, entry.ProductSpec, active, footprint, CellDatum(cell))
                {
                    Clearances = cell is IClearanceAdjustmentSource source && view is { } v
                        ? source.ClearancesIn(new BoundingBox(v.South, v.West, v.North, v.East))
                        : null,
                };

            case S104DatasetProcessor s104:
                var times = s104.AvailableTimes;
                return new DepthBasisDataset(
                    entry.DisplayName,
                    DepthBasisEvaluator.WaterLevelSpec,
                    active,
                    footprint,
                    s104.VerticalDatum,
                    times.Count > 0 ? times.Min() : null,
                    times.Count > 0 ? times.Max() : null,
                    s104.IsGriddedSurface ? WaterLevelSourceKind.Grid : WaterLevelSourceKind.Station,
                    s104.IssueTime);

            default:
                return null;
        }
    }

    /// <summary>The cell's datum once read; starts the read the first time and recomputes when it lands.</summary>
    private int? CellDatum(IChartDepthCell cell)
    {
        if (_cellDatums.TryGetValue(cell, out var slot))
            return slot.Code;

        slot = new DatumSlot();
        _cellDatums.Add(cell, slot);
        _ = ReadAsync(cell, slot);
        return slot.Code;
    }

    private async Task ReadAsync(IChartDepthCell cell, DatumSlot slot)
    {
        try
        {
            var read = _readDatum(() => cell.SoundingDatum);
            if (read.IsCompleted)
            {
                // Read inline (tests): the caller picks the code up straight away.
                slot.Code = await read.ConfigureAwait(false);
                return;
            }

            slot.Code = await read.ConfigureAwait(false);
        }
        catch (Exception)
        {
            // A cell whose features can't be read declares no datum.
            slot.Code = null;
        }

        _post(Invalidate);
    }

    private void OnDatasetChanged(DatasetEntry entry) => Invalidate();

    private void OnActiveChanged(string datasetId) => Invalidate();

    private void OnInputChanged(object? sender, EventArgs e) => Invalidate();

    private sealed class DatumSlot
    {
        public int? Code { get; set; }
    }
}
