using System.ComponentModel;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Mcp.Tools.Watch;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Tracking.Voyage;

namespace EncDotNet.S100.Mcp.Tools.Fleet;

/// <summary>
/// A host's fleets, as the fleet tools read and change them (#2153): its
/// vessels with their AIS status, the routes they're on, and what lies ahead
/// of them. SoundCharts runs it over its Vessels panel; <c>s100</c> over a
/// fleet file and the AIS sources it's given.
/// </summary>
public interface IFleetHost
{
    /// <summary>The fleets, their vessels' status and their voyages now.</summary>
    /// <param name="ct">Cancels the wait.</param>
    Task<FleetHostSnapshot> ReadAsync(CancellationToken ct = default);

    /// <summary>Creates a fleet, or changes an existing one.</summary>
    /// <param name="change">The fleet to write.</param>
    /// <param name="ct">Cancels the wait.</param>
    /// <returns>The fleet as saved.</returns>
    Task<FleetDefinition> SaveFleetAsync(FleetChange change, CancellationToken ct = default);

    /// <summary>Adds a vessel to a fleet, or replaces the one with the same <see cref="VesselProfile.Key"/>.</summary>
    /// <param name="fleetId">The fleet, which exists.</param>
    /// <param name="vessel">The vessel.</param>
    /// <param name="ct">Cancels the wait.</param>
    /// <returns>The fleet as saved.</returns>
    Task<FleetDefinition> SaveVesselAsync(string fleetId, VesselProfile vessel, CancellationToken ct = default);

    /// <summary>Puts a fleet vessel on a route, or takes it off the one it's on.</summary>
    /// <param name="vessel">The vessel, which is in a fleet.</param>
    /// <param name="route">The route as the host names it (a route id, or a route file's path), or <see langword="null"/> to take the vessel off its route.</param>
    /// <param name="ct">Cancels the wait.</param>
    /// <returns>The voyage, <see langword="null"/> when the vessel was taken off its route, or why the route can't be used.</returns>
    Task<ToolResult<FleetVoyage?>> AssignVoyageAsync(VesselKey vessel, string? route, CancellationToken ct = default);

    /// <summary>What lies ahead of the vessels on their routes.</summary>
    /// <param name="vessels">The vessels, each in a fleet.</param>
    /// <param name="ct">Cancels the checks.</param>
    /// <returns>One result per vessel, in the order given.</returns>
    Task<IReadOnlyList<FleetVesselRisk>> CheckRisksAsync(IReadOnlyList<VesselKey> vessels, CancellationToken ct = default);

    /// <summary>The currently active proactive fleet and voyage alerts.</summary>
    /// <param name="ct">Cancels the wait.</param>
    Task<FleetAlertSnapshot> GetFleetAlertsAsync(CancellationToken ct = default);

    /// <summary>Acknowledges an active fleet alert by identifier.</summary>
    /// <param name="alertId">The alert's <see cref="FleetAlert.AlertId"/>.</param>
    /// <param name="ct">Cancels the wait.</param>
    /// <returns>The acknowledged alert, or <see cref="FleetAlertNotFound"/> when no active alert has that id.</returns>
    Task<ToolResult<FleetAlertAcknowledgeOutcome>> AcknowledgeFleetAlertAsync(string alertId, CancellationToken ct = default);
}

/// <summary>The outcome of acknowledging an active fleet alert.</summary>
/// <param name="Alert">The alert after the acknowledgement attempt.</param>
/// <param name="Acknowledged"><see langword="true"/> when the alert transitioned to acknowledged; <see langword="false"/> when it was already acknowledged.</param>
public sealed record FleetAlertAcknowledgeOutcome(FleetAlert Alert, bool Acknowledged);

/// <summary>A fleet to write.</summary>
/// <param name="Id">The fleet to change, or <see langword="null"/> to create one.</param>
/// <param name="Name">Its name.</param>
/// <param name="ShortLabel">Its short label for the map, or <see langword="null"/> to make one from the name.</param>
/// <param name="Vessels">Its vessels, or <see langword="null"/> to leave them as they are.</param>
public sealed record FleetChange(string? Id, string Name, string? ShortLabel, IReadOnlyList<VesselProfile>? Vessels);

/// <summary>What <see cref="IFleetHost.ReadAsync"/> returns: one consistent moment.</summary>
public sealed record FleetHostSnapshot
{
    /// <summary>When it was read.</summary>
    public required DateTimeOffset Time { get; init; }

