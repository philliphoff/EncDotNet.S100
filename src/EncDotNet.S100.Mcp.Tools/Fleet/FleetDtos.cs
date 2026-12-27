using EncDotNet.S100.Navigation;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Tracking.Voyage;

namespace EncDotNet.S100.Mcp.Tools.Fleet;

/// <summary>The fleet types as the tools and <c>s100 fleet</c> return them.</summary>
public static class FleetDtos
{
    /// <summary>A fleet with its vessels' profiles.</summary>
    /// <param name="fleet">The fleet.</param>
    /// <param name="now">What the host read.</param>
    public static FleetDto Fleet(FleetSnapshot fleet, FleetHostSnapshot now)
    {
        ArgumentNullException.ThrowIfNull(fleet);
        ArgumentNullException.ThrowIfNull(now);
        return Fleet(fleet.Fleet, now);
    }

    /// <summary>A fleet with every vessel's AIS status.</summary>
    /// <param name="fleet">The fleet.</param>
    /// <param name="now">What the host read.</param>
    public static FleetStatusDto Status(FleetSnapshot fleet, FleetHostSnapshot now)
    {
        ArgumentNullException.ThrowIfNull(fleet);
        ArgumentNullException.ThrowIfNull(now);
        var fleetId = fleet.Fleet.Id;
        var memberKeys = fleet.Members.Select(m => m.Profile.Key).ToHashSet();
        var activeCount = 0;
        var unacknowledgedCount = 0;
        foreach (var alert in now.Alerts.Alerts)
        {
            if (alert.FleetIds.Contains(fleetId, StringComparer.Ordinal) || memberKeys.Contains(alert.VesselKey))
            {
                activeCount++;
                if (alert.State == FleetAlertState.New)
                    unacknowledgedCount++;
            }
        }

        return new FleetStatusDto(
            fleetId,
            fleet.Fleet.Name,
            fleet.LiveCount,
            fleet.StaleCount,
            fleet.SilentCount,
            fleet.UnheardCount,
            [.. fleet.Members.Select(m => Member(m, now))],
            activeCount,
            unacknowledgedCount);
    }

    /// <summary>A voyage and where its vessel is on it.</summary>
    /// <param name="voyage">The voyage.</param>
    /// <param name="now">What the host read.</param>
    public static VoyageDto Voyage(FleetVoyage voyage, FleetHostSnapshot now)
    {
        ArgumentNullException.ThrowIfNull(voyage);
        ArgumentNullException.ThrowIfNull(now);
        var a = voyage.Assessment;

        // A vessel that was never heard has no place on its route.
        var placed = a is not null && now.Find(voyage.Vessel) is { LastKnown: not null };
        return new VoyageDto(
            voyage.Vessel.Value,
            NameOf(voyage.Vessel, now),
            voyage.RouteId,
            voyage.RouteName,
            a?.Status switch
            {
                VoyageStatus.BeforeStart => "before_start",
                VoyageStatus.OnTrack => "on_track",
                VoyageStatus.OffTrack => "off_track",
                VoyageStatus.Diverted => "diverted",
                VoyageStatus.Arrived => "arrived",
                VoyageStatus.SignalLost => "signal_lost",
                _ => "not_followed",
            },
            placed ? a!.NearestLegIndex : null,
            placed ? a!.NextWaypointIndex : null,
            placed ? Math.Round(a!.CrossTrack.TotalMetres, 1) : null,
            placed ? Math.Round(a!.ActiveCrossTrackLimit.TotalMetres, 1) : null,
            placed ? Math.Round(a!.ProgressFraction * 100, 1) : null,
            placed ? Math.Round(a!.DistanceToGo.TotalNauticalMiles, 2) : null,
            a?.EstimatedNextWaypointTime,
            a?.EstimatedArrival,
            a?.PlannedArrival,
            a?.ScheduleVariance is { } late ? Math.Round(late.TotalMinutes, 1) : null,
            a?.IsScheduleDelayed ?? false);
    }

