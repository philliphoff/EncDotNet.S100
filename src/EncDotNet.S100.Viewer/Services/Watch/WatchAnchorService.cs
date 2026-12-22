using EncDotNet.S100.Datasets.Pipelines.Watch;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

namespace EncDotNet.S100.Viewer.Services.Watch;

/// <summary>A vessel at anchor, with whose it is now.</summary>
/// <param name="Vessel">The vessel, its swing circle and what's charted there.</param>
/// <param name="Location">The area and sector it's in: the operator's, when it's in several.</param>
/// <param name="IsMine">Whether it's in the operator's sectors, so it counts.</param>
internal sealed record WatchAnchor(AnchoredVessel Vessel, WatchLocation Location, bool IsMine)
{
    /// <summary>The sector or, outside every sector, the area.</summary>
    public string Place => Location.Sector?.Name ?? Location.Area.Name;
}

/// <summary>The vessels at anchor in the watch areas at one moment; replaced, never changed.</summary>
internal sealed class WatchAnchors
{
    /// <summary>Nothing watched.</summary>
    public static WatchAnchors None { get; } = new();

    /// <summary>The areas watched; empty when there are none or no AIS layer to watch them with.</summary>
    public WatchAreaSet Areas { get; init; } = WatchAreaSet.Empty;

    /// <summary>The vessels at anchor, in every sector.</summary>
    public IReadOnlyList<WatchAnchor> Vessels { get; init; } = [];
}

/// <summary>
/// Looks for vessels at anchor in the watch areas once a second, off the UI
/// thread, with the library's <see cref="AnchorWatch"/> (shore watch design
/// note P5). The anchorages, fairways and berths come from the loaded charts,
/// read in the background. What the user does about an alert is
/// <see cref="ITrafficAlertService"/>'s. Nothing survives a restart.
/// </summary>
internal sealed class WatchAnchorService : IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    private readonly AisLayerSession _session;
    private readonly WatchAreaState _areas;
    private readonly Func<ChartWatchFeatureSource> _charts;
    private readonly TimeProvider _time;
    private readonly Action<Action> _background;
    private readonly Action<Action> _post;
    private readonly AnchorWatch _watch = new(WatchAreaSet.Empty);
    private readonly Lock _gate = new();
    private readonly ITimer _timer;
    private (ChartWatchFeatureSource Charts, WatchAreaSet Areas)? _grounds;
    private AggregatedAisFeatureSource? _source;
    private volatile WatchAnchors _current = WatchAnchors.None;
    private volatile bool _disposed;

    /// <summary>Creates the service and starts it.</summary>
    /// <param name="session">The loaded AIS layer.</param>
    /// <param name="areas">The watch areas.</param>
    /// <param name="charts">The loaded charts' watch features now; the same source while the charts are.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="background">Runs an action off the UI thread; reading a chart's features can take seconds.</param>
    /// <param name="post">Runs an action on the UI thread.</param>
    public WatchAnchorService(
        AisLayerSession session,
        WatchAreaState areas,
        Func<ChartWatchFeatureSource> charts,
        TimeProvider timeProvider,
        Action<Action> background,
        Action<Action> post)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(areas);
        ArgumentNullException.ThrowIfNull(charts);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(background);
        ArgumentNullException.ThrowIfNull(post);
        _session = session;
        _areas = areas;
        _charts = charts;
        _time = timeProvider;
        _background = background;
        _post = post;
        _session.CurrentChanged += OnInputChanged;
        _areas.Changed += OnInputChanged;
        Evaluate();
        _timer = timeProvider.CreateTimer(_ => Evaluate(skipIfBusy: true), null, Interval, Interval);
    }

    /// <summary>The vessels at anchor now. Safe to read from any thread.</summary>
    public WatchAnchors Current => _current;

    /// <summary>Raised after <see cref="Current"/> is replaced, on the UI thread.</summary>
    public event EventHandler? Changed;

    /// <summary>Sets the radius of a vessel's swing circle until it weighs anchor.</summary>
    /// <param name="id">The vessel.</param>
    /// <param name="radius">The radius, or <see langword="null"/> for its length plus the allowance again.</param>
    public void SetSwingRadius(TargetId id, Length? radius)
    {
        if (_watch.SetSwingRadius(id, radius))
            Evaluate();
    }

    /// <summary>Moves a vessel's swing circle to where it is now.</summary>
    /// <param name="id">The vessel.</param>
    public void MoveCircleToVessel(TargetId id)
    {
        if (_watch.MoveAnchorToVessel(id))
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
            if (before.Vessels.Count == 0 && _current.Vessels.Count == 0 && ReferenceEquals(before.Areas, _current.Areas))
                return;
        }
        finally
        {
            _gate.Exit();
        }

        _post(() =>
        {
            if (!_disposed)
                Changed?.Invoke(this, EventArgs.Empty);
        });
    }

    private WatchAnchors Look()
    {
        var areas = _areas.Current;
        var source = _session.Current;
        if (!ReferenceEquals(source, _source))
        {
            _source = source;
            _watch.Clear();
        }

        _watch.Areas = areas.Areas;
        if (source is null)
            return WatchAnchors.None;

        // Without areas the vessels are still followed, so an area drawn later knows how long they have been there.
        var anchored = _watch.Update(_time.GetUtcNow(), [.. source.GetReportedVessels().Select(v => v.ToAnchorWatchVessel())]);
        if (areas.IsEmpty)
            return WatchAnchors.None;

        ReadGrounds(areas.Areas);
        return new WatchAnchors
        {
            Areas = areas.Areas,
            Vessels = [.. anchored.Select(v =>
            {
                var isMine = v.Locations.Any(areas.MySectors.IsOperators);
                return new WatchAnchor(v, isMine ? v.Locations.First(areas.MySectors.IsOperators) : v.Locations[0], isMine);
            })],
        };
    }

    private void ReadGrounds(WatchAreaSet areas)
    {
        var charts = _charts();
        if (_grounds is { } asked && ReferenceEquals(asked.Charts, charts) && ReferenceEquals(asked.Areas, areas))
            return;
        _grounds = (charts, areas);
        _background(() =>
        {
            var grounds = charts.GetAnchorGrounds(areas);
            lock (_gate)
            {
                // Otherwise charts opened since have newer ones on the way.
                if (_grounds is { } latest && ReferenceEquals(latest.Charts, charts) && ReferenceEquals(latest.Areas, areas))
                    _watch.Grounds = grounds;
            }
        });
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
