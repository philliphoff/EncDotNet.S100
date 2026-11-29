using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// Draws date-dependent chart features at each map's view time: S-101
/// features with a fixed or periodic date range, whose portrayal makes their
/// instructions valid only in those dates (S-100 Part 9 <c>timeValid</c>;
/// S-98 §12.8.1). Sets each open map's <see cref="DatasetEntry.PortrayalTimeIn"/>
/// (or <see cref="DatasetEntry.PortrayalTime"/> while no map is open) on the
/// datasets that have them, and tells the Timeline they're loaded
/// (<see cref="HasDateDependentData"/>), so a pinned view time says
/// "Display Not Real Time" (S-98 §12.8.2). Live sources whose features are
/// values at a time (predicted tide and current stations) get each map's time
/// the same way, so every pane draws them at its own time (split map step 3
/// §2.7); they don't count as date-dependent data.
/// </summary>
/// <remarks>
/// <para>
/// Dates are read in the zone the viewer shows times in: the machine's zone,
/// or UTC under the UTC setting. Never the chart's own local time.
/// </para>
/// <para>
/// A dataset re-renders only when moving the view time changes what it draws
/// (<see cref="PortrayalTimeFilter.Changes"/>), so scrubbing within a day
/// redraws nothing, and only in the map whose time moved (split map step 3
/// §2.2). A live view is judged again once a minute, which picks up
/// midnight. A map that opens is judged at its seeded time before its session
/// catches up.
/// </para>
/// </remarks>
internal sealed class DateDependentDrawingService : IDisposable
{
    private readonly IDatasetLoaderService _loader;
    private readonly MapTimes _times;
    private readonly ITimeFormatProvider? _timeFormat;
    private readonly TimeProvider _time;
    private readonly ITimer? _clock;
    private bool _hasDateDependentData;

    /// <param name="loader">The loaded datasets; asked to set the time before each dataset's first render.</param>
    /// <param name="times">Each map's time, and the maps.</param>
    /// <param name="timeFormat">The Local/UTC setting dates are read in; local when <see langword="null"/>.</param>
    /// <param name="time">The machine's zone and the once-a-minute check.</param>
    /// <param name="dispatch">Runs the minute check on the UI thread; <see langword="null"/> for no minute check.</param>
    public DateDependentDrawingService(
        IDatasetLoaderService loader,
        MapTimes times,
        ITimeFormatProvider? timeFormat,
        TimeProvider time,
        Action<Action>? dispatch)
    {
        ArgumentNullException.ThrowIfNull(loader);
        ArgumentNullException.ThrowIfNull(times);
        ArgumentNullException.ThrowIfNull(time);
        _loader = loader;
        _times = times;
        _timeFormat = timeFormat;
        _time = time;
        _loader.SetPortrayalTimeOnLoad(TimeOnLoad);
        _loader.DatasetLoaded += _ => Apply();
        _loader.DatasetRemoved += _ => Apply();
        _loader.LayerStackChanged += Apply;
        _times.TimeChanged += (_, map) => Apply(map);
        _times.Range.RangeChanged += Apply;
        _times.Views.ViewSeeding += (_, view) => Apply(view.Id);
        if (_timeFormat is not null)
            _timeFormat.TimeFormatChanged += _ => Apply();
        if (dispatch is not null)
            _clock = _time.CreateTimer(_ => dispatch(Apply), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
        Apply();
    }

    /// <summary>
    /// Whether a loaded dataset draws some features only at some dates, so
    /// the display depends on the view time.
    /// </summary>
    public bool HasDateDependentData => _hasDateDependentData;

    /// <summary>Raised after <see cref="HasDateDependentData"/> changes.</summary>
    public event EventHandler? Changed;

    /// <summary>The time the active map draws date-dependent features at now.</summary>
    public PortrayalTime Current => CurrentIn(null);

    /// <summary>The time <paramref name="map"/> draws date-dependent features at now.</summary>
    /// <param name="map">The map; <see langword="null"/> for the active map.</param>
    /// <returns>The portrayal time.</returns>
    public PortrayalTime CurrentIn(MapViewId? map) => PortrayalTime.At(_times.CurrentOf(map), Zone);

    private TimeZoneInfo Zone => (_timeFormat?.Current ?? TimeFormat.Local) == TimeFormat.Utc
        ? TimeZoneInfo.Utc
        : _time.LocalTimeZone;

    /// <summary>Judges every date-dependent dataset at each map's view time again.</summary>
    public void Apply() => Apply(map: null, everyMap: true);

    // One map's time moved (null: the time while no map is open).
    private void Apply(MapViewId? map) => Apply(map, everyMap: false);

    private void Apply(MapViewId? map, bool everyMap)
    {
        var open = _times.Views.All.Select(view => view.Id).ToList();
        if (map is { } one && !open.Contains(one))
            open.Add(one); // a map being seeded isn't in the list yet
        // Every open map, or the one that moved; with no map open, the value
        // every map starts from.
        IReadOnlyList<MapViewId?> targets = open.Count == 0
            ? [null]
            : everyMap ? [.. open.Select(id => (MapViewId?)id)] : map is null ? [] : [map];
        var any = false;
        var moved = new List<(DatasetEntry Entry, MapViewId? Map, PortrayalTime Time)>();
        using (var processors = _loader.AcquireProcessors())
        {
            foreach (var (entry, processor) in processors)
            {
                if (FollowsViewTime(processor))
                {
                    // Predicted stations draw each map's values at its time
                    // (split map step 3 §2.7, D27): any move to another minute
                    // redraws them in that map.
                    foreach (var target in targets)
                    {
                        var now = CurrentIn(target);
                        var drawn = target is { } id ? entry.PortrayalTimeIn(id) : entry.PortrayalTime;
                        if (drawn is null || Minute(drawn.Start) != Minute(now.Start))
                            moved.Add((entry, target, now));
                    }

                    continue;
                }

                if (processor is not IDateDependentDatasetProcessor dated)
                    continue;
                var intervals = dated.PortrayalTimeIntervals;
                any |= intervals.Count > 0;
                foreach (var target in targets)
                {
                    var now = CurrentIn(target);
                    var drawn = target is { } id ? entry.PortrayalTimeIn(id) : entry.PortrayalTime;
                    // Datasets with nothing dated keep their time from the
                    // load, so one that turns out dated after a re-portrayal
                    // is still judged against a time, not drawn whole.
                    if (drawn is null || PortrayalTimeFilter.Changes(intervals, drawn, now))
                        moved.Add((entry, target, now));
                }
            }
        }

        // Each change re-renders its dataset in its map, outside the
        // processor snapshot.
        foreach (var (entry, target, now) in moved)
        {
            if (target is { } id)
                entry.SetPortrayalTimeIn(id, now);
            else
                entry.PortrayalTime = now;
        }

        if (any == _hasDateDependentData)
            return;
        _hasDateDependentData = any;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private PortrayalTime? TimeOnLoad(DatasetEntry entry, IDatasetProcessor processor, MapViewId? map) =>
        processor is IDateDependentDatasetProcessor || FollowsViewTime(processor) ? CurrentIn(map) : null;

    // A live source whose features are values at a time, such as predicted
    // tide and current stations (ITimeDependentDynamicSource).
    private static bool FollowsViewTime(IDatasetProcessor processor) =>
        processor is EncDotNet.S100.Datasets.Pipelines.DynamicSources.DynamicSourceProcessor { IsTimeDependent: true };

    private static long Minute(DateTimeOffset time) => time.UtcTicks / TimeSpan.TicksPerMinute;

    /// <inheritdoc />
    public void Dispose() => _clock?.Dispose();
}
