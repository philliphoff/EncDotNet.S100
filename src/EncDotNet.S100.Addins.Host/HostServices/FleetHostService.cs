using EncDotNet.S100.Addins.Protocol.Host.V1;
using Grpc.Core;

namespace EncDotNet.S100.Addins.Host.HostServices;

/// <summary>Serves <c>host.fleet.v1</c> from an <see cref="IHostFleetSource"/>.</summary>
internal sealed class FleetHostService : Fleet.FleetBase
{
    /// <summary>The shortest interval <c>Watch</c> allows.</summary>
    internal static readonly TimeSpan MinimumWatchInterval = TimeSpan.FromMilliseconds(500);

    private readonly IHostFleetSource _source;
    private readonly TimeProvider _time;

    public FleetHostService(IHostFleetSource source, TimeProvider? timeProvider)
    {
        _source = source;
        _time = timeProvider ?? TimeProvider.System;
    }

    public override Task<FleetHostState> Get(GetFleetRequest request, ServerCallContext context) =>
        Task.FromResult(ToState(_source.Read()));

    public override Task Watch(WatchFleetRequest request, IServerStreamWriter<FleetHostState> responseStream, ServerCallContext context) =>
        HostWatch.RunAsync(
            () => ToState(_source.Read()),
            handler => _source.Changed += handler,
            handler => _source.Changed -= handler,
            HostWatch.Interval(request.MinIntervalMs, MinimumWatchInterval),
            _time,
            responseStream,
            context.CancellationToken);

