using EncDotNet.S100.DataModel;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Quantities;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

/// <summary>
/// External inputs read by <see cref="OwnShipLookAheadService"/>: own ship's
/// position and hull geometry, loaded chart/depth/water-level sources, vessel
/// draught/UKC settings, and the operational clock.
/// </summary>
internal sealed record OwnShipLookAheadEnvironment
{
    /// <summary>Own ship's live position and kinematics.</summary>
    public required IOwnShipPositionProvider Position { get; init; }

    /// <summary>Own ship's hull dimensions.</summary>
    public required IOwnShipVesselGeometryProvider Geometry { get; init; }

    /// <summary>Whether own ship is currently enabled. Safe to call on any thread.</summary>
    public required Func<bool> IsOwnShipOn { get; init; }

    /// <summary>Loaded chart, depth, and water-level sources. Safe to call on any thread.</summary>
    public required Func<RouteCheckSources> Charts { get; init; }

    /// <summary>Whether water levels with an undeclared vertical datum may be applied.</summary>
    public required Func<bool> ApplyUndeclaredDatum { get; init; }

    /// <summary>Own ship's deepest draught, or <see langword="null"/> when unconfigured.</summary>
    public required Func<Quantities.Depth?> Draft { get; init; }

    /// <summary>Fixed squat allowance when no speed-based squat estimate applies.</summary>
    public Func<Quantities.Depth> Squat { get; init; } = static () => Quantities.Depth.Zero;

    /// <summary>Optional speed-based squat estimate.</summary>
    public Func<SquatEstimate?> SquatEstimate { get; init; } = static () => null;

    /// <summary>Optional required UKC override; <see langword="null"/> uses <see cref="LiveUkcOptions"/> defaults.</summary>
    public Func<Quantities.Depth?> RequiredUkc { get; init; } = static () => null;

    /// <summary>Optional mariner safety contour depth.</summary>
    public required Func<Quantities.Depth?> SafetyContour { get; init; }

    /// <summary>Reads the persisted enabled flag.</summary>
    public required Func<bool> GetEnabled { get; init; }

    /// <summary>Persists changes to the enabled flag.</summary>
    public required Action<bool> SetEnabled { get; init; }

    /// <summary>Marshals <see cref="IOwnShipLookAhead.Changed"/> onto the UI thread.</summary>
    public required Action<Action> Post { get; init; }

    /// <summary>Operational clock driving evaluation cadence and water-level lookups.</summary>
    public required TimeProvider Time { get; init; }

    /// <summary>Logger for transient source read failures.</summary>
    public required ILogger<OwnShipLookAheadService> Logger { get; init; }

    /// <summary>Base live UKC evaluation and hysteresis options.</summary>
    public LiveUkcOptions Options { get; init; } = LiveUkcOptions.Default;
}

/// <summary>
/// Evaluates own ship's live under-keel clearance and forward chart look-ahead
/// corridor at 1 Hz off the UI thread using <see cref="LiveUkcMonitor"/> and
/// <see cref="ChartLookAheadEvaluator"/> (#2317).
/// </summary>
internal sealed class OwnShipLookAheadService : IOwnShipLookAhead, IDisposable
{
    /// <summary>Cadence at which own ship's UKC and look-ahead corridor are evaluated.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    private readonly OwnShipLookAheadEnvironment _environment;
    private readonly TimeProvider _time;
    private readonly LiveUkcOptions _baseOptions;
    private readonly LiveUkcMonitor _monitor;
    private readonly Lock _work = new();
    private readonly ITimer _timer;
    private readonly List<Action> _cleanup = [];
    private RouteCheckSources? _appliedCharts;
    private bool _appliedUndeclared;
    private volatile OwnShipLookAheadSnapshot _current;
    private volatile bool _disposed;

