using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Sonar;
using EncDotNet.S100.DynamicSources.Sonar.Transport;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Viewer.Services.Sonar;

/// <summary>What <see cref="SonarService"/> reads: own ship, the charts and the clock.</summary>
internal sealed record SonarInputs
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

    /// <summary>Opens a network sonar's UDP port.</summary>
    public required Func<int, ISonarPingTransport> OpenPort { get; init; }

    /// <summary>The clock.</summary>
    public required TimeProvider Time { get; init; }

    /// <summary>Receives input failures.</summary>
    public required ILogger<SonarService> Logger { get; init; }
}

/// <summary>
/// Runs the forward-looking sonar: pings once a second from the simulator, or
/// takes them from the network, gathers the swath, and checks the water ahead
/// of own ship after each look. It all happens off the UI thread.
/// </summary>
/// <remarks>
/// The sonar never changes the chart's depths. The swath, the look-ahead and
/// <see cref="ReadAt"/> are always shown beside the charted depth.
/// </remarks>
internal sealed class SonarService : ISonarDepths, IDisposable
{
    /// <summary>How often the simulator pings and the water ahead is checked.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    /// <summary>With no ping for this long, a network sonar is taken to have stopped.</summary>
    public static readonly TimeSpan PingTimeout = TimeSpan.FromSeconds(10);

    /// <summary>How far ahead of the transducer a simulated shoal is put, in metres.</summary>
    public const double SimulatedShoalDistance = 110;

    private const double SimulatedShoalRadius = 20;

    // The charted depths of a difference map follow the tide at this pace.
    private static readonly TimeSpan ReferenceLifetime = TimeSpan.FromMinutes(5);

    private readonly SonarState _state;
    private readonly SonarInputs _inputs;
    private readonly Lock _work = new();
    private readonly Lock _shoalGate = new();
    private readonly ITimer _timer;
    private readonly List<SimulatedSonarHazard> _shoals = [];
    private SonarConfiguration? _applied;
    private bool _appliedUndeclared;
    private int? _appliedDatum;
    private DynamicVesselGeometry? _appliedGeometry;
    private RouteCheckSources? _charts;
    private ForwardSonarSource? _source;
    private ForwardSonarSimulator? _simulator;
    private IReadOnlyList<SimulatedSonarHazard> _simulatedShoals = [];
    private volatile LookAheadEvaluator? _evaluator;
    private DateTimeOffset _referencesReadAt;
    private NetworkInput? _network;
    private volatile SonarSnapshot _current = SonarSnapshot.Off;
    private volatile bool _clearRequested;
    private volatile bool _disposed;

