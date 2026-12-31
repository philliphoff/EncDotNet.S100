namespace EncDotNet.S100.Addins.Host.HostServices;

/// <summary>Operational visibility state of a managed fleet vessel.</summary>
public enum HostFleetPresence
{
    /// <summary>Presence is unspecified or unknown.</summary>
    Unknown,

    /// <summary>The vessel is actively reporting.</summary>
    Live,

    /// <summary>The vessel's reports are overdue.</summary>
    Stale,

    /// <summary>The vessel is silent or restored from a last-known store.</summary>
    Silent,

    /// <summary>The vessel has never been observed and has no last-known fix.</summary>
    Unheard,
}

/// <summary>Operational adherence phase of a vessel on its assigned voyage.</summary>
public enum HostFleetVoyagePhase
{
    /// <summary>Voyage status is unspecified or not yet evaluated.</summary>
    Unknown,

    /// <summary>The vessel has not yet started the route.</summary>
    BeforeStart,

    /// <summary>The vessel is following the route within limits.</summary>
    OnTrack,

    /// <summary>The vessel is outside its active cross-track or course corridor.</summary>
    OffTrack,

    /// <summary>The vessel has diverted away from the assigned route.</summary>
    Diverted,

    /// <summary>The vessel has arrived at the destination waypoint.</summary>
    Arrived,

    /// <summary>No recent observation is available for the vessel.</summary>
    SignalLost,
}

/// <summary>Underway passage-risk verdict for the remaining portion of an assigned voyage.</summary>
public enum HostFleetRiskLevel
{
    /// <summary>No passage-risk evaluation has completed yet.</summary>
    Unknown,

    /// <summary>No findings to check or review.</summary>
    Clear,

    /// <summary>Advisory check findings ahead, nothing must-review.</summary>
    Check,

    /// <summary>Water-level coverage ends before arrival, nothing must-review.</summary>
    WaterLevelEndsBeforeArrival,

    /// <summary>One or more must-review findings lie ahead.</summary>
    MustReview,

    /// <summary>The passage-risk evaluation failed.</summary>
    Failed,
}

/// <summary>Classification of a proactive fleet or voyage alert.</summary>
public enum HostFleetAlertCategory
{
    /// <summary>Unspecified alert kind.</summary>
    Unknown,

    /// <summary>Vessel diverted from its assigned voyage.</summary>
    VoyageDiverted,

    /// <summary>Vessel went off track on its assigned voyage.</summary>
    VoyageOffTrack,

    /// <summary>Signal lost on an active assigned voyage.</summary>
    VoyageSignalLost,

    /// <summary>New passage-risk findings appeared ahead.</summary>
    VoyageRiskAdded,

    /// <summary>Existing passage-risk findings worsened ahead.</summary>
    VoyageRiskWorsened,

    /// <summary>Managed vessel rebound to a different MMSI.</summary>
    MmsiRebound,

    /// <summary>Estimated arrival slipped behind planned schedule.</summary>
    VoyageDelayed,

    /// <summary>AIS static draught differs from configured profile draft.</summary>
    DraftDiscrepancy,

    /// <summary>Previously active fleet vessel became silent.</summary>
    VesselSilent,

    /// <summary>Vessel arrived at the destination of its assigned voyage.</summary>
    VoyageArrived,

    /// <summary>Vessel's live under-hull or look-ahead UKC is below its required margin.</summary>
    UkcBreach,

    /// <summary>Charted land, drying area, shoaler depth, or isolated danger lies ahead in the projected corridor.</summary>
    GroundingAhead,
}

/// <summary>Urgency level of a fleet alert.</summary>
public enum HostFleetAlertUrgency
{
    /// <summary>Unspecified severity.</summary>
    Unknown,

    /// <summary>Informational event.</summary>
    Info,

    /// <summary>Condition warranting operator attention.</summary>
    Warning,

    /// <summary>High-priority condition requiring prompt review.</summary>
    Critical,
}

/// <summary>Operator lifecycle state of an active fleet alert.</summary>
public enum HostFleetAlertLifecycle
{
    /// <summary>Unspecified state.</summary>
    Unknown,

    /// <summary>Unacknowledged alert.</summary>
    New,

