using System.Net;
using System.Net.Sockets;
using System.Text;
using EncDotNet.S100.Quantities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EncDotNet.S100.DynamicSources.Position;

/// <summary>
/// Built-in cross-platform <see cref="IPositionSource"/> that connects to a
/// <c>gpsd</c> daemon over TCP (default <c>localhost:2947</c>), issues
/// <c>?WATCH={"enable":true,"json":true}</c>, and streams <c>TPV</c>,
/// <c>SKY</c>, and <c>ATT</c> JSON reports.
/// </summary>
public sealed class GpsdPositionSource : IPositionSource
{
    /// <summary>Standard <c>gpsd</c> TCP port: 2947.</summary>
    public const int DefaultPort = 2947;

    /// <summary>Default TTL for auxiliary <c>SKY</c> and <c>ATT</c> metadata.</summary>
    public static readonly TimeSpan DefaultAuxiliaryFieldTtl = TimeSpan.FromSeconds(10);

    private static readonly byte[] WatchCommandBytes =
        Encoding.ASCII.GetBytes("?WATCH={\"enable\":true,\"json\":true}\n");

    private readonly Func<CancellationToken, ValueTask<Stream>> _openStream;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<GpsdPositionSource> _logger;
    private readonly TimeSpan _reconnectDelay;
    private readonly TimeSpan _auxiliaryFieldTtl;