    /// <summary>Creates the service, and starts the sonar if it was left on.</summary>
    /// <param name="state">The sonar's set-up.</param>
    /// <param name="inputs">What it reads.</param>
    public SonarService(SonarState state, SonarInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(inputs);
        _state = state;
        _inputs = inputs;
        _timer = inputs.Time.CreateTimer(_ => Look(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _state.Changed += OnStateChanged;
        if (_state.Current.IsOn)
            _timer.Change(Interval, Interval);
    }

    /// <summary>The swath, for the maps. Always the same object.</summary>
    public LiveSonarCoverage Coverage { get; } = new();

    /// <summary>What the sonar holds now. Safe to read from any thread.</summary>
    public SonarSnapshot Current => _current;

    /// <inheritdoc />
    public bool IsSimulated => _state.Current.Input == SonarInput.Simulator;

    /// <inheritdoc cref="ISonarDepths.Changed" />
    public event EventHandler? Changed;

    /// <inheritdoc />
    public LiveDepthReading? ReadAt(GeoPosition position) =>
        _state.Current.IsOn ? _evaluator?.ReadAt(position, _inputs.Time.GetUtcNow()) : null;

    /// <summary>
    /// Puts an uncharted shoal ahead of own ship in the simulated seabed,
    /// shallow enough to raise an alert.
    /// </summary>
    /// <returns>Whether there was a position to put it ahead of.</returns>
    public bool AddSimulatedShoal()
    {
        var configuration = _state.Current;
        if (!configuration.IsOn || configuration.Input != SonarInput.Simulator || !_inputs.IsOwnShipOn() || Fix() is not { } fix)
            return false;
        var bow = _inputs.Geometry.Current?.BowOffsetMetres ?? 0;
        var at = Wgs84Geodesy.GeodesicDestination(
            fix.Position, fix.Heading.TotalDegrees, bow - configuration.TransducerAftOfBow + SimulatedShoalDistance);

        // Shoals are in the charts' depths; the sonar sees them with the water level on top.
        var water = Water(_inputs.Charts(), _inputs.Time.GetUtcNow())?.Sample(at)?.HeightMeters ?? 0;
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
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _state.Changed -= OnStateChanged;
        _timer.Dispose();
        lock (_work)
        {
            Stop();
        }
    }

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
            if (_disposed)
                return;
            var configuration = _state.Current;
            if (!configuration.IsOn)
            {
                Stop();
                _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

                // Switched on again while this look was stopping it.
                if (_state.Current.IsOn)
                    Wake();
                if (!_current.IsOn)
                    return;
                _current = SonarSnapshot.Off with { Configuration = configuration };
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
            _inputs.Logger.LogWarning(ex, "The sonar look failed.");
            _current = new SonarSnapshot(_state.Current, SonarStatus.Failed);
        }
        finally
        {
            _work.Exit();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private SonarSnapshot Sound(SonarConfiguration configuration)
    {
        var now = _inputs.Time.GetUtcNow();
        var status = SonarStatus.Running;
        var fix = Fix();
        if (!_inputs.IsOwnShipOn())
            status = SonarStatus.OwnShipOff;
        else if (fix is null)
            status = SonarStatus.NoPosition;

        LookAheadReport? report = null;
        if (status == SonarStatus.Running && fix is { } at && _source is { } source && _evaluator is { } evaluator)
        {
            if (_simulator is { } simulator)
            {
                var ping = simulator.GeneratePing(new SonarVesselPose(at.Position, at.Heading, now) { SpeedOverGround = at.Speed });
                if (ping.Returns.Count == 0)
                    status = SonarStatus.NoCharts;
                source.IngestPing(ping);
            }
            else if (_network is { } network)
            {
                status = network.StatusAt(now);
            }

            if (status == SonarStatus.Running)
            {
                var geometry = _inputs.Geometry.Current;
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
        }

        var metadata = Coverage.Metadata;
        return new SonarSnapshot(configuration, status)
        {
            Report = report,
            VerticalReference = metadata.VerticalReference,
            VerticalDatum = metadata.VerticalDatumCode,
            Features = status == SonarStatus.Running ? _source?.CurrentFeatures ?? [] : [],
            LastPing = _source?.LastPose?.TimestampUtc,
            WaterLevel = _source?.LastWaterLevelResolution,
            InputError = _network?.Error,
            SimulatedShoals = _simulator is null ? 0 : _simulatedShoals.Count,
        };
    }

    private void Apply(SonarConfiguration configuration)
    {
        var charts = _inputs.Charts();
        var geometry = _inputs.Geometry.Current;
        var undeclared = _inputs.ApplyUndeclaredDatum();
        var before = _applied;
        var offsets = Offsets(configuration, geometry);

        // Depths are reduced to the datum of the chart own ship is on; where that isn't known, to the last one.
        var datum = configuration.Vertical == SonarVerticalReductionMode.ReduceToChartDatum
            ? (Fix() is { } fix ? charts.Depth?.Sample(fix.Position)?.VerticalDatum : null) ?? _appliedDatum
            : null;

        // Soundings taken from another place on the hull, or on another reference, can't be mixed.
        var newSonar = _source is null || before is null
            || before.Input != configuration.Input
            || before.Vertical != configuration.Vertical
            || offsets != Offsets(before, _appliedGeometry)
            || datum != _appliedDatum
            || undeclared != _appliedUndeclared;
        if (newSonar)
        {
            _source?.Dispose();
            _source = new ForwardSonarSource(
                LiveSonarCoverage.Options() with
                {
                    VerticalReductionMode = configuration.Vertical,
                    TargetVerticalDatumCode = datum,
                    AllowUndeclaredWaterLevelDatum = undeclared,
                },
                WaterNow);
            Coverage.SetSource(_source);
        }

        IReadOnlyList<SimulatedSonarHazard> shoals;
        lock (_shoalGate)
        {
            shoals = _shoals.SequenceEqual(_simulatedShoals) ? _simulatedShoals : [.. _shoals];
        }

        var newCharts = !ReferenceEquals(charts, _charts);
        _charts = charts;

        // The simulated seabed is made up from the charts, so soundings of the
        // earlier ones would show as differences from the new ones.
        if (newCharts && !newSonar && configuration.Input == SonarInput.Simulator)
            _source?.Clear();
        if (configuration.Input != SonarInput.Simulator)
        {
            _simulator = null;
        }
        else if (newSonar || newCharts || _simulator is null || !ReferenceEquals(shoals, _simulatedShoals))
        {
            _simulator = new ForwardSonarSimulator(
                charts.Depth,
                WaterNow,
                offsets,
                new ForwardSonarSimulatorOptions { BeamCount = 61, RangeStepMetres = 2.5, InjectedHazards = shoals });
        }

        _simulatedShoals = shoals;
        if (configuration.Input != SonarInput.Network || _network?.Port != configuration.UdpPort || newSonar)
        {
            _network?.Dispose();
            _network = configuration.Input == SonarInput.Network && _source is { } source
                ? new NetworkInput(configuration.UdpPort, offsets, _inputs, source)
                : null;
        }

        if (newSonar || newCharts || _evaluator is null)
            _evaluator = new LookAheadEvaluator(Coverage, charts.Depth, charts.WaterLevel, LookAheadOptions.Default);

        var now = _inputs.Time.GetUtcNow();
        var difference = configuration.Swath == SonarSwathMode.Difference;
        if (newSonar || newCharts || before is null || difference != (before.Swath == SonarSwathMode.Difference)
            || (difference && now - _referencesReadAt >= ReferenceLifetime))
        {
            _referencesReadAt = now;
            var evaluator = _evaluator;
            Coverage.SetReferences(
                position => evaluator.ReadAt(position, _inputs.Time.GetUtcNow())?.ReferenceDepth is { } depth ? (float)depth.TotalMetres : null,
                difference);
        }

        _applied = configuration;
        _appliedGeometry = geometry;
        _appliedUndeclared = undeclared;
        _appliedDatum = datum;
    }

    private void Stop()
    {
        _network?.Dispose();
        _network = null;
        _simulator = null;
        _evaluator = null;
        _charts = null;
        _applied = null;
        _appliedDatum = null;
        Coverage.SetReferences(null, needed: false);
        Coverage.SetSource(null);
        _source?.Dispose();
        _source = null;
    }

    private IWaterLevelField? WaterNow() => Water(_charts, _inputs.Time.GetUtcNow());

    private static WaterLevelSnapshot? Water(RouteCheckSources? charts, DateTimeOffset time) =>
        charts?.WaterLevel is { } level ? new WaterLevelSnapshot(level, time.UtcDateTime) : null;

    private static SonarTransducerOffsets Offsets(SonarConfiguration configuration, DynamicVesselGeometry? geometry) =>
        geometry is null
            ? new SonarTransducerOffsets { StarboardMetres = configuration.TransducerStarboard, DepthBelowWaterlineMetres = configuration.TransducerDepth }
            : SonarTransducerOffsets.FromHull(geometry, configuration.TransducerAftOfBow, configuration.TransducerStarboard, configuration.TransducerDepth);

    private OwnShipFix? Fix()
    {
        if (_inputs.Position.Current is not { IsStale: false } fix || (fix.Heading ?? fix.CourseOverGround) is not { } heading)
            return null;
        return new OwnShipFix(
            new GeoPosition(fix.Latitude, fix.Longitude), heading, fix.CourseOverGround, fix.SpeedOverGround, fix.RateOfTurnDegPerMin ?? 0);
    }

    private readonly record struct OwnShipFix(GeoPosition Position, Angle Heading, Angle? Course, Speed? Speed, double TurnRate);

    /// <summary>A network sonar: its port, and own ship's motion for placing each ping.</summary>
    private sealed class NetworkInput : IDisposable
    {
        private readonly SonarInputs _inputs;
        private readonly SonarPoseHistory _poses = new();
        private readonly SonarIngestPipeline _pipeline;
        private readonly CancellationTokenSource _stop = new();

        public NetworkInput(int port, SonarTransducerOffsets offsets, SonarInputs inputs, ForwardSonarSource source)
        {
            Port = port;
            _inputs = inputs;
            _pipeline = new SonarIngestPipeline(
                new PacketSonarSource(
                    new SonarSourceMetadata { Id = "network", DisplayName = "Network", Kind = SonarSourceKind.Live },
                    inputs.OpenPort(port),
                    static () => new SonarPingFrame(),
                    inputs.Time),
                _poses,
                offsets,
                ping =>
                {
                    try
                    {
                        source.IngestPing(ping);
                    }
                    catch (ObjectDisposedException)
                    {
                        // The set-up changed as the ping arrived.
                    }
                },
                inputs.Time);
            inputs.Position.Updated += OnFix;
            if (inputs.Position.Current is { } fix)
                OnFix(this, fix);
            _ = RunAsync();
        }

        public int Port { get; }

        public string? Error => _pipeline.Status.Source.Error;

        public SonarStatus StatusAt(DateTimeOffset now)
        {
            var status = _pipeline.Status;
            if (status.Source.State == SonarConnectionState.Waiting)
                return SonarStatus.InputFailed;
            return status.LastPingUtc is { } last && now - last <= PingTimeout ? SonarStatus.Running : SonarStatus.WaitingForPings;
        }

        public void Dispose()
        {
            _inputs.Position.Updated -= OnFix;
            _stop.Cancel();
        }

        private async Task RunAsync()
        {
            try
            {
                await _pipeline.RunAsync(_stop.Token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _inputs.Logger.LogWarning(ex, "The sonar input stopped.");
            }
        }

        private void OnFix(object? sender, OwnShipPosition fix)
        {
            if (fix.IsStale)
                return;
            _poses.AddPosition(fix.Timestamp, new GeoPosition(fix.Latitude, fix.Longitude), fix.SpeedOverGround);
            if ((fix.Heading ?? fix.CourseOverGround) is { } heading)
                _poses.AddHeading(fix.Timestamp, heading);
        }
    }
}
