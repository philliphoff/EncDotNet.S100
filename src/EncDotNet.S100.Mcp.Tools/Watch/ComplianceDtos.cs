using System.ComponentModel;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Watch;

namespace EncDotNet.S100.Mcp.Tools.Watch;

/// <summary>
/// A host's chart-driven compliance rules, extracted zones, and active
/// violations (#2221), shared between SoundCharts and headless
/// <c>s100 mcp serve</c>.
/// </summary>
public interface IComplianceHost
{
    /// <summary>Reads the current compliance rule configuration and active violations.</summary>
    /// <param name="ct">Cancels the wait.</param>
    Task<ComplianceHostSnapshot> ReadAsync(CancellationToken ct = default);

    /// <summary>Returns compliance zones extracted from the host's loaded datasets.</summary>
    /// <param name="extent">Optional WGS-84 bounding box filter.</param>
    /// <param name="at">Optional reference instant for temporal validity and S-124 withdrawal checks.</param>
    /// <param name="ct">Cancels the wait.</param>
    Task<ComplianceZoneSet> GetZonesAsync(BoundingBox? extent = null, DateTimeOffset? at = null, CancellationToken ct = default);

    /// <summary>Applies updated compliance rules and returns the resulting configuration.</summary>
    /// <param name="enabled">Whether compliance monitoring is enabled.</param>
    /// <param name="options">The updated compliance monitor options.</param>
    /// <param name="ct">Cancels the wait.</param>
    Task<ComplianceRuleConfig> SetRulesAsync(bool enabled, ComplianceOptions options, CancellationToken ct = default);
}

/// <summary>The compliance rule enablement state and <see cref="ComplianceOptions"/>.</summary>
/// <param name="Enabled">Whether compliance monitoring is enabled.</param>
/// <param name="Options">The configured rule flags, tolerances, and exemptions.</param>
public sealed record ComplianceRuleConfig(bool Enabled, ComplianceOptions Options);

/// <summary>What <see cref="IComplianceHost.ReadAsync"/> returns: one consistent moment.</summary>
public sealed class ComplianceHostSnapshot
{
    /// <summary>An empty snapshot with default rules and no active violations.</summary>
    public static ComplianceHostSnapshot Empty { get; } = new() { Time = DateTimeOffset.UnixEpoch };

    /// <summary>When the snapshot was taken, UTC.</summary>
    public required DateTimeOffset Time { get; init; }

    /// <summary>Whether compliance monitoring is currently enabled.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>The configured compliance rule options.</summary>
    public ComplianceOptions Options { get; init; } = ComplianceOptions.Default;

    /// <summary>Currently active compliance violations, worst severity first.</summary>
    public IReadOnlyList<ComplianceViolation> Violations { get; init; } = [];

    /// <summary>Known vessel names by tracking identifier, used as fallback when a violation carries no name.</summary>
    public IReadOnlyDictionary<TargetId, string> VesselNames { get; init; } = new Dictionary<TargetId, string>();
}

/// <summary>The configured chart-driven compliance rule families and thresholds.</summary>
[Description("The configured chart-driven compliance rule families, tolerances, and exemptions.")]
public sealed record ComplianceRulesDto(
    [property: Description("Master switch for chart-driven compliance monitoring.")] bool Enabled,
    [property: Description("True when proceeding against traffic in a TSS lane alerts (COLREGs Rule 10(b)).")] bool TssWrongWay,
    [property: Description("True when crossing a TSS lane at an oblique angle alerts (COLREGs Rule 10(c)).")] bool TssObliqueCrossing,
    [property: Description("True when entering a traffic separation zone alerts (COLREGs Rule 10(e)).")] bool SeparationZone,
    [property: Description("True when exceeding a charted or default MPA speed limit alerts.")] bool SpeedLimit,
    [property: Description("True when entering an entry-prohibited area or area to be avoided alerts.")] bool EntryProhibited,
    [property: Description("True when entering an entry-restricted area (S-100 restriction=8, such as an RNA) alerts; off by default.")] bool EntryRestricted,
    [property: Description("True when anchoring or stopping where prohibited alerts.")] bool AnchoringProhibited,
    [property: Description("True when fishing or trawling where prohibited alerts.")] bool FishingProhibited,
    [property: Description("True when entering an active S-124 navigational warning alerts.")] bool NavigationalWarning,
    [property: Description("True when exceeding a zone's charted maximum permitted draught or length alerts.")] bool DimensionLimit,
    [property: Description("Additive speed margin above a zone's limit before alerting, knots.")] double SpeedLimitMarginKnots,
    [property: Description("Optional default speed limit applied to speed-restricted MPAs that carry no numeric limit, knots; null when unset.")] double? DefaultMpaSpeedLimitKnots,
    [property: Description("True when non-closure S-124 navigational warnings raise caution alerts; closure warnings always alert while navigationalWarning is enabled.")] bool AlertCautionWarnings,
    [property: Description("True when service craft (AIS ship types 50-58: pilot, SAR, tug, tender, law enforcement) are exempt from TSS and separation-zone rules.")] bool ExemptServiceCraft);

