using System.Threading.Channels;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.Position.V1;
using EncDotNet.S100.Core;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Position;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Timing;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using DomainAccuracy = EncDotNet.S100.DynamicSources.Position.PositionAccuracyPreference;
using ProtoAccuracy = EncDotNet.S100.Addins.Protocol.Position.V1.PositionAccuracyPreference;

namespace EncDotNet.S100.Addins.Position;

/// <summary>
/// <see cref="IPositionSource"/> adapter backed by a gRPC
/// <c>encdotnet.s100.addins.position.v1.PositionProvider</c> service — either a
/// locally supervised <see cref="OutOfProcAddinHost"/> over Unix Domain Socket
/// or a remote HTTP/2 TLS endpoint.
/// </summary>
public sealed class GrpcPositionSource : IPositionSource
{
    private readonly Func<GrpcChannel?> _channelAccessor;
    private readonly OutOfProcAddinHost? _host;
    private readonly IReadOnlyDictionary<string, string> _config;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<GrpcPositionSource> _logger;
    private readonly TimeSpan _initialReconnectDelay;
    private readonly TimeSpan _maxReconnectDelay;
    private volatile PositionSourceMetadata _metadata;

    /// <summary>Creates a gRPC position source over a supervised <see cref="OutOfProcAddinHost"/>.</summary>
    /// <param name="host">The supervised out-of-process add-in host.</param>
    /// <param name="config">Resolved configuration key/value pairs sent in <see cref="PositionSubscribeCommand.Config"/>.</param>
    /// <param name="loggerFactory">Optional logger factory.</param>
    /// <param name="timeProvider">Clock used for receive timestamps.</param>
    /// <param name="initialReconnectDelay">Initial backoff before reconnecting a dropped gRPC stream.</param>
    /// <param name="maxReconnectDelay">Maximum reconnect backoff.</param>
    /// <param name="metadata">Display metadata, or <see langword="null"/> to derive from the add-in manifest.</param>
    public GrpcPositionSource(
        OutOfProcAddinHost host,
        IReadOnlyDictionary<string, string>? config = null,
        ILoggerFactory? loggerFactory = null,
        TimeProvider? timeProvider = null,
        TimeSpan? initialReconnectDelay = null,
        TimeSpan? maxReconnectDelay = null,
        PositionSourceMetadata? metadata = null)
        : this(
            () => host.Channel,
            metadata ?? new PositionSourceMetadata
            {
                DisplayName = host.RuntimeManifest?.DisplayName
                    ?? host.ManifestFile.DisplayName
                    ?? host.ManifestFile.Id,
                Kind = DynamicSourceKind.Live,
                Description = host.RuntimeManifest?.Description
                    ?? $"Out-of-process gRPC position add-in ({host.ManifestFile.Id}).",
                ProvidesPosition = true,
                ProvidesHeading = true,
                SupportsOneShotQuery = true,
            },
            config,
            loggerFactory,
            timeProvider,
            initialReconnectDelay,
            maxReconnectDelay)
    {
        ArgumentNullException.ThrowIfNull(host);
        _host = host;
    }

    /// <summary>Creates a gRPC position source over a direct (for example remote) <see cref="GrpcChannel"/>.</summary>
    /// <param name="channel">The gRPC channel.</param>
    /// <param name="metadata">Display metadata for this provider.</param>
    /// <param name="config">Resolved configuration key/value pairs.</param>
    /// <param name="loggerFactory">Optional logger factory.</param>
    /// <param name="timeProvider">Clock used for receive timestamps.</param>
    /// <param name="initialReconnectDelay">Initial reconnect backoff.</param>
    /// <param name="maxReconnectDelay">Maximum reconnect backoff.</param>
    public GrpcPositionSource(
        GrpcChannel channel,
        PositionSourceMetadata metadata,
        IReadOnlyDictionary<string, string>? config = null,
        ILoggerFactory? loggerFactory = null,
        TimeProvider? timeProvider = null,
        TimeSpan? initialReconnectDelay = null,
        TimeSpan? maxReconnectDelay = null)
        : this(
            () => channel,
            metadata,
            config,
            loggerFactory,
            timeProvider,
            initialReconnectDelay,
            maxReconnectDelay)
    {
        ArgumentNullException.ThrowIfNull(channel);
    }