    /// <summary>The AIS sources the host listens to; empty when it listens to none, so every vessel is silent or unheard.</summary>
    public IReadOnlyList<string> Sources { get; init; } = [];

    /// <summary>The fleets with their vessels' status.</summary>
    public IReadOnlyList<FleetSnapshot> Fleets { get; init; } = [];

    /// <summary>The names vessels report over AIS, by MMSI, for profiles without one.</summary>
    public IReadOnlyDictionary<uint, string> ReportedNames { get; init; } = new Dictionary<uint, string>();

    /// <summary>The voyages: one for each vessel that is on a route.</summary>
    public IReadOnlyList<FleetVoyage> Voyages { get; init; } = [];

    /// <summary>Active proactive fleet and voyage alerts at <see cref="Time"/>.</summary>
    public FleetAlertSnapshot Alerts { get; init; } = FleetAlertSnapshot.Empty;

    /// <summary>What a vessel goes by: its profile's name, the name it reports, or its key.</summary>
    /// <param name="member">The vessel.</param>
    public string NameOf(FleetMemberSnapshot member)
    {
        ArgumentNullException.ThrowIfNull(member);
        if (!string.IsNullOrWhiteSpace(member.Profile.Name))
            return member.Profile.Name.Trim();
        return member.BoundMmsi is { } mmsi && ReportedNames.TryGetValue(mmsi, out var name) && !string.IsNullOrWhiteSpace(name)
            ? name.Trim()
            : member.Profile.Key.Value;
    }

    /// <summary>The vessel with a key, or <see langword="null"/>.</summary>
    /// <param name="vessel">The key.</param>
    public FleetMemberSnapshot? Find(VesselKey vessel) =>
        Fleets.SelectMany(f => f.Members).FirstOrDefault(m => m.Profile.Key == vessel);
}

/// <summary>A fleet vessel's voyage.</summary>
/// <param name="Vessel">The vessel.</param>
/// <param name="RouteId">The route as the host names it.</param>
/// <param name="RouteName">The route's name, or <see langword="null"/>.</param>
/// <param name="Assessment">Where the vessel is on it, or <see langword="null"/> when it can't be followed, such as when its route isn't open.</param>
public sealed record FleetVoyage(VesselKey Vessel, string RouteId, string? RouteName, VoyageAssessment? Assessment);

/// <summary>Why there is, or isn't, a risk result for a vessel.</summary>
public enum FleetRiskState
{
    /// <summary>The rest of its route was checked.</summary>
    Checked,

    /// <summary>It isn't on a route.</summary>
    NoVoyage,

    /// <summary>It has arrived, so nothing is left to check.</summary>
    Arrived,

    /// <summary>The host hasn't checked it yet, or its route isn't open.</summary>
    NotChecked,

    /// <summary>The check failed.</summary>
    Failed,
}

/// <summary>Where a check of a vessel's passage started from.</summary>
public enum FleetRiskStart
{
    /// <summary>The vessel's position.</summary>
    Position,

    /// <summary>The start of the route: the vessel hasn't left, or its position isn't known.</summary>
    RouteStart,
}

/// <summary>What lies ahead of a fleet vessel.</summary>
/// <param name="Vessel">The vessel.</param>
/// <param name="State">Whether it was checked.</param>
public sealed record FleetVesselRisk(VesselKey Vessel, FleetRiskState State)
{
    /// <summary>When it was checked.</summary>
    public DateTimeOffset? CheckedAt { get; init; }

    /// <summary>What was found, and what changed; set when <see cref="State"/> is <see cref="FleetRiskState.Checked"/>.</summary>
    public VoyageRiskDelta? Delta { get; init; }

    /// <summary>Where the check started from.</summary>
    public FleetRiskStart Start { get; init; }

    /// <summary>Why it failed.</summary>
    public string? Error { get; init; }
}

/// <summary>A vessel as the tools take it; omitted values are left as they are.</summary>
[Description("A fleet vessel. Give imo, mmsi or both; omitted values keep what the vessel already has.")]
public sealed record FleetVesselArgument
{
    /// <summary>IMO number.</summary>
    [Description("IMO number, 7 digits. It stays with the ship when it changes flag and MMSI, so prefer it.")]
    public int? Imo { get; init; }

    /// <summary>MMSI.</summary>
    [Description("MMSI. Without one the vessel is found when its AIS static data gives its IMO number.")]
    public uint? Mmsi { get; init; }

    /// <summary>Name.</summary>
    [Description("Name.")]
    public string? Name { get; init; }

