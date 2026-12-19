using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EncDotNet.S100.DynamicSources.Sonar.Transport;

/// <summary>Tuning for <see cref="SonarIngestPipeline"/>.</summary>
public sealed record SonarIngestOptions
{
    /// <summary>
    /// The most messages to hold for a slow consumer. When a live input fills
    /// it, the oldest is dropped, so what's drawn stays current and the socket
    /// is always read. Default 32.
    /// </summary>
    public int QueueCapacity { get; init; } = 32;

    /// <summary>The wait before the first reconnection. It doubles at each failure. Default 1 s.</summary>
    public TimeSpan ReconnectDelay { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>The longest wait between reconnections. Default 30 s.</summary>
    public TimeSpan MaximumReconnectDelay { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long after its arrival to hold a live ping for the position, heading
    /// and attitude samples that follow it, so its pose is interpolated. After
    /// that the motion is carried on from the last samples. Default 250 ms.
    /// </summary>
    public TimeSpan MaximumPoseWait { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// Added to every ping's time to put it on the pose's clock: negative for
    /// a delay between the sounding and its message, or to correct a sonar
    /// whose clock is fast. Default none.
    /// </summary>
    public TimeSpan TimeOffset { get; init; }
}

/// <summary>The state of a pipeline's input.</summary>
public enum SonarConnectionState
{
    /// <summary>Not running.</summary>
    Stopped,

    /// <summary>Opening the input.</summary>
    Connecting,

    /// <summary>The input is open.</summary>
    Connected,

    /// <summary>The input failed or dropped, and will be opened again.</summary>
    Waiting,
}

/// <summary>What a pipeline has done so far.</summary>
/// <param name="State">The state of the input.</param>
/// <param name="Error">Why the input last failed, or <c>null</c> while it's open.</param>
/// <param name="PacketsReceived">The messages read.</param>
/// <param name="PacketsDropped">The messages dropped because the consumer fell behind.</param>
/// <param name="PacketsRejected">The messages that were corrupt or another protocol's.</param>
/// <param name="PingsDelivered">The pings passed on.</param>
/// <param name="PingsWithoutPose">
/// The pings discarded because the vessel's pose at their time isn't known.
/// When this rises while nothing is delivered, check the position and heading
/// inputs, and that the clocks agree.
/// </param>
/// <param name="LastPingUtc">The time of the last ping passed on.</param>
public sealed record SonarIngestStatus(
    SonarConnectionState State,
    string? Error,
    long PacketsReceived,
    long PacketsDropped,
    long PacketsRejected,
    long PingsDelivered,
    long PingsWithoutPose,
    DateTimeOffset? LastPingUtc);

/// <summary>
/// Runs a sonar feed: reads a transport in the background, decodes its
/// messages, gives each ping the vessel's pose at its own time, and passes it
/// on, usually to <see cref="ForwardSonarSource.IngestPing"/>.
/// </summary>
public sealed class SonarIngestPipeline
{
    private readonly ISonarPingTransport _transport;
    private readonly ISonarPacketDecoder _decoder;
    private readonly SonarPoseHistory _poses;
    private readonly Action<SonarPing> _deliver;
    private readonly SonarIngestOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly Lock _gate = new();
    private SonarConnectionState _state;
    private string? _error;
    private DateTimeOffset? _lastPing;
    private long _received;
    private long _dropped;
    private long _rejected;
    private long _delivered;
    private long _withoutPose;
    private int _running;

    /// <summary>Creates a pipeline.</summary>
    /// <param name="transport">Where the messages come from.</param>
    /// <param name="decoder">What they mean.</param>
    /// <param name="poses">The vessel's motion, which the host keeps adding to.</param>
    /// <param name="deliver">Receives each ping, one at a time, on a background thread. An exception it throws ends the run.</param>
    /// <param name="timeProvider">The clock the waits run on.</param>
    /// <param name="options">Tuning; <c>null</c> for the defaults.</param>
    /// <param name="logger">Receives connection failures and the first rejected message.</param>
    public SonarIngestPipeline(
        ISonarPingTransport transport,
        ISonarPacketDecoder decoder,
        SonarPoseHistory poses,
        Action<SonarPing> deliver,
        TimeProvider timeProvider,
        SonarIngestOptions? options = null,
        ILogger<SonarIngestPipeline>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(decoder);
        ArgumentNullException.ThrowIfNull(poses);
        ArgumentNullException.ThrowIfNull(deliver);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _transport = transport;
        _decoder = decoder;
        _poses = poses;
        _deliver = deliver;
        _time = timeProvider;
        _options = options ?? new SonarIngestOptions();
        _logger = logger ?? NullLogger<SonarIngestPipeline>.Instance;
        if (_options.QueueCapacity < 1
            || _options.ReconnectDelay <= TimeSpan.Zero
            || _options.MaximumReconnectDelay < _options.ReconnectDelay
            || _options.MaximumPoseWait < TimeSpan.Zero)
        {
            throw new ArgumentException("The ingest options are out of range.", nameof(options));
        }
    }

    /// <summary>What the pipeline has done so far.</summary>
    public SonarIngestStatus Status
    {
        get
        {
            lock (_gate)
            {
                return new SonarIngestStatus(
                    _state,
                    _error,
                    Interlocked.Read(ref _received),
                    Interlocked.Read(ref _dropped),
                    Interlocked.Read(ref _rejected),
                    Interlocked.Read(ref _delivered),
                    Interlocked.Read(ref _withoutPose),
                    _lastPing);
            }
        }
    }

    /// <summary>Raised on a background thread when the input opens, fails or stops.</summary>
    public event EventHandler? StateChanged;

    /// <summary>
    /// Runs until it's cancelled, or until the end of an input that isn't live.
    /// A live input that fails is opened again for as long as it takes.
    /// </summary>
    /// <param name="cancellationToken">Stops the pipeline; the task then completes normally.</param>
    /// <returns>A task for the run. It fails when an input that isn't live can't be read, or the delivery throws.</returns>
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _running, 1) != 0)
        {
            throw new InvalidOperationException("The pipeline is already running.");
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            var queue = Channel.CreateBounded<SonarPacket>(
                new BoundedChannelOptions(_options.QueueCapacity)
                {
                    FullMode = _transport.IsLive ? BoundedChannelFullMode.DropOldest : BoundedChannelFullMode.Wait,
                    SingleReader = true,
                    SingleWriter = true,
                },
                _ => Interlocked.Increment(ref _dropped));

            // Off the caller's thread, and each stops the other when it fails.
            var read = Task.Run(() => StopOnFailure(ReadAsync(queue.Writer, stop.Token)), CancellationToken.None);
            var consume = Task.Run(() => StopOnFailure(ConsumeAsync(queue.Reader, stop.Token)), CancellationToken.None);
            await Task.WhenAll(read, consume).ConfigureAwait(false);
        }
        finally
        {
            SetState(SonarConnectionState.Stopped, null);
            Volatile.Write(ref _running, 0);
        }

        async Task StopOnFailure(Task task)
        {
            try
            {
                await task.ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
            }
            catch
            {
                await stop.CancelAsync().ConfigureAwait(false);
                throw;
            }
        }
    }