    /// <summary>Acknowledged by an operator.</summary>
    Acknowledged,

    /// <summary>Temporarily muted.</summary>
    Muted,
}

/// <summary>
/// Point-in-time fleet, voyage and alert state as a host knows it, read by
/// <see cref="IHostFleetSource"/> for <see cref="Protocol.AddinHostServices.FleetV1"/>.
/// </summary>
public sealed record HostFleetSnapshot
{
    /// <summary>An empty snapshot with no fleets, vessels, voyages or alerts.</summary>
    public static HostFleetSnapshot Empty { get; } = new();

    /// <summary>UTC timestamp when this snapshot last changed.</summary>
    public DateTimeOffset UpdatedAt { get; init; }

    /// <summary>Managed fleets in display order.</summary>
    public IReadOnlyList<HostFleetSummaryInfo> Fleets { get; init; } = [];

    /// <summary>Deduplicated managed fleet vessels across all fleets.</summary>
    public IReadOnlyList<HostFleetMemberInfo> Members { get; init; } = [];

    /// <summary>Assigned voyages and their latest adherence and passage-risk summaries.</summary>
    public IReadOnlyList<HostFleetVoyageInfo> Voyages { get; init; } = [];

    /// <summary>Active proactive fleet and voyage alerts.</summary>
    public IReadOnlyList<HostFleetAlertInfo> Alerts { get; init; } = [];
}

/// <summary>Summary of one managed fleet in a <see cref="HostFleetSnapshot"/>.</summary>
public sealed record HostFleetSummaryInfo
{
    /// <summary>Stable unique fleet identifier.</summary>
    public required string Id { get; init; }

    /// <summary>Display name of the fleet.</summary>
    public required string Name { get; init; }

    /// <summary>Optional short label or abbreviation.</summary>
    public string? ShortLabel { get; init; }

    /// <summary>Optional logical colour key.</summary>
    public string? ColourKey { get; init; }

    /// <summary>Whether the fleet definition is read-only (externally managed).</summary>
    public bool IsReadOnly { get; init; }

    /// <summary>Total number of vessels in the fleet.</summary>
    public int VesselCount { get; init; }

    /// <summary>Number of vessels with <see cref="HostFleetPresence.Live"/> presence.</summary>
    public int LiveCount { get; init; }

    /// <summary>Number of vessels with <see cref="HostFleetPresence.Stale"/> presence.</summary>
    public int StaleCount { get; init; }

    /// <summary>Number of vessels with <see cref="HostFleetPresence.Silent"/> presence.</summary>
    public int SilentCount { get; init; }

    /// <summary>Number of vessels with <see cref="HostFleetPresence.Unheard"/> presence.</summary>
    public int UnheardCount { get; init; }
}

/// <summary>State of one managed fleet vessel in a <see cref="HostFleetSnapshot"/>.</summary>
public sealed record HostFleetMemberInfo
{
    /// <summary>Durable vessel key (for example <c>imo:9074729</c> or <c>mmsi:366999111</c>).</summary>
    public required string VesselKey { get; init; }

    /// <summary>Identifiers of all fleets containing this vessel.</summary>
    public IReadOnlyList<string> FleetIds { get; init; } = [];

    /// <summary>Validated 7-digit IMO number, when known.</summary>
    public int? Imo { get; init; }

    /// <summary>Currently bound AIS MMSI, when known.</summary>
    public uint? Mmsi { get; init; }

    /// <summary>Display name of the vessel, when known.</summary>
    public string? Name { get; init; }

    /// <summary>Radio call sign, when known.</summary>
    public string? CallSign { get; init; }

    /// <summary>Operational presence of the vessel.</summary>
    public HostFleetPresence Presence { get; init; }

    /// <summary>UTC timestamp of the latest known observation, when available.</summary>
    public DateTimeOffset? LastSeenAt { get; init; }

    /// <summary>Elapsed time since <see cref="LastSeenAt"/>, when available.</summary>
    public TimeSpan? SilenceDuration { get; init; }

    /// <summary>Latest known WGS-84 latitude, in degrees.</summary>
    public double? Latitude { get; init; }