    /// <summary>Call sign.</summary>
    [Description("Call sign.")]
    public string? CallSign { get; init; }

    /// <summary>Length overall in metres.</summary>
    [Description("Length overall, metres.")]
    public double? LengthMetres { get; init; }

    /// <summary>Beam in metres.</summary>
    [Description("Beam, metres.")]
    public double? BeamMetres { get; init; }

    /// <summary>Draft in metres.</summary>
    [Description("Draft, metres. Checks use it where the route has none.")]
    public double? DraftMetres { get; init; }

    /// <summary>Squat in metres.</summary>
    [Description("Squat allowance, metres.")]
    public double? SquatMetres { get; init; }

    /// <summary>Required under-keel clearance in metres.</summary>
    [Description("Required under-keel clearance, metres.")]
    public double? RequiredUkcMetres { get; init; }

    /// <summary>Air draft in metres.</summary>
    [Description("Air draft, metres.")]
    public double? AirDraftMetres { get; init; }

    /// <summary>Required air gap in metres.</summary>
    [Description("Clearance to keep above the air draft, metres.")]
    public double? RequiredAirGapMetres { get; init; }

    /// <summary>Wind limit in knots.</summary>
    [Description("Wind limit, knots.")]
    public double? MaxWindKnots { get; init; }

    /// <summary>Wave limit in metres.</summary>
    [Description("Significant wave height limit, metres.")]
    public double? MaxWaveMetres { get; init; }

    /// <summary>Notes.</summary>
    [Description("Notes.")]
    public string? Notes { get; init; }
}

/// <summary>A fleet vessel's profile.</summary>
[Description("A fleet vessel's profile. Null values aren't set.")]
public sealed record FleetVesselDto(
    [property: Description("The key the other fleet tools take: 'imo:9074729', or 'mmsi:235000001' for a vessel added without an IMO number.")] string Key,
    [property: Description("Its name, the name it reports over AIS, or its key.")] string Name,
    [property: Description("IMO number.")] int? Imo,
    [property: Description("The MMSI it is followed by now.")] uint? Mmsi,
    [property: Description("Call sign.")] string? CallSign,
    [property: Description("Length overall, metres.")] double? LengthMetres,
    [property: Description("Beam, metres.")] double? BeamMetres,
    [property: Description("Draft, metres.")] double? DraftMetres,
    [property: Description("Squat allowance, metres.")] double? SquatMetres,
    [property: Description("Required under-keel clearance, metres.")] double? RequiredUkcMetres,
    [property: Description("Air draft, metres.")] double? AirDraftMetres,
    [property: Description("Clearance to keep above the air draft, metres.")] double? RequiredAirGapMetres,
    [property: Description("Wind limit, knots.")] double? MaxWindKnots,
    [property: Description("Significant wave height limit, metres.")] double? MaxWaveMetres,
    [property: Description("Notes.")] string? Notes);

/// <summary>A fleet.</summary>
[Description("A fleet and its vessels.")]
public sealed record FleetDto(
    [property: Description("Its id.")] string Id,
    [property: Description("Its name.")] string Name,
    [property: Description("Its short label, or null for one made from the name.")] string? ShortLabel,
    [property: Description("True when it can't be changed.")] bool ReadOnly,
    [property: Description("Its vessels.")] IReadOnlyList<FleetVesselDto> Vessels);

/// <summary>What list_fleets returns.</summary>
[Description("The fleets.")]
public sealed record ListFleetsResult(
    [property: Description("The fleets.")] IReadOnlyList<FleetDto> Fleets);

/// <summary>What upsert_fleet returns.</summary>
[Description("The fleet as saved.")]
public sealed record UpsertFleetResult(
    [property: Description("True when it was created, false when it was changed.")] bool Created,
    [property: Description("The fleet.")] FleetDto Fleet);

/// <summary>What add_fleet_vessel returns.</summary>
[Description("The vessel as saved.")]
public sealed record AddFleetVesselResult(
    [property: Description("True when it was added, false when it was already in the fleet and was changed.")] bool Added,
    [property: Description("The fleet.")] string FleetId,
    [property: Description("The vessel.")] FleetVesselDto Vessel);

/// <summary>A change of the MMSI a vessel is followed by.</summary>
[Description("A change of the MMSI a vessel is followed by, from its AIS static data.")]
public sealed record FleetBindingChangeDto(
    [property: Description("The MMSI before, or null when it had none.")] uint? PreviousMmsi,
    [property: Description("The MMSI now.")] uint Mmsi,
    [property: Description("When.")] DateTimeOffset At,
    [property: Description("True when it replaced another MMSI: the vessel changed flag.")] bool Reflagged);