    private async Task ReadAsync(ChannelWriter<SonarPacket> queue, CancellationToken cancellationToken)
    {
        try
        {
            var delay = _options.ReconnectDelay;
            while (true)
            {
                SetState(SonarConnectionState.Connecting, null);
                string error;
                try
                {
                    await foreach (var packet in _transport.ReadPacketsAsync(() => SetState(SonarConnectionState.Connected, null), cancellationToken).ConfigureAwait(false))
                    {
                        Interlocked.Increment(ref _received);
                        delay = _options.ReconnectDelay;
                        await queue.WriteAsync(packet, cancellationToken).ConfigureAwait(false);
                    }

                    if (!_transport.IsLive)
                    {
                        return;
                    }

                    error = "The connection was closed.";
                }
                catch (Exception ex) when (_transport.IsLive && !cancellationToken.IsCancellationRequested)
                {
                    error = ex.Message;
                }

                _logger.LogWarning("Sonar input {Input} failed: {Error} Retrying in {Delay}.", _transport.Description, error, delay);
                SetState(SonarConnectionState.Waiting, error);
                await Task.Delay(delay, _time, cancellationToken).ConfigureAwait(false);
                delay = delay * 2 < _options.MaximumReconnectDelay ? delay * 2 : _options.MaximumReconnectDelay;
            }
        }
        finally
        {
            queue.TryComplete();
        }
    }

    private async Task ConsumeAsync(ChannelReader<SonarPacket> queue, CancellationToken cancellationToken)
    {
        var pings = new List<DecodedSonarPing>();
        await foreach (var packet in queue.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            pings.Clear();
            if (!_decoder.TryDecode(packet, pings))
            {
                if (Interlocked.Increment(ref _rejected) == 1)
                {
                    _logger.LogWarning("Sonar input {Input} sent a message that can't be decoded ({Length} bytes).", _transport.Description, packet.Payload.Length);
                }

                continue;
            }

            foreach (var ping in pings)
            {
                var time = ping.TimestampUtc + _options.TimeOffset;
                if (_transport.IsLive)
                {
                    // From its arrival, so pings that queued behind a slow GNSS don't each wait in turn.
                    var waited = _time.GetUtcNow() - packet.ReceivedUtc;
                    var wait = waited > TimeSpan.Zero ? _options.MaximumPoseWait - waited : _options.MaximumPoseWait;
                    await _poses.WaitUntilAsync(time, wait, _time, cancellationToken).ConfigureAwait(false);
                }

                if (!_poses.TryGetPose(time, out var pose))
                {
                    Interlocked.Increment(ref _withoutPose);
                    continue;
                }

                _deliver(new SonarPing(pose, ping.MaxRangeMetres, ping.HorizontalFieldOfViewDegrees, ping.Returns));
                Interlocked.Increment(ref _delivered);
                lock (_gate)
                {
                    _lastPing = time;
                }
            }
        }
    }

    private void SetState(SonarConnectionState state, string? error)
    {
        lock (_gate)
        {
            if (_state == state && _error == error)
            {
                return;
            }

            _state = state;
            _error = error;
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }
}