/// <summary>Partial update to compliance rule settings; omitted fields keep their current values.</summary>
[Description("Changes to chart-driven compliance rules. Omitted (null) fields keep their current values.")]
public sealed record SetComplianceRulesRequest
{
    /// <summary>Master enable/disable switch.</summary>
    [Description("Master enable/disable switch for compliance monitoring.")]
    public bool? Enabled { get; init; }

    /// <summary>Enable or disable TSS wrong-way alerts.</summary>
    [Description("Enable or disable TSS wrong-way alerts (COLREGs Rule 10(b)).")]
    public bool? TssWrongWay { get; init; }

    /// <summary>Enable or disable TSS oblique-crossing alerts.</summary>
    [Description("Enable or disable TSS oblique-crossing alerts (COLREGs Rule 10(c)).")]
    public bool? TssObliqueCrossing { get; init; }

    /// <summary>Enable or disable separation zone incursion alerts.</summary>
    [Description("Enable or disable traffic separation zone incursion alerts (COLREGs Rule 10(e)).")]
    public bool? SeparationZone { get; init; }

    /// <summary>Enable or disable speed limit alerts.</summary>
    [Description("Enable or disable charted and default MPA speed-limit alerts.")]
    public bool? SpeedLimit { get; init; }

    /// <summary>Enable or disable entry-prohibited alerts.</summary>
    [Description("Enable or disable entry-prohibited area alerts.")]
    public bool? EntryProhibited { get; init; }

    /// <summary>Enable or disable entry-restricted alerts.</summary>
    [Description("Enable or disable entry-restricted area alerts (S-100 restriction=8).")]
    public bool? EntryRestricted { get; init; }

    /// <summary>Enable or disable anchoring/stopping prohibited alerts.</summary>
    [Description("Enable or disable anchoring or stopping prohibited alerts.")]
    public bool? AnchoringProhibited { get; init; }

    /// <summary>Enable or disable fishing/trawling prohibited alerts.</summary>
    [Description("Enable or disable fishing or trawling prohibited alerts.")]
    public bool? FishingProhibited { get; init; }

    /// <summary>Enable or disable S-124 navigational warning alerts.</summary>
    [Description("Enable or disable active S-124 navigational warning alerts.")]
    public bool? NavigationalWarning { get; init; }

    /// <summary>Enable or disable dimension limit alerts.</summary>
    [Description("Enable or disable maximum permitted draught and vessel length alerts.")]
    public bool? DimensionLimit { get; init; }

    /// <summary>Additive speed margin above a limit, knots.</summary>
    [Description("Additive speed margin above a zone's limit before alerting, knots (non-negative).")]
    public double? SpeedLimitMarginKnots { get; init; }

    /// <summary>Default speed limit for speed-restricted MPAs without a numeric limit, knots.</summary>
    [Description("Default speed limit for speed-restricted MPAs without a numeric limit, knots (non-negative).")]
    public double? DefaultMpaSpeedLimitKnots { get; init; }

    /// <summary>True to clear the default MPA speed limit back to null.</summary>
    [Description("True to clear defaultMpaSpeedLimitKnots back to null.")]
    public bool? ClearDefaultMpaSpeedLimit { get; init; }

    /// <summary>Whether non-closure S-124 warnings raise caution alerts.</summary>
    [Description("True to raise caution alerts for non-closure S-124 navigational warnings.")]
    public bool? AlertCautionWarnings { get; init; }