/// <summary>A fleet vessel's status.</summary>
[Description("A fleet vessel's AIS status. Null values aren't known.")]
public sealed record FleetMemberDto(
    [property: Description("Its key.")] string Key,
    [property: Description("Its name, the name it reports over AIS, or its key.")] string Name,
    [property: Description("IMO number.")] int? Imo,
    [property: Description("The MMSI it is followed by.")] uint? Mmsi,
    [property: Description("'live', 'stale' (late reporting), 'silent' (was heard, isn't now) or 'unheard' (never heard).")] string Presence,
    [property: Description("'bound' (its MMSI is known), 'rebound' (its static data gave another MMSI than before) or 'unbound' (no MMSI yet, so it can't be followed).")] string Binding,
    [property: Description("The last change of MMSI, or null.")] FleetBindingChangeDto? BindingChange,
    [property: Description("Its last known position.")] FleetPositionDto? Position,
    [property: Description("When it was there.")] DateTimeOffset? LastSeenAt,
    [property: Description("Minutes since then.")] double? SilentForMinutes,
    [property: Description("Speed over ground, knots.")] double? SpeedKnots,
    [property: Description("Course over ground, degrees true.")] double? CourseDegrees,
    [property: Description("Heading, degrees true.")] double? HeadingDegrees,
    [property: Description("The AIS source of that report.")] string? Source,
    [property: Description("The draft in its profile, metres.")] double? ProfileDraftMetres,
    [property: Description("The draught it reports over AIS, metres.")] double? ReportedDraughtMetres,
    [property: Description("What needs attention: 'draught_mismatch', 'mmsi_changed', 'no_mmsi', 'silent' or 'unheard'.")] IReadOnlyList<string> Flags,
    [property: Description("How many active alerts belong to this vessel.")] int ActiveAlertCount = 0,
    [property: Description("How many unacknowledged alerts belong to this vessel.")] int UnacknowledgedAlertCount = 0);

/// <summary>A position.</summary>
[Description("A position, WGS-84 decimal degrees.")]
public sealed record FleetPositionDto(
    [property: Description("Latitude, decimal degrees.")] double Latitude,
    [property: Description("Longitude, decimal degrees.")] double Longitude);

/// <summary>A fleet's status.</summary>
[Description("A fleet's AIS status: every vessel, heard or not.")]
public sealed record FleetStatusDto(
    [property: Description("Its id.")] string Id,
    [property: Description("Its name.")] string Name,
    [property: Description("How many are live.")] int Live,
    [property: Description("How many are stale.")] int Stale,
    [property: Description("How many are silent.")] int Silent,
    [property: Description("How many were never heard.")] int Unheard,
    [property: Description("Its vessels.")] IReadOnlyList<FleetMemberDto> Vessels,
    [property: Description("How many active alerts belong to this fleet.")] int ActiveAlertCount = 0,
    [property: Description("How many unacknowledged alerts belong to this fleet.")] int UnacknowledgedAlertCount = 0);

/// <summary>What get_fleet_status returns.</summary>
[Description("The fleets' AIS status.")]
public sealed record FleetStatusResult(
    [property: Description("When it was read, UTC.")] DateTimeOffset Time,
    [property: Description("The AIS sources listened to. Empty when there are none, so no vessel can be live.")] IReadOnlyList<string> Sources,
    [property: Description("The fleets.")] IReadOnlyList<FleetStatusDto> Fleets,
    [property: Description("Active chart-driven compliance violations for the fleet when compliance checking was requested; null otherwise.")] ComplianceViolationsResultDto? Compliance = null);

