using System.Threading.Channels;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.Ais.V1;
using EncDotNet.S100.Core;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EncDotNet.S100.Addins.Ais;

/// <summary>
/// <see cref="IAisMessageSource"/> adapter backed by a gRPC
/// <c>encdotnet.s100.addins.ais.v1.AisProvider</c> service — either a locally
/// supervised <see cref="OutOfProcAddinHost"/> over Unix Domain Socket or a
/// remote HTTP/2 TLS endpoint.
/// </summary>
public sealed class GrpcAisMessageSource : IAisMessageSource
{
    private readonly Func<GrpcChannel?> _channelAccessor;
    private readonly OutOfProcAddinHost? _host;
    private readonly IReadOnlyDictionary<string, string> _config;
    private readonly ILogger<GrpcAisMessageSource> _logger;
    private readonly TimeSpan _initialReconnectDelay;
    private readonly TimeSpan _maxReconnectDelay;
    private volatile AisSourceMetadata _metadata;

    /// <summary>Creates a gRPC AIS message source over a supervised <see cref="OutOfProcAddinHost"/>.</summary>
    /// <param name="host">The supervised out-of-process add-in host.</param>
    /// <param name="config">Resolved configuration key/value pairs sent in <see cref="AisSubscribeCommand.Config"/>.</param>
    /// <param name="loggerFactory">Optional logger factory.</param>
    /// <param name="initialReconnectDelay">Initial backoff before reconnecting a dropped gRPC stream.</param>
    /// <param name="maxReconnectDelay">Maximum reconnect backoff.</param>
    /// <param name="metadata">Display metadata, or <see langword="null"/> for what the add-in says about itself.</param>
    public GrpcAisMessageSource(
        OutOfProcAddinHost host,
        IReadOnlyDictionary<string, string>? config = null,
        ILoggerFactory? loggerFactory = null,
        TimeSpan? initialReconnectDelay = null,
        TimeSpan? maxReconnectDelay = null,
        AisSourceMetadata? metadata = null)
        : this(
            () => host.Channel,
            metadata ?? new AisSourceMetadata
            {
                DisplayName = host.RuntimeManifest?.DisplayName
                    ?? host.ManifestFile.DisplayName
                    ?? host.ManifestFile.Id,
                Kind = DynamicSourceKind.Live,
                Description = host.RuntimeManifest?.Description
                    ?? $"Out-of-process gRPC AIS add-in ({host.ManifestFile.Id}).",
            },
            config,
            loggerFactory,
            initialReconnectDelay,
            maxReconnectDelay)
    {
        ArgumentNullException.ThrowIfNull(host);
        _host = host;
    }

    /// <summary>Creates a gRPC AIS message source over a direct (e.g. remote) <see cref="GrpcChannel"/>.</summary>
    /// <param name="channel">The gRPC channel.</param>
    /// <param name="metadata">Display metadata for this provider.</param>
    /// <param name="config">Resolved configuration key/value pairs sent in <see cref="AisSubscribeCommand.Config"/>.</param>
    /// <param name="loggerFactory">Optional logger factory.</param>
    /// <param name="initialReconnectDelay">Initial backoff before reconnecting a dropped gRPC stream.</param>
    /// <param name="maxReconnectDelay">Maximum reconnect backoff.</param>
    public GrpcAisMessageSource(
        GrpcChannel channel,
        AisSourceMetadata metadata,
        IReadOnlyDictionary<string, string>? config = null,
        ILoggerFactory? loggerFactory = null,
        TimeSpan? initialReconnectDelay = null,
        TimeSpan? maxReconnectDelay = null)
        : this(
            () => channel,
            metadata,
            config,
            loggerFactory,
            initialReconnectDelay,
            maxReconnectDelay)
    {
        ArgumentNullException.ThrowIfNull(channel);
    }