    /// <summary>What lies ahead of the vessels, worst first.</summary>
    /// <param name="risks">The results.</param>
    /// <param name="now">What the host read.</param>
    /// <param name="includeInfo">Whether to list info findings too.</param>
    public static CheckFleetRisksResult Risks(IReadOnlyList<FleetVesselRisk> risks, FleetHostSnapshot now, bool includeInfo)
    {
        ArgumentNullException.ThrowIfNull(risks);
        ArgumentNullException.ThrowIfNull(now);
        var voyages = now.Voyages.ToDictionary(v => v.Vessel);
        return new CheckFleetRisksResult(
            [
                .. risks
                    .OrderBy(r => r.Delta is null)
                    .ThenBy(r => r.Delta?.CurrentVerdict.Kind)
                    .Select(r => Risk(r, voyages.GetValueOrDefault(r.Vessel), now, includeInfo)),
            ],
            CheckRouteResult.DisclaimerText);
    }

    /// <summary>Converts an active <see cref="FleetAlert"/> to its DTO.</summary>
    /// <param name="alert">The alert.</param>
    /// <param name="now">The host snapshot used to resolve fallback vessel names.</param>
    public static FleetAlertDto Alert(FleetAlert alert, FleetHostSnapshot now)
    {
        ArgumentNullException.ThrowIfNull(alert);
        ArgumentNullException.ThrowIfNull(now);
        var vesselName = !string.IsNullOrWhiteSpace(alert.VesselName)
            ? alert.VesselName.Trim()
            : NameOf(alert.VesselKey, now);
        return new FleetAlertDto(
            alert.AlertId,
            alert.VesselKey.Value,
            vesselName,
            alert.FleetIds,
            KindCode(alert.Kind),
            SeverityCode(alert.Severity),
            StateCode(alert.State),
            alert.Title,
            alert.Summary,
            alert.Position is { } pos ? new FleetPositionDto(Math.Round(pos.Latitude, 6), Math.Round(pos.Longitude, 6)) : null,
            alert.CrossTrackError is { } xte ? Math.Round(xte.TotalMetres, 1) : null,
            alert.ScheduleVariance is { } delay ? Math.Round(delay.TotalMinutes, 1) : null,
            alert.SilenceDuration is { } silence ? Math.Round(silence.TotalMinutes, 1) : null,
            alert.PreviousMmsi,
            alert.NewMmsi,
            alert.DraftDiscrepancy is { } draft ? Math.Round(draft.TotalMetres, 2) : null,
            alert.RouteId,
            alert.RouteName,
            alert.RiskFindingCount,
            alert.RaisedAt,
            alert.UpdatedAt,
            alert.AcknowledgedAt,
            alert.MutedUntil);
    }

    /// <summary>Builds a <see cref="GetFleetAlertsResult"/> from filtered active alerts.</summary>
    /// <param name="alerts">The filtered alerts in display order.</param>
    /// <param name="generatedAt">When the underlying snapshot was generated.</param>
    /// <param name="now">The host snapshot used to resolve fallback vessel names.</param>
    public static GetFleetAlertsResult Alerts(IReadOnlyList<FleetAlert> alerts, DateTimeOffset generatedAt, FleetHostSnapshot now)
    {
        ArgumentNullException.ThrowIfNull(alerts);
        ArgumentNullException.ThrowIfNull(now);
        var unacknowledged = 0;
        FleetAlertSeverity? worst = null;
        foreach (var alert in alerts)
        {
            if (alert.State == FleetAlertState.New)
            {
                unacknowledged++;
                if (worst is null || alert.Severity > worst.Value)
                    worst = alert.Severity;
            }
        }

        return new GetFleetAlertsResult(
            generatedAt,
            alerts.Count,
            unacknowledged,
            worst is { } severity ? SeverityCode(severity) : null,
            [.. alerts.Select(a => Alert(a, now))]);
    }

    /// <summary>A fleet as it was just saved.</summary>
    internal static FleetDto Saved(FleetDefinition fleet, FleetHostSnapshot now) => Fleet(fleet, now);

