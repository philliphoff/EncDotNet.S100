using System.Collections.Concurrent;
using System.Security.Cryptography;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.Host.V1;
using Grpc.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ProtoHost = EncDotNet.S100.Addins.Protocol.Host.V1;

namespace EncDotNet.S100.Addins.Sdk.Testing;

/// <summary>
/// Stands in for the host's services (<c>host.ownship.v1</c>,
/// <c>host.environment.v1</c> and <c>host.view.v1</c>) on a real Unix domain
/// socket, for testing an add-in that reads them. Pass it to
/// <see cref="AddinTestHost.StartAsync"/> or <see cref="AddinTestHost.StartProcessAsync"/>,
/// which give the add-in its socket and token as the host does.
/// </summary>
/// <remarks>
/// It checks the token as the host does, and answers a service whose status
/// isn't <see cref="HostServiceStatus.Available"/> as the host would:
/// <c>PERMISSION_DENIED</c> when not granted, <c>UNIMPLEMENTED</c> when not in
/// the host. Every service starts available.
/// </remarks>
/// <example>
/// <code language="csharp">
/// await using var services = await FakeHostServices.StartAsync();
/// services.OwnShip.SetFix(50.80, -1.10, courseDegrees: 90, speedKnots: 8);
/// services.Environment.SetChartedDepth(4.2);
/// await using var host = await AddinTestHost.StartAsync(builder => ..., hostServices: services);
/// </code>
/// </example>
public sealed class FakeHostServices : IAsyncDisposable
{
    private readonly ConcurrentDictionary<string, HostServiceStatus> _statuses = new(StringComparer.Ordinal)
    {
        [AddinHostServices.OwnShipV1] = HostServiceStatus.Available,
        [AddinHostServices.EnvironmentV1] = HostServiceStatus.Available,
        [AddinHostServices.ViewV1] = HostServiceStatus.Available,
        [AddinHostServices.FleetV1] = HostServiceStatus.Available,
    };

    private readonly string _directory;
    private WebApplication? _app;

    private FakeHostServices(string directory)
    {
        _directory = directory;
        SocketPath = Path.Combine(directory, "host.sock");
        Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
    }

    /// <summary>The socket the services listen on.</summary>
    public string SocketPath { get; }

    /// <summary>The token an add-in must send.</summary>
    public string Token { get; }

    /// <summary>The name <c>HostInfo.GetServices</c> gives. <c>Test host</c> by default.</summary>
    public string HostName { get; set; } = "Test host";

    /// <summary>Own ship, for <c>host.ownship.v1</c>.</summary>
    public FakeOwnShip OwnShip { get; } = new();

    /// <summary>Depths, for <c>host.environment.v1</c>.</summary>
    public FakeHostEnvironment Environment { get; } = new();

    /// <summary>The maps, for <c>host.view.v1</c>.</summary>
    public FakeHostView View { get; } = new();

    /// <summary>Managed fleets, vessels, voyages and alerts, for <c>host.fleet.v1</c>.</summary>
    public FakeHostFleet Fleet { get; } = new();

    /// <summary>Starts the services on a new socket.</summary>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <returns>The running services.</returns>
    public static async Task<FakeHostServices> StartAsync(CancellationToken cancellationToken = default)
    {
        var services = new FakeHostServices(Directory.CreateTempSubdirectory("s100-host-").FullName);
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options =>
            options.ListenUnixSocket(services.SocketPath, listen => listen.Protocols = HttpProtocols.Http2));
        builder.Services.AddGrpc();
        builder.Services.AddSingleton(services);
        var app = builder.Build();
        app.MapGrpcService<FakeHostInfoService>();
        app.MapGrpcService<FakeOwnShipService>();
        app.MapGrpcService<FakeEnvironmentService>();
        app.MapGrpcService<FakeViewService>();
        app.MapGrpcService<FakeFleetService>();
        try
        {
            await app.StartAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await app.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        services._app = app;
        return services;
    }

