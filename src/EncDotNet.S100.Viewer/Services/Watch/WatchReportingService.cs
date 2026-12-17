using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

namespace EncDotNet.S100.Viewer.Services.Watch;

/// <summary>A report item, with whose it is now.</summary>
/// <param name="Item">The item.</param>
/// <param name="VesselName">The vessel's name as last heard, or <see langword="null"/> when it never sent one.</param>
/// <param name="Place">The sector it was crossed in or, outside every sector, the area.</param>
/// <param name="IsMine">Whether it's in the operator's sectors, so it counts.</param>
internal sealed record WatchReport(ReportItem Item, string? VesselName, string Place, bool IsMine)
{
    /// <summary>Whether it's overdue.</summary>
    public bool IsOverdue => Item.State == ReportItemState.Overdue;

    /// <summary>Whether it counts on the badge, the tab and the TRAFFIC cell: overdue, in the operator's sectors.</summary>
    public bool Counts => IsMine && IsOverdue;
}

/// <summary>The reports of the watch areas at one moment; replaced, never changed.</summary>
internal sealed class WatchReports
{
    /// <summary>No reports.</summary>
    public static WatchReports None { get; } = new([]);

    /// <summary>Creates the reports.</summary>
    /// <param name="reports">The reports, oldest first.</param>
    public WatchReports(IReadOnlyList<WatchReport> reports)
    {
        Reports = reports;
        OverdueCount = reports.Count(r => r.Counts);
    }

    /// <summary>The reports of the areas watched, open and answered, oldest first.</summary>
    public IReadOnlyList<WatchReport> Reports { get; }

    /// <summary>How many are overdue in the operator's sectors.</summary>
    public int OverdueCount { get; }
}

/// <summary>The reports of the watch areas, for the badge, the TRAFFIC cell and the map.</summary>
internal interface IWatchReports
{
    /// <summary>The reports now.</summary>
    WatchReports Current { get; }

    /// <summary>Raised after <see cref="Current"/> is replaced, on the UI thread.</summary>
    event EventHandler? Changed;
}

/// <summary>
/// Looks for vessels crossing the watch areas' reporting lines once a second,
/// off the UI thread, with the library's <see cref="ReportingMonitor"/>, and
/// keeps the session's traffic log (shore watch design note P4). Neither
/// survives a restart.
/// </summary>
internal sealed class WatchReportingService : IWatchReports, IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    private readonly AisLayerSession _session;
    private readonly WatchAreaState _areas;
    private readonly TimeProvider _time;
    private readonly Action<Action> _post;
    private readonly ReportingMonitor _monitor = new();
    private readonly Lock _gate = new();
    private readonly ITimer _timer;
    private Dictionary<TargetId, string?> _names = [];
    private AggregatedAisFeatureSource? _source;
    private volatile WatchReports _current = WatchReports.None;
    private volatile bool _disposed;

    /// <summary>Creates the service and starts it.</summary>
    /// <param name="session">The loaded AIS layer.</param>
    /// <param name="areas">The watch areas, with their reporting lines.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="post">Runs an action on the UI thread.</param>
    public WatchReportingService(AisLayerSession session, WatchAreaState areas, TimeProvider timeProvider, Action<Action> post)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(areas);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(post);
        _session = session;
        _areas = areas;
        _time = timeProvider;
        _post = post;
        _session.CurrentChanged += OnInputChanged;
        _areas.Changed += OnInputChanged;
        Evaluate();
        _timer = timeProvider.CreateTimer(_ => Evaluate(skipIfBusy: true), null, Interval, Interval);
    }

    /// <inheritdoc />
    public WatchReports Current => _current;

    /// <summary>The session's crossings, area entries and exits, and answers.</summary>
    public TrafficLog Log => _monitor.Log;

    /// <inheritdoc />
    public event EventHandler? Changed;

    /// <summary>Records the operator's answer to a report. An answered one can be answered again, to correct it.</summary>
    /// <param name="itemId">The item's id.</param>
    /// <param name="answer">The answer.</param>
    public void Answer(string itemId, ReportAnswer answer)
    {
        if (_monitor.Answer(itemId, answer, _time.GetUtcNow()) is not null)
            Evaluate();
    }

    private void OnInputChanged(object? sender, EventArgs e) => Evaluate();

    private void Evaluate(bool skipIfBusy = false)
    {
        // With many vessels a look can take longer than the interval; the next tick catches up.
        if (!skipIfBusy)
            _gate.Enter();
        else if (!_gate.TryEnter())
            return;
        try
        {
            if (_disposed)
                return;
            var logged = _monitor.Log.Count;
            var next = Look();
            if (logged != _monitor.Log.Count || !next.Reports.SequenceEqual(_current.Reports))
                _current = next;
            // While one waits, how long it has waited changes.
            else if (!next.Reports.Any(r => r.Item.IsOpen))
                return;
        }
        finally
        {
            _gate.Exit();
        }

        _post(() => Changed?.Invoke(this, EventArgs.Empty));
    }

    private WatchReports Look()
    {
        var areas = _areas.Current;

        // Ticking a sector makes a new set of the same areas. Giving it to the
        // monitor would make it miss the crossings of that moment.
        if (!_monitor.Areas.Areas.SequenceEqual(areas.Areas.Areas))
            _monitor.Areas = areas.Areas;

        var now = _time.GetUtcNow();
        Observe(areas.IsEmpty ? null : _session.Current);
        _monitor.Update(now);
        if (areas.IsEmpty)
            return WatchReports.None;

        var reports = new List<WatchReport>();
        foreach (var item in _monitor.Items)
        {
            // An area no longer watched takes its reports along; the log keeps them.
            if (areas.Find(item.Area.Id) is not { Area: var area })
                continue;

            // A line across an area's edge can be crossed just outside the sector it belongs to.
            var sector = item.Sector is { } crossed ? area.FindSector(crossed.Id) : area.SectorAt(item.Line.Midpoint);
            reports.Add(new WatchReport(
                item,
                _names.GetValueOrDefault(item.Vessel.Id) ?? item.Vessel.Name,
                sector?.Name ?? area.Name,
                areas.MySectors.IsOperators(new WatchLocation(area, sector))));
        }

        return new WatchReports(reports);
    }

    private void Observe(AggregatedAisFeatureSource? source)
    {
        var replaced = !ReferenceEquals(source, _source);
        _source = source;
        var vessels = source?.GetReportedVessels() ?? [];
        var names = new Dictionary<TargetId, string?>(vessels.Count);
        foreach (var vessel in vessels)
            names[vessel.Vessel.Id] = vessel.Vessel.Name;
        foreach (var known in _names.Keys)
        {
            // Where a lost vessel went in the meantime isn't known.
            if (replaced || !names.ContainsKey(known))
                _monitor.Forget(known);
        }

        _names = names;
        foreach (var vessel in vessels)
            _monitor.Observe(vessel.Vessel, vessel.Position, vessel.ReportedAt);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        _timer.Dispose();
        _session.CurrentChanged -= OnInputChanged;
        _areas.Changed -= OnInputChanged;
    }
}