/// <summary>A vessel's voyage.</summary>
[Description("A fleet vessel's voyage. Null values aren't known.")]
public sealed record VoyageDto(
    [property: Description("The vessel's key.")] string Vessel,
    [property: Description("Its name.")] string VesselName,
    [property: Description("The route's id, or the path of the file it was read from.")] string RouteId,
    [property: Description("The route's name.")] string? RouteName,
    [property: Description("'before_start', 'on_track', 'off_track', 'diverted', 'arrived', 'signal_lost' (no recent position) or 'not_followed' (its route isn't open).")] string Status,
    [property: Description("Zero-based leg it is on.")] int? LegIndex,
    [property: Description("Zero-based waypoint it is heading for.")] int? NextWaypointIndex,
    [property: Description("Distance off the track, metres.")] double? CrossTrackMetres,
    [property: Description("The leg's limit on that side, metres.")] double? CrossTrackLimitMetres,
    [property: Description("How far it has come, percent.")] double? ProgressPercent,
    [property: Description("Distance left, nautical miles.")] double? DistanceToGoNm,
    [property: Description("When it reaches the next waypoint at its present speed.")] DateTimeOffset? NextWaypointEta,
    [property: Description("When it arrives at its present speed.")] DateTimeOffset? Eta,
    [property: Description("When the route plans it to arrive.")] DateTimeOffset? PlannedArrival,
    [property: Description("Minutes behind the plan; negative when ahead.")] double? DelayMinutes,
    [property: Description("True when it's later than the plan allows for.")] bool Delayed);

/// <summary>What assign_voyage returns.</summary>
[Description("The vessel's voyage.")]
public sealed record AssignVoyageResult(
    [property: Description("The vessel's key.")] string Vessel,
    [property: Description("The voyage, or null when the vessel was taken off its route.")] VoyageDto? Voyage);

/// <summary>What get_voyage_status returns.</summary>
[Description("The fleet vessels' voyages.")]
public sealed record GetVoyageStatusResult(
    [property: Description("When it was read, UTC.")] DateTimeOffset Time,
    [property: Description("The voyages.")] IReadOnlyList<VoyageDto> Voyages,
    [property: Description("The keys of the vessels asked about that aren't on a route.")] IReadOnlyList<string> NotOnARoute);

/// <summary>A finding that got worse.</summary>
[Description("A finding that got worse.")]
public sealed record WorsenedFindingDto(
    [property: Description("The finding's id in findings.")] string Id,
    [property: Description("What it was: 'check' or 'info'.")] string Was);

/// <summary>What changed since the check before.</summary>
[Description("What changed since the check it was compared with.")]
public sealed record FleetRiskChangesDto(
    [property: Description("Ids of the new findings in findings.")] IReadOnlyList<string> Added,
    [property: Description("Findings that got worse.")] IReadOnlyList<WorsenedFindingDto> Worsened,
    [property: Description("Findings that are gone: passed, cancelled or no longer true.")] IReadOnlyList<CheckRouteFinding> Resolved,
    [property: Description("The verdict before.")] string PreviousVerdict,
    [property: Description("True when the verdict got worse.")] bool VerdictWorsened);

/// <summary>What lies ahead of a vessel.</summary>
[Description("What lies ahead of a fleet vessel on its route.")]
public sealed record FleetVesselRiskDto(
    [property: Description("The vessel's key.")] string Vessel,
    [property: Description("Its name.")] string VesselName,
    [property: Description("Its route's id, or the path of the file it was read from; null when it isn't on one.")] string? RouteId,
    [property: Description("Its route's name, or null.")] string? RouteName,
    [property: Description("'checked', 'no_voyage', 'arrived', 'not_checked' (not checked yet, or its route isn't open) or 'failed'.")] string State,
    [property: Description("Why it failed, or null.")] string? Error,
    [property: Description("When it was checked, or null.")] DateTimeOffset? CheckedAt,
    [property: Description("Where the check starts: 'position', or 'route_start' when the vessel hasn't left or its position isn't known; null when it wasn't checked.")] string? CheckedFrom,
    [property: Description("Zero-based leg of its route the check starts on.")] int? FirstLegIndex,
    [property: Description("Distance checked, nautical miles.")] double? DistanceNm,
    [property: Description("The worst thing found.")] CheckRouteVerdict? Verdict,
    [property: Description("Counts, with the info findings findings leaves out.")] CheckRouteSummary? Summary,
    [property: Description("Whether each check ran, and why not.")] IReadOnlyList<CheckRouteCheck>? Checks,
    [property: Description("The findings, worst first. Legs are the whole route's; distances count from where the check starts.")] IReadOnlyList<CheckRouteFinding>? Findings,
    [property: Description("What changed, or null when there was nothing to compare with.")] FleetRiskChangesDto? Changes);

/// <summary>What check_fleet_risks returns.</summary>
[Description("What lies ahead of the fleet vessels on their routes.")]
public sealed record CheckFleetRisksResult(
    [property: Description("The vessels, worst verdict first, then those that weren't checked.")] IReadOnlyList<FleetVesselRiskDto> Vessels,
    [property: Description("Disclaimer to show once with the findings.")] string Disclaimer);