    /// <summary>Latest known WGS-84 longitude, in degrees.</summary>
    public double? Longitude { get; init; }

    /// <summary>Course over ground, degrees true.</summary>
    public double? CourseOverGroundDegrees { get; init; }

    /// <summary>Speed over ground, knots.</summary>
    public double? SpeedOverGroundKnots { get; init; }

    /// <summary>Heading, degrees true.</summary>
    public double? HeadingDegrees { get; init; }

    /// <summary>Configured static profile draught, metres.</summary>
    public double? ProfileDraftMetres { get; init; }

    /// <summary>Latest AIS-reported static draught, metres.</summary>
    public double? ReportedDraughtMetres { get; init; }

    /// <summary>Whether reported draught differs from profile draught beyond tolerance.</summary>
    public bool HasDraftDiscrepancy { get; init; }

    /// <summary>Signed difference (<c>ReportedDraught - ProfileDraft</c>), metres.</summary>
    public double? DraftDiscrepancyMetres { get; init; }

    /// <summary>Live under-keel clearance and grounding-ahead evaluation, when available.</summary>
    public HostFleetLiveUkcInfo? LiveUkc { get; init; }
}

/// <summary>Live under-keel clearance and grounding-ahead summary for one fleet vessel in a <see cref="HostFleetSnapshot"/>.</summary>
public sealed record HostFleetLiveUkcInfo
{
    /// <summary>Under-hull under-keel clearance at the vessel's current position, metres.</summary>
    public double? UnderHullUkcMetres { get; init; }

    /// <summary>Minimum under-keel clearance along the look-ahead corridor, metres.</summary>
    public double? MinimumLookAheadUkcMetres { get; init; }

    /// <summary>Vessel's required minimum under-keel clearance margin, metres.</summary>
    public double? RequiredUkcMetres { get; init; }

    /// <summary>Controlling water depth (charted or water-level adjusted), metres.</summary>
    public double? WaterDepthMetres { get; init; }

    /// <summary>Depth datum or water-level basis (for example <c>"adjusted"</c>, <c>"charted_only"</c>, or <c>"datum_unverified"</c>).</summary>
    public string? DepthBasis { get; init; }

    /// <summary>Whether live under-hull or look-ahead UKC is below the vessel's required margin.</summary>
    public bool IsUkcBreach { get; init; }

    /// <summary>Whether charted land, drying area, shoaler depth, or isolated danger lies ahead.</summary>
    public bool IsGroundingAhead { get; init; }

    /// <summary>Estimated time until the vessel reaches the look-ahead breach or grounding hazard, when applicable.</summary>
    public TimeSpan? TimeToReach { get; init; }

    /// <summary>Concise human-readable description of the controlling hazard or shoal, when available.</summary>
    public string? HazardSummary { get; init; }

    /// <summary>UTC timestamp when the live UKC evaluation was produced, when available.</summary>
    public DateTimeOffset? EvaluatedAt { get; init; }
}

/// <summary>State of one assigned vessel voyage in a <see cref="HostFleetSnapshot"/>.</summary>
public sealed record HostFleetVoyageInfo
{
    /// <summary>Durable vessel key.</summary>
    public required string VesselKey { get; init; }

    /// <summary>Identifier of the evaluated voyage.</summary>
    public required string VoyageId { get; init; }

    /// <summary>Identifier of the assigned route.</summary>
    public required string RouteId { get; init; }

    /// <summary>Human-readable route name, when available.</summary>
    public string? RouteName { get; init; }

    /// <summary>Current voyage adherence phase.</summary>
    public HostFleetVoyagePhase Status { get; init; }

    /// <summary>One-based index of the next waypoint, when evaluated.</summary>
    public int? NextWaypointIndex { get; init; }

    /// <summary>Signed cross-track distance from the active leg, metres (positive starboard).</summary>
    public double? CrossTrackMetres { get; init; }

    /// <summary>Active cross-track limit on the current leg, metres.</summary>
    public double? ActiveCrossTrackLimitMetres { get; init; }

    /// <summary>Remaining distance along the route to destination, metres.</summary>
    public double? DistanceToGoMetres { get; init; }

    /// <summary>Total planned distance along the route, metres.</summary>
    public double? TotalRouteDistanceMetres { get; init; }