    /// <summary>Creates a <c>gpsd</c> position source connecting to <paramref name="host"/>:<paramref name="port"/>.</summary>
    /// <param name="host">Hostname or IP address of the <c>gpsd</c> server (e.g. <c>"localhost"</c> or <c>"openplotter.local"</c>).</param>
    /// <param name="port">TCP port (defaults to <see cref="DefaultPort"/>, 2947).</param>
    /// <param name="displayName">Optional display name.</param>
    /// <param name="timeProvider">Clock for receive timestamps and reconnect delays.</param>
    /// <param name="loggerFactory">Optional logger factory.</param>
    /// <param name="reconnectDelay">Wait before reconnecting after a dropped or refused connection.</param>
    /// <param name="auxiliaryFieldTtl">Maximum age for auxiliary <c>SKY</c>/<c>ATT</c> fields merged onto <c>TPV</c> fixes.</param>
    public GpsdPositionSource(
        string host = "localhost",
        int port = DefaultPort,
        string? displayName = null,
        TimeProvider? timeProvider = null,
        ILoggerFactory? loggerFactory = null,
        TimeSpan? reconnectDelay = null,
        TimeSpan? auxiliaryFieldTtl = null)
        : this(
            ct => OpenTcpStreamAsync(host, port, ct),
            string.IsNullOrWhiteSpace(displayName) ? $"gpsd ({host}:{port})" : displayName,
            $"gpsd TCP JSON stream from {host}:{port}.",
            timeProvider,
            loggerFactory,
            reconnectDelay,
            auxiliaryFieldTtl)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(port);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, IPEndPoint.MaxPort);
    }

    /// <summary>Creates a <c>gpsd</c> position source over a custom stream factory (useful for tests or tunneled sockets).</summary>
    /// <param name="openStream">Factory returning a connected read/write stream for each session.</param>
    /// <param name="displayName">Display name for this source.</param>
    /// <param name="description">Optional longer description.</param>
    /// <param name="timeProvider">Clock for receive timestamps and reconnect delays.</param>
    /// <param name="loggerFactory">Optional logger factory.</param>
    /// <param name="reconnectDelay">Wait before reconnecting after a failure.</param>
    /// <param name="auxiliaryFieldTtl">Maximum age for auxiliary <c>SKY</c>/<c>ATT</c> metadata.</param>
    public GpsdPositionSource(
        Func<CancellationToken, ValueTask<Stream>> openStream,
        string displayName,
        string? description = null,
        TimeProvider? timeProvider = null,
        ILoggerFactory? loggerFactory = null,
        TimeSpan? reconnectDelay = null,
        TimeSpan? auxiliaryFieldTtl = null)
    {
        ArgumentNullException.ThrowIfNull(openStream);
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        _openStream = openStream;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = (loggerFactory ?? NullLoggerFactory.Instance).CreateLogger<GpsdPositionSource>();
        _reconnectDelay = reconnectDelay ?? TimeSpan.FromSeconds(5);
        _auxiliaryFieldTtl = auxiliaryFieldTtl ?? DefaultAuxiliaryFieldTtl;

        Metadata = new PositionSourceMetadata
        {
            DisplayName = displayName,
            Description = description ?? "gpsd JSON stream.",
            ProvidesPosition = true,
            ProvidesHeading = true,
            SupportsOneShotQuery = false,
        };
    }

    /// <inheritdoc />
    public PositionSourceMetadata Metadata { get; }

    /// <inheritdoc />
    public IPositionSubscription Subscribe(PositionSubscriptionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new GpsdSubscription(
            _openStream,
            Metadata.DisplayName,
            _timeProvider,
            _logger,
            _reconnectDelay,
            _auxiliaryFieldTtl,
            startImmediately: true);
    }

    /// <inheritdoc />
    public async Task<PositionFix?> GetCurrentPositionAsync(
        PositionSubscriptionRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        var tcs = new TaskCompletionSource<PositionFix?>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var subscription = new GpsdSubscription(
            _openStream,
            Metadata.DisplayName,
            _timeProvider,
            _logger,
            _reconnectDelay,
            _auxiliaryFieldTtl,
            startImmediately: false);

        void OnFix(object? sender, PositionFix fix)
        {
            if (fix.Quality != PositionFixQuality.NoFix)
            {
                tcs.TrySetResult(fix);
            }
        }

        void OnStatus(object? sender, EventArgs e)
        {
            var state = subscription.ConnectionStatus.State;
            if (state is PositionConnectionState.PermissionDenied
                or PositionConnectionState.Unavailable
                or PositionConnectionState.Stopped)
            {
                tcs.TrySetResult(null);
            }
        }

        subscription.FixReceived += OnFix;
        subscription.ConnectionStatusChanged += OnStatus;
        try
        {
            subscription.Start();
            using var registration = cancellationToken.Register(
                static state => ((TaskCompletionSource<PositionFix?>)state!).TrySetCanceled(),
                tcs);
            return await tcs.Task.ConfigureAwait(false);
        }
        finally
        {
            subscription.FixReceived -= OnFix;
            subscription.ConnectionStatusChanged -= OnStatus;
        }
    }

    private static async ValueTask<Stream> OpenTcpStreamAsync(string host, int port, CancellationToken ct)
    {
        var client = new TcpClient();
        try
        {
            await client.ConnectAsync(host, port, ct).ConfigureAwait(false);
            return new OwnedNetworkStream(client);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private sealed class OwnedNetworkStream(TcpClient client) : Stream
    {
        private readonly NetworkStream _inner = client.GetStream();

        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => _inner.CanWrite;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => _inner.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken) => _inner.FlushAsync(cancellationToken);
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            _inner.ReadAsync(buffer, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => _inner.Write(buffer, offset, count);
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            _inner.WriteAsync(buffer, cancellationToken);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _inner.Dispose();
                client.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    private sealed class GpsdSubscription : IPositionSubscription
    {
        private readonly Func<CancellationToken, ValueTask<Stream>> _openStream;
        private readonly string _displayName;
        private readonly TimeProvider _timeProvider;
        private readonly ILogger _logger;
        private readonly TimeSpan _reconnectDelay;
        private readonly TimeSpan _auxTtl;
        private readonly CancellationTokenSource _cts = new();
        private Task _pumpTask = Task.CompletedTask;
        private volatile PositionConnectionStatus _connectionStatus = PositionConnectionStatus.Connecting;

        private (double Hdop, DateTimeOffset At)? _hdop;
        private (int Sats, DateTimeOffset At)? _satellites;
        private (Angle Heading, DateTimeOffset At)? _heading;

        public GpsdSubscription(
            Func<CancellationToken, ValueTask<Stream>> openStream,
            string displayName,
            TimeProvider timeProvider,
            ILogger logger,
            TimeSpan reconnectDelay,
            TimeSpan auxTtl,
            bool startImmediately)
        {
            _openStream = openStream;
            _displayName = displayName;
            _timeProvider = timeProvider;
            _logger = logger;
            _reconnectDelay = reconnectDelay;
            _auxTtl = auxTtl;
            if (startImmediately)
            {
                Start();
            }
        }

        public void Start() => _pumpTask = Task.Run(() => PumpLoopAsync(_cts.Token));

        public PositionConnectionStatus ConnectionStatus => _connectionStatus;

        public event EventHandler? ConnectionStatusChanged;
        public event EventHandler<PositionFix>? FixReceived;
        public event EventHandler<HeadingReading>? HeadingReceived;

        private async Task PumpLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await using var stream = await _openStream(ct).ConfigureAwait(false);
                    if (stream.CanWrite)
                    {
                        await stream.WriteAsync(WatchCommandBytes, ct).ConfigureAwait(false);
                        await stream.FlushAsync(ct).ConfigureAwait(false);
                    }

                    SetStatus(PositionConnectionStatus.AcquiringFix);

                    using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
                    while (!ct.IsCancellationRequested)
                    {
                        var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                        if (line is null)
                        {
                            break;
                        }

                        if (!GpsdJsonParser.TryParseLine(line, out var tpv, out var sky, out var att))
                        {
                            continue;
                        }

                        var now = _timeProvider.GetUtcNow();
                        if (sky is not null)
                        {
                            if (sky.Hdop is { } h)
                            {
                                _hdop = (h, now);
                            }

                            if (sky.SatellitesInUse is { } s)
                            {
                                _satellites = (s, now);
                            }
                        }
                        else if (att is { Heading: { } hdg })
                        {
                            _heading = (hdg, now);
                            HeadingReceived?.Invoke(this, new HeadingReading
                            {
                                Timestamp = att.Timestamp ?? now,
                                ReceivedAt = now,
                                Heading = hdg,
                            });
                        }
                        else if (tpv is not null)
                        {
                            if (!tpv.HasFix)
                            {
                                SetStatus(PositionConnectionStatus.NoFix);
                                continue;
                            }

                            SetStatus(PositionConnectionStatus.Connected);
                            FixReceived?.Invoke(this, new PositionFix
                            {
                                Latitude = tpv.Latitude!.Value,
                                Longitude = tpv.Longitude!.Value,
                                Timestamp = tpv.Timestamp ?? now,
                                ReceivedAt = now,
                                CourseOverGround = tpv.CourseOverGround,
                                SpeedOverGround = tpv.SpeedOverGround,
                                Heading = Fresh(_heading, now),
                                MagneticVariation = tpv.MagneticVariation,
                                Quality = tpv.Quality,
                                HorizontalAccuracy = tpv.HorizontalAccuracy,
                                Altitude = tpv.Altitude,
                                VerticalAccuracy = tpv.VerticalAccuracy,
                                Hdop = Fresh(_hdop, now),
                                SatellitesInUse = Fresh(_satellites, now),
                            });
                        }
                    }

                    if (ct.IsCancellationRequested)
                    {
                        break;
                    }

                    // Server closed socket; reconnect after delay.
                    SetStatus(new PositionConnectionStatus
                    {
                        State = PositionConnectionState.WaitingToRetry,
                        Error = "gpsd closed the connection.",
                        RetryAt = _timeProvider.GetUtcNow() + _reconnectDelay,
                    });
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    _logger.LogWarning(ex, "gpsd source '{Name}' failed; reconnecting in {Delay}.", _displayName, _reconnectDelay);
                    SetStatus(new PositionConnectionStatus
                    {
                        State = PositionConnectionState.WaitingToRetry,
                        Error = ex.Message,
                        Failure = PositionConnectionFailures.Classify(ex),
                        RetryAt = _timeProvider.GetUtcNow() + _reconnectDelay,
                    });
                }

                try
                {
                    await Task.Delay(_reconnectDelay, _timeProvider, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                SetStatus(_connectionStatus with { State = PositionConnectionState.Connecting, RetryAt = null });
            }
        }

        private T? Fresh<T>((T Value, DateTimeOffset At)? sample, DateTimeOffset now) where T : struct =>
            sample is { } s && now - s.At <= _auxTtl ? s.Value : null;

        private void SetStatus(PositionConnectionStatus status)
        {
            if (_connectionStatus == status)
            {
                return;
            }

            _connectionStatus = status;
            ConnectionStatusChanged?.Invoke(this, EventArgs.Empty);
        }

        public async ValueTask DisposeAsync()
        {
            await _cts.CancelAsync().ConfigureAwait(false);
            try
            {
                await _pumpTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected on shutdown.
            }

            _cts.Dispose();
        }
    }
}
