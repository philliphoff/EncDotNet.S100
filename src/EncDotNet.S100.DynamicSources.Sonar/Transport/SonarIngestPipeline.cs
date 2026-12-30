using System.Threading.Channels;

namespace EncDotNet.S100.DynamicSources.Sonar.Transport;

/// <summary>Tuning for <see cref="SonarIngestPipeline"/>.</summary>
public sealed record SonarIngestOptions
{
    /// <summary>
    /// The most pings to hold for a slow consumer. When a live sonar fills
    /// it, the oldest is dropped, so what's drawn stays current and the
    /// input is always read. Default 32.
    /// </summary>
    public int QueueCapacity { get; init; } = 32;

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

/// <summary>What a pipeline has done so far.</summary>
/// <param name="Source">The state of the source, and what has arrived from it.</param>
/// <param name="PingsDropped">The pings dropped because the consumer fell behind.</param>
/// <param name="PingsDelivered">The pings passed on.</param>
/// <param name="PingsWithoutPose">
/// The pings discarded because the vessel's pose at their time isn't known.
/// When this rises while nothing is delivered, check the position and heading
/// inputs, and that the clocks agree.
/// </param>
/// <param name="LastPingUtc">The time of the last ping passed on.</param>
public sealed record SonarIngestStatus(
    SonarSourceStatus Source,
    long PingsDropped,
    long PingsDelivered,
    long PingsWithoutPose,
    DateTimeOffset? LastPingUtc);

/// <summary>
/// Runs one sonar: reads its source in the background, gives each ping the
/// vessel's pose at its own time and the transducer's place on the hull, and
/// passes it on, usually to <see cref="ForwardSonarSource.IngestPing"/>. Use one
/// pipeline for each sonar; several can feed the same source.
/// </summary>
public sealed class SonarIngestPipeline
{
    private readonly ISonarSource _source;
    private readonly SonarPoseHistory _poses;
    private readonly SonarTransducerOffsets _offsets;
    private readonly Action<SonarPing> _deliver;
    private readonly SonarIngestOptions _options;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private ISonarSubscription? _subscription;
    private DateTimeOffset? _lastPing;
    private long _dropped;
    private long _delivered;
    private long _withoutPose;
    private int _running;

    /// <summary>Creates a pipeline.</summary>
    /// <param name="source">The sonar.</param>
    /// <param name="poses">The vessel's motion, which the host keeps adding to. Sonars of one vessel can share it.</param>
    /// <param name="transducerOffsets">Where the sonar's transducer is on the hull.</param>
    /// <param name="deliver">Receives each ping, one at a time, on a background thread. An exception it throws ends the run.</param>
    /// <param name="timeProvider">The clock the waits run on.</param>
    /// <param name="options">Tuning; <c>null</c> for the defaults.</param>
    public SonarIngestPipeline(
        ISonarSource source,
        SonarPoseHistory poses,
        SonarTransducerOffsets transducerOffsets,
        Action<SonarPing> deliver,
        TimeProvider timeProvider,
        SonarIngestOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(poses);
        ArgumentNullException.ThrowIfNull(transducerOffsets);
        ArgumentNullException.ThrowIfNull(deliver);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _source = source;
        _poses = poses;
        _offsets = transducerOffsets;
        _deliver = deliver;
        _time = timeProvider;
        _options = options ?? new SonarIngestOptions();
        if (_options.QueueCapacity < 1 || _options.MaximumPoseWait < TimeSpan.Zero)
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
                    _subscription?.Status ?? new SonarSourceStatus(SonarConnectionState.Stopped),
                    Interlocked.Read(ref _dropped),
                    Interlocked.Read(ref _delivered),
                    Interlocked.Read(ref _withoutPose),
                    _lastPing);
            }
        }
    }

    /// <summary>Raised on a background thread when the source opens, fails or stops.</summary>
    public event EventHandler? StateChanged;

    /// <summary>
    /// Runs until it's cancelled, or until the end of a recording. Any other
    /// source that fails is opened again for as long as it takes.
    /// </summary>
    /// <param name="cancellationToken">Stops the pipeline; the task then completes normally.</param>
    /// <returns>A task for the run. It fails when a recording can't be read, or the delivery throws.</returns>
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _running, 1) != 0)
        {
            throw new InvalidOperationException("The pipeline is already running.");
        }

        var subscription = _source.Subscribe();
        lock (_gate)
        {
            _subscription = subscription;
        }

        subscription.StatusChanged += OnStatusChanged;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            var queue = Channel.CreateBounded<(DecodedSonarPing Ping, DateTimeOffset ReceivedUtc)>(
                new BoundedChannelOptions(_options.QueueCapacity)
                {
                    FullMode = IsReplay ? BoundedChannelFullMode.Wait : BoundedChannelFullMode.DropOldest,
                    SingleReader = true,
                    SingleWriter = true,
                },
                _ => Interlocked.Increment(ref _dropped));

            // Off the caller's thread, and each stops the other when it fails.
            var read = Task.Run(() => StopOnFailure(ReadAsync(subscription, queue.Writer, stop.Token)), CancellationToken.None);
            var consume = Task.Run(() => StopOnFailure(ConsumeAsync(queue.Reader, stop.Token)), CancellationToken.None);
            await Task.WhenAll(read, consume).ConfigureAwait(false);
        }
        finally
        {
            subscription.StatusChanged -= OnStatusChanged;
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

    private bool IsReplay => _source.Metadata.Kind == DynamicSourceKind.Replayed;

    private async Task ReadAsync(ISonarSubscription subscription, ChannelWriter<(DecodedSonarPing Ping, DateTimeOffset ReceivedUtc)> queue, CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var ping in subscription.ReadPingsAsync(cancellationToken).ConfigureAwait(false))
            {
                await queue.WriteAsync((ping, _time.GetUtcNow()), cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            queue.TryComplete();
        }
    }

    private async Task ConsumeAsync(ChannelReader<(DecodedSonarPing Ping, DateTimeOffset ReceivedUtc)> queue, CancellationToken cancellationToken)
    {
        await foreach (var (ping, received) in queue.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            var time = ping.TimestampUtc + _options.TimeOffset;
            if (!IsReplay)
            {
                // From its arrival, so pings that queued behind a slow GNSS don't each wait in turn.
                var waited = _time.GetUtcNow() - received;
                var wait = waited > TimeSpan.Zero ? _options.MaximumPoseWait - waited : _options.MaximumPoseWait;
                await _poses.WaitUntilAsync(time, wait, _time, cancellationToken).ConfigureAwait(false);
            }

            if (!_poses.TryGetPose(time, out var pose))
            {
                Interlocked.Increment(ref _withoutPose);
                continue;
            }

            if (ping.Motion is { } motion)
            {
                pose = pose with
                {
                    Pitch = motion.Pitch ?? pose.Pitch,
                    Roll = motion.Roll ?? pose.Roll,
                    HeaveMetres = motion.HeaveMetres ?? pose.HeaveMetres,
                };
            }

            _deliver(new SonarPing(_source.Metadata.Id, pose, _offsets, ping.MaxRangeMetres, ping.HorizontalFieldOfViewDegrees, ping.Returns));
            Interlocked.Increment(ref _delivered);
            lock (_gate)
            {
                _lastPing = time;
            }
        }
    }

    private void OnStatusChanged(object? sender, EventArgs e) => StateChanged?.Invoke(this, EventArgs.Empty);
}