    /// <summary>Whether service craft (AIS ship types 50-58) are exempt from TSS rules.</summary>
    [Description("True to exempt service craft (AIS ship types 50-58) from TSS and separation-zone rules.")]
    public bool? ExemptServiceCraft { get; init; }
}

/// <summary>An active chart-driven compliance violation.</summary>
[Description("An active regulatory, COLREGs, or navigational-warning compliance violation.")]
public sealed record ComplianceViolationDto(
    [property: Description("Deterministic violation key ('VesselId/ZoneId/Rule').")] string Key,
    [property: Description("The violating vessel.")] WatchVesselDto Vessel,
    [property: Description("The violated compliance zone's id.")] string ZoneId,
    [property: Description("The zone's name or warning title, or null.")] string? ZoneName,
    [property: Description("The zone kind: 'tss_lane', 'separation_zone', 'tss_crossing', 'tss_roundabout', 'precautionary_area', 'inshore_traffic_zone', 'restricted_area', 'speed_zone', 'mpa', or 'navigational_warning'.")] string ZoneKind,
    [property: Description("The violated rule: 'tss_wrong_way', 'tss_oblique_crossing', 'separation_zone', 'speed_limit', 'entry_prohibited', 'entry_restricted', 'anchoring_prohibited', 'fishing_prohibited', 'restricted_area', 'navigational_warning', or 'dimension_limit'.")] string Rule,
    [property: Description("Severity: 'caution', 'warning', or 'critical'.")] string Severity,
    [property: Description("The vessel's latest observed position.")] WatchPositionDto Position,
    [property: Description("When the vessel first entered the violating condition, UTC.")] DateTimeOffset EnteredAt,
    [property: Description("When the violation passed dwell and became active, UTC.")] DateTimeOffset RaisedAt,
    [property: Description("When the violation was last updated, UTC.")] DateTimeOffset UpdatedAt,
    [property: Description("True when an operator has acknowledged this violation.")] bool Acknowledged,
    [property: Description("When acknowledged, UTC, or null.")] DateTimeOffset? AcknowledgedAt,
    [property: Description("Observed speed over ground, knots, when applicable.")] double? ObservedSpeedKnots,
    [property: Description("Applicable maximum speed limit, knots, when applicable.")] double? SpeedLimitKnots,
    [property: Description("Observed heading (or COG fallback), degrees true, when applicable.")] double? ObservedCourseDegrees,
    [property: Description("Expected TSS lane traffic orientation, degrees true, when applicable.")] double? ExpectedOrientationDegrees,
    [property: Description("Angular deviation from expected lane orientation, degrees, when applicable.")] double? CourseDeviationDegrees,
    [property: Description("Observed vessel draught, metres, when applicable.")] double? ObservedDraughtMetres,
    [property: Description("Zone maximum permitted draught, metres, when applicable.")] double? MaximumPermittedDraughtMetres,
    [property: Description("Observed vessel length, metres, when applicable.")] double? ObservedLengthMetres,
    [property: Description("Zone maximum permitted length, metres, when applicable.")] double? MaximumPermittedLengthMetres,
    [property: Description("Human-readable summary of the violation, or null.")] string? Summary,
    [property: Description("Containing watch area id, or null when outside all watch areas.")] string? WatchAreaId,
    [property: Description("Containing watch area name, or null.")] string? WatchAreaName,
    [property: Description("Containing watch sector id, or null.")] string? SectorId,
    [property: Description("Containing watch sector name, or null.")] string? SectorName,
    [property: Description("Fleet ids the violating vessel belongs to.")] IReadOnlyList<string> FleetIds);

/// <summary>What <c>get_compliance_violations</c> returns.</summary>
[Description("Active chart-driven compliance violations matching the filter, plus the active rule summary.")]
public sealed record ComplianceViolationsResultDto(
    [property: Description("When the snapshot was taken, UTC.")] DateTimeOffset Time,
    [property: Description("True when compliance monitoring is enabled.")] bool Monitoring,
    [property: Description("Number of violations returned after filtering.")] int Count,
    [property: Description("Total active violations before filtering.")] int TotalActiveCount,
    [property: Description("Currently configured compliance rules.")] ComplianceRulesDto Rules,
    [property: Description("Active violations matching the filter, worst severity first.")] IReadOnlyList<ComplianceViolationDto> Violations);