    private GrpcPositionSource(
        Func<GrpcChannel?> channelAccessor,
        PositionSourceMetadata metadata,
        IReadOnlyDictionary<string, string>? config,
        ILoggerFactory? loggerFactory,
        TimeProvider? timeProvider,
        TimeSpan? initialReconnectDelay,
        TimeSpan? maxReconnectDelay)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        _channelAccessor = channelAccessor;
        _metadata = metadata;
        _config = config is null
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : new Dictionary<string, string>(config, StringComparer.Ordinal);
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = (loggerFactory ?? NullLoggerFactory.Instance).CreateLogger<GrpcPositionSource>();
        _initialReconnectDelay = initialReconnectDelay ?? TimeSpan.FromMilliseconds(250);
        _maxReconnectDelay = maxReconnectDelay ?? TimeSpan.FromSeconds(15);
    }

    /// <inheritdoc />
    /// <remarks>
    /// <see cref="PositionSourceMetadata.Kind"/> is what it was created with until the
    /// provider has said what it is, before each stream.
    /// </remarks>
    public PositionSourceMetadata Metadata => _metadata;

    /// <inheritdoc />
    public IPositionSubscription Subscribe(PositionSubscriptionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new GrpcPositionSubscription(
            this,
            _channelAccessor,
            _host,
            Metadata.DisplayName,
            _config,
            request,
            _timeProvider,
            _logger,
            _initialReconnectDelay,
            _maxReconnectDelay);
    }

    /// <inheritdoc />
    public async Task<PositionFix?> GetCurrentPositionAsync(
        PositionSubscriptionRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        var effective = request ?? PositionSubscriptionRequest.Default;
        var channel = _channelAccessor();
        if (channel is not null)
        {
            try
            {
                var client = new PositionProvider.PositionProviderClient(channel);
                var rpcRequest = new GetCurrentPositionRequest
                {
                    DesiredAccuracy = ToProto(effective.DesiredAccuracy),
                    TimeoutMs = 10_000,
                };
                foreach (var (k, v) in _config)
                {
                    rpcRequest.Config[k] = v;
                }

                var response = await client.GetCurrentPositionAsync(rpcRequest, cancellationToken: cancellationToken).ConfigureAwait(false);
                if (response.Fix is { } fix)
                {
                    var converted = FromProto(fix, _timeProvider.GetUtcNow());
                    return converted.Quality == PositionFixQuality.NoFix ? null : converted;
                }

                return null;
            }
            catch (RpcException ex) when (ex.StatusCode == StatusCode.Unimplemented)
            {
                // Fall back to a short-lived streaming subscription when the provider
                // doesn't implement the optional unary GetCurrentPosition RPC.
            }
        }

        return await OneShotViaStreamAsync(effective, cancellationToken).ConfigureAwait(false);
    }

    private async Task<PositionFix?> OneShotViaStreamAsync(PositionSubscriptionRequest request, CancellationToken ct)
    {
        var tcs = new TaskCompletionSource<PositionFix?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var subscription = Subscribe(request);

        void OnFix(object? sender, PositionFix fix)
        {
            if (fix.Quality != PositionFixQuality.NoFix)
            {
                tcs.TrySetResult(fix);
            }
        }

        void OnStatus(object? sender, EventArgs e)
        {
            if (subscription.ConnectionStatus.State is PositionConnectionState.PermissionDenied
                or PositionConnectionState.Unavailable
                or PositionConnectionState.Stopped)
            {
                tcs.TrySetResult(null);
            }
        }

        await using (subscription.ConfigureAwait(false))
        {
            subscription.FixReceived += OnFix;
            subscription.ConnectionStatusChanged += OnStatus;
            try
            {
                subscription.Start();
                OnStatus(subscription, EventArgs.Empty);
                using var registration = ct.Register(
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
    }

    internal static ProtoAccuracy ToProto(DomainAccuracy accuracy) => accuracy switch
    {
        DomainAccuracy.High => ProtoAccuracy.PositionAccuracyHigh,
        DomainAccuracy.Balanced => ProtoAccuracy.PositionAccuracyBalanced,
        DomainAccuracy.Coarse => ProtoAccuracy.PositionAccuracyCoarse,
        _ => ProtoAccuracy.PositionAccuracyUnspecified,
    };

    internal static PositionFixQuality FromProto(PositionFixQualityProto quality) => quality switch
    {
        PositionFixQualityProto.PositionFixQualityNoFix => PositionFixQuality.NoFix,
        PositionFixQualityProto.PositionFixQualityNetwork => PositionFixQuality.Network,
        PositionFixQualityProto.PositionFixQualityAutonomous => PositionFixQuality.Autonomous,
        PositionFixQualityProto.PositionFixQualityDifferential => PositionFixQuality.Differential,
        PositionFixQualityProto.PositionFixQualityRtkFloat => PositionFixQuality.RtkFloat,
        PositionFixQualityProto.PositionFixQualityRtkFixed => PositionFixQuality.RtkFixed,
        PositionFixQualityProto.PositionFixQualityDeadReckoned => PositionFixQuality.DeadReckoned,
        PositionFixQualityProto.PositionFixQualitySimulated => PositionFixQuality.Simulated,
        _ => PositionFixQuality.Unknown,
    };

    internal static PositionFix FromProto(PositionFixProto proto, DateTimeOffset receivedAt) =>
        new()
        {
            Timestamp = DateTimeOffset.FromUnixTimeMilliseconds(proto.TimestampUnixMs),
            ReceivedAt = receivedAt,
            Latitude = proto.Latitude,
            Longitude = proto.Longitude,
            Altitude = proto.HasAltitudeMetres ? Length.FromMetres(proto.AltitudeMetres) : null,
            CourseOverGround = proto.HasCourseOverGroundDeg ? Angle.FromDegrees(proto.CourseOverGroundDeg) : null,
            SpeedOverGround = proto.HasSpeedOverGroundKnots ? Speed.FromKnots(proto.SpeedOverGroundKnots) : null,
            Heading = proto.HasHeadingDeg ? Angle.FromDegrees(proto.HeadingDeg) : null,
            RateOfTurnDegPerMin = proto.HasRateOfTurnDegPerMin ? proto.RateOfTurnDegPerMin : null,
            MagneticVariation = proto.HasMagneticVariationDeg ? Angle.FromDegrees(proto.MagneticVariationDeg) : null,
            HorizontalAccuracy = proto.HasHorizontalAccuracyMetres ? Length.FromMetres(proto.HorizontalAccuracyMetres) : null,
            VerticalAccuracy = proto.HasVerticalAccuracyMetres ? Length.FromMetres(proto.VerticalAccuracyMetres) : null,
            Hdop = proto.HasHdop ? proto.Hdop : null,
            SatellitesInUse = proto.HasSatellitesInUse ? proto.SatellitesInUse : null,
            Quality = FromProto(proto.Quality),
        };

    internal static HeadingReading FromProto(HeadingReadingProto proto, DateTimeOffset receivedAt) =>
        new()
        {
            Timestamp = DateTimeOffset.FromUnixTimeMilliseconds(proto.TimestampUnixMs),
            ReceivedAt = receivedAt,
            Heading = proto.HasHeadingDeg ? Angle.FromDegrees(proto.HeadingDeg) : null,
            RateOfTurnDegPerMin = proto.HasRateOfTurnDegPerMin ? proto.RateOfTurnDegPerMin : null,
            MagneticVariation = proto.HasMagneticVariationDeg ? Angle.FromDegrees(proto.MagneticVariationDeg) : null,
        };

    /// <summary>Asks the provider whether what it reports is real and current. One that doesn't answer the call is as it was created.</summary>
    private async Task LearnKindAsync(PositionProvider.PositionProviderClient client, CancellationToken cancellationToken)
    {
        try
        {
            var capabilities = await client.GetCapabilitiesAsync(
                new GetPositionCapabilitiesRequest(),
                deadline: DateTime.UtcNow + PositionEndpointProbe.DefaultTimeout,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            DynamicSourceKind? kind = capabilities.SourceKind switch
            {
                PositionSourceKind.Live => DynamicSourceKind.Live,
                PositionSourceKind.Simulated => DynamicSourceKind.Simulated,
                PositionSourceKind.Replayed => DynamicSourceKind.Replayed,
                _ => null,
            };
            if (kind is { } declared)
            {
                _metadata = _metadata with { Kind = declared };
            }
        }
        catch (RpcException ex) when (ex.StatusCode != StatusCode.Unavailable && !cancellationToken.IsCancellationRequested)
        {
            // Not worth losing the stream for, which reports what else is wrong.
            _logger.LogDebug(ex, "{Provider} didn't say whether it's live.", _metadata.DisplayName);
        }
    }

    private sealed class GrpcPositionSubscription : IPositionSubscription
    {
        private readonly GrpcPositionSource _source;
        private readonly Func<GrpcChannel?> _channelAccessor;
        private readonly OutOfProcAddinHost? _host;
        private readonly string _displayName;
        private readonly IReadOnlyDictionary<string, string> _config;
        private readonly PositionSubscriptionRequest _request;
        private readonly TimeProvider _timeProvider;
        private readonly ILogger _logger;
        private readonly TimeSpan _initialReconnectDelay;
        private readonly TimeSpan _maxReconnectDelay;
        private readonly Channel<PositionClientCommand> _outbound = Channel.CreateUnbounded<PositionClientCommand>(
            new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
        private readonly CancellationTokenSource _cts = new();
        private readonly Lock _startLock = new();
        private Task? _pumpTask;
        private bool _disposed;
        private volatile PositionConnectionStatus _streamStatus = PositionConnectionStatus.Connecting;

        public GrpcPositionSubscription(
            GrpcPositionSource source,
            Func<GrpcChannel?> channelAccessor,
            OutOfProcAddinHost? host,
            string displayName,
            IReadOnlyDictionary<string, string> config,
            PositionSubscriptionRequest request,
            TimeProvider timeProvider,
            ILogger logger,
            TimeSpan initialReconnectDelay,
            TimeSpan maxReconnectDelay)
        {
            _source = source;
            _channelAccessor = channelAccessor;
            _host = host;
            _displayName = displayName;
            _config = config;
            _request = request;
            _timeProvider = timeProvider;
            _logger = logger;
            _initialReconnectDelay = initialReconnectDelay;
            _maxReconnectDelay = maxReconnectDelay;
            if (_host is not null)
            {
                _host.StatusChanged += OnHostStatusChanged;
            }
        }

        public void Start()
        {
            lock (_startLock)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                _pumpTask ??= Task.Run(() => RunStreamLoopAsync(_cts.Token));
            }
        }

        /// <summary>What an error names: the address, or a local add-in's name.</summary>
        private string Address => _host is null && _channelAccessor() is { } channel ? channel.Target : _displayName;

        public PositionConnectionStatus ConnectionStatus => _host?.Status switch
        {
            { State: OutOfProcAddinState.Restarting } restarting => new PositionConnectionStatus
            {
                State = PositionConnectionState.Restarting,
                RestartAttempt = restarting.RestartAttempt,
                MaxRestartAttempts = restarting.MaxRestartAttempts,
                Error = restarting.Error?.Detail ?? restarting.Error?.Message,
                Failure = restarting.Error,
            },
            { State: OutOfProcAddinState.Faulted or OutOfProcAddinState.Stopped } ended => new PositionConnectionStatus
            {
                State = PositionConnectionState.Stopped,
                RestartAttempt = ended.RestartAttempt,
                MaxRestartAttempts = ended.MaxRestartAttempts,
                Error = ended.Error?.Detail ?? ended.Error?.Message,
                Failure = ended.Error,
            },
            { State: OutOfProcAddinState.Starting } => PositionConnectionStatus.Connecting,
            _ => _streamStatus,
        };

        public event EventHandler? ConnectionStatusChanged;
        public event EventHandler<PositionFix>? FixReceived;
        public event EventHandler<HeadingReading>? HeadingReceived;

        private async Task RunStreamLoopAsync(CancellationToken ct)
        {
            var attempt = 0;
            while (!ct.IsCancellationRequested)
            {
                var channel = _channelAccessor();
                if (channel is null)
                {
                    await DelayAsync(BackoffFor(++attempt), ct).ConfigureAwait(false);
                    continue;
                }

                try
                {
                    var client = new PositionProvider.PositionProviderClient(channel);
                    await _source.LearnKindAsync(client, ct).ConfigureAwait(false);
                    using var call = client.Stream(cancellationToken: ct);
                    await call.RequestStream.WriteAsync(BuildSubscribeCommand(), ct).ConfigureAwait(false);
                    if (!_streamStatus.IsAuthenticationFailure)
                    {
                        SetStreamStatus(PositionConnectionStatus.AcquiringFix);
                    }

                    using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    var writerTask = ForwardOutboundCommandsAsync(call.RequestStream, sessionCts.Token);

                    try
                    {
                        await foreach (var evt in call.ResponseStream.ReadAllAsync(ct).ConfigureAwait(false))
                        {
                            attempt = 0;
                            DispatchEvent(evt);
                        }

                        throw new RpcException(new Status(StatusCode.Unavailable, "The server closed the stream."));
                    }
                    finally
                    {
                        await sessionCts.CancelAsync().ConfigureAwait(false);
                        try
                        {
                            await writerTask.ConfigureAwait(false);
                        }
                        catch (OperationCanceledException)
                        {
                            // Normal session teardown.
                        }
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch (RpcException ex) when (ct.IsCancellationRequested && ex.StatusCode == StatusCode.Cancelled)
                {
                    break;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    attempt++;
                    var wait = BackoffFor(attempt);
                    var rpcStatus = (ex as RpcException)?.StatusCode;
                    var reported = _streamStatus is { State: PositionConnectionState.WaitingToRetry } s ? s : null;
                    SetStreamStatus(new PositionConnectionStatus
                    {
                        State = PositionConnectionState.WaitingToRetry,
                        Error = reported?.Error ?? PositionEndpointProbe.ErrorText(ex),
                        Failure = reported?.Failure ?? AddinErrors.FromCall(ex, Address, AddinCapabilities.PositionProviderV1),
                        IsAuthenticationFailure = reported?.IsAuthenticationFailure == true
                            || rpcStatus is StatusCode.Unauthenticated or StatusCode.PermissionDenied,
                        RetryAt = _timeProvider.GetRealTime().GetUtcNow() + wait,
                    });
                    _logger.LogWarning(ex, "gRPC position stream '{Name}' disconnected (attempt {Attempt}); reconnecting.", _displayName, attempt);
                    await DelayAsync(wait, ct).ConfigureAwait(false);
                    SetStreamStatus(_streamStatus with { State = PositionConnectionState.Connecting, RetryAt = null });
                }
            }
        }

        private async Task ForwardOutboundCommandsAsync(
            IClientStreamWriter<PositionClientCommand> requestStream,
            CancellationToken ct)
        {
            await foreach (var cmd in _outbound.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                await requestStream.WriteAsync(cmd, ct).ConfigureAwait(false);
            }
        }

        private PositionClientCommand BuildSubscribeCommand()
        {
            var sub = new PositionSubscribeCommand
            {
                DesiredAccuracy = ToProto(_request.DesiredAccuracy),
            };
            if (_request.MinUpdateInterval is { } interval && interval > TimeSpan.Zero)
            {
                sub.MinUpdateIntervalMs = (uint)Math.Clamp(interval.TotalMilliseconds, 1, uint.MaxValue);
            }

            if (_request.MinDistanceMetres is { } distance && distance >= 0)
            {
                sub.MinDistanceMetres = distance;
            }

            foreach (var (k, v) in _config)
            {
                sub.Config[k] = v;
            }

            return new PositionClientCommand { Subscribe = sub };
        }

        private void DispatchEvent(PositionServerEvent evt)
        {
            var now = _timeProvider.GetUtcNow();
            if (evt.Status is { } reported && StatusFromProto(reported) is { } status)
            {
                SetStreamStatus(status);
            }
            else if (evt.Fixes.Count > 0)
            {
                SetStreamStatus(PositionConnectionStatus.Connected);
            }

            foreach (var fixProto in evt.Fixes)
            {
                var fix = FromProto(fixProto, now);
                if (fix.Quality == PositionFixQuality.NoFix)
                {
                    SetStreamStatus(PositionConnectionStatus.NoFix);
                }
                else
                {
                    SetStreamStatus(PositionConnectionStatus.Connected);
                    FixReceived?.Invoke(this, fix);
                }
            }

            if (evt.Heading is { } headingProto)
            {
                HeadingReceived?.Invoke(this, FromProto(headingProto, now));
            }
        }

        private static PositionConnectionStatus? StatusFromProto(PositionStreamStatusProto proto)
        {
            var message = string.IsNullOrWhiteSpace(proto.Message) ? null : proto.Message;
            return proto.State switch
            {
                PositionStreamState.Connecting => PositionConnectionStatus.Connecting,
                PositionStreamState.AcquiringFix => PositionConnectionStatus.AcquiringFix,
                PositionStreamState.Streaming => PositionConnectionStatus.Connected,
                PositionStreamState.NoFix => new PositionConnectionStatus { State = PositionConnectionState.NoFix, Error = message },
                PositionStreamState.PermissionDenied => new PositionConnectionStatus
                {
                    State = PositionConnectionState.PermissionDenied,
                    Error = message,
                    Failure = new CodedError(ConnectionErrors.NoPermission).WithDetail(message),
                },
                PositionStreamState.Unavailable => new PositionConnectionStatus
                {
                    State = PositionConnectionState.Unavailable,
                    Error = message,
                    Failure = new CodedError(ConnectionErrors.Unavailable).WithDetail(message),
                },
                PositionStreamState.AuthFailed => new PositionConnectionStatus
                {
                    State = PositionConnectionState.WaitingToRetry,
                    Error = message,
                    Failure = new CodedError(ConnectionErrors.KeyRefused).WithDetail(message),
                    IsAuthenticationFailure = true,
                },
                PositionStreamState.Reconnecting or PositionStreamState.Error => new PositionConnectionStatus
                {
                    State = PositionConnectionState.WaitingToRetry,
                    Error = message,
                    Failure = new CodedError(ConnectionErrors.ReportedBySource).WithDetail(message),
                },
                _ => null,
            };
        }

        private void OnHostStatusChanged(object? sender, EventArgs e) =>
            ConnectionStatusChanged?.Invoke(this, EventArgs.Empty);

        private void SetStreamStatus(PositionConnectionStatus status)
        {
            if (_streamStatus == status)
            {
                return;
            }

            _streamStatus = status;
            ConnectionStatusChanged?.Invoke(this, EventArgs.Empty);
        }

        private TimeSpan BackoffFor(int attempt) =>
            TimeSpan.FromMilliseconds(Math.Min(
                _maxReconnectDelay.TotalMilliseconds,
                _initialReconnectDelay.TotalMilliseconds * Math.Pow(2, Math.Max(0, attempt - 1))));

        private static async Task DelayAsync(TimeSpan delay, CancellationToken ct)
        {
            try
            {
                await Task.Delay(delay, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Shutdown.
            }
        }

        public async ValueTask DisposeAsync()
        {
            Task? pumpTask;
            lock (_startLock)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                pumpTask = _pumpTask;
            }

            if (_host is not null)
            {
                _host.StatusChanged -= OnHostStatusChanged;
            }

            _outbound.Writer.TryComplete();
            await _cts.CancelAsync().ConfigureAwait(false);
            try
            {
                if (pumpTask is not null)
                {
                    await pumpTask.ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                // Expected.
            }

            _cts.Dispose();
        }
    }
}