    /// <summary>
    /// Sets what <c>HostInfo.GetServices</c> says of a service, and how its
    /// calls are answered.
    /// </summary>
    /// <param name="serviceId">The service, such as <see cref="AddinHostServices.OwnShipV1"/>.</param>
    /// <param name="status">Its status; <see cref="HostServiceStatus.NotInHost"/> leaves it out of the list.</param>
    public void SetStatus(string serviceId, HostServiceStatus status)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceId);
        _statuses[serviceId] = status;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_app is { } app)
        {
            await app.StopAsync().ConfigureAwait(false);
            await app.DisposeAsync().ConfigureAwait(false);
        }

        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
            // Left for the system to clean up.
        }
    }

    internal GetServicesResponse Describe(ServerCallContext context)
    {
        CheckToken(context);
        var response = new GetServicesResponse { HostName = HostName };
        foreach (var (id, status) in _statuses.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (status != HostServiceStatus.NotInHost)
            {
                response.Services.Add(new HostServiceInfo { Id = id, Status = status });
            }
        }

        return response;
    }

    internal void Check(ServerCallContext context, string serviceId)
    {
        CheckToken(context);
        switch (_statuses.GetValueOrDefault(serviceId, HostServiceStatus.NotInHost))
        {
            case HostServiceStatus.Available:
                return;
            case HostServiceStatus.NotGranted:
                throw new RpcException(new Status(StatusCode.PermissionDenied, $"The add-in didn't declare {serviceId}."));
            default:
                throw new RpcException(new Status(StatusCode.Unimplemented, $"The host doesn't serve {serviceId}."));
        }
    }

    private void CheckToken(ServerCallContext context)
    {
        if (!string.Equals(context.RequestHeaders.GetValue(AddinHostServices.TokenMetadataKey), Token, StringComparison.Ordinal))
        {
            throw new RpcException(new Status(StatusCode.Unauthenticated, "The host token is missing or wrong."));
        }
    }
}

/// <summary>A value that a watch call sends now and on every change.</summary>
/// <typeparam name="T">The value.</typeparam>
public abstract class FakeWatchedValue<T>
    where T : class
{
    private readonly Lock _gate = new();
    private T _value;
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _watchers;

    private protected FakeWatchedValue(T initial) => _value = initial;

    /// <summary>The value now.</summary>
    public T Current
    {
        get
        {
            lock (_gate)
            {
                return _value;
            }
        }
    }

    /// <summary>How many watch calls are open.</summary>
    public int Watchers => Volatile.Read(ref _watchers);

    /// <summary>Sets the value and sends it to every watch call.</summary>
    /// <param name="value">The value.</param>
    public void Set(T value)
    {
        ArgumentNullException.ThrowIfNull(value);
        TaskCompletionSource changed;
        lock (_gate)
        {
            _value = value;
            changed = _changed;
            _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        changed.TrySetResult();
    }

    internal async Task WatchAsync(IServerStreamWriter<T> writer, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _watchers);
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                T value;
                Task changed;
                lock (_gate)
                {
                    value = _value;
                    changed = _changed.Task;
                }

                await writer.WriteAsync(value, cancellationToken).ConfigureAwait(false);
                await changed.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // The add-in ended the watch.
        }
        finally
        {
            Interlocked.Decrement(ref _watchers);
        }
    }
}

/// <summary>Own ship, for <c>host.ownship.v1</c>. It starts with no fix.</summary>
public sealed class FakeOwnShip : FakeWatchedValue<OwnShipState>
{
    internal FakeOwnShip()
        : base(new OwnShipState())
    {
    }