    /// <summary>Completed fraction of the voyage, clamped to <c>[0.0, 1.0]</c>.</summary>
    public double? ProgressFraction { get; init; }

    /// <summary>Estimated UTC arrival time at destination, when computable.</summary>
    public DateTimeOffset? EstimatedArrival { get; init; }

    /// <summary>Planned UTC arrival time at destination, when specified.</summary>
    public DateTimeOffset? PlannedArrival { get; init; }

    /// <summary>Signed schedule variance (<c>EstimatedArrival - PlannedArrival</c>); positive is delayed.</summary>
    public TimeSpan? ScheduleVariance { get; init; }

    /// <summary>Whether schedule variance meets or exceeds the delay threshold.</summary>
    public bool IsScheduleDelayed { get; init; }

    /// <summary>Latest underway passage-risk verdict.</summary>
    public HostFleetRiskLevel RiskVerdict { get; init; }

    /// <summary>Number of newly added or worsened non-info passage-risk findings.</summary>
    public int NewRiskCount { get; init; }

    /// <summary>Total number of non-info passage-risk findings ahead.</summary>
    public int TotalRiskCount { get; init; }

    /// <summary>One-line human-readable risk summary, when available.</summary>
    public string? RiskSummary { get; init; }
}

/// <summary>One active proactive fleet alert in a <see cref="HostFleetSnapshot"/>.</summary>
public sealed record HostFleetAlertInfo
{
    /// <summary>Stable unique alert identifier.</summary>
    public required string AlertId { get; init; }

    /// <summary>Durable key of the vessel associated with the alert.</summary>
    public required string VesselKey { get; init; }

    /// <summary>Display name of the vessel, when known.</summary>
    public string? VesselName { get; init; }

    /// <summary>Identifiers of fleets to which the vessel belongs.</summary>
    public IReadOnlyList<string> FleetIds { get; init; } = [];

    /// <summary>Classification of the alert condition.</summary>
    public HostFleetAlertCategory Kind { get; init; }

    /// <summary>Urgency level of the alert.</summary>
    public HostFleetAlertUrgency Severity { get; init; }

    /// <summary>Operator lifecycle state of the alert.</summary>
    public HostFleetAlertLifecycle State { get; init; }

    /// <summary>Short headline describing the alert.</summary>
    public required string Title { get; init; }

    /// <summary>Human-readable summary with vessel and condition context.</summary>
    public required string Summary { get; init; }

    /// <summary>Latest known WGS-84 latitude associated with the alert, when available.</summary>
    public double? Latitude { get; init; }

    /// <summary>Latest known WGS-84 longitude associated with the alert, when available.</summary>
    public double? Longitude { get; init; }

    /// <summary>Identifier of the assigned route associated with the alert, when applicable.</summary>
    public string? RouteId { get; init; }

    /// <summary>Human-readable name of the assigned route, when applicable.</summary>
    public string? RouteName { get; init; }

    /// <summary>UTC timestamp when the alert was first raised.</summary>
    public DateTimeOffset RaisedAt { get; init; }

    /// <summary>UTC timestamp when the alert last changed.</summary>
    public DateTimeOffset UpdatedAt { get; init; }

    /// <summary>UTC timestamp when the alert was acknowledged, if acknowledged.</summary>
    public DateTimeOffset? AcknowledgedAt { get; init; }

    /// <summary>UTC timestamp until which the alert is muted, if muted.</summary>
    public DateTimeOffset? MutedUntil { get; init; }
}

/// <summary>
/// Managed fleets, vessels, voyages and alerts as the host knows them, for
/// <see cref="AddinHostServiceDefinition.Fleet"/>.
/// </summary>
/// <remarks>Implementations must be safe to call from several threads at once.</remarks>
public interface IHostFleetSource
{
    /// <summary>Reads the current fleet snapshot. Called on any thread.</summary>
    /// <returns>The snapshot; <see cref="HostFleetSnapshot.Empty"/> when no fleets exist.</returns>
    HostFleetSnapshot Read();

    /// <summary>Raised, on any thread, after fleets, members, voyages or alerts change.</summary>
    event EventHandler? Changed;
}
