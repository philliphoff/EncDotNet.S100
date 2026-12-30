using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources.Sonar;
using EncDotNet.S100.DynamicSources.Sonar.Transport;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Services.Secrets;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Viewer.Services.Sonar;

/// <summary>What a sonar input is doing.</summary>
internal enum SonarInputState
{
    /// <summary>Switched off.</summary>
    Off,

    /// <summary>Switched on, but kept off by an input set: it replaces the user's inputs, or its soundings can't be mixed with this one's.</summary>
    Held,

    /// <summary>Switched on, while the sonar itself is off.</summary>
    Ready,

    /// <summary>Opening.</summary>
    Connecting,

    /// <summary>Open, with no usable ping lately.</summary>
    Waiting,

    /// <summary>Pings arrive, but own ship's position and heading at their times aren't known.</summary>
    NotPlaced,

    /// <summary>Pings are arriving.</summary>
    Receiving,

    /// <summary>It can't be opened or read.</summary>
    Failed,

    /// <summary>The recording has been played to its end.</summary>
    Finished,
}

/// <summary>A sonar input and what it's doing.</summary>
/// <param name="Input">The input.</param>
/// <param name="State">What it's doing.</param>
/// <param name="Error">Why it failed, or <see langword="null"/>.</param>
/// <param name="LastPing">When its last usable ping was taken, or <see langword="null"/> for none.</param>
internal sealed record SonarInputStatus(SonarInput Input, SonarInputState State, string? Error = null, DateTimeOffset? LastPing = null);

/// <summary>
/// One live or recorded input while it's switched on: its source, and the
/// pipeline that places its pings. After <see cref="Dispose"/> returns it
/// delivers nothing more.
/// </summary>
internal sealed class SonarInputRun : IDisposable
{
    private readonly SonarEnvironment _environment;
    private readonly Action<SonarPing> _deliver;
    private readonly Lock _delivery = new();
    private readonly CancellationTokenSource _stop = new();
    private SonarIngestPipeline? _pipeline;
    private volatile SonarReplay? _replay;
    private volatile string? _failure;
    private volatile bool _finished;
    private bool _stopped;
    private Task _running = Task.CompletedTask;
    private long _withoutPose;
    private DateTimeOffset? _lastWithoutPose;

    private SonarInputRun(SonarInput input, SonarTransducerOffsets offsets, SonarEnvironment environment, Action<SonarPing> deliver)
    {
        Input = input;
        Offsets = offsets;
        _environment = environment;
        _deliver = deliver;
    }

    /// <summary>The input, as it was when it was started.</summary>
    public SonarInput Input { get; }

    /// <summary>Where its transducer is.</summary>
    public SonarTransducerOffsets Offsets { get; }

    /// <summary>The <see cref="SonarEnvironment.SourceVersion"/> that was opened.</summary>
    public object? Version { get; private init; }

    /// <summary>How far a recording's times are moved to play it now; zero for a live input, and until a recording is open.</summary>
    public TimeSpan TimeOffset => _replay?.TimeOffset ?? TimeSpan.Zero;

    /// <summary>Completes, without failing, when the source is no longer read.</summary>
    public Task Ended => _running;

    /// <summary>Starts a live input.</summary>
    /// <param name="input">The input.</param>
    /// <param name="offsets">Where its transducer is.</param>
    /// <param name="environment">What it reads.</param>
    /// <param name="poses">Own ship's motion.</param>
    /// <param name="deliver">Receives each placed ping, on a background thread.</param>
    /// <returns>The running input.</returns>
    public static SonarInputRun Live(
        SonarInput input, SonarTransducerOffsets offsets, SonarEnvironment environment, SonarPoseHistory poses, Action<SonarPing> deliver)
    {
        var run = new SonarInputRun(input, offsets, environment, deliver) { Version = environment.SourceVersion(input) };
        try
        {
            if ((input.Source ?? environment.OpenSource(input)) is { } source)
                run.Start(source, poses, TimeSpan.Zero);
            else
                run._failure = SonarInput.AddressError(input.Kind, input.Address) ?? input.Address;
        }
        catch (Exception ex) when (ex is InvalidOperationException or SecretStoreException)
        {
            run._failure = ex.Message;
        }

        return run;
    }

