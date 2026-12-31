using System.Net.Sockets;
using System.Runtime.CompilerServices;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.Host.V1;
using EncDotNet.S100.Addins.Protocol.V1;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.Extensions.Options;
using ProtoHost = EncDotNet.S100.Addins.Protocol.Host.V1;

namespace EncDotNet.S100.Addins.Sdk;

/// <summary>The <see cref="IHostContext"/> over the host's socket.</summary>
internal sealed class HostContext : IHostContext, IDisposable
{
    private readonly GrpcChannel? _channel;
    private readonly Metadata _headers = [];
    private readonly HashSet<string> _declared;
    private readonly Lock _gate = new();
    private Task<GetServicesResponse>? _services;

    public HostContext(IOptions<AddinHostContextOptions> options, AddinManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(manifest);
        _declared = new HashSet<string>(manifest.HostServices, StringComparer.Ordinal);
        if (options.Value is { SocketPath: { Length: > 0 } socketPath, Token: { Length: > 0 } token })
        {
            _channel = CreateChannel(socketPath);
            _headers.Add(AddinHostServices.TokenMetadataKey, token);
        }

        OwnShip = new OwnShipClient(this);
        Environment = new EnvironmentClient(this);
        View = new ViewClient(this);
        Fleet = new FleetClient(this);
    }

    public bool IsConnected => _channel is not null;

    public IHostOwnShipClient OwnShip { get; }

    public IHostEnvironmentClient Environment { get; }

    public IHostViewClient View { get; }

    public IHostFleetClient Fleet { get; }

    public async Task<string?> GetHostNameAsync(CancellationToken cancellationToken = default) =>
        _channel is null ? null : (await GetServicesAsync(cancellationToken).ConfigureAwait(false)).HostName;

    public void Dispose() => _channel?.Dispose();

    internal async ValueTask<HostServiceAvailability> StatusOfAsync(string serviceId, CancellationToken cancellationToken)
    {
        if (!_declared.Contains(serviceId))
        {
            return HostServiceAvailability.NotDeclared;
        }

        if (_channel is null)
        {
            return HostServiceAvailability.NoHost;
        }

        var services = await GetServicesAsync(cancellationToken).ConfigureAwait(false);
        return services.Services.FirstOrDefault(s => string.Equals(s.Id, serviceId, StringComparison.Ordinal))?.Status switch
        {
            HostServiceStatus.Available => HostServiceAvailability.Available,
            HostServiceStatus.NotGranted => HostServiceAvailability.NotGranted,
            _ => HostServiceAvailability.NotInHost,
        };
    }

    internal CallInvoker Invoker(string serviceId) => _channel?.CreateCallInvoker() ?? throw new InvalidOperationException(
        $"The add-in has no host to call {serviceId}: it runs without {AddinHostServices.UnixSocketEnvironmentVariable} and {AddinHostServices.TokenEnvironmentVariable}.");

    internal CallOptions Options(CancellationToken cancellationToken) => new(_headers, cancellationToken: cancellationToken);

    private Task<GetServicesResponse> GetServicesAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            // A failed call is asked again next time.
            if (_services is null or { IsFaulted: true } or { IsCanceled: true })
            {
                var client = new HostInfo.HostInfoClient(Invoker("HostInfo"));
                _services = client.GetServicesAsync(new GetServicesRequest(), Options(CancellationToken.None)).ResponseAsync;
            }