    /// <summary>Sets a fix, timed now, keeping the vessel.</summary>
    /// <param name="latitude">WGS 84 latitude, in degrees.</param>
    /// <param name="longitude">WGS 84 longitude, in degrees.</param>
    /// <param name="courseDegrees">Course over ground, in degrees true, or <see langword="null"/>.</param>
    /// <param name="speedKnots">Speed over ground, in knots, or <see langword="null"/>.</param>
    public void SetFix(double latitude, double longitude, double? courseDegrees = null, double? speedKnots = null)
    {
        var fix = new OwnShipFix
        {
            TimestampUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            Latitude = latitude,
            Longitude = longitude,
            SourceId = "test",
            SourceName = "Test",
        };
        if (courseDegrees is { } course)
        {
            fix.CourseOverGroundDeg = course;
        }

        if (speedKnots is { } speed)
        {
            fix.SpeedOverGroundKnots = speed;
        }

        Set(new OwnShipState { Fix = fix, Vessel = Current.Vessel });
    }

    /// <summary>Sets the vessel, keeping the fix.</summary>
    /// <param name="draughtMetres">The draught, in metres, or <see langword="null"/>.</param>
    /// <param name="lengthMetres">The length overall, in metres, or <see langword="null"/>.</param>
    public void SetVessel(double? draughtMetres, double? lengthMetres = null)
    {
        var vessel = new OwnShipVessel();
        if (draughtMetres is { } draught)
        {
            vessel.DraughtMetres = draught;
        }

        if (lengthMetres is { } length)
        {
            vessel.LengthMetres = length;
        }

        var current = Current;
        Set(new OwnShipState { Fix = current.Fix, FixWithheld = current.FixWithheld, Vessel = vessel });
    }

    /// <summary>Clears the fix, as when the position source is lost.</summary>
    public void ClearFix() => Set(new OwnShipState { Vessel = Current.Vessel });
}

/// <summary>The maps, for <c>host.view.v1</c>. It starts with no map and the day palette.</summary>
public sealed class FakeHostView : FakeWatchedValue<ViewState>
{
    internal FakeHostView()
        : base(new ViewState { Palette = DisplayPalette.Day })
    {
    }
}

/// <summary>Managed fleets, voyages and alerts, for <c>host.fleet.v1</c>. It starts empty.</summary>
public sealed class FakeHostFleet : FakeWatchedValue<FleetHostState>
{
    internal FakeHostFleet()
        : base(new FleetHostState())
    {
    }

    /// <summary>Sets the state from an SDK <see cref="HostFleetState"/> and pushes it to every watch call.</summary>
    /// <param name="state">The fleet state.</param>
    public void Set(HostFleetState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        Set(ToProto(state));
    }

    /// <summary>Resets the fleet state to empty and pushes the update to every watch call.</summary>
    public void Clear() => Set(new FleetHostState());

