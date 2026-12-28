using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Sonar;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Services.InputSets;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Viewer.Services.Sonar;

/// <summary>What <see cref="SonarService"/> reads: own ship, the charts and the clock.</summary>
internal sealed record SonarEnvironment
{
    /// <summary>Own ship's position and heading.</summary>
    public required IOwnShipPositionProvider Position { get; init; }

    /// <summary>Own ship's dimensions.</summary>
    public required IOwnShipVesselGeometryProvider Geometry { get; init; }

    /// <summary>Whether own ship is shown. Called on any thread.</summary>
    public required Func<bool> IsOwnShipOn { get; init; }

    /// <summary>The loaded charts' depths and water levels; the same object until they change. Called on any thread.</summary>
    public required Func<RouteCheckSources> Charts { get; init; }

    /// <summary>Whether a water level with no declared datum is applied anyway. Called on any thread.</summary>
    public required Func<bool> ApplyUndeclaredDatum { get; init; }

    /// <summary>Makes the source of a live input, or gives <see langword="null"/> when its address isn't understood.
    /// Throws <see cref="InvalidOperationException"/>, with the reason for the user, when it can't be used.</summary>
    public required Func<SonarInput, ISonarSource?> OpenSource { get; init; }

    /// <summary>Gives a value that changes when an open input must be opened again. Called on any thread.</summary>
    public required Func<SonarInput, object?> SourceVersion { get; init; }

    /// <summary>The clock.</summary>
    public required TimeProvider Time { get; init; }

    /// <summary>Receives input failures.</summary>
    public required ILogger<SonarService> Logger { get; init; }
}

/// <summary>
/// Runs the forward-looking sonar: takes pings from every input that's on, or
/// makes them up once a second for the simulator, gathers them in one swath,
/// and checks the water ahead of own ship after each look. It all happens off
/// the UI thread.
/// </summary>
/// <remarks>
/// The sonar never changes the chart's depths. The swath, the look-ahead and
/// <see cref="ReadAt"/> are always shown beside the charted depth.
/// </remarks>
internal sealed class SonarService : ISonarDepths, IInputSetHost, IDisposable
{
    /// <summary>How often the simulator pings and the water ahead is checked.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    /// <summary>With no ping for this long, a sonar is taken to have stopped.</summary>
    public static readonly TimeSpan PingTimeout = TimeSpan.FromSeconds(10);

    /// <summary>How far ahead of the transducer a simulated shoal is put, in metres.</summary>
    public const double SimulatedShoalDistance = 110;

    private const double SimulatedShoalRadius = 20;

    // The charted depths of a difference map follow the tide at this pace.
    private static readonly TimeSpan ReferenceLifetime = TimeSpan.FromMinutes(5);

    private readonly SonarState _state;
    private readonly SonarEnvironment _environment;
    private readonly Lock _work = new();
    private readonly Lock _shoalGate = new();
    private readonly ITimer _timer;
    private readonly List<SimulatedSonarHazard> _shoals = [];
    private readonly List<SonarInputRun> _runs = [];
    private Task _ending = Task.CompletedTask;
    private SonarConfiguration? _applied;
    private bool _appliedUndeclared;
    private int? _appliedDatum;
    private DynamicVesselGeometry? _appliedGeometry;
    private RouteCheckSources? _charts;
    private IWaterLevelSource? _waterLevel;
    private TimeSpan _appliedTimeOffset;
    private volatile ForwardSonarSource? _source;
    private ForwardSonarSimulator? _simulator;
    private IReadOnlyList<SimulatedSonarHazard> _simulatedShoals = [];
    private volatile LookAheadEvaluator? _evaluator;
    private DateTimeOffset _referencesReadAt;
    private OwnShipPoses? _poses;
    private volatile SonarSnapshot _current;
    private volatile bool _clearRequested;
    private volatile bool _disposed;