/// <summary>An active proactive fleet or voyage alert.</summary>
[Description("An active proactive fleet or voyage alert. Null values aren't applicable.")]
public sealed record FleetAlertDto(
    [property: Description("Stable alert id to pass to acknowledge_fleet_alert.")] string AlertId,
    [property: Description("The vessel's key.")] string VesselKey,
    [property: Description("The vessel's name, or its key.")] string VesselName,
    [property: Description("The ids of fleets the vessel belongs to.")] IReadOnlyList<string> FleetIds,
    [property: Description("Alert kind: 'voyage_diverted', 'voyage_off_track', 'voyage_signal_lost', 'voyage_risk_added', 'voyage_risk_worsened', 'mmsi_rebound', 'voyage_delayed', 'draft_discrepancy', 'vessel_silent' or 'voyage_arrived'.")] string Kind,
    [property: Description("Severity: 'info', 'warning' or 'critical'.")] string Severity,
    [property: Description("Lifecycle state: 'new', 'acknowledged' or 'muted'.")] string State,
    [property: Description("Short headline.")] string Title,
    [property: Description("Human-readable summary.")] string Summary,
    [property: Description("Latest known position, when available.")] FleetPositionDto? Position,
    [property: Description("Cross-track error, metres, for track deviation alerts.")] double? CrossTrackMetres,
    [property: Description("Schedule variance, minutes; positive when late.")] double? DelayMinutes,
    [property: Description("Elapsed silence, minutes.")] double? SilentForMinutes,
    [property: Description("Previous MMSI for MMSI rebound alerts.")] uint? PreviousMmsi,
    [property: Description("New MMSI for MMSI rebound alerts.")] uint? NewMmsi,
    [property: Description("Draught discrepancy (reported minus profile), metres.")] double? DraftDiscrepancyMetres,
    [property: Description("Assigned route id, when applicable.")] string? RouteId,
    [property: Description("Assigned route name, when applicable.")] string? RouteName,
    [property: Description("Number of added or worsened risk findings, when applicable.")] int? RiskFindingCount,
    [property: Description("When the alert was first raised, UTC.")] DateTimeOffset RaisedAt,
    [property: Description("When the alert was last updated, UTC.")] DateTimeOffset UpdatedAt,
    [property: Description("When the alert was acknowledged, UTC, or null.")] DateTimeOffset? AcknowledgedAt,
    [property: Description("When an active mute expires, UTC, or null.")] DateTimeOffset? MutedUntil);

/// <summary>What get_fleet_alerts returns.</summary>
[Description("Active fleet and voyage alerts, worst severity first then newest first.")]
public sealed record GetFleetAlertsResult(
    [property: Description("When the alert snapshot was generated, UTC.")] DateTimeOffset GeneratedAt,
    [property: Description("Total active alerts matching the filter.")] int ActiveCount,
    [property: Description("Unacknowledged alerts matching the filter.")] int UnacknowledgedCount,
    [property: Description("Highest severity among unacknowledged alerts ('info', 'warning', 'critical'), or null.")] string? WorstUnacknowledgedSeverity,
    [property: Description("The active alerts.")] IReadOnlyList<FleetAlertDto> Alerts);

/// <summary>What acknowledge_fleet_alert returns.</summary>
[Description("The acknowledged fleet alert.")]
public sealed record AcknowledgeFleetAlertResult(
    [property: Description("True when the alert transitioned to acknowledged; false when it was already acknowledged.")] bool Acknowledged,
    [property: Description("The alert.")] FleetAlertDto Alert);

/// <summary>No fleet has the id.</summary>
[Description("Raised when no fleet has that id (call list_fleets).")]
public sealed record FleetNotFound(
    [property: Description("The id asked for.")] string FleetId) : ToolError(
    "fleet_not_found",
    $"No fleet has id '{FleetId}'.");

/// <summary>No fleet vessel matches.</summary>
[Description("Raised when no fleet has the vessel (call list_fleets).")]
public sealed record FleetVesselNotFound(
    [property: Description("The vessel asked for.")] string Vessel) : ToolError(
    "fleet_vessel_not_found",
    $"No fleet has a vessel '{Vessel}'.");

/// <summary>No active fleet alert has the id.</summary>
[Description("Raised when no active fleet alert has that id (call get_fleet_alerts).")]
public sealed record FleetAlertNotFound(
    [property: Description("The alert id asked for.")] string AlertId) : ToolError(
    "fleet_alert_not_found",
    $"No active fleet alert has id '{AlertId}'.");