    private static FleetHostState ToProto(HostFleetState state)
    {
        var proto = new FleetHostState
        {
            UpdatedUnixMs = state.UpdatedAt == default ? 0 : state.UpdatedAt.ToUnixTimeMilliseconds(),
        };

        foreach (var fleet in state.Fleets)
        {
            proto.Fleets.Add(new HostFleetSummary
            {
                Id = fleet.Id,
                Name = fleet.Name,
                ShortLabel = fleet.ShortLabel ?? string.Empty,
                ColourKey = fleet.ColourKey ?? string.Empty,
                IsReadOnly = fleet.IsReadOnly,
                VesselCount = fleet.VesselCount,
                LiveCount = fleet.LiveCount,
                StaleCount = fleet.StaleCount,
                SilentCount = fleet.SilentCount,
                UnheardCount = fleet.UnheardCount,
            });
        }

        foreach (var member in state.Members)
        {
            var m = new ProtoHost.HostFleetMember
            {
                VesselKey = member.VesselKey,
                Name = member.Name ?? string.Empty,
                CallSign = member.CallSign ?? string.Empty,
                Presence = member.Presence switch
                {
                    HostFleetPresence.Live => FleetHostVesselPresence.Live,
                    HostFleetPresence.Stale => FleetHostVesselPresence.Stale,
                    HostFleetPresence.Silent => FleetHostVesselPresence.Silent,
                    HostFleetPresence.Unheard => FleetHostVesselPresence.Unheard,
                    _ => FleetHostVesselPresence.Unspecified,
                },
                HasDraftDiscrepancy = member.HasDraftDiscrepancy,
            };
            m.FleetIds.AddRange(member.FleetIds);
            if (member.Imo is { } imo) m.Imo = imo;
            if (member.Mmsi is { } mmsi) m.Mmsi = mmsi;
            if (member.LastSeenAt is { } lastSeen) m.LastSeenUnixMs = lastSeen.ToUnixTimeMilliseconds();
            if (member.SilenceDuration is { } silence) m.SilenceDurationMs = (long)silence.TotalMilliseconds;
            if (member.Latitude is { } lat) m.Latitude = lat;
            if (member.Longitude is { } lon) m.Longitude = lon;
            if (member.CourseOverGroundDegrees is { } cog) m.CourseOverGroundDeg = cog;
            if (member.SpeedOverGroundKnots is { } sog) m.SpeedOverGroundKnots = sog;
            if (member.HeadingDegrees is { } heading) m.HeadingDeg = heading;
            if (member.ProfileDraftMetres is { } profileDraft) m.ProfileDraftMetres = profileDraft;
            if (member.ReportedDraughtMetres is { } reportedDraught) m.ReportedDraughtMetres = reportedDraught;
            if (member.DraftDiscrepancyMetres is { } discrepancy) m.DraftDiscrepancyMetres = discrepancy;
            if (member.LiveUkc is { } liveUkc)
            {
                var ukc = new ProtoHost.LiveUkcSummary
                {
                    DepthBasis = liveUkc.DepthBasis ?? string.Empty,
                    IsUkcBreach = liveUkc.IsUkcBreach,
                    IsGroundingAhead = liveUkc.IsGroundingAhead,
                    HazardSummary = liveUkc.HazardSummary ?? string.Empty,
                };
                if (liveUkc.UnderHullUkcMetres is { } underHull) ukc.UnderHullUkcMetres = underHull;
                if (liveUkc.MinimumLookAheadUkcMetres is { } minLookAhead) ukc.MinLookAheadUkcMetres = minLookAhead;
                if (liveUkc.RequiredUkcMetres is { } required) ukc.RequiredUkcMetres = required;
                if (liveUkc.WaterDepthMetres is { } waterDepth) ukc.WaterDepthMetres = waterDepth;
                if (liveUkc.TimeToReach is { } timeToReach) ukc.TimeToReachSeconds = timeToReach.TotalSeconds;
                if (liveUkc.EvaluatedAt is { } evaluatedAt) ukc.EvaluatedAtUnixMs = evaluatedAt.ToUnixTimeMilliseconds();
                m.LiveUkc = ukc;
            }

            proto.Members.Add(m);
        }

        foreach (var voyage in state.Voyages)
        {
            var v = new ProtoHost.HostFleetVoyage
            {
                VesselKey = voyage.VesselKey,
                VoyageId = voyage.VoyageId,
                RouteId = voyage.RouteId,
                RouteName = voyage.RouteName ?? string.Empty,
                Status = voyage.Status switch
                {
                    HostFleetVoyageStatus.BeforeStart => FleetHostVoyageStatus.BeforeStart,
                    HostFleetVoyageStatus.OnTrack => FleetHostVoyageStatus.OnTrack,
                    HostFleetVoyageStatus.OffTrack => FleetHostVoyageStatus.OffTrack,
                    HostFleetVoyageStatus.Diverted => FleetHostVoyageStatus.Diverted,
                    HostFleetVoyageStatus.Arrived => FleetHostVoyageStatus.Arrived,
                    HostFleetVoyageStatus.SignalLost => FleetHostVoyageStatus.SignalLost,
                    _ => FleetHostVoyageStatus.Unspecified,
                },
                IsScheduleDelayed = voyage.IsScheduleDelayed,
                RiskVerdict = voyage.RiskVerdict switch
                {
                    HostFleetRiskVerdict.Clear => FleetHostRiskVerdict.Clear,
                    HostFleetRiskVerdict.Check => FleetHostRiskVerdict.Check,
                    HostFleetRiskVerdict.WaterLevelEndsBeforeArrival => FleetHostRiskVerdict.WaterLevelEndsBeforeArrival,
                    HostFleetRiskVerdict.MustReview => FleetHostRiskVerdict.MustReview,
                    HostFleetRiskVerdict.Failed => FleetHostRiskVerdict.Failed,
                    _ => FleetHostRiskVerdict.Unspecified,
                },
                NewRiskCount = voyage.NewRiskCount,
                TotalRiskCount = voyage.TotalRiskCount,
                RiskSummary = voyage.RiskSummary ?? string.Empty,
            };
            if (voyage.NextWaypointIndex is { } nextWp) v.NextWaypointIndex = nextWp;
            if (voyage.CrossTrackMetres is { } xtd) v.CrossTrackMetres = xtd;
            if (voyage.ActiveCrossTrackLimitMetres is { } xtdLimit) v.ActiveCrossTrackLimitMetres = xtdLimit;
            if (voyage.DistanceToGoMetres is { } dtg) v.DistanceToGoMetres = dtg;
            if (voyage.TotalRouteDistanceMetres is { } total) v.TotalRouteDistanceMetres = total;
            if (voyage.ProgressFraction is { } progress) v.ProgressFraction = progress;
            if (voyage.EstimatedArrival is { } eta) v.EstimatedArrivalUnixMs = eta.ToUnixTimeMilliseconds();
            if (voyage.PlannedArrival is { } planned) v.PlannedArrivalUnixMs = planned.ToUnixTimeMilliseconds();
            if (voyage.ScheduleVariance is { } variance) v.ScheduleVarianceMs = (long)variance.TotalMilliseconds;
            proto.Voyages.Add(v);
        }

        foreach (var alert in state.Alerts)
        {
            var a = new ProtoHost.HostFleetAlert
            {
                AlertId = alert.AlertId,
                VesselKey = alert.VesselKey,
                VesselName = alert.VesselName ?? string.Empty,
                Kind = alert.Kind switch
                {
                    HostFleetAlertKind.VoyageDiverted => FleetHostAlertKind.VoyageDiverted,
                    HostFleetAlertKind.VoyageOffTrack => FleetHostAlertKind.VoyageOffTrack,
                    HostFleetAlertKind.VoyageSignalLost => FleetHostAlertKind.VoyageSignalLost,
                    HostFleetAlertKind.VoyageRiskAdded => FleetHostAlertKind.VoyageRiskAdded,
                    HostFleetAlertKind.VoyageRiskWorsened => FleetHostAlertKind.VoyageRiskWorsened,
                    HostFleetAlertKind.MmsiRebound => FleetHostAlertKind.MmsiRebound,
                    HostFleetAlertKind.VoyageDelayed => FleetHostAlertKind.VoyageDelayed,
                    HostFleetAlertKind.DraftDiscrepancy => FleetHostAlertKind.DraftDiscrepancy,
                    HostFleetAlertKind.VesselSilent => FleetHostAlertKind.VesselSilent,
                    HostFleetAlertKind.VoyageArrived => FleetHostAlertKind.VoyageArrived,
                    HostFleetAlertKind.UkcBreach => FleetHostAlertKind.UkcBreach,
                    HostFleetAlertKind.GroundingAhead => FleetHostAlertKind.GroundingAhead,
                    _ => FleetHostAlertKind.Unspecified,
                },
                Severity = alert.Severity switch
                {
                    HostFleetAlertSeverity.Info => FleetHostAlertSeverity.Info,
                    HostFleetAlertSeverity.Warning => FleetHostAlertSeverity.Warning,
                    HostFleetAlertSeverity.Critical => FleetHostAlertSeverity.Critical,
                    _ => FleetHostAlertSeverity.Unspecified,
                },
                State = alert.State switch
                {
                    HostFleetAlertState.New => FleetHostAlertState.New,
                    HostFleetAlertState.Acknowledged => FleetHostAlertState.Acknowledged,
                    HostFleetAlertState.Muted => FleetHostAlertState.Muted,
                    _ => FleetHostAlertState.Unspecified,
                },
                Title = alert.Title,
                Summary = alert.Summary,
                RouteId = alert.RouteId ?? string.Empty,
                RouteName = alert.RouteName ?? string.Empty,
                RaisedAtUnixMs = alert.RaisedAt == default ? 0 : alert.RaisedAt.ToUnixTimeMilliseconds(),
                UpdatedAtUnixMs = alert.UpdatedAt == default ? 0 : alert.UpdatedAt.ToUnixTimeMilliseconds(),
            };
            a.FleetIds.AddRange(alert.FleetIds);
            if (alert.Latitude is { } lat) a.Latitude = lat;
            if (alert.Longitude is { } lon) a.Longitude = lon;
            if (alert.AcknowledgedAt is { } ack) a.AcknowledgedAtUnixMs = ack.ToUnixTimeMilliseconds();
            if (alert.MutedUntil is { } muted) a.MutedUntilUnixMs = muted.ToUnixTimeMilliseconds();
            proto.Alerts.Add(a);
        }

        return proto;
    }
}