    /// <summary>Creates the service, and starts the sonar if it was left on.</summary>
    /// <param name="state">The sonar's set-up.</param>
    /// <param name="environment">What it reads.</param>
    public SonarService(SonarState state, SonarEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(environment);
        _state = state;
        _environment = environment;
        _timer = environment.Time.CreateTimer(_ => Look(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _current = SwitchedOff(state.InUse);
        _state.InUseChanged += OnStateChanged;
        if (_state.InUse.IsOn)
            _timer.Change(Interval, Interval);
    }

    /// <summary>The swath, for the maps. Always the same object.</summary>
    public LiveSonarCoverage Coverage { get; } = new();

    /// <summary>What the sonar holds now. Safe to read from any thread.</summary>
    public SonarSnapshot Current => _current;

    /// <inheritdoc />
    public DynamicSourceKind SourceKind => _state.InUse.SourceKind;

    /// <inheritdoc cref="ISonarDepths.Changed" />
    public event EventHandler? Changed;

    /// <inheritdoc />
    public LiveDepthReading? ReadAt(GeoPosition position) =>
        _state.InUse.IsOn ? _evaluator?.ReadAt(position, _environment.Time.GetUtcNow()) : null;

    /// <summary>
    /// Puts an uncharted shoal ahead of own ship in the simulated seabed,
    /// shallow enough to raise an alert.
    /// </summary>
    /// <returns>Whether there was a position to put it ahead of.</returns>
    public bool AddSimulatedShoal()
    {
        var configuration = _state.InUse;
        if (!configuration.IsOn || Simulator(configuration) is not { } simulator || !_environment.IsOwnShipOn() || Fix() is not { } fix)
            return false;
        var bow = _environment.Geometry.Current?.BowOffsetMetres ?? 0;
        var at = Wgs84Geodesy.GeodesicDestination(
            fix.Position, fix.Heading.TotalDegrees, bow - simulator.TransducerAftOfBow + SimulatedShoalDistance);

        // Shoals are in the charts' depths; the sonar sees them with the water level on top.
        var water = Water(_environment.Charts().WaterLevel, _environment.Time.GetUtcNow())?.Sample(at)?.HeightMeters ?? 0;
        var depth = configuration.Draught + (0.25 * configuration.RequiredUkc) - water;
        lock (_shoalGate)
        {
            _shoals.Add(new SimulatedSonarHazard(at, SimulatedShoalRadius, (float)depth));
        }

        Wake();
        return true;
    }

    /// <summary>Takes the simulated shoals away and clears the swath that showed them.</summary>
    public void ClearSimulatedShoals()
    {
        lock (_shoalGate)
        {
            _shoals.Clear();
        }

        ClearSwath();
    }

    /// <summary>Forgets every sounding taken so far.</summary>
    public void ClearSwath()
    {
        // The next look clears it: one may be running now, and the UI thread mustn't wait for it.
        _clearRequested = true;
        Wake();
    }

    /// <inheritdoc />
    Task IInputSetHost.HoldAsync(InputSet set) => UseAsync(set, isConnected: false);

    /// <inheritdoc />
    Task IInputSetHost.ConnectAsync(InputSet set) => UseAsync(set, isConnected: true);

    /// <inheritdoc />
    Task IInputSetHost.ReleaseAsync(InputSet set) => UseAsync(set, isConnected: false);

    /// <inheritdoc />
    void IInputSetHost.Resume() => _state.UseSet(null, isConnected: false);

    // Completes when the inputs that are no longer used have ended, not at some later look.
    private async Task UseAsync(InputSet set, bool isConnected)
    {
        _state.UseSet(set, isConnected);
        await Task.Run(() =>
        {
            lock (_work)
            {
                LookOnce();

                // A look that failed, as when a chart closes, may have left some running.
                if (_runs.FindAll(run => !_state.InUse.InputsOn.Any(i => i.SoundsLike(run.Input))) is { Count: > 0 } left)
                {
                    left.ForEach(End);
                    _applied = null;
                }

                return _ending;
            }
        }).ConfigureAwait(false);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _state.InUseChanged -= OnStateChanged;
        _timer.Dispose();
        lock (_work)
        {
            Stop();
        }
    }

    private static SonarSnapshot SwitchedOff(SonarConfiguration configuration) => new(configuration, SonarStatus.Off)
    {
        Inputs = [.. configuration.Inputs.Select(static i => new SonarInputStatus(i, i.IsOn ? SonarInputState.Ready : SonarInputState.Off))],
    };

    private void OnStateChanged(object? sender, EventArgs e) => Wake();

    private void Wake()
    {
        if (!_disposed)
            _timer.Change(TimeSpan.Zero, Interval);
    }

    // One look: apply any change, ping, and check the water ahead.
    private void Look()
    {
        // A look at dense charts can take longer than the interval; the next one catches up.
        if (!_work.TryEnter())
            return;
        try
        {
            LookOnce();
        }
        finally
        {
            _work.Exit();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    // The caller holds _work.
    private void LookOnce()
    {
        try
        {
            if (_disposed)
                return;
            var configuration = _state.InUse;
            if (!configuration.IsOn)
            {
                Stop();
                _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

                // Switched on again while this look was stopping it.
                if (_state.InUse.IsOn)
                    Wake();
                _current = SwitchedOff(configuration);
            }
            else
            {
                Apply(configuration);
                if (_clearRequested)
                {
                    _clearRequested = false;
                    _source?.Clear();
                }

                _current = Sound(configuration);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A dataset can close while it's being read; the next look has the new ones.
            _environment.Logger.LogWarning(ex, "The sonar look failed.");
            _current = new SonarSnapshot(_state.InUse, SonarStatus.Failed);
        }
    }

    private SonarSnapshot Sound(SonarConfiguration configuration)
    {
        var now = _environment.Time.GetUtcNow();
        var fix = Fix();
        var status = !configuration.InputsOn.Any() ? SonarStatus.NoInput

            // A recording has its own positions.
            : configuration.HasRecordedPositions ? SonarStatus.Running
            : !_environment.IsOwnShipOn() ? SonarStatus.OwnShipOff
            : fix is null ? SonarStatus.NoPosition
            : SonarStatus.Running;

        if (status == SonarStatus.Running && fix is { } here && _simulator is { } simulator && _source is { } swath)
        {
            var ping = simulator.GeneratePing(new SonarVesselPose(here.Position, here.Heading, now) { SpeedOverGround = here.Speed });
            if (ping.Returns.Count == 0)
                status = SonarStatus.NoCharts;
            swath.IngestPing(ping);
        }

        var inputs = StatusOfInputs(configuration, status, now);
        if (status == SonarStatus.Running && _simulator is null)
            status = Overall(inputs);

        // A quiet sonar loses its sector; what it saw ages in the swath.
        foreach (var quiet in inputs.Where(static i => i.State != SonarInputState.Receiving))
            _source?.ClearFeatures(quiet.Input.Id);

        LookAheadReport? report = null;
        if (status == SonarStatus.Running && !configuration.HasRecordedPositions && fix is { } at && _evaluator is { } evaluator)
        {
            var geometry = _environment.Geometry.Current;
            report = evaluator.Evaluate(
                new LookAheadVessel(at.Position, at.Heading, Quantities.Depth.FromMetres(configuration.Draught))
                {
                    CourseOverGround = at.Course,
                    SpeedOverGround = at.Speed,
                    TurnRateDegreesPerMinute = at.TurnRate,
                    BowOffset = Length.FromMetres(geometry?.BowOffsetMetres ?? 0),
                    Beam = Length.FromMetres(geometry?.BeamMetres ?? 0),
                    RequiredUkc = Quantities.Depth.FromMetres(configuration.RequiredUkc),
                },
                now);
        }

        var metadata = Coverage.Metadata;
        return new SonarSnapshot(configuration, status)
        {
            Inputs = inputs,
            Report = report,
            VerticalReference = metadata.VerticalReference,
            VerticalDatum = metadata.VerticalDatumCode,
            Features = status == SonarStatus.Running ? _source?.CurrentFeatures ?? [] : [],
            LastPing = _source?.LastPose?.TimestampUtc,
            TimeOffset = _appliedTimeOffset,
            WaterLevel = _source?.LastWaterLevelResolution,
            SimulatedShoals = _simulator is null ? 0 : _simulatedShoals.Count,
        };
    }

    private List<SonarInputStatus> StatusOfInputs(SonarConfiguration configuration, SonarStatus status, DateTimeOffset now) =>
    [
        .. configuration.Inputs.Select(input =>
            !input.IsOn ? new SonarInputStatus(input, SonarInputState.Off)
            : input.Kind == SonarInputKind.Simulator
                ? new SonarInputStatus(
                    input, status == SonarStatus.Running ? SonarInputState.Receiving : SonarInputState.Waiting, LastPing: _source?.LastPose?.TimestampUtc)
            : _runs.Find(r => r.Input.Id == input.Id) is { } run ? run.StatusAt(now) with { Input = input }
            : new SonarInputStatus(input, SonarInputState.Connecting)),
    ];

    // Any sonar that works is enough; all must have failed for the sonar to have failed.
    private static SonarStatus Overall(List<SonarInputStatus> inputs)
    {
        var used = inputs.FindAll(static i => i.Input.IsOn);
        return used.Exists(static i => i.State == SonarInputState.Receiving) ? SonarStatus.Running
            : used.TrueForAll(static i => i.State == SonarInputState.Failed) ? SonarStatus.InputFailed
            : used.Exists(static i => i.State == SonarInputState.Finished) ? SonarStatus.Finished
            : used.Exists(static i => i.State == SonarInputState.NotPlaced) ? SonarStatus.NotPlaced
            : SonarStatus.WaitingForPings;
    }

    private void Apply(SonarConfiguration configuration)
    {
        var charts = _environment.Charts();
        var geometry = _environment.Geometry.Current;
        var undeclared = _environment.ApplyUndeclaredDatum();
        var before = _applied;
        var kind = configuration.SourceKind;
        var simulatorInput = Simulator(configuration);

        // Depths are reduced to the datum of the chart the soundings are on; where that isn't known, to the last one.
        var place = configuration.HasRecordedPositions ? _source?.LastPose?.Position : Fix()?.Position;
        var datum = configuration.Vertical == SonarVerticalReductionMode.ReduceToChartDatum
            ? (place is { } at ? charts.Depth?.Sample(at)?.VerticalDatum : null) ?? _appliedDatum
            : null;

        // Soundings can't be taken out of the swath one input at a time, and those from
        // another place on the hull or on another reference can't be mixed.
        var ended = _runs.FindAll(run => !configuration.InputsOn.Any(i => i.SoundsLike(run.Input))
            || run.Offsets != run.Input.Offsets(geometry)
            || !Equals(run.Version, run.Input.Kind == SonarInputKind.Recording ? null : _environment.SourceVersion(run.Input)));
        var newSonar = _source is null || before is null
            || ended.Count > 0
            || before.SourceKind != kind
            || Simulator(before)?.Offsets(_appliedGeometry) != simulatorInput?.Offsets(geometry)
            || before.Vertical != configuration.Vertical
            || datum != _appliedDatum
            || undeclared != _appliedUndeclared;
        ended.ForEach(End);

        // The depths of a recording were measured with the water level at that time.
        var timeOffset = _runs.Find(static r => r.Input.Kind == SonarInputKind.Recording)?.TimeOffset ?? TimeSpan.Zero;
        var newCharts = !ReferenceEquals(charts, _charts);
        var newWater = newCharts || timeOffset != _appliedTimeOffset;
        if (newWater)
        {
            _waterLevel = charts.WaterLevel is { } level && timeOffset != TimeSpan.Zero ? new RecordedWaterLevel(level, timeOffset) : charts.WaterLevel;
        }

        _charts = charts;
        _appliedTimeOffset = timeOffset;
        if (newSonar)
        {
            var old = _source;
            _source = new ForwardSonarSource(
                LiveSonarCoverage.Options() with
                {
                    VerticalReductionMode = configuration.Vertical,
                    TargetVerticalDatumCode = datum,
                    AllowUndeclaredWaterLevelDatum = undeclared,
                },
                WaterNow);
            old?.Dispose();
            Coverage.SetSource(_source);
        }

        IReadOnlyList<SimulatedSonarHazard> shoals;
        lock (_shoalGate)
        {
            shoals = _shoals.SequenceEqual(_simulatedShoals) ? _simulatedShoals : [.. _shoals];
        }

        // The simulated seabed is made up from the charts, so soundings of the
        // earlier ones would show as differences from the new ones.
        if (newCharts && !newSonar && simulatorInput is not null)
            _source?.Clear();
        if (simulatorInput is null)
        {
            _simulator = null;
        }
        else if (newSonar || newCharts || _simulator is null || !ReferenceEquals(shoals, _simulatedShoals))
        {
            _simulator = new ForwardSonarSimulator(
                charts.Depth,
                WaterNow,
                simulatorInput.Offsets(geometry),
                new ForwardSonarSimulatorOptions
                {
                    SourceId = simulatorInput.Id,
                    BeamCount = 61,
                    RangeStepMetres = 2.5,
                    InjectedHazards = shoals,
                });
        }

        _simulatedShoals = shoals;
        if (newSonar || newWater || _evaluator is null)
            _evaluator = new LookAheadEvaluator(Coverage, charts.Depth, _waterLevel, LookAheadOptions.Default);

        StartInputs(configuration, geometry);

        var now = _environment.Time.GetUtcNow();
        var difference = configuration.Swath == SonarSwathMode.Difference;
        if (newSonar || newWater || before is null || difference != (before.Swath == SonarSwathMode.Difference)
            || (difference && now - _referencesReadAt >= ReferenceLifetime))
        {
            _referencesReadAt = now;
            var evaluator = _evaluator;
            Coverage.SetReferences(
                position => evaluator.ReadAt(position, _environment.Time.GetUtcNow())?.ReferenceDepth is { } depth ? (float)depth.TotalMetres : null,
                difference);
        }

        _applied = configuration;
        _appliedGeometry = geometry;
        _appliedUndeclared = undeclared;
        _appliedDatum = datum;
    }

    private void StartInputs(SonarConfiguration configuration, DynamicVesselGeometry? geometry)
    {
        if (!configuration.InputsOn.Any(static i => i.Kind is not (SonarInputKind.Simulator or SonarInputKind.Recording)))
        {
            _poses?.Dispose();
            _poses = null;
        }

        foreach (var input in configuration.InputsOn.Where(static i => i.Kind != SonarInputKind.Simulator))
        {
            if (_runs.Find(r => r.Input.Id == input.Id) is { } run)
            {
                // A recording plays once the swath has the water level for its time.
                if (run.TimeOffset == _appliedTimeOffset)
                    run.Play();
            }
            else if (input.Kind == SonarInputKind.Recording)
            {
                _runs.Add(SonarInputRun.Recording(input, input.Offsets(geometry), _environment, Ingest, Wake));
            }
            else
            {
                _poses ??= new OwnShipPoses(_environment.Position);
                _runs.Add(SonarInputRun.Live(input, input.Offsets(geometry), _environment, _poses.History, Ingest));
            }
        }
    }

    private void Ingest(SonarPing ping)
    {
        try
        {
            _source?.IngestPing(ping);
        }
        catch (ObjectDisposedException)
        {
            // The set-up changed as the ping arrived.
        }
    }

    private static SonarInput? Simulator(SonarConfiguration configuration) =>
        configuration.InputsOn.FirstOrDefault(static i => i.Kind == SonarInputKind.Simulator);

    private void End(SonarInputRun run)
    {
        run.Dispose();
        _runs.Remove(run);
        _ending = _ending.IsCompleted ? run.Ended : Task.WhenAll(_ending, run.Ended);
    }

    private void Stop()
    {
        foreach (var run in _runs.ToArray())
            End(run);
        _poses?.Dispose();
        _poses = null;
        _simulator = null;
        _evaluator = null;
        _charts = null;
        _waterLevel = null;
        _appliedTimeOffset = TimeSpan.Zero;
        _applied = null;
        _appliedDatum = null;
        Coverage.SetReferences(null, needed: false);
        Coverage.SetSource(null);
        _source?.Dispose();
        _source = null;
    }

    private IWaterLevelField? WaterNow() => Water(_waterLevel, _environment.Time.GetUtcNow());

    private static WaterLevelSnapshot? Water(IWaterLevelSource? level, DateTimeOffset time) =>
        level is not null ? new WaterLevelSnapshot(level, time.UtcDateTime) : null;

    private OwnShipFix? Fix()
    {
        if (_environment.Position.Current is not { IsStale: false } fix || (fix.Heading ?? fix.CourseOverGround) is not { } heading)
            return null;
        return new OwnShipFix(
            new GeoPosition(fix.Latitude, fix.Longitude), heading, fix.CourseOverGround, fix.SpeedOverGround, fix.RateOfTurnDegPerMin ?? 0);
    }

    private readonly record struct OwnShipFix(GeoPosition Position, Angle Heading, Angle? Course, Speed? Speed, double TurnRate);
}