    private GrpcAisMessageSource(
        Func<GrpcChannel?> channelAccessor,
        AisSourceMetadata metadata,
        IReadOnlyDictionary<string, string>? config,
        ILoggerFactory? loggerFactory,
        TimeSpan? initialReconnectDelay,
        TimeSpan? maxReconnectDelay)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        _channelAccessor = channelAccessor;
        _metadata = metadata;
        _config = config is null
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : new Dictionary<string, string>(config, StringComparer.Ordinal);
        _logger = (loggerFactory ?? NullLoggerFactory.Instance).CreateLogger<GrpcAisMessageSource>();
        _initialReconnectDelay = initialReconnectDelay ?? TimeSpan.FromMilliseconds(250);
        _maxReconnectDelay = maxReconnectDelay ?? TimeSpan.FromSeconds(15);
    }

    /// <inheritdoc />
    /// <remarks>
    /// <see cref="AisSourceMetadata.Kind"/> is what it was created with until the
    /// provider has said what it is, before each stream.
    /// </remarks>
    public AisSourceMetadata Metadata => _metadata;

    /// <inheritdoc />
    public IAisSubscription Subscribe(AisSubscriptionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new GrpcAisSubscription(
            this,
            _channelAccessor,
            _host,
            Metadata.DisplayName,
            _config,
            request,
            _logger,
            _initialReconnectDelay,
            _maxReconnectDelay);
    }

    /// <summary>Asks the provider whether what it reports is real and current. One that doesn't answer the call is as it was created.</summary>
    private async Task LearnKindAsync(AisProvider.AisProviderClient client, CancellationToken cancellationToken)
    {
        try
        {
            var capabilities = await client.GetCapabilitiesAsync(
                new GetAisCapabilitiesRequest(),
                deadline: DateTime.UtcNow + AisEndpointProbe.DefaultTimeout,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            DynamicSourceKind? kind = capabilities.SourceKind switch
            {
                AisSourceKind.Live => DynamicSourceKind.Live,
                AisSourceKind.Simulated => DynamicSourceKind.Simulated,
                AisSourceKind.Replayed => DynamicSourceKind.Replayed,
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

    private sealed class GrpcAisSubscription : IAisSubscription
    {
        private readonly GrpcAisMessageSource _source;
        private readonly Func<GrpcChannel?> _channelAccessor;
        private readonly OutOfProcAddinHost? _host;
        private readonly string _displayName;
        private readonly IReadOnlyDictionary<string, string> _config;
        private readonly ILogger _logger;
        private readonly TimeSpan _initialReconnectDelay;
        private readonly TimeSpan _maxReconnectDelay;
        private readonly Lock _requestLock = new();
        private readonly Channel<AisClientCommand> _outbound = Channel.CreateUnbounded<AisClientCommand>(
            new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
        private readonly CancellationTokenSource _cts = new();
        private Task? _pumpTask;
        private bool _disposed;
        private AisSubscriptionRequest _activeRequest;
        private volatile AisConnectionStatus _streamStatus = AisConnectionStatus.Connecting;

        public GrpcAisSubscription(
            GrpcAisMessageSource source,
            Func<GrpcChannel?> channelAccessor,
            OutOfProcAddinHost? host,
            string displayName,
            IReadOnlyDictionary<string, string> config,
            AisSubscriptionRequest request,
            ILogger logger,
            TimeSpan initialReconnectDelay,
            TimeSpan maxReconnectDelay)
        {
            _source = source;
            _channelAccessor = channelAccessor;
            _host = host;
            _displayName = displayName;
            _config = config;
            _activeRequest = request;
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
            lock (_requestLock)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                _pumpTask ??= Task.Run(() => RunStreamLoopAsync(_cts.Token));
            }
        }

        public AisSubscriptionRequest ActiveRequest
        {
            get
            {
                lock (_requestLock)
                {
                    return _activeRequest;
                }
            }
        }

        /// <summary>The stream's status, unless the add-in process behind it isn't running.</summary>
        /// <summary>What an error names: the address, or a local add-in's name.</summary>
        private string Address => _host is null && _channelAccessor() is { } channel ? channel.Target : _displayName;

        public AisConnectionStatus ConnectionStatus => _host?.Status switch
        {
            { State: OutOfProcAddinState.Restarting } restarting => new AisConnectionStatus
            {
                State = AisConnectionState.Restarting,
                RestartAttempt = restarting.RestartAttempt,
                MaxRestartAttempts = restarting.MaxRestartAttempts,
                Error = restarting.Error?.Detail ?? restarting.Error?.Message,
                Failure = restarting.Error,
            },
            { State: OutOfProcAddinState.Faulted or OutOfProcAddinState.Stopped } ended => new AisConnectionStatus
            {
                State = AisConnectionState.Stopped,
                RestartAttempt = ended.RestartAttempt,
                MaxRestartAttempts = ended.MaxRestartAttempts,
                Error = ended.Error?.Detail ?? ended.Error?.Message,
                Failure = ended.Error,
            },
            { State: OutOfProcAddinState.Starting } => AisConnectionStatus.Connecting,
            _ => _streamStatus,
        };

        public event EventHandler? ConnectionStatusChanged;
        public event EventHandler<AisPositionReport>? PositionReportReceived;
        public event EventHandler<AisStaticVoyageData>? StaticVoyageDataReceived;
        public event EventHandler<AisTargetLost>? TargetLost;

        public bool TryUpdateAreas(IReadOnlyList<BoundingBox>? areas)
        {
            var update = new AisUpdateAreaCommand();
            lock (_requestLock)
            {
                _activeRequest = _activeRequest with { Areas = areas };
                if (_activeRequest.Areas is { } requested)
                {
                    update.Area = Enclosing(requested);
                    update.Areas.AddRange(requested.Select(ToProto));
                }
            }

            _outbound.Writer.TryWrite(new AisClientCommand { UpdateArea = update });
            return true;
        }

        public bool TryUpdateMmsis(IReadOnlyCollection<uint>? mmsis)
        {
            var update = new AisUpdateMmsisCommand();
            lock (_requestLock)
            {
                _activeRequest = _activeRequest with { Mmsis = mmsis is null ? null : [.. mmsis] };
                if (_activeRequest.Mmsis is { Count: > 0 } requested)
                {
                    update.Mmsis.AddRange(requested);
                }
            }

            _outbound.Writer.TryWrite(new AisClientCommand { UpdateMmsis = update });
            return true;
        }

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
                    var client = new AisProvider.AisProviderClient(channel);
                    await _source.LearnKindAsync(client, ct).ConfigureAwait(false);
                    using var call = client.Stream(cancellationToken: ct);

                    // Send initial subscribe command with the latest active request.
                    await call.RequestStream.WriteAsync(BuildSubscribeCommand(ActiveRequest), ct).ConfigureAwait(false);
                    // Refused credentials stay refused until a batch proves otherwise.
                    if (!_streamStatus.IsAuthenticationFailure)
                    {
                        SetStreamStatus(AisConnectionStatus.Connected);
                    }

                    using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    var writerTask = ForwardOutboundCommandsAsync(call.RequestStream, sessionCts.Token);

                    try
                    {
                        await foreach (var batch in call.ResponseStream.ReadAllAsync(ct).ConfigureAwait(false))
                        {
                            // Accepting the stream isn't proof of service; a batch is.
                            attempt = 0;
                            DispatchBatch(batch);
                        }

                        // A server that ends the stream is retried after a wait, like one that fails.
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
                    var reported = _streamStatus is { State: AisConnectionState.WaitingToRetry } s ? s : null;
                    SetStreamStatus(new AisConnectionStatus
                    {
                        State = AisConnectionState.WaitingToRetry,
                        // What the provider said before it closed beats the transport's account of it.
                        Error = reported?.Error ?? AisEndpointProbe.ErrorText(ex),
                        Failure = reported?.Failure ?? AddinErrors.FromCall(ex, Address, AddinCapabilities.AisProviderV1),
                        IsAuthenticationFailure = reported?.IsAuthenticationFailure == true
                            || rpcStatus is StatusCode.Unauthenticated or StatusCode.PermissionDenied,
                        RetryAt = DateTimeOffset.UtcNow + wait,
                    });
                    _logger.LogWarning(ex, "gRPC AIS stream '{Name}' disconnected (attempt {Attempt}); reconnecting.", _displayName, attempt);
                    await DelayAsync(wait, ct).ConfigureAwait(false);
                    // Why it failed stays known until a try works.
                    SetStreamStatus(_streamStatus with { State = AisConnectionState.Connecting, RetryAt = null });
                }
            }
        }

        private async Task ForwardOutboundCommandsAsync(
            IClientStreamWriter<AisClientCommand> requestStream,
            CancellationToken ct)
        {
            await foreach (var cmd in _outbound.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                await requestStream.WriteAsync(cmd, ct).ConfigureAwait(false);
            }
        }

        private AisClientCommand BuildSubscribeCommand(AisSubscriptionRequest request)
        {
            var sub = new AisSubscribeCommand
            {
                IncludePositions = request.Include.HasFlag(AisMessageKinds.PositionReports),
                IncludeStatic = request.Include.HasFlag(AisMessageKinds.StaticVoyageData),
            };

            foreach (var (k, v) in _config)
            {
                sub.Config[k] = v;
            }

            if (request.Areas is { } areas)
            {
                sub.Area = Enclosing(areas);
                sub.Areas.AddRange(areas.Select(ToProto));
            }

            if (request.Mmsis is { Count: > 0 } mmsis)
            {
                sub.Mmsis.AddRange(mmsis);
            }

            return new AisClientCommand { Subscribe = sub };
        }

        private void OnHostStatusChanged(object? sender, EventArgs e) =>
            ConnectionStatusChanged?.Invoke(this, EventArgs.Empty);

        private void SetStreamStatus(AisConnectionStatus status)
        {
            if (_streamStatus == status)
            {
                return;
            }

            _streamStatus = status;
            ConnectionStatusChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>The status a provider reports about its own upstream.</summary>
        private static AisConnectionStatus? FromProto(AisStreamStatusProto proto)
        {
            var message = string.IsNullOrWhiteSpace(proto.Message) ? null : proto.Message;
            return proto.State switch
            {
                AisStreamState.Connecting => AisConnectionStatus.Connecting,
                AisStreamState.Streaming => AisConnectionStatus.Connected,
                AisStreamState.AuthFailed => new AisConnectionStatus
                {
                    State = AisConnectionState.WaitingToRetry,
                    Error = message,
                    Failure = new CodedError(ConnectionErrors.KeyRefused).WithDetail(message),
                    IsAuthenticationFailure = true,
                },
                AisStreamState.Reconnecting or AisStreamState.RateLimited or AisStreamState.Error => new AisConnectionStatus
                {
                    State = AisConnectionState.WaitingToRetry,
                    Error = message,
                    Failure = new CodedError(ConnectionErrors.ReportedBySource).WithDetail(message),
                },
                _ => null,
            };
        }

        private void DispatchBatch(AisServerBatch batch)
        {
            if (batch.Status is { } reported && FromProto(reported) is { } status)
            {
                SetStreamStatus(status);
            }
            else if (batch.Positions.Count + batch.StaticData.Count > 0)
            {
                // Reports again after a reported failure: it recovered.
                SetStreamStatus(AisConnectionStatus.Connected);
            }

            foreach (var pos in batch.Positions)
            {
                PositionReportReceived?.Invoke(this, FromProto(pos));
            }

            foreach (var stat in batch.StaticData)
            {
                StaticVoyageDataReceived?.Invoke(this, FromProto(stat));
            }

            foreach (var lost in batch.LostTargets)
            {
                TargetLost?.Invoke(this, new AisTargetLost
                {
                    Mmsi = lost.Mmsi,
                    Timestamp = DateTimeOffset.FromUnixTimeMilliseconds(lost.TimestampUnixMs),
                });
            }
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

        /// <summary>
        /// The one box for an add-in that predates <c>areas</c>: around all of
        /// them, since too much traffic beats missing the vessels near own ship.
        /// </summary>
        private static GeoBoundingBox Enclosing(IReadOnlyList<BoundingBox> areas) =>
            new()
            {
                SouthLatitude = areas.Min(a => a.SouthLatitude),
                WestLongitude = areas.Min(a => a.WestLongitude),
                NorthLatitude = areas.Max(a => a.NorthLatitude),
                EastLongitude = areas.Max(a => a.EastLongitude),
            };

        private static GeoBoundingBox ToProto(BoundingBox area) =>
            new()
            {
                SouthLatitude = area.SouthLatitude,
                WestLongitude = area.WestLongitude,
                NorthLatitude = area.NorthLatitude,
                EastLongitude = area.EastLongitude,
            };

        private static AisPositionReport FromProto(AisPositionReportProto proto) =>
            new()
            {
                Mmsi = proto.Mmsi,
                Timestamp = DateTimeOffset.FromUnixTimeMilliseconds(proto.TimestampUnixMs),
                Latitude = proto.Latitude,
                Longitude = proto.Longitude,
                CourseOverGround = proto.HasCourseOverGroundDeg ? Angle.FromDegrees(proto.CourseOverGroundDeg) : null,
                Heading = proto.HasHeadingDeg ? Angle.FromDegrees(proto.HeadingDeg) : null,
                SpeedOverGround = proto.HasSpeedOverGroundKnots ? Speed.FromKnots(proto.SpeedOverGroundKnots) : null,
                NavigationStatus = proto.HasNavigationStatus && Enum.IsDefined((AisNavigationStatus)proto.NavigationStatus)
                    ? (AisNavigationStatus)proto.NavigationStatus
                    : null,
                RateOfTurnDegPerMin = proto.HasRateOfTurnDegPerMin ? proto.RateOfTurnDegPerMin : null,
            };

        private static AisStaticVoyageData FromProto(AisStaticVoyageDataProto proto)
        {
            var shipType = (AisShipType)proto.ShipType;
            AisDimensions? dims = proto.Dimensions is { LengthMetres: > 0, BeamMetres: > 0 } d
                ? new AisDimensions
                {
                    LengthMetres = d.LengthMetres,
                    BeamMetres = d.BeamMetres,
                    BowOffsetMetres = d.BowOffsetMetres,
                    PortOffsetMetres = d.PortOffsetMetres,
                }
                : null;

            return new AisStaticVoyageData
            {
                Mmsi = proto.Mmsi,
                Timestamp = DateTimeOffset.FromUnixTimeMilliseconds(proto.TimestampUnixMs),
                ImoNumber = proto.HasImoNumber ? proto.ImoNumber : null,
                CallSign = proto.HasCallSign ? proto.CallSign : null,
                VesselName = proto.HasVesselName ? proto.VesselName : null,
                ShipType = shipType,
                ShipTypeClass = shipType.ToClass(),
                Dimensions = dims,
                DraughtMetres = proto.HasDraughtMetres ? proto.DraughtMetres : null,
                Destination = proto.HasDestination ? proto.Destination : null,
                Eta = proto.HasEtaUnixMs ? DateTimeOffset.FromUnixTimeMilliseconds(proto.EtaUnixMs) : null,
            };
        }

        public async ValueTask DisposeAsync()
        {
            Task? pumpTask;
            lock (_requestLock)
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