    /// <summary>A vessel's profile.</summary>
    internal static FleetVesselDto Vessel(VesselProfile v, FleetHostSnapshot now)
    {
        var member = now.Find(v.Key);
        return new FleetVesselDto(
            v.Key.Value,
            NameOf(v, member, now),
            (v.Imo ?? v.Key.Imo)?.Value,
            member?.BoundMmsi ?? v.BoundMmsi ?? v.Key.Mmsi,
            v.CallSign,
            v.Length?.TotalMetres,
            v.Beam?.TotalMetres,
            v.Draft?.TotalMetres,
            v.Squat?.TotalMetres,
            v.RequiredUkc?.TotalMetres,
            v.AirDraft?.TotalMetres,
            v.RequiredAirGap?.TotalMetres,
            v.MaxWindSpeed is { } wind ? Math.Round(wind.TotalKnots, 2) : null,
            v.MaxWaveHeight?.TotalMetres,
            v.Notes);
    }

    private static FleetDto Fleet(FleetDefinition fleet, FleetHostSnapshot now) =>
        new(fleet.Id, fleet.Name, fleet.ShortLabel, fleet.IsReadOnly, [.. fleet.Vessels.Select(v => Vessel(v, now))]);

    private static FleetMemberDto Member(FleetMemberSnapshot m, FleetHostSnapshot now)
    {
        var flags = new List<string>();
        if (m.HasDraftDiscrepancy)
            flags.Add("draught_mismatch");
        if (m.BindingStatus == VesselBindingStatus.Rebound)
            flags.Add("mmsi_changed");
        if (m.BindingStatus == VesselBindingStatus.Unbound)
            flags.Add("no_mmsi");
        if (m.Presence == FleetVesselPresence.Silent)
            flags.Add("silent");
        if (m.Presence == FleetVesselPresence.Unheard)
            flags.Add("unheard");

        var activeAlertCount = 0;
        var unacknowledgedAlertCount = 0;
        foreach (var alert in now.Alerts.Alerts)
        {
            if (alert.VesselKey == m.Profile.Key)
            {
                activeAlertCount++;
                if (alert.State == FleetAlertState.New)
                    unacknowledgedAlertCount++;
            }
        }

        var last = m.LastKnown;
        return new FleetMemberDto(
            m.Profile.Key.Value,
            now.NameOf(m),
            (m.Profile.Imo ?? m.Profile.Key.Imo)?.Value,
            m.BoundMmsi,
            m.Presence switch
            {
                FleetVesselPresence.Live => "live",
                FleetVesselPresence.Stale => "stale",
                FleetVesselPresence.Silent => "silent",
                _ => "unheard",
            },
            m.BindingStatus switch
            {
                VesselBindingStatus.Bound => "bound",
                VesselBindingStatus.Rebound => "rebound",
                _ => "unbound",
            },
            m.LastBindingChange is { } change
                ? new FleetBindingChangeDto(change.PreviousMmsi, change.NewMmsi, change.OccurredAt, change.IsReflag)
                : null,
            last is null ? null : new FleetPositionDto(Math.Round(last.Position.Latitude, 6), Math.Round(last.Position.Longitude, 6)),
            m.LastSeenAt,
            m.SilenceDuration is { } silence ? Math.Round(silence.TotalMinutes, 1) : null,
            last?.SpeedOverGround is { } speed ? Math.Round(speed.TotalKnots, 1) : null,
            last?.CourseOverGround is { } course ? Math.Round(course.TotalDegrees, 1) : null,
            last?.Heading is { } heading ? Math.Round(heading.TotalDegrees, 1) : null,
            last?.SourceId,
            m.Profile.Draft?.TotalMetres,
            m.ReportedDraught?.TotalMetres,
            flags,
            activeAlertCount,
            unacknowledgedAlertCount);
    }