            return _services.WaitAsync(cancellationToken);
        }
    }

    private static GrpcChannel CreateChannel(string socketPath)
    {
        var endpoint = new UnixDomainSocketEndPoint(socketPath);
        var handler = new SocketsHttpHandler
        {
            ConnectCallback = async (_, cancellationToken) =>
            {
                var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                try
                {
                    await socket.ConnectAsync(endpoint, cancellationToken).ConfigureAwait(false);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            },
        };
        return GrpcChannel.ForAddress("http://localhost", new GrpcChannelOptions { HttpHandler = handler, DisposeHttpClient = true });
    }

    private static uint Milliseconds(TimeSpan interval) =>
        interval <= TimeSpan.Zero ? 0 : (uint)Math.Min(interval.TotalMilliseconds, uint.MaxValue);

    private abstract class Client(HostContext context, string serviceId) : IHostServiceClient
    {
        public string ServiceId => serviceId;

        protected HostContext Context => context;

        public ValueTask<HostServiceAvailability> GetStatusAsync(CancellationToken cancellationToken = default) =>
            context.StatusOfAsync(serviceId, cancellationToken);

        protected CallInvoker Invoker() => context.Invoker(serviceId);
    }

    private sealed class OwnShipClient(HostContext context) : Client(context, AddinHostServices.OwnShipV1), IHostOwnShipClient
    {
        public async Task<OwnShipState> GetAsync(CancellationToken cancellationToken = default) =>
            await new Protocol.Host.V1.OwnShip.OwnShipClient(Invoker())
                .GetAsync(new GetOwnShipRequest(), Context.Options(cancellationToken)).ConfigureAwait(false);

        public async IAsyncEnumerable<OwnShipState> WatchAsync(TimeSpan minimumInterval, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            using var call = new Protocol.Host.V1.OwnShip.OwnShipClient(Invoker())
                .Watch(new WatchOwnShipRequest { MinIntervalMs = Milliseconds(minimumInterval) }, Context.Options(cancellationToken));
            await foreach (var state in call.ResponseStream.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                yield return state;
            }
        }
    }

    private sealed class EnvironmentClient(HostContext context) : Client(context, AddinHostServices.EnvironmentV1), IHostEnvironmentClient
    {
        public async Task<SampleDepthResponse> SampleDepthAsync(IReadOnlyList<GeoPoint> points, DateTimeOffset? time = null, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(points);
            if (points.Count is 0 or > IHostEnvironmentClient.MaxPoints)
            {
                throw new ArgumentException($"Sample from 1 to {IHostEnvironmentClient.MaxPoints} points.", nameof(points));
            }

            var request = new SampleDepthRequest();
            request.Points.AddRange(points);
            if (time is { } at)
            {
                request.TimeUnixMs = at.ToUnixTimeMilliseconds();
            }

            return await new HostEnvironment.HostEnvironmentClient(Invoker())
                .SampleDepthAsync(request, Context.Options(cancellationToken)).ConfigureAwait(false);
        }

        public async Task<DepthSample> SampleDepthAsync(double latitude, double longitude, DateTimeOffset? time = null, CancellationToken cancellationToken = default)
        {
            var samples = (await SampleDepthAsync([new GeoPoint { Latitude = latitude, Longitude = longitude }], time, cancellationToken).ConfigureAwait(false)).Samples;
            return samples.Count == 1 ? samples[0] : throw new InvalidOperationException("The host answered with no sample.");
        }
    }

    private sealed class ViewClient(HostContext context) : Client(context, AddinHostServices.ViewV1), IHostViewClient
    {
        public async Task<ViewState> GetAsync(CancellationToken cancellationToken = default) =>
            await new Protocol.Host.V1.View.ViewClient(Invoker())
                .GetAsync(new GetViewRequest(), Context.Options(cancellationToken)).ConfigureAwait(false);

        public async IAsyncEnumerable<ViewState> WatchAsync(TimeSpan minimumInterval, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            using var call = new Protocol.Host.V1.View.ViewClient(Invoker())
                .Watch(new WatchViewRequest { MinIntervalMs = Milliseconds(minimumInterval) }, Context.Options(cancellationToken));
            await foreach (var state in call.ResponseStream.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                yield return state;
            }
        }
    }

    private sealed class FleetClient(HostContext context) : Client(context, AddinHostServices.FleetV1), IHostFleetClient
    {
        public async Task<HostFleetState> GetAsync(CancellationToken cancellationToken = default)
        {
            var proto = await new ProtoHost.Fleet.FleetClient(Invoker())
                .GetAsync(new GetFleetRequest(), Context.Options(cancellationToken)).ConfigureAwait(false);
            return MapState(proto);
        }

        public async IAsyncEnumerable<HostFleetState> WatchAsync(TimeSpan minimumInterval, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            using var call = new ProtoHost.Fleet.FleetClient(Invoker())
                .Watch(new WatchFleetRequest { MinIntervalMs = Milliseconds(minimumInterval) }, Context.Options(cancellationToken));
            await foreach (var state in call.ResponseStream.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                yield return MapState(state);
            }
        }

        private static HostFleetState MapState(FleetHostState proto) => new()
        {
            UpdatedAt = proto.UpdatedUnixMs == 0 ? default : DateTimeOffset.FromUnixTimeMilliseconds(proto.UpdatedUnixMs),
            Fleets = [.. proto.Fleets.Select(MapFleet)],
            Members = [.. proto.Members.Select(MapMember)],
            Voyages = [.. proto.Voyages.Select(MapVoyage)],
            Alerts = [.. proto.Alerts.Select(MapAlert)],
        };

        private static HostFleetInfo MapFleet(HostFleetSummary proto) => new()
        {
            Id = proto.Id,
            Name = proto.Name,
            ShortLabel = NullIfEmpty(proto.ShortLabel),
            ColourKey = NullIfEmpty(proto.ColourKey),
            IsReadOnly = proto.IsReadOnly,
            VesselCount = proto.VesselCount,
            LiveCount = proto.LiveCount,
            StaleCount = proto.StaleCount,
            SilentCount = proto.SilentCount,
            UnheardCount = proto.UnheardCount,
        };

        private static HostFleetMember MapMember(ProtoHost.HostFleetMember proto) => new()
        {
            VesselKey = proto.VesselKey,
            FleetIds = [.. proto.FleetIds],
            Imo = proto.HasImo ? proto.Imo : null,
            Mmsi = proto.HasMmsi ? proto.Mmsi : null,
            Name = NullIfEmpty(proto.Name),
            CallSign = NullIfEmpty(proto.CallSign),
            Presence = proto.Presence switch
            {
                FleetHostVesselPresence.Live => HostFleetPresence.Live,
                FleetHostVesselPresence.Stale => HostFleetPresence.Stale,
                FleetHostVesselPresence.Silent => HostFleetPresence.Silent,
                FleetHostVesselPresence.Unheard => HostFleetPresence.Unheard,
                _ => HostFleetPresence.Unknown,
            },
            LastSeenAt = proto.HasLastSeenUnixMs ? DateTimeOffset.FromUnixTimeMilliseconds(proto.LastSeenUnixMs) : null,
            SilenceDuration = proto.HasSilenceDurationMs ? TimeSpan.FromMilliseconds(proto.SilenceDurationMs) : null,
            Latitude = proto.HasLatitude ? proto.Latitude : null,
            Longitude = proto.HasLongitude ? proto.Longitude : null,
            CourseOverGroundDegrees = proto.HasCourseOverGroundDeg ? proto.CourseOverGroundDeg : null,
            SpeedOverGroundKnots = proto.HasSpeedOverGroundKnots ? proto.SpeedOverGroundKnots : null,
            HeadingDegrees = proto.HasHeadingDeg ? proto.HeadingDeg : null,
            ProfileDraftMetres = proto.HasProfileDraftMetres ? proto.ProfileDraftMetres : null,
            ReportedDraughtMetres = proto.HasReportedDraughtMetres ? proto.ReportedDraughtMetres : null,
            HasDraftDiscrepancy = proto.HasDraftDiscrepancy,
            DraftDiscrepancyMetres = proto.HasDraftDiscrepancyMetres ? proto.DraftDiscrepancyMetres : null,
            LiveUkc = proto.LiveUkc is { } liveUkc ? MapLiveUkc(liveUkc) : null,
        };

        private static HostFleetLiveUkc MapLiveUkc(ProtoHost.LiveUkcSummary proto) => new()
        {
            UnderHullUkcMetres = proto.HasUnderHullUkcMetres ? proto.UnderHullUkcMetres : null,
            MinimumLookAheadUkcMetres = proto.HasMinLookAheadUkcMetres ? proto.MinLookAheadUkcMetres : null,
            RequiredUkcMetres = proto.HasRequiredUkcMetres ? proto.RequiredUkcMetres : null,
            WaterDepthMetres = proto.HasWaterDepthMetres ? proto.WaterDepthMetres : null,
            DepthBasis = NullIfEmpty(proto.DepthBasis),
            IsUkcBreach = proto.IsUkcBreach,
            IsGroundingAhead = proto.IsGroundingAhead,
            TimeToReach = proto.HasTimeToReachSeconds ? TimeSpan.FromSeconds(proto.TimeToReachSeconds) : null,
            HazardSummary = NullIfEmpty(proto.HazardSummary),
            EvaluatedAt = proto.HasEvaluatedAtUnixMs ? DateTimeOffset.FromUnixTimeMilliseconds(proto.EvaluatedAtUnixMs) : null,
        };

        private static HostFleetVoyage MapVoyage(ProtoHost.HostFleetVoyage proto) => new()
        {
            VesselKey = proto.VesselKey,
            VoyageId = proto.VoyageId,
            RouteId = proto.RouteId,
            RouteName = NullIfEmpty(proto.RouteName),
            Status = proto.Status switch
            {
                FleetHostVoyageStatus.BeforeStart => HostFleetVoyageStatus.BeforeStart,
                FleetHostVoyageStatus.OnTrack => HostFleetVoyageStatus.OnTrack,
                FleetHostVoyageStatus.OffTrack => HostFleetVoyageStatus.OffTrack,
                FleetHostVoyageStatus.Diverted => HostFleetVoyageStatus.Diverted,
                FleetHostVoyageStatus.Arrived => HostFleetVoyageStatus.Arrived,
                FleetHostVoyageStatus.SignalLost => HostFleetVoyageStatus.SignalLost,
                _ => HostFleetVoyageStatus.Unknown,
            },
            NextWaypointIndex = proto.HasNextWaypointIndex ? proto.NextWaypointIndex : null,
            CrossTrackMetres = proto.HasCrossTrackMetres ? proto.CrossTrackMetres : null,
            ActiveCrossTrackLimitMetres = proto.HasActiveCrossTrackLimitMetres ? proto.ActiveCrossTrackLimitMetres : null,
            DistanceToGoMetres = proto.HasDistanceToGoMetres ? proto.DistanceToGoMetres : null,
            TotalRouteDistanceMetres = proto.HasTotalRouteDistanceMetres ? proto.TotalRouteDistanceMetres : null,
            ProgressFraction = proto.HasProgressFraction ? proto.ProgressFraction : null,
            EstimatedArrival = proto.HasEstimatedArrivalUnixMs ? DateTimeOffset.FromUnixTimeMilliseconds(proto.EstimatedArrivalUnixMs) : null,
            PlannedArrival = proto.HasPlannedArrivalUnixMs ? DateTimeOffset.FromUnixTimeMilliseconds(proto.PlannedArrivalUnixMs) : null,
            ScheduleVariance = proto.HasScheduleVarianceMs ? TimeSpan.FromMilliseconds(proto.ScheduleVarianceMs) : null,
            IsScheduleDelayed = proto.IsScheduleDelayed,
            RiskVerdict = proto.RiskVerdict switch
            {
                FleetHostRiskVerdict.Clear => HostFleetRiskVerdict.Clear,
                FleetHostRiskVerdict.Check => HostFleetRiskVerdict.Check,
                FleetHostRiskVerdict.WaterLevelEndsBeforeArrival => HostFleetRiskVerdict.WaterLevelEndsBeforeArrival,
                FleetHostRiskVerdict.MustReview => HostFleetRiskVerdict.MustReview,
                FleetHostRiskVerdict.Failed => HostFleetRiskVerdict.Failed,
                _ => HostFleetRiskVerdict.Unknown,
            },
            NewRiskCount = proto.NewRiskCount,
            TotalRiskCount = proto.TotalRiskCount,
            RiskSummary = NullIfEmpty(proto.RiskSummary),
        };

        private static HostFleetAlert MapAlert(ProtoHost.HostFleetAlert proto) => new()
        {
            AlertId = proto.AlertId,
            VesselKey = proto.VesselKey,
            VesselName = NullIfEmpty(proto.VesselName),
            FleetIds = [.. proto.FleetIds],
            Kind = proto.Kind switch
            {
                FleetHostAlertKind.VoyageDiverted => HostFleetAlertKind.VoyageDiverted,
                FleetHostAlertKind.VoyageOffTrack => HostFleetAlertKind.VoyageOffTrack,
                FleetHostAlertKind.VoyageSignalLost => HostFleetAlertKind.VoyageSignalLost,
                FleetHostAlertKind.VoyageRiskAdded => HostFleetAlertKind.VoyageRiskAdded,
                FleetHostAlertKind.VoyageRiskWorsened => HostFleetAlertKind.VoyageRiskWorsened,
                FleetHostAlertKind.MmsiRebound => HostFleetAlertKind.MmsiRebound,
                FleetHostAlertKind.VoyageDelayed => HostFleetAlertKind.VoyageDelayed,
                FleetHostAlertKind.DraftDiscrepancy => HostFleetAlertKind.DraftDiscrepancy,
                FleetHostAlertKind.VesselSilent => HostFleetAlertKind.VesselSilent,
                FleetHostAlertKind.VoyageArrived => HostFleetAlertKind.VoyageArrived,
                FleetHostAlertKind.UkcBreach => HostFleetAlertKind.UkcBreach,
                FleetHostAlertKind.GroundingAhead => HostFleetAlertKind.GroundingAhead,
                _ => HostFleetAlertKind.Unknown,
            },
            Severity = proto.Severity switch
            {
                FleetHostAlertSeverity.Info => HostFleetAlertSeverity.Info,
                FleetHostAlertSeverity.Warning => HostFleetAlertSeverity.Warning,
                FleetHostAlertSeverity.Critical => HostFleetAlertSeverity.Critical,
                _ => HostFleetAlertSeverity.Unknown,
            },
            State = proto.State switch
            {
                FleetHostAlertState.New => HostFleetAlertState.New,
                FleetHostAlertState.Acknowledged => HostFleetAlertState.Acknowledged,
                FleetHostAlertState.Muted => HostFleetAlertState.Muted,
                _ => HostFleetAlertState.Unknown,
            },
            Title = proto.Title,
            Summary = proto.Summary,
            Latitude = proto.HasLatitude ? proto.Latitude : null,
            Longitude = proto.HasLongitude ? proto.Longitude : null,
            RouteId = NullIfEmpty(proto.RouteId),
            RouteName = NullIfEmpty(proto.RouteName),
            RaisedAt = proto.RaisedAtUnixMs == 0 ? default : DateTimeOffset.FromUnixTimeMilliseconds(proto.RaisedAtUnixMs),
            UpdatedAt = proto.UpdatedAtUnixMs == 0 ? default : DateTimeOffset.FromUnixTimeMilliseconds(proto.UpdatedAtUnixMs),
            AcknowledgedAt = proto.HasAcknowledgedAtUnixMs ? DateTimeOffset.FromUnixTimeMilliseconds(proto.AcknowledgedAtUnixMs) : null,
            MutedUntil = proto.HasMutedUntilUnixMs ? DateTimeOffset.FromUnixTimeMilliseconds(proto.MutedUntilUnixMs) : null,
        };

        private static string? NullIfEmpty(string value) => string.IsNullOrEmpty(value) ? null : value;
    }
}