    /// <summary>Creates the service and starts 1 Hz evaluation when enabled and own ship is on.</summary>
    /// <param name="environment">Inputs read by the service.</param>
    public OwnShipLookAheadService(OwnShipLookAheadEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        _environment = environment;
        _time = environment.Time;
        _baseOptions = environment.Options;
        _appliedUndeclared = environment.ApplyUndeclaredDatum();
        _monitor = new LiveUkcMonitor(
            RouteCheckSources.Empty,
            _baseOptions with { ApplyUndeclaredWaterLevelDatum = _appliedUndeclared });

        var enabled = environment.GetEnabled();
        var ownShipOn = environment.IsOwnShipOn();
        _current = new OwnShipLookAheadSnapshot
        {
            IsEnabled = enabled,
            IsOwnShipOn = ownShipOn,
            SourceKind = ownShipOn ? environment.Position.Kind : null,
        };

        _timer = _time.CreateTimer(_ => EvaluateTick(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        if (enabled && ownShipOn)
        {
            _timer.Change(Interval, Interval);
        }
    }

    /// <inheritdoc />
    public OwnShipLookAheadSnapshot Current => _current;

    /// <inheritdoc />
    public bool IsEnabled
    {
        get => _environment.GetEnabled();
        set
        {
            if (_environment.GetEnabled() == value)
                return;
            _environment.SetEnabled(value);
            NotifyConfigurationChanged();
        }
    }

    /// <inheritdoc />
    public event EventHandler? Changed;

    /// <summary>
    /// Registers an unsubscribe callback executed during <see cref="Dispose"/>
    /// (used by DI wiring for settings and source subscriptions).
    /// </summary>
    internal void AddDisposal(Action cleanup)
    {
        ArgumentNullException.ThrowIfNull(cleanup);
        lock (_cleanup)
        {
            if (_disposed)
            {
                cleanup();
                return;
            }

            _cleanup.Add(cleanup);
        }
    }

    /// <summary>Wakes the background evaluation timer after a relevant setting or state change.</summary>
    public void NotifyConfigurationChanged()
    {
        if (_disposed)
            return;
        _timer.Change(TimeSpan.Zero, Interval);
    }

    /// <inheritdoc />
    public void EvaluateNow()
    {
        if (_disposed)
            return;

        bool changed;
        lock (_work)
        {
            changed = EvaluateCore();
        }

        if (changed)
            PostChanged();
    }

    /// <inheritdoc />
    public bool Acknowledge(LiveUkcAlertKey key)
    {
        if (_disposed)
            return false;

        bool acknowledged;
        lock (_work)
        {
            acknowledged = _monitor.Acknowledge(key, _time.GetUtcNow());
            if (acknowledged)
            {
                _current = _current with { ActiveAlerts = _monitor.CurrentAlerts };
            }
        }

        if (acknowledged)
            PostChanged();
        return acknowledged;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        Action[] cleanups;
        lock (_cleanup)
        {
            cleanups = [.. _cleanup];
            _cleanup.Clear();
        }

        foreach (var cleanup in cleanups)
            cleanup();

        _timer.Dispose();
        lock (_work)
        {
            _monitor.Clear();
        }
    }

    private void EvaluateTick()
    {
        if (_disposed || !_work.TryEnter())
            return;

        bool changed;
        try
        {
            changed = EvaluateCore();
        }
        finally
        {
            _work.Exit();
        }

        if (changed)
            PostChanged();
    }

    // Caller holds _work.
    private bool EvaluateCore()
    {
        if (_disposed)
            return false;

        var previous = _current;
        var isEnabled = _environment.GetEnabled();
        var isOwnShipOn = _environment.IsOwnShipOn();

        if (!isEnabled || !isOwnShipOn)
        {
            _monitor.Clear();
            _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            var nextOff = new OwnShipLookAheadSnapshot
            {
                IsEnabled = isEnabled,
                IsOwnShipOn = isOwnShipOn,
                Assessment = null,
                ActiveAlerts = [],
                SourceKind = isOwnShipOn ? _environment.Position.Kind : null,
            };
            _current = nextOff;
            return HasChanged(previous, nextOff);
        }

        try
        {
            var charts = _environment.Charts();
            if (!ReferenceEquals(charts, _appliedCharts))
            {
                _monitor.Sources = charts;
                _appliedCharts = charts;
            }

            var applyUndeclared = _environment.ApplyUndeclaredDatum();
            if (applyUndeclared != _appliedUndeclared)
            {
                _monitor.Options = _baseOptions with { ApplyUndeclaredWaterLevelDatum = applyUndeclared };
                _appliedUndeclared = applyUndeclared;
            }

            var now = _time.GetUtcNow();
            var fix = _environment.Position.Current;
            LiveUkcAssessment? assessment = null;

            if (fix is { IsStale: false })
            {
                var draft = _environment.Draft();
                var geometry = _environment.Geometry.Current;
                var reportedAt = fix.Timestamp > now ? fix.Timestamp : now;
                var vessel = new LiveUkcVessel
                {
                    Id = OwnShipSource.FeatureId,
                    Position = new GeoPosition(fix.Latitude, fix.Longitude),
                    ReportedAt = reportedAt,
                    Draft = draft is { TotalMetres: > 0 } ? draft : null,
                    Heading = fix.Heading,
                    CourseOverGround = fix.CourseOverGround,
                    SpeedOverGround = fix.SpeedOverGround,
                    TurnRateDegreesPerMinute = fix.RateOfTurnDegPerMin ?? 0,
                    BowOffset = geometry is not null ? Length.FromMetres(geometry.BowOffsetMetres) : Length.Zero,
                    Beam = geometry is not null ? Length.FromMetres(geometry.BeamMetres) : Length.Zero,
                    Length = geometry is not null ? Length.FromMetres(geometry.LengthMetres) : Length.Zero,
                    Squat = _environment.Squat(),
                    SquatEstimate = _environment.SquatEstimate(),
                    RequiredUkc = _environment.RequiredUkc(),
                    SafetyContour = _environment.SafetyContour(),
                };

                var batch = _monitor.Update(now, [vessel]);
                assessment = batch.Count > 0 ? batch[0] : null;
            }
            else
            {
                _monitor.Update(now, []);
            }

            var next = new OwnShipLookAheadSnapshot
            {
                IsEnabled = true,
                IsOwnShipOn = true,
                Assessment = assessment,
                ActiveAlerts = _monitor.CurrentAlerts,
                SourceKind = _environment.Position.Kind,
            };
            _current = next;
            _timer.Change(Interval, Interval);
            return HasChanged(previous, next);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A chart dataset can close while being read; the next 1 Hz tick picks up the current bundle.
            _environment.Logger.LogWarning(ex, "Own-ship live UKC look-ahead evaluation failed.");
            return false;
        }
    }

    private static bool HasChanged(OwnShipLookAheadSnapshot previous, OwnShipLookAheadSnapshot next) =>
        previous.IsEnabled != next.IsEnabled
        || previous.IsOwnShipOn != next.IsOwnShipOn
        || previous.SourceKind != next.SourceKind
        || !ReferenceEquals(previous.Assessment, next.Assessment)
        || !ReferenceEquals(previous.ActiveAlerts, next.ActiveAlerts);

    private void PostChanged()
    {
        if (_disposed)
            return;
        _environment.Post(() =>
        {
            if (!_disposed)
                Changed?.Invoke(this, EventArgs.Empty);
        });
    }
}