    private static FleetVesselRiskDto Risk(FleetVesselRisk risk, FleetVoyage? voyage, FleetHostSnapshot now, bool includeInfo)
    {
        var report = risk.Delta?.CurrentReport;
        var result = report is null ? null : CheckRouteResult.From(report);
        return new FleetVesselRiskDto(
            risk.Vessel.Value,
            NameOf(risk.Vessel, now),
            voyage?.RouteId,
            voyage?.RouteName,
            risk.State switch
            {
                FleetRiskState.Checked => "checked",
                FleetRiskState.NoVoyage => "no_voyage",
                FleetRiskState.Arrived => "arrived",
                FleetRiskState.Failed => "failed",
                _ => "not_checked",
            },
            risk.Error,
            risk.CheckedAt,
            report is null ? null : risk.Start == FleetRiskStart.Position ? "position" : "route_start",
            report?.Plan.FirstLegIndex,
            result?.DistanceNm,
            result?.Verdict,
            result?.Summary,
            result?.Checks,
            report is null
                ? null
                : [.. report.Findings.Where(f => includeInfo || f.Group != RouteFindingGroup.Info).Select(f => Finding(f, report))],
            risk.Delta is { } delta ? Changes(delta) : null);
    }

    private static FleetRiskChangesDto? Changes(VoyageRiskDelta delta) =>
        delta.PreviousReport is not { } previous
            ? null
            : new FleetRiskChangesDto(
                [.. delta.Added.Select(f => f.Id)],
                [.. delta.Worsened.Select(w => new WorsenedFindingDto(w.Current.Id, Finding(w.Previous, previous).Group))],
                [.. delta.Resolved.Select(f => Finding(f, previous))],
                CheckRouteResult.VerdictCode(previous.Verdict.Kind),
                delta.VerdictWorsened);

    // A remaining passage's findings name the full route's legs (#2152).
    private static CheckRouteFinding Finding(RouteFinding finding, RouteCheckReport report)
    {
        var inRoute = finding.WithLegOffset(report.Plan.FirstLegIndex);
        var isBuiltIn = RouteFindingCodes.TryGet(finding.Code.Value, out var known) && known == finding.Code;
        return CheckRouteFinding.From(
            isBuiltIn && report.Plan.FirstLegIndex > 0 ? RouteFindingFormatter.Default.Render(inRoute) : inRoute);
    }

    private static string NameOf(VesselKey vessel, FleetHostSnapshot now) =>
        now.Find(vessel) is { } member ? now.NameOf(member) : vessel.Value;

    private static string NameOf(VesselProfile profile, FleetMemberSnapshot? member, FleetHostSnapshot now) =>
        !string.IsNullOrWhiteSpace(profile.Name) ? profile.Name.Trim()
        : member is not null ? now.NameOf(member)
        : profile.Key.Value;

    private static string KindCode(FleetAlertKind kind) => kind switch
    {
        FleetAlertKind.VoyageDiverted => "voyage_diverted",
        FleetAlertKind.VoyageOffTrack => "voyage_off_track",
        FleetAlertKind.VoyageSignalLost => "voyage_signal_lost",
        FleetAlertKind.VoyageRiskAdded => "voyage_risk_added",
        FleetAlertKind.VoyageRiskWorsened => "voyage_risk_worsened",
        FleetAlertKind.MmsiRebound => "mmsi_rebound",
        FleetAlertKind.VoyageDelayed => "voyage_delayed",
        FleetAlertKind.DraftDiscrepancy => "draft_discrepancy",
        FleetAlertKind.VesselSilent => "vessel_silent",
        FleetAlertKind.VoyageArrived => "voyage_arrived",
        _ => kind.ToString().ToLowerInvariant(),
    };

    private static string SeverityCode(FleetAlertSeverity severity) => severity switch
    {
        FleetAlertSeverity.Critical => "critical",
        FleetAlertSeverity.Warning => "warning",
        _ => "info",
    };

    private static string StateCode(FleetAlertState state) => state switch
    {
        FleetAlertState.Acknowledged => "acknowledged",
        FleetAlertState.Muted => "muted",
        _ => "new",
    };
}