/// <summary>
/// Depths, for <c>host.environment.v1</c>. It starts with no chart: every
/// point is <see cref="WaterMask.Uncharted"/>.
/// </summary>
public sealed class FakeHostEnvironment
{
    private Func<GeoPoint, DateTimeOffset?, DepthSample> _sample = static (point, _) =>
        new DepthSample { Point = point, WaterMask = WaterMask.Uncharted };

    private int _calls;

    /// <summary>How many <c>SampleDepth</c> calls it has answered.</summary>
    public int Calls => Volatile.Read(ref _calls);

    /// <summary>Answers each point with a sample from a function.</summary>
    /// <param name="sample">Makes the sample for a point at a time; the time is <see langword="null"/> when the add-in sent none.</param>
    public void SetDepths(Func<GeoPoint, DateTimeOffset?, DepthSample> sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        Volatile.Write(ref _sample, sample);
    }

    /// <summary>
    /// Answers every point with one charted depth: a preferred
    /// <see cref="DepthKind.DepthArea"/> value, from a test S-101 chart.
    /// </summary>
    /// <param name="depthMetres">The depth, in metres below the chart datum.</param>
    /// <param name="waterLevelMetres">A water level to apply, in metres above the chart datum, or <see langword="null"/> for none.</param>
    public void SetChartedDepth(double depthMetres, double? waterLevelMetres = null) =>
        SetDepths((point, _) => ChartedDepth(point, depthMetres, waterLevelMetres));

