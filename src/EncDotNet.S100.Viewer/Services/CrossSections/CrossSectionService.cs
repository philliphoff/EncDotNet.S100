using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Tools;

namespace EncDotNet.S100.Viewer.Services.CrossSections;

/// <summary>High or low water at the section for the day shown (D5).</summary>
/// <param name="Height">The level relative to chart datum.</param>
/// <param name="Time">When it's reached.</param>
internal sealed record CrossSectionDayTide(Length Height, DateTimeOffset Time);

/// <summary>One finished section: the built line and what it is at each map's time.</summary>
/// <param name="Section">The line, sampled.</param>
/// <param name="Need">The depth it was measured against.</param>
/// <param name="Active">The evaluation at the active map's time.</param>
/// <param name="ByMap">The evaluation at each open map's own time.</param>
/// <param name="HighWater">High water for the day shown, or <c>null</c> when the data doesn't cover the whole day.</param>
/// <param name="LowWater">Low water for the day shown, or <c>null</c> when the data doesn't cover the whole day.</param>
/// <param name="Day">The day shown (UTC): the calendar day of the active map's time, in the user's Local or UTC setting (D13).</param>
/// <param name="ActiveMap">The map <paramref name="Active"/> is for, or <c>null</c> while none is open.</param>
/// <param name="DepthSpecs">The products the depths come from, such as <c>S-102</c>.</param>
internal sealed record CrossSectionSnapshot(
    CrossSection Section,
    CrossSectionNeed Need,
    CrossSectionEvaluation Active,
    IReadOnlyDictionary<MapViewId, CrossSectionEvaluation> ByMap,
    CrossSectionDayTide? HighWater,
    CrossSectionDayTide? LowWater,
    (DateTime Start, DateTime End) Day,
    MapViewId? ActiveMap,
    IReadOnlyList<string> DepthSpecs)
{
    /// <summary>The names of the datasets on the line that are open and couldn't be read, so the section doesn't show them.</summary>
    public IReadOnlyList<string> Unread { get; init; } = [];

    /// <summary>The evaluation at a map's time, or the active map's for one that isn't known yet.</summary>
    public CrossSectionEvaluation For(MapViewId map) => ByMap.GetValueOrDefault(map, Active);
}

/// <summary>
/// Builds the section of the shared <see cref="CrossSectionState"/> line and
/// evaluates it at each map's view time, off the UI thread (cross-section
/// design note §4). The depths, water levels and width all come from
/// <see cref="CrossSection"/>; this only says which line, when, and how much
/// water is needed.
/// </summary>
/// <remarks>
/// One job runs at a time. A new line or a change to the loaded datasets
/// cancels it and drops its result. A new time or needed depth doesn't: the
/// result is shown, then the job runs again, so a drag along the Timeline
/// keeps the section moving. Everything public is used on the UI thread.
/// </remarks>
internal sealed class CrossSectionService : IDisposable
{
    private readonly IDatasetCatalog _catalog;
    private readonly RouteCheckSourceCache _sources;
    private readonly MapTimes _times;
    private readonly RoutesService _routes;
    private readonly IMarinerSettingsProvider? _mariner;
    private readonly ITimeFormatProvider? _timeFormat;
    private readonly Action<Action> _post;

    private (GeoPosition A, GeoPosition B)? _line;
    private CrossSection? _built; // for _line and the loaded datasets
    private IReadOnlyList<string> _unread = []; // on _line, when _built was
    private int? _reading; // the version whose charts are being read
    private CancellationTokenSource _cancel = new();
    private TaskCompletionSource? _idle;
    private int _version;
    private bool _running;
    private bool _dirty;
    private bool _disposed;