    /// <summary>
    /// Opens a recording. It plays when <see cref="Play"/> is called, once the
    /// water level is the one at the recorded time.
    /// </summary>
    /// <param name="input">The input.</param>
    /// <param name="offsets">Where its transducer is.</param>
    /// <param name="environment">What it reads.</param>
    /// <param name="deliver">Receives each placed ping, on a background thread.</param>
    /// <param name="opened">Called on a background thread when the recording is open, or can't be opened.</param>
    /// <returns>The opening input.</returns>
    public static SonarInputRun Recording(
        SonarInput input, SonarTransducerOffsets offsets, SonarEnvironment environment, Action<SonarPing> deliver, Action opened)
    {
        var run = new SonarInputRun(input, offsets, environment, deliver);
        _ = Task.Run(OpenAsync);
        return run;

        async Task OpenAsync()
        {
            try
            {
                run._replay = await SonarReplay.OpenAsync(
                    input.Id, input.DisplayName, input.Address, environment.Time, cancellationToken: run._stop.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                run.Fail(ex);
            }

            opened();
        }
    }

    /// <summary>Plays a recording that has been opened and isn't playing yet.</summary>
    public void Play()
    {
        if (_pipeline is null && _replay is { } replay)
            Start(replay.Source, replay.Poses, replay.TimeOffset);
    }

    /// <summary>What the input is doing.</summary>
    /// <param name="now">The time now.</param>
    /// <returns>Its status.</returns>
    public SonarInputStatus StatusAt(DateTimeOffset now)
    {
        if (_pipeline?.Status is not { } status)
            return new SonarInputStatus(Input, _failure is null ? SonarInputState.Connecting : SonarInputState.Failed, _failure);
        if (status.PingsWithoutPose != _withoutPose)
        {
            _withoutPose = status.PingsWithoutPose;
            _lastWithoutPose = now;
        }

        var state = _failure is not null || status.Source.State == SonarConnectionState.Waiting ? SonarInputState.Failed
            : _finished ? SonarInputState.Finished
            : IsRecent(status.LastPingUtc) ? SonarInputState.Receiving
            : IsRecent(_lastWithoutPose) ? SonarInputState.NotPlaced
            : status.Source.State == SonarConnectionState.Connected ? SonarInputState.Waiting
            : SonarInputState.Connecting;
        return new SonarInputStatus(Input, state, state == SonarInputState.Failed ? _failure ?? status.Source.Error : null, status.LastPingUtc);

        bool IsRecent(DateTimeOffset? at) => at is { } time && now - time <= SonarService.PingTimeout;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _stop.Cancel();
        lock (_delivery)
        {
            _stopped = true;
        }
    }

    private void Start(ISonarSource source, SonarPoseHistory poses, TimeSpan timeOffset)
    {
        _pipeline = new SonarIngestPipeline(
            source,
            poses,
            Offsets,
            Deliver,
            _environment.Time,
            new SonarIngestOptions { TimeOffset = timeOffset + TimeSpan.FromSeconds(Input.ClockCorrection) });
        _running = RunAsync(_pipeline);
    }

    private void Deliver(SonarPing ping)
    {
        lock (_delivery)
        {
            if (!_stopped)
                _deliver(ping);
        }
    }

    private async Task RunAsync(SonarIngestPipeline pipeline)
    {
        try
        {
            await pipeline.RunAsync(_stop.Token).ConfigureAwait(false);
            _finished = true;
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
    }

    private void Fail(Exception ex)
    {
        _environment.Logger.LogWarning(ex, "A sonar input stopped.");
        _failure = ex.Message;
    }
}

/// <summary>Own ship's motion, kept for placing live pings.</summary>
internal sealed class OwnShipPoses : IDisposable
{
    private readonly IOwnShipPositionProvider _position;

    /// <summary>Starts keeping it.</summary>
    /// <param name="position">Own ship's position and heading.</param>
    public OwnShipPoses(IOwnShipPositionProvider position)
    {
        ArgumentNullException.ThrowIfNull(position);
        _position = position;
        position.Updated += OnFix;
        if (position.Current is { } fix)
            OnFix(this, fix);
    }

    /// <summary>The motion.</summary>
    public SonarPoseHistory History { get; } = new();

    /// <inheritdoc />
    public void Dispose() => _position.Updated -= OnFix;

    private void OnFix(object? sender, OwnShipPosition fix)
    {
        if (fix.IsStale)
            return;
        History.AddPosition(fix.Timestamp, new GeoPosition(fix.Latitude, fix.Longitude), fix.SpeedOverGround);
        if ((fix.Heading ?? fix.CourseOverGround) is { } heading)
            History.AddHeading(fix.Timestamp, heading);
    }
}

/// <summary>
/// The water level for a recording: asked for a time in the replay, it answers
/// for the time that was recorded.
/// </summary>
/// <param name="source">The water levels.</param>
/// <param name="offset">What's added to a recorded time to play it.</param>
internal sealed class RecordedWaterLevel(IWaterLevelSource source, TimeSpan offset) : IWaterLevelSource
{
    /// <inheritdoc />
    public IReadOnlyList<WaterLevelSourceInfo> Datasets => source.Datasets;

    /// <inheritdoc />
    public IReadOnlyList<CoverageArea> Footprint => source.Footprint;

    /// <inheritdoc />
    public IReadOnlyList<IWaterLevelSeries> Locate(GeoPosition position) =>
        [.. source.Locate(position).Select(series => new Series(series, offset))];

    private sealed class Series(IWaterLevelSeries series, TimeSpan offset) : IWaterLevelSeries
    {
        public WaterLevelSourceInfo Source => series.Source;

        public DateTime Start => series.Start + offset;

        public DateTime End => series.End + offset;

        public WaterLevelReading? ValueAt(DateTime utc) => series.ValueAt(utc - offset);

        public IReadOnlyList<DateTime> StepsWithin(DateTime start, DateTime end) =>
            [.. series.StepsWithin(start - offset, end - offset).Select(step => step + offset)];
    }
}