/// <summary>A charted vessel speed limit inside a compliance zone.</summary>
[Description("A charted vessel speed limit inside a compliance zone.")]
public sealed record ComplianceSpeedLimitDto(
    [property: Description("Maximum permitted speed, knots.")] double MaximumSpeedKnots,
    [property: Description("Vessel class the limit applies to (S-101 vesselClass), or null for all vessels.")] string? VesselClass);

/// <summary>An S-100 fixed or periodic validity date range.</summary>
[Description("An S-100 fixed or periodic validity date range.")]
public sealed record ComplianceDateRangeDto(
    [property: Description("Start date (S100_TruncatedDate), or null when open.")] string? DateStart,
    [property: Description("End date (S100_TruncatedDate), or null when open.")] string? DateEnd,
    [property: Description("Start time of day UTC, or null.")] string? TimeOfDayStart,
    [property: Description("End time of day UTC, or null.")] string? TimeOfDayEnd);

/// <summary>A compliance zone extracted from loaded S-101, S-122, or S-124 datasets.</summary>
[Description("A charted regulatory, traffic, MPA, or navigational-warning compliance zone.")]
public sealed record ComplianceZoneDto(
    [property: Description("Unique zone id within the loaded catalog.")] string Id,
    [property: Description("Zone kind: 'tss_lane', 'separation_zone', 'tss_crossing', 'tss_roundabout', 'precautionary_area', 'inshore_traffic_zone', 'restricted_area', 'speed_zone', 'mpa', or 'navigational_warning'.")] string Kind,
    [property: Description("Feature name or warning title, or null.")] string? Name,
    [property: Description("Source product specification (e.g. 'S-101', 'S-122', 'S-124'), or null.")] string? SourceProduct,
    [property: Description("Source chart or warning feature link, or null.")] WatchFeatureDto? Source,
    [property: Description("Applicable compliance rules inferred for this zone.")] IReadOnlyList<string> Rules,
    [property: Description("WGS-84 bounding box enclosing the zone.")] WatchBoundsDto Bounds,
    [property: Description("Established traffic orientation from true north, degrees, for directional TSS lanes.")] double? OrientationDegrees,
    [property: Description("True when a TSS lane permits traffic in any direction.")] bool IsOmnidirectional,
    [property: Description("Traffic flow direction: 'inbound', 'outbound', 'one_way', 'two_way', or null.")] string? TrafficFlow,
    [property: Description("Charted vessel speed limits inside the zone.")] IReadOnlyList<ComplianceSpeedLimitDto> SpeedLimits,
    [property: Description("Charted maximum permitted vessel draught, metres, or null.")] double? MaximumPermittedDraughtMetres,
    [property: Description("Charted maximum permitted vessel length, metres, or null.")] double? MaximumPermittedLengthMetres,
    [property: Description("S-100 restriction codes on the zone.")] IReadOnlyList<int> Restrictions,
    [property: Description("S-100 category codes on the zone.")] IReadOnlyList<int> Categories,
    [property: Description("Fixed temporal validity ranges (empty when unbounded).")] IReadOnlyList<ComplianceDateRangeDto> FixedDateRanges,
    [property: Description("Seasonal periodic validity ranges (empty when active all year).")] IReadOnlyList<ComplianceDateRangeDto> PeriodicDateRanges,
    [property: Description("For navigational warnings, true when the warning is a closure or exclusion hazard; null for non-warnings.")] bool? IsClosureWarning,
    [property: Description("For navigational warnings, the S-124 navwarnTypeDetails code, or null.")] int? NavwarnTypeCode,
    [property: Description("For navigational warnings, the series/number label (e.g. 'NAVAREA X 106/26'), or null.")] string? WarningLabel,
    [property: Description("Human-readable summary of regulations, restrictions, or warning text, or null.")] string? Summary);

/// <summary>What <c>list_compliance_zones</c> returns.</summary>
[Description("Extracted chart compliance zones matching the filters.")]
public sealed record ComplianceZonesResultDto(
    [property: Description("Number of zones returned in this response.")] int Count,
    [property: Description("Total zones matching the filters before maxResults capping.")] int TotalMatchingCount,
    [property: Description("True when more matching zones exist beyond maxResults.")] bool Truncated,
    [property: Description("Reference instant used for temporal filtering, UTC, or null.")] DateTimeOffset? InForceAt,
    [property: Description("Matching compliance zones.")] IReadOnlyList<ComplianceZoneDto> Zones);