    /// <param name="state">The line.</param>
    /// <param name="catalog">The loaded datasets.</param>
    /// <param name="sources">The depth, water-level and chart sources, shared with the route check.</param>
    /// <param name="times">Each map's view time.</param>
    /// <param name="routes">The active route, for the needed depth.</param>
    /// <param name="mariner">The Safety Depth; <c>null</c> uses the default settings.</param>
    /// <param name="timeFormat">Local or UTC, for the day of high and low water; <c>null</c> uses local time.</param>
    /// <param name="post">Runs work on the UI thread.</param>
    public CrossSectionService(
        CrossSectionState state,
        IDatasetCatalog catalog,
        RouteCheckSourceCache sources,
        MapTimes times,
        RoutesService routes,
        IMarinerSettingsProvider? mariner,
        ITimeFormatProvider? timeFormat,
        Action<Action> post)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(times);
        ArgumentNullException.ThrowIfNull(routes);
        ArgumentNullException.ThrowIfNull(post);
        State = state;
        _catalog = catalog;
        _sources = sources;
        _times = times;
        _routes = routes;
        _mariner = mariner;
        _timeFormat = timeFormat;
        _post = post;

        State.Changed += OnLineChanged;
        _catalog.Changed += OnCatalogChanged;
        _sources.Changed += OnSourcesChanged;
        _times.TimeChanged += OnTimeChanged;
        _times.ActiveMapChanged += OnInputsChanged;
        _routes.Routes.Changed += OnInputsChanged;
        if (_mariner is not null)
            _mariner.Changed += OnMarinerChanged;
        if (_timeFormat is not null)
            _timeFormat.TimeFormatChanged += OnTimeFormatChanged;
        OverDay = new CrossSectionDayService(this, times, post);
    }

    /// <summary>The same section over the day shown: the tide curve and the width (D11, D13).</summary>
    public CrossSectionDayService OverDay { get; }

    /// <summary>The line this is the section of.</summary>
    public CrossSectionState State { get; }

    /// <summary>
    /// The last finished section, or <c>null</c> without one. While
    /// <see cref="IsStale"/> it's an earlier line's, or from before the
    /// datasets changed.
    /// </summary>
    public CrossSectionSnapshot? Current { get; private set; }

    /// <summary>Whether <see cref="Current"/> isn't the section of the line as it is now.</summary>
    public bool IsStale { get; private set; }

    /// <summary>Whether a section is being worked out.</summary>
    public bool IsBuilding => _running || _dirty;

    /// <summary>Why the last section couldn't be built, or <c>null</c>.</summary>
    public string? Error { get; private set; }

    /// <summary>The values typed for this section (D8).</summary>
    public CrossSectionEdits Edits { get; private set; } = CrossSectionEdits.None;

    /// <summary>Raised when the section, the needed depth or the state of the work changes.</summary>
    public event EventHandler? Changed;

    /// <summary>For tests: awaited off the UI thread before each job, to hold a result back.</summary>
    internal Func<CancellationToken, Task>? HoldHook { get; set; }

    /// <summary>Completes when no section is being worked out.</summary>
    public Task WhenIdle() => _idle?.Task ?? Task.CompletedTask;

    /// <summary>The needed depth for the line as it is now, or <c>null</c> without one.</summary>
    public CrossSectionNeed? Need => State.Line is { } line ? NeedFor(line.A, line.B) : null;

    /// <summary>Changes the typed values. They go when the section is closed.</summary>
    public void SetEdits(CrossSectionEdits edits)
    {
        ArgumentNullException.ThrowIfNull(edits);
        if (edits == Edits || !State.HasSection)
            return;
        Edits = edits;
        Request();
    }

    /// <summary>Goes to the nearest time with water-level data (D19), or <c>null</c> when there's none or it isn't needed.</summary>
    public DateTimeOffset? NearestDataTime =>
        Current is { Active: { IsOutsideWaterLevelTime: true } active, Section: { } section } && section.WaterLevelTimeRange() is { } range
            ? new DateTimeOffset(DateTime.SpecifyKind(active.Time.UtcDateTime < range.Start ? range.Start : range.End, DateTimeKind.Utc))
            : null;

    /// <summary>Moves the active map's view time to <see cref="NearestDataTime"/> (D12, D19).</summary>
    public void GoToNearestData()
    {
        if (NearestDataTime is { } time)
            _times.SetTime(null, time.UtcDateTime);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        OverDay.Dispose();
        State.Changed -= OnLineChanged;
        _catalog.Changed -= OnCatalogChanged;
        _sources.Changed -= OnSourcesChanged;
        _times.TimeChanged -= OnTimeChanged;
        _times.ActiveMapChanged -= OnInputsChanged;
        _routes.Routes.Changed -= OnInputsChanged;
        if (_mariner is not null)
            _mariner.Changed -= OnMarinerChanged;
        if (_timeFormat is not null)
            _timeFormat.TimeFormatChanged -= OnTimeFormatChanged;
        _cancel.Cancel();
        _idle?.TrySetResult();
    }

    private void OnLineChanged(object? sender, EventArgs e)
    {
        if (State.Line == _line)
        {
            if (!State.HasSection)
                Clear();
            return;
        }

        Invalidate();
    }

    private void OnCatalogChanged(object? sender, DatasetCatalogChangedEventArgs e) => _post(() =>
    {
        // The charts being read for the line arrive one by one. The section
        // takes them all when they are in, rather than starting again for each.
        if (e.Kind == DatasetCatalogChangeKind.UnreadChanged || _reading != _version)
            OnDatasetsChanged();
    });

    private void OnSourcesChanged(object? sender, EventArgs e) => _post(OnDatasetsChanged);

    private void OnDatasetsChanged()
    {
        if (_line is not null)
            Invalidate();
    }

    private void OnTimeChanged(object? sender, MapViewId? map) => _post(Request);

    private void OnInputsChanged(object? sender, EventArgs e) => _post(Request);

    private void OnMarinerChanged(MarinerSettings settings) => _post(Request);

    private void OnTimeFormatChanged(TimeFormat format) => _post(Request);

    // The line or the data changed: what's running is for something else.
    private void Invalidate()
    {
        _version++;
        _cancel.Cancel();
        _cancel = new CancellationTokenSource();
        _line = State.Line;
        _built = null;
        if (_line is null)
        {
            if (!State.HasSection)
                Clear();
            else
                MarkStale();
            return;
        }

        IsStale = Current is not null;
        Request();
    }

    private void MarkStale()
    {
        _dirty = false;
        IsStale = Current is not null;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Clear()
    {
        _dirty = false;
        Current = null;
        IsStale = false;
        Error = null;
        Edits = CrossSectionEdits.None;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Request()
    {
        if (_disposed || _line is null)
            return;
        _dirty = true;
        _idle ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_running)
            Start();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Start()
    {
        if (_line is not { } line)
            return;
        _dirty = false;
        _running = true;
        var active = _times.CurrentOf(null);
        var job = new Job(
            _version,
            line,
            _built,
            _unread,
            NeedFor(line.A, line.B),
            active,
            _times.Views.All.ToDictionary(v => v.Id, v => _times.CurrentOf(v.Id)),
            DayOf(active),
            _times.ActiveMap,
            _cancel.Token);
        if (job.Section is null)
            _reading = job.Version;
        _ = Task.Run(async () =>
        {
            CrossSectionSnapshot? snapshot = null;
            string? error = null;
            try
            {
                if (HoldHook is { } hold)
                    await hold(job.Token).ConfigureAwait(false);
                if (job.Section is null)
                    job = job with { Unread = await ReadLineAsync(job).ConfigureAwait(false) };
                snapshot = Compute(job, _catalog.Datasets);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                // A dataset that can't be read must not take the app down; the tab says so.
                error = ex.Message;
            }

            _post(() => Complete(job, snapshot, error));
        });
    }

    private void Complete(Job job, CrossSectionSnapshot? snapshot, string? error)
    {
        _running = false;
        if (_disposed)
            return;

        // A result for an older line, or from before the data changed, is dropped.
        if (job.Version == _version && _line is not null && (snapshot is not null || error is not null))
        {
            Error = error;
            Current = snapshot;
            _built = snapshot?.Section;
            _unread = snapshot?.Unread ?? [];
            IsStale = false;
        }

        if (_dirty && _line is not null)
        {
            Start();
        }
        else
        {
            _dirty = false;
            _idle?.TrySetResult();
            _idle = null;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    // Reads the charts on the line that no map has shown yet, and returns those it couldn't.
    private async Task<IReadOnlyList<string>> ReadLineAsync(Job job)
    {
        try
        {
            var reader = new CatalogAreaReader(_catalog);
            await reader.ReadWithStationsAsync(RouteReadArea.Along(job.Line.A, job.Line.B), _sources, job.Token).ConfigureAwait(false);
            return reader.Unread;
        }
        finally
        {
            // Behind the changes the reading made, and before the datasets are taken.
            _post(() =>
            {
                if (_reading == job.Version)
                    _reading = null;
            });
        }
    }

    private CrossSectionSnapshot Compute(Job job, IReadOnlyList<LoadedDataset> datasets)
    {
        job.Token.ThrowIfCancellationRequested();
        var section = job.Section ?? CrossSection.Build(job.Line.A, job.Line.B, _sources.Get(datasets), job.Token);
        var byTime = new Dictionary<DateTimeOffset, CrossSectionEvaluation>();
        var active = At(job.ActiveTime);
        var byMap = job.MapTimes.ToDictionary(m => m.Key, m => At(m.Value));
        job.Token.ThrowIfCancellationRequested();
        var (high, low) = Tides(section, job.Day);
        return new CrossSectionSnapshot(section, job.Need, active, byMap, high, low, job.Day, job.ActiveMap, DepthSpecs(section, datasets)) { Unread = job.Unread };

        CrossSectionEvaluation At(DateTimeOffset time)
        {
            job.Token.ThrowIfCancellationRequested();
            if (!byTime.TryGetValue(time, out var evaluation))
                byTime[time] = evaluation = section.Evaluate(time, job.Need.Needed);
            return evaluation;
        }
    }

    private static IReadOnlyList<string> DepthSpecs(CrossSection section, IReadOnlyList<LoadedDataset> datasets)
    {
        var ids = section.DepthDatasets.ToHashSet(StringComparer.Ordinal);
        return [.. datasets.Where(d => ids.Contains(d.Id.Value)).Select(d => d.Spec.Name).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>
    /// High and low water for a day at the line's deepest charted point (D13).
    /// Neither is given unless the data covers the whole day, so a part of a
    /// day never reads as its range.
    /// </summary>
    internal static (CrossSectionDayTide? High, CrossSectionDayTide? Low) Tides(CrossSection section, (DateTime Start, DateTime End) day)
    {
        if (section.DeepestSample is not { Depth: { } depth } deepest)
            return (null, null);

        var datum = depth.VerticalDatum;
        return (
            Tide(WaterLevelPeriodMaximum.Resolve(deepest.Series, day.Start, day.End, datum)),
            Tide(WaterLevelPeriodMinimum.Resolve(deepest.Series, day.Start, day.End, datum)));

        static CrossSectionDayTide? Tide(WaterLevelAtPoint level) =>
            level is { Status: WaterLevelStatus.Applied, Sample: { } sample }
                ? new CrossSectionDayTide(Length.FromMetres(sample.HeightMeters), new DateTimeOffset(DateTime.SpecifyKind(sample.StepTime, DateTimeKind.Utc)))
                : null;
    }

    // The calendar day in the user's Local or UTC setting (D13).
    private (DateTime Start, DateTime End) DayOf(DateTimeOffset time)
    {
        if (_timeFormat?.Current == TimeFormat.Utc)
        {
            var utc = time.UtcDateTime.Date;
            return (utc, utc.AddDays(1));
        }

        var local = DateTime.SpecifyKind(time.LocalDateTime.Date, DateTimeKind.Local);
        return (local.ToUniversalTime(), local.AddDays(1).ToUniversalTime());
    }

    /// <summary>The needed depth a line from <paramref name="a"/> to <paramref name="b"/> would have (D8).</summary>
    internal CrossSectionNeed NeedFor(GeoPosition a, GeoPosition b) => CrossSectionNeed.Resolve(
        a,
        b,
        _routes.Routes.ActiveRoute,
        (_mariner?.Current ?? new MarinerSettings()).SafetyDepth,
        Edits);

    private sealed record Job(
        int Version,
        (GeoPosition A, GeoPosition B) Line,
        CrossSection? Section,
        IReadOnlyList<string> Unread,
        CrossSectionNeed Need,
        DateTimeOffset ActiveTime,
        IReadOnlyDictionary<MapViewId, DateTimeOffset> MapTimes,
        (DateTime Start, DateTime End) Day,
        MapViewId? ActiveMap,
        CancellationToken Token);
}