    /// <summary>A sample with one charted depth, as <see cref="SetChartedDepth"/> answers.</summary>
    /// <param name="point">The point.</param>
    /// <param name="depthMetres">The depth, in metres below the chart datum.</param>
    /// <param name="waterLevelMetres">A water level to apply, in metres above the chart datum, or <see langword="null"/> for none.</param>
    /// <returns>The sample.</returns>
    public static DepthSample ChartedDepth(GeoPoint point, double depthMetres, double? waterLevelMetres = null)
    {
        ArgumentNullException.ThrowIfNull(point);
        var value = new DepthValue
        {
            Kind = DepthKind.DepthArea,
            DepthMetres = depthMetres,
            DepthReference = DepthReference.VerticalDatum,
            VerticalDatum = 12, // S-100 Part 4a, vertical datum 12: lowest astronomical tide.
            Product = "S-101",
            DatasetId = "TEST0001",
            Preferred = true,
            WaterLevel = new WaterLevel { Status = WaterLevelStatus.NoCoverage },
        };
        if (waterLevelMetres is { } level)
        {
            value.WaterLevel = new WaterLevel
            {
                Status = WaterLevelStatus.Applied,
                HeightMetres = level,
                SourceKind = WaterLevelSourceKind.Prediction,
                VerticalDatum = 12,
            };
            value.DepthWithWaterLevelMetres = depthMetres + level;
        }

        var sample = new DepthSample { Point = point, WaterMask = WaterMask.Water };
        sample.Values.Add(value);
        return sample;
    }