    internal static FleetHostState ToState(HostFleetSnapshot snapshot)
    {
        var state = new FleetHostState
        {
            UpdatedUnixMs = snapshot.UpdatedAt == default ? 0 : snapshot.UpdatedAt.ToUnixTimeMilliseconds(),
        };

        foreach (var fleet in snapshot.Fleets)
        {
            state.Fleets.Add(new HostFleetSummary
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

        foreach (var member in snapshot.Members)
        {
            state.Members.Add(ToMember(member));
        }

        foreach (var voyage in snapshot.Voyages)
        {
            state.Voyages.Add(ToVoyage(voyage));
        }

        foreach (var alert in snapshot.Alerts)
        {
            state.Alerts.Add(ToAlert(alert));
        }

        return state;
    }

    private static HostFleetMember ToMember(HostFleetMemberInfo member)
    {
        var result = new HostFleetMember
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
        result.FleetIds.AddRange(member.FleetIds);

        if (member.Imo is { } imo)
        {
            result.Imo = imo;
        }

        if (member.Mmsi is { } mmsi)
        {
            result.Mmsi = mmsi;
        }

        if (member.LastSeenAt is { } lastSeen)
        {
            result.LastSeenUnixMs = lastSeen.ToUnixTimeMilliseconds();
        }

        if (member.SilenceDuration is { } silence)
        {
            result.SilenceDurationMs = (long)silence.TotalMilliseconds;
        }

        if (member.Latitude is { } latitude)
        {
            result.Latitude = latitude;
        }

        if (member.Longitude is { } longitude)
        {
            result.Longitude = longitude;
        }

        if (member.CourseOverGroundDegrees is { } cog)
        {
            result.CourseOverGroundDeg = cog;
        }

        if (member.SpeedOverGroundKnots is { } sog)
        {
            result.SpeedOverGroundKnots = sog;
        }

        if (member.HeadingDegrees is { } heading)
        {
            result.HeadingDeg = heading;
        }

        if (member.ProfileDraftMetres is { } profileDraft)
        {
            result.ProfileDraftMetres = profileDraft;
        }

        if (member.ReportedDraughtMetres is { } reportedDraught)
        {
            result.ReportedDraughtMetres = reportedDraught;
        }

        if (member.DraftDiscrepancyMetres is { } discrepancy)
        {
            result.DraftDiscrepancyMetres = discrepancy;
        }

        if (member.LiveUkc is { } liveUkc)
        {
            result.LiveUkc = ToLiveUkc(liveUkc);
        }

        return result;
    }

    private static LiveUkcSummary ToLiveUkc(HostFleetLiveUkcInfo liveUkc)
    {
        var result = new LiveUkcSummary
        {
            DepthBasis = liveUkc.DepthBasis ?? string.Empty,
            IsUkcBreach = liveUkc.IsUkcBreach,
            IsGroundingAhead = liveUkc.IsGroundingAhead,
            HazardSummary = liveUkc.HazardSummary ?? string.Empty,
        };

        if (liveUkc.UnderHullUkcMetres is { } underHull)
        {
            result.UnderHullUkcMetres = underHull;
        }

        if (liveUkc.MinimumLookAheadUkcMetres is { } minLookAhead)
        {
            result.MinLookAheadUkcMetres = minLookAhead;
        }

        if (liveUkc.RequiredUkcMetres is { } required)
        {
            result.RequiredUkcMetres = required;
        }

        if (liveUkc.WaterDepthMetres is { } waterDepth)
        {
            result.WaterDepthMetres = waterDepth;
        }

        if (liveUkc.TimeToReach is { } timeToReach)
        {
            result.TimeToReachSeconds = timeToReach.TotalSeconds;
        }

        if (liveUkc.EvaluatedAt is { } evaluatedAt)
        {
            result.EvaluatedAtUnixMs = evaluatedAt.ToUnixTimeMilliseconds();
        }

        return result;
    }

    private static HostFleetVoyage ToVoyage(HostFleetVoyageInfo voyage)
    {
        var result = new HostFleetVoyage
        {
            VesselKey = voyage.VesselKey,
            VoyageId = voyage.VoyageId,
            RouteId = voyage.RouteId,
            RouteName = voyage.RouteName ?? string.Empty,
            Status = voyage.Status switch
            {
                HostFleetVoyagePhase.BeforeStart => FleetHostVoyageStatus.BeforeStart,
                HostFleetVoyagePhase.OnTrack => FleetHostVoyageStatus.OnTrack,
                HostFleetVoyagePhase.OffTrack => FleetHostVoyageStatus.OffTrack,
                HostFleetVoyagePhase.Diverted => FleetHostVoyageStatus.Diverted,
                HostFleetVoyagePhase.Arrived => FleetHostVoyageStatus.Arrived,
                HostFleetVoyagePhase.SignalLost => FleetHostVoyageStatus.SignalLost,
                _ => FleetHostVoyageStatus.Unspecified,
            },
            IsScheduleDelayed = voyage.IsScheduleDelayed,
            RiskVerdict = voyage.RiskVerdict switch
            {
                HostFleetRiskLevel.Clear => FleetHostRiskVerdict.Clear,
                HostFleetRiskLevel.Check => FleetHostRiskVerdict.Check,
                HostFleetRiskLevel.WaterLevelEndsBeforeArrival => FleetHostRiskVerdict.WaterLevelEndsBeforeArrival,
                HostFleetRiskLevel.MustReview => FleetHostRiskVerdict.MustReview,
                HostFleetRiskLevel.Failed => FleetHostRiskVerdict.Failed,
                _ => FleetHostRiskVerdict.Unspecified,
            },
            NewRiskCount = voyage.NewRiskCount,
            TotalRiskCount = voyage.TotalRiskCount,
            RiskSummary = voyage.RiskSummary ?? string.Empty,
        };

        if (voyage.NextWaypointIndex is { } nextWaypoint)
        {
            result.NextWaypointIndex = nextWaypoint;
        }

        if (voyage.CrossTrackMetres is { } crossTrack)
        {
            result.CrossTrackMetres = crossTrack;
        }

        if (voyage.ActiveCrossTrackLimitMetres is { } limit)
        {
            result.ActiveCrossTrackLimitMetres = limit;
        }

        if (voyage.DistanceToGoMetres is { } dtg)
        {
            result.DistanceToGoMetres = dtg;
        }

        if (voyage.TotalRouteDistanceMetres is { } total)
        {
            result.TotalRouteDistanceMetres = total;
        }

        if (voyage.ProgressFraction is { } progress)
        {
            result.ProgressFraction = progress;
        }

        if (voyage.EstimatedArrival is { } eta)
        {
            result.EstimatedArrivalUnixMs = eta.ToUnixTimeMilliseconds();
        }

        if (voyage.PlannedArrival is { } planned)
        {
            result.PlannedArrivalUnixMs = planned.ToUnixTimeMilliseconds();
        }

        if (voyage.ScheduleVariance is { } variance)
        {
            result.ScheduleVarianceMs = (long)variance.TotalMilliseconds;
        }

        return result;
    }

    private static HostFleetAlert ToAlert(HostFleetAlertInfo alert)
    {
        var result = new HostFleetAlert
        {
            AlertId = alert.AlertId,
            VesselKey = alert.VesselKey,
            VesselName = alert.VesselName ?? string.Empty,
            Kind = alert.Kind switch
            {
                HostFleetAlertCategory.VoyageDiverted => FleetHostAlertKind.VoyageDiverted,
                HostFleetAlertCategory.VoyageOffTrack => FleetHostAlertKind.VoyageOffTrack,
                HostFleetAlertCategory.VoyageSignalLost => FleetHostAlertKind.VoyageSignalLost,
                HostFleetAlertCategory.VoyageRiskAdded => FleetHostAlertKind.VoyageRiskAdded,
                HostFleetAlertCategory.VoyageRiskWorsened => FleetHostAlertKind.VoyageRiskWorsened,
                HostFleetAlertCategory.MmsiRebound => FleetHostAlertKind.MmsiRebound,
                HostFleetAlertCategory.VoyageDelayed => FleetHostAlertKind.VoyageDelayed,
                HostFleetAlertCategory.DraftDiscrepancy => FleetHostAlertKind.DraftDiscrepancy,
                HostFleetAlertCategory.VesselSilent => FleetHostAlertKind.VesselSilent,
                HostFleetAlertCategory.VoyageArrived => FleetHostAlertKind.VoyageArrived,
                HostFleetAlertCategory.UkcBreach => FleetHostAlertKind.UkcBreach,
                HostFleetAlertCategory.GroundingAhead => FleetHostAlertKind.GroundingAhead,
                _ => FleetHostAlertKind.Unspecified,
            },
            Severity = alert.Severity switch
            {
                HostFleetAlertUrgency.Info => FleetHostAlertSeverity.Info,
                HostFleetAlertUrgency.Warning => FleetHostAlertSeverity.Warning,
                HostFleetAlertUrgency.Critical => FleetHostAlertSeverity.Critical,
                _ => FleetHostAlertSeverity.Unspecified,
            },
            State = alert.State switch
            {
                HostFleetAlertLifecycle.New => FleetHostAlertState.New,
                HostFleetAlertLifecycle.Acknowledged => FleetHostAlertState.Acknowledged,
                HostFleetAlertLifecycle.Muted => FleetHostAlertState.Muted,
                _ => FleetHostAlertState.Unspecified,
            },
            Title = alert.Title,
            Summary = alert.Summary,
            RouteId = alert.RouteId ?? string.Empty,
            RouteName = alert.RouteName ?? string.Empty,
            RaisedAtUnixMs = alert.RaisedAt == default ? 0 : alert.RaisedAt.ToUnixTimeMilliseconds(),
            UpdatedAtUnixMs = alert.UpdatedAt == default ? 0 : alert.UpdatedAt.ToUnixTimeMilliseconds(),
        };
        result.FleetIds.AddRange(alert.FleetIds);

        if (alert.Latitude is { } latitude)
        {
            result.Latitude = latitude;
        }

        if (alert.Longitude is { } longitude)
        {
            result.Longitude = longitude;
        }

        if (alert.AcknowledgedAt is { } ack)
        {
            result.AcknowledgedAtUnixMs = ack.ToUnixTimeMilliseconds();
        }

        if (alert.MutedUntil is { } muted)
        {
            result.MutedUntilUnixMs = muted.ToUnixTimeMilliseconds();
        }

        return result;
    }
}
