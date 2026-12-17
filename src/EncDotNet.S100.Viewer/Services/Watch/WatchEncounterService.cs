using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

namespace EncDotNet.S100.Viewer.Services.Watch;

/// <summary>What the watch areas hold at one moment; replaced, never changed.</summary>
internal sealed class WatchTraffic
{
    /// <summary>Nothing watched.</summary>
    public static WatchTraffic None { get; } = new();

    /// <summary>Whether there are areas and an AIS layer to watch them with.</summary>
    public bool IsWatching { get; init; }

    /// <summary>The areas watched.</summary>
    public WatchAreaSet Areas { get; init; } = WatchAreaSet.Empty;

    /// <summary>The operator's sectors.</summary>
    public WatchSectorSelection MySectors { get; init; } = WatchSectorSelection.None;

    /// <summary>The pairs that alert, in every sector.</summary>
    public IReadOnlyList<AreaEncounter> Encounters { get; init; } = [];

    /// <summary>The pairs within limits that don't alert: service craft, and those the user ignored.</summary>
    public IReadOnlyList<AreaEncounter> Quiet { get; init; } = [];

    /// <summary>Every pair the user ignored, within limits or not.</summary>
    public IReadOnlyList<IgnoredPair> Ignored { get; init; } = [];

    /// <summary>The vessels of <see cref="Encounters"/> that are in the operator's sectors.</summary>
    public IReadOnlySet<TargetId> InMySectors { get; init; } = new HashSet<TargetId>();

    /// <summary>How many moving vessels are in the operator's sectors.</summary>
    public int MovingInMySectors { get; init; }

    /// <summary>Whether a pair is quiet.</summary>
    /// <param name="pair">The pair.</param>
    public bool IsQuiet(TargetPair pair) => Quiet.Any(q => q.Pair == pair) || Ignored.Any(i => i.Pair == pair);

    /// <summary>Whether a vessel of an encounter is in the operator's sectors.</summary>
    /// <param name="id">The vessel.</param>
    public bool IsInMySectors(TargetId id) => InMySectors.Contains(id);
}

/// <summary>
/// Looks for close approaches between vessels in the watch areas once a
/// second, off the UI thread, with the library's
/// <see cref="AreaEncounterMonitor"/>. What the user does about them is
/// <see cref="ITrafficAlertService"/>'s.
/// </summary>
internal sealed class WatchEncounterService : IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    private readonly AisLayerSession _session;
    private readonly WatchAreaState _areas;
    private readonly TimeProvider _time;
    private readonly AreaEncounterMonitor _monitor = new(WatchAreaSet.Empty);
    private readonly Lock _gate = new();
    private readonly ITimer _timer;
    private HashSet<TargetId> _known = [];
    private AggregatedAisFeatureSource? _source;
    private volatile WatchTraffic _current = WatchTraffic.None;
    private volatile bool _disposed;

    /// <summary>Creates the service and starts it.</summary>
    /// <param name="session">The loaded AIS layer.</param>
    /// <param name="areas">The watch areas.</param>
    /// <param name="timeProvider">The clock.</param>
    public WatchEncounterService(AisLayerSession session, WatchAreaState areas, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(areas);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _session = session;
        _areas = areas;
        _time = timeProvider;
        _session.CurrentChanged += OnInputChanged;
        _areas.Changed += OnInputChanged;
        Evaluate();
        _timer = timeProvider.CreateTimer(_ => Evaluate(skipIfBusy: true), null, Interval, Interval);
    }

    /// <summary>The encounters now. Safe to read from any thread.</summary>
    public WatchTraffic Current => _current;

    /// <summary>Raised after <see cref="Current"/> is replaced, on any thread.</summary>
    public event EventHandler? Changed;

    /// <summary>Ignores a pair until either vessel leaves the area or a time has passed.</summary>
    /// <param name="pair">The pair.</param>
    /// <param name="duration">How long for, or <see langword="null"/> until a vessel leaves the area.</param>
    public void Ignore(TargetPair pair, TimeSpan? duration)
    {
        if (_monitor.IgnorePair(pair, _time.GetUtcNow(), duration))
            Evaluate();
    }

    /// <summary>Stops ignoring a pair.</summary>
    /// <param name="pair">The pair.</param>
    public void Unignore(TargetPair pair)
    {
        if (_monitor.UnignorePair(pair))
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
            var before = _current;
            _current = Look();
            if (!before.IsWatching && !_current.IsWatching)
                return;
        }
        finally
        {
            _gate.Exit();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private WatchTraffic Look()
    {
        var areas = _areas.Current;
        var source = _session.Current;
        if (!ReferenceEquals(source, _source) || areas.IsEmpty)
        {
            _source = source;
            _known = [];
            _monitor.Clear();
        }

        if (source is null || areas.IsEmpty)
            return WatchTraffic.None;

        _monitor.Areas = areas.Areas;
        _monitor.Options = new AreaEncounterOptions
        {
            QuietServicePairs = areas.QuietServicePairs,
            KinematicsOptions = source.Tracker.Options,
        };

        var now = _time.GetUtcNow();
        var vessels = source.GetWatchVessels(now);
        var ids = vessels.Select(v => v.Id).ToHashSet();
        foreach (var gone in _known.Where(id => !ids.Contains(id)))
            _monitor.Remove(gone);
        _known = ids;

        var found = _monitor.Update(now, vessels).ToLookup(e => e.Quiet == AreaEncounterQuiet.None);
        AreaEncounter[] alerting = [.. found[true].Where(e => e.IsAlerting)];
        var close = alerting.SelectMany(e => new[] { e.Pair.First, e.Pair.Second }).ToHashSet();
        var mine = new HashSet<TargetId>();
        var moving = 0;
        foreach (var vessel in vessels)
        {
            if ((vessel.IsStationary && !close.Contains(vessel.Id))
                || !areas.Areas.IsOperators(vessel.Participant.Position, areas.MySectors))
            {
                continue;
            }

            if (!vessel.IsStationary)
                moving++;
            if (close.Contains(vessel.Id))
                mine.Add(vessel.Id);
        }

        return new WatchTraffic
        {
            IsWatching = true,
            Areas = areas.Areas,
            MySectors = areas.MySectors,
            Encounters = alerting,
            Quiet = [.. found[false]],
            Ignored = _monitor.IgnoredPairs,
            InMySectors = mine,
            MovingInMySectors = moving,
        };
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