    internal SampleDepthResponse Sample(SampleDepthRequest request)
    {
        if (request.Points.Count is 0 or > 1000)
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, "Send from 1 to 1000 points."));
        }

        Interlocked.Increment(ref _calls);
        DateTimeOffset? time = request.HasTimeUnixMs ? DateTimeOffset.FromUnixTimeMilliseconds(request.TimeUnixMs) : null;
        var sample = Volatile.Read(ref _sample);
        var response = new SampleDepthResponse();
        foreach (var point in request.Points)
        {
            response.Samples.Add(sample(point, time));
        }

        return response;
    }
}

internal sealed class FakeHostInfoService(FakeHostServices services) : HostInfo.HostInfoBase
{
    public override Task<GetServicesResponse> GetServices(GetServicesRequest request, ServerCallContext context) =>
        Task.FromResult(services.Describe(context));
}

internal sealed class FakeOwnShipService(FakeHostServices services) : Protocol.Host.V1.OwnShip.OwnShipBase
{
    public override Task<OwnShipState> Get(GetOwnShipRequest request, ServerCallContext context)
    {
        services.Check(context, AddinHostServices.OwnShipV1);
        return Task.FromResult(services.OwnShip.Current);
    }

    public override Task Watch(WatchOwnShipRequest request, IServerStreamWriter<OwnShipState> responseStream, ServerCallContext context)
    {
        services.Check(context, AddinHostServices.OwnShipV1);
        return services.OwnShip.WatchAsync(responseStream, context.CancellationToken);
    }
}

internal sealed class FakeEnvironmentService(FakeHostServices services) : HostEnvironment.HostEnvironmentBase
{
    public override Task<SampleDepthResponse> SampleDepth(SampleDepthRequest request, ServerCallContext context)
    {
        services.Check(context, AddinHostServices.EnvironmentV1);
        return Task.FromResult(services.Environment.Sample(request));
    }
}

internal sealed class FakeViewService(FakeHostServices services) : Protocol.Host.V1.View.ViewBase
{
    public override Task<ViewState> Get(GetViewRequest request, ServerCallContext context)
    {
        services.Check(context, AddinHostServices.ViewV1);
        return Task.FromResult(services.View.Current);
    }

    public override Task Watch(WatchViewRequest request, IServerStreamWriter<ViewState> responseStream, ServerCallContext context)
    {
        services.Check(context, AddinHostServices.ViewV1);
        return services.View.WatchAsync(responseStream, context.CancellationToken);
    }
}

internal sealed class FakeFleetService(FakeHostServices services) : ProtoHost.Fleet.FleetBase
{
    public override Task<FleetHostState> Get(GetFleetRequest request, ServerCallContext context)
    {
        services.Check(context, AddinHostServices.FleetV1);
        return Task.FromResult(services.Fleet.Current);
    }

    public override Task Watch(WatchFleetRequest request, IServerStreamWriter<FleetHostState> responseStream, ServerCallContext context)
    {
        services.Check(context, AddinHostServices.FleetV1);
        return services.Fleet.WatchAsync(responseStream, context.CancellationToken);
    }
}
