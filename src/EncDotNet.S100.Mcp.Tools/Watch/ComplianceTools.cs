using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Watch;

namespace EncDotNet.S100.Mcp.Tools.Watch;

/// <summary>Lists active chart-driven compliance violations (MCP <c>get_compliance_violations</c>).</summary>
/// <param name="host">The host's compliance monitor.</param>
public sealed class GetComplianceViolationsTool(IComplianceHost host)
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "get_compliance_violations";

    private readonly IComplianceHost _host = host ?? throw new ArgumentNullException(nameof(host));

    /// <summary>Lists active violations matching the optional filters.</summary>
    /// <param name="scope">'all' (default), 'watch_areas', or 'fleet'.</param>
    /// <param name="fleetId">Optional fleet id to filter by.</param>
    /// <param name="watchAreaId">Optional watch area id to filter by.</param>
    /// <param name="ruleKind">Optional compliance rule kind to filter by.</param>
    /// <param name="minSeverity">Optional minimum severity: 'caution', 'warning', or 'critical'.</param>
    /// <param name="ct">Cancels the wait.</param>
    public async Task<ToolResult<ComplianceViolationsResultDto>> InvokeAsync(
        string? scope = null,
        string? fleetId = null,
        string? watchAreaId = null,
        string? ruleKind = null,
        string? minSeverity = null,
        CancellationToken ct = default)
    {
        var normalizedScope = string.IsNullOrWhiteSpace(scope) ? "all" : scope.Trim().ToLowerInvariant();
        if (normalizedScope is not ("all" or "watch_areas" or "fleet"))
            return Err(new InvalidArgument("scope", "must be 'all', 'watch_areas', or 'fleet'"));

        ComplianceRuleKind? parsedRule = null;
        if (!string.IsNullOrWhiteSpace(ruleKind))
        {
            parsedRule = ComplianceMapping.ParseRuleKind(ruleKind);
            if (parsedRule is null)
            {
                return Err(new InvalidArgument(
                    "ruleKind",
                    "must be one of 'tss_wrong_way', 'tss_oblique_crossing', 'separation_zone', 'speed_limit', 'entry_prohibited', 'entry_restricted', 'anchoring_prohibited', 'fishing_prohibited', 'restricted_area', 'navigational_warning', or 'dimension_limit'"));
            }
        }

        ComplianceSeverity? parsedSeverity = null;
        if (!string.IsNullOrWhiteSpace(minSeverity))
        {
            parsedSeverity = ComplianceMapping.ParseSeverity(minSeverity);
            if (parsedSeverity is null)
                return Err(new InvalidArgument("minSeverity", "must be 'caution', 'warning', or 'critical'"));
        }

        var fleetFilter = string.IsNullOrWhiteSpace(fleetId) ? null : fleetId.Trim();
        var areaFilter = string.IsNullOrWhiteSpace(watchAreaId) ? null : watchAreaId.Trim();

        var snapshot = await _host.ReadAsync(ct).ConfigureAwait(false);
        var filtered = new List<ComplianceViolationDto>();
        foreach (var violation in snapshot.Violations)
        {
            if (normalizedScope == "watch_areas" && violation.Location is null)
                continue;
            if (normalizedScope == "fleet" && violation.FleetIds.Count == 0)
                continue;
            if (fleetFilter is not null && !violation.FleetIds.Contains(fleetFilter, StringComparer.Ordinal))
                continue;
            if (areaFilter is not null && !string.Equals(violation.Location?.Area.Id, areaFilter, StringComparison.Ordinal))
                continue;
            if (parsedRule is { } rule && violation.Rule != rule)
                continue;
            if (parsedSeverity is { } severity && violation.Severity < severity)
                continue;

            filtered.Add(ComplianceMapping.Violation(violation, snapshot.VesselNames));
        }

        return ToolResult<ComplianceViolationsResultDto>.Ok(new ComplianceViolationsResultDto(
            snapshot.Time,
            snapshot.Enabled,
            filtered.Count,
            snapshot.Violations.Count,
            ComplianceMapping.Rules(snapshot.Enabled, snapshot.Options),
            filtered));
    }

    private static ToolResult<ComplianceViolationsResultDto> Err(ToolError error) =>
        ToolResult<ComplianceViolationsResultDto>.Err(error);
}

/// <summary>Lists compliance zones extracted from loaded S-101, S-122, and S-124 datasets (MCP <c>list_compliance_zones</c>).</summary>
/// <param name="host">The host's compliance monitor.</param>
public sealed class ListComplianceZonesTool(IComplianceHost host)
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "list_compliance_zones";

    /// <summary>Default maximum number of zones returned when <c>maxResults</c> is omitted.</summary>
    public const int DefaultMaxResults = 100;

    /// <summary>Hard upper bound on <c>maxResults</c>.</summary>
    public const int MaxResultsLimit = 500;

    private readonly IComplianceHost _host = host ?? throw new ArgumentNullException(nameof(host));

    /// <summary>Lists compliance zones matching the optional spatial, kind, and temporal filters.</summary>
    /// <param name="bbox">Optional WGS-84 bounding box formatted as 'south,west,north,east'.</param>
    /// <param name="kind">Optional zone kind filter (e.g. 'tss_lane', 'separation_zone', 'speed_zone', 'restricted_area', 'mpa', 'navigational_warning').</param>
    /// <param name="inForceAt">Optional ISO-8601 UTC timestamp to check temporal validity and S-124 withdrawal status.</param>
    /// <param name="maxResults">Maximum zones to return (default 100, capped at 500).</param>
    /// <param name="ct">Cancels the wait.</param>
    public async Task<ToolResult<ComplianceZonesResultDto>> InvokeAsync(
        string? bbox = null,
        string? kind = null,
        string? inForceAt = null,
        int? maxResults = null,
        CancellationToken ct = default)
    {
        BoundingBox? extent = null;
        if (!string.IsNullOrWhiteSpace(bbox))
        {
            if (!TryParseBbox(bbox, out extent, out var bboxError))
                return Err(new InvalidArgument("bbox", bboxError!));
        }

        ComplianceZoneKind? parsedKind = null;
        if (!string.IsNullOrWhiteSpace(kind))
        {
            parsedKind = ComplianceMapping.ParseZoneKind(kind);
            if (parsedKind is null)
            {
                return Err(new InvalidArgument(
                    "kind",
                    "must be one of 'tss_lane', 'separation_zone', 'tss_crossing', 'tss_roundabout', 'precautionary_area', 'inshore_traffic_zone', 'restricted_area', 'speed_zone', 'mpa', or 'navigational_warning'"));
            }
        }

        DateTimeOffset? parsedTime = null;
        if (!string.IsNullOrWhiteSpace(inForceAt))
        {
            if (!DateTimeOffset.TryParse(
                    inForceAt.Trim(),
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind | DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out var ts))
            {
                return Err(new InvalidArgument("inForceAt", "must be an ISO-8601 timestamp (e.g. '2026-06-15T12:00:00Z')"));
            }

            parsedTime = ts;
        }

        if (maxResults is <= 0)
            return Err(new InvalidArgument("maxResults", "must be at least 1"));

        var limit = Math.Min(maxResults ?? DefaultMaxResults, MaxResultsLimit);
        var zoneSet = await _host.GetZonesAsync(extent, parsedTime, ct).ConfigureAwait(false);

        var matching = new List<ComplianceZone>();
        foreach (var zone in zoneSet.Zones)
        {
            if (parsedKind is { } filterKind && zone.Kind != filterKind)
                continue;
            if (parsedTime is { } at && !zone.IsInForceAt(at))
                continue;

            matching.Add(zone);
        }

        var truncated = matching.Count > limit;
        var page = truncated ? matching.Take(limit) : matching;
        return ToolResult<ComplianceZonesResultDto>.Ok(new ComplianceZonesResultDto(
            truncated ? limit : matching.Count,
            matching.Count,
            truncated,
            parsedTime,
            [.. page.Select(ComplianceMapping.Zone)]));
    }

    private static bool TryParseBbox(string raw, out BoundingBox? box, out string? error)
    {
        box = null;
        error = null;
        var parts = raw.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != 4)
        {
            error = "must be four comma-separated numbers: 'south,west,north,east'";
            return false;
        }

        var values = new double[4];
        for (var i = 0; i < 4; i++)
        {
            if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i])
                || !double.IsFinite(values[i]))
            {
                error = "must be four finite comma-separated numbers: 'south,west,north,east'";
                return false;
            }
        }

        var (south, west, north, east) = (values[0], values[1], values[2], values[3]);
        if (south is < -90 or > 90 || north is < -90 or > 90)
        {
            error = "south and north latitudes must be between -90 and 90";
            return false;
        }

        if (south > north)
        {
            error = "south latitude must be less than or equal to north latitude";
            return false;
        }

        if (west is < -180 or > 180 || east is < -180 or > 180)
        {
            error = "west and east longitudes must be between -180 and 180";
            return false;
        }

        box = new BoundingBox(south, west, north, east);
        return true;
    }

    private static ToolResult<ComplianceZonesResultDto> Err(ToolError error) =>
        ToolResult<ComplianceZonesResultDto>.Err(error);
}

/// <summary>Updates chart-driven compliance monitoring rules (MCP <c>set_compliance_rules</c>).</summary>
/// <param name="host">The host's compliance monitor.</param>
public sealed class SetComplianceRulesTool(IComplianceHost host)
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "set_compliance_rules";

    private readonly IComplianceHost _host = host ?? throw new ArgumentNullException(nameof(host));

    /// <summary>Updates enabled compliance rule families, tolerances, and exemptions.</summary>
    /// <param name="request">The partial rule changes; omitted fields keep their current values.</param>
    /// <param name="ct">Cancels the wait.</param>
    public async Task<ToolResult<ComplianceRulesDto>> InvokeAsync(
        SetComplianceRulesRequest? request,
        CancellationToken ct = default)
    {
        var req = request ?? new SetComplianceRulesRequest();

        if (req.SpeedLimitMarginKnots is { } margin && (!double.IsFinite(margin) || margin < 0))
            return Err(new InvalidArgument("speedLimitMarginKnots", "must be a finite non-negative number of knots"));

        if (req.DefaultMpaSpeedLimitKnots is { } mpaSpeed && (!double.IsFinite(mpaSpeed) || mpaSpeed < 0))
            return Err(new InvalidArgument("defaultMpaSpeedLimitKnots", "must be a finite non-negative number of knots"));

        if (req.ClearDefaultMpaSpeedLimit == true && req.DefaultMpaSpeedLimitKnots is not null)
            return Err(new InvalidArgument("clearDefaultMpaSpeedLimit", "cannot be combined with defaultMpaSpeedLimitKnots"));

        var current = await _host.ReadAsync(ct).ConfigureAwait(false);
        var enabled = req.Enabled ?? current.Enabled;
        var rules = current.Options.EnabledRules;

        rules = ApplyFlag(rules, ComplianceRuleKind.TssWrongWay, req.TssWrongWay);
        rules = ApplyFlag(rules, ComplianceRuleKind.TssObliqueCrossing, req.TssObliqueCrossing);
        rules = ApplyFlag(rules, ComplianceRuleKind.SeparationZoneIncursion, req.SeparationZone);
        rules = ApplyFlag(rules, ComplianceRuleKind.SpeedLimit, req.SpeedLimit);
        rules = ApplyFlag(rules, ComplianceRuleKind.EntryProhibited, req.EntryProhibited);
        rules = ApplyFlag(rules, ComplianceRuleKind.EntryRestricted, req.EntryRestricted);
        rules = ApplyFlag(rules, ComplianceRuleKind.AnchoringOrStoppingProhibited, req.AnchoringProhibited);
        rules = ApplyFlag(rules, ComplianceRuleKind.FishingProhibited, req.FishingProhibited);
        rules = ApplyFlag(rules, ComplianceRuleKind.NavigationalWarning, req.NavigationalWarning);
        rules = ApplyFlag(rules, ComplianceRuleKind.DimensionLimit, req.DimensionLimit);

        var defaultMpaLimit = req.ClearDefaultMpaSpeedLimit == true
            ? null
            : req.DefaultMpaSpeedLimitKnots is { } mpaKnots
                ? Speed.FromKnots(mpaKnots)
                : current.Options.DefaultMpaSpeedLimit;

        var updatedOptions = current.Options with
        {
            EnabledRules = rules,
            SpeedLimitMargin = req.SpeedLimitMarginKnots is { } marginKnots
                ? Speed.FromKnots(marginKnots)
                : current.Options.SpeedLimitMargin,
            DefaultMpaSpeedLimit = defaultMpaLimit,
            AlertCautionWarnings = req.AlertCautionWarnings ?? current.Options.AlertCautionWarnings,
            ExemptServiceCraft = req.ExemptServiceCraft ?? current.Options.ExemptServiceCraft,
        };

        var applied = await _host.SetRulesAsync(enabled, updatedOptions, ct).ConfigureAwait(false);
        return ToolResult<ComplianceRulesDto>.Ok(ComplianceMapping.Rules(applied.Enabled, applied.Options));
    }

    private static ComplianceRuleKind ApplyFlag(ComplianceRuleKind mask, ComplianceRuleKind flag, bool? value) =>
        value switch
        {
            true => mask | flag,
            false => mask & ~flag,
            null => mask,
        };

    private static ToolResult<ComplianceRulesDto> Err(ToolError error) =>
        ToolResult<ComplianceRulesDto>.Err(error);
}

/// <summary>Projects <c>Tracking.Watch</c> compliance domain types to MCP DTOs and parses filter strings.</summary>
internal static class ComplianceMapping
{
    private const string AisPrefix = "ais:";

    private static readonly ComplianceRuleKind[] AllSingleRules =
    [
        ComplianceRuleKind.TssWrongWay,
        ComplianceRuleKind.TssObliqueCrossing,
        ComplianceRuleKind.SeparationZoneIncursion,
        ComplianceRuleKind.SpeedLimit,
        ComplianceRuleKind.EntryProhibited,
        ComplianceRuleKind.EntryRestricted,
        ComplianceRuleKind.AnchoringOrStoppingProhibited,
        ComplianceRuleKind.FishingProhibited,
        ComplianceRuleKind.RestrictedArea,
        ComplianceRuleKind.NavigationalWarning,
        ComplianceRuleKind.DimensionLimit,
    ];

    public static ComplianceRulesDto Rules(bool enabled, ComplianceOptions options) => new(
        Enabled: enabled,
        TssWrongWay: options.EnabledRules.HasFlag(ComplianceRuleKind.TssWrongWay),
        TssObliqueCrossing: options.EnabledRules.HasFlag(ComplianceRuleKind.TssObliqueCrossing),
        SeparationZone: options.EnabledRules.HasFlag(ComplianceRuleKind.SeparationZoneIncursion),
        SpeedLimit: options.EnabledRules.HasFlag(ComplianceRuleKind.SpeedLimit),
        EntryProhibited: options.EnabledRules.HasFlag(ComplianceRuleKind.EntryProhibited),
        EntryRestricted: options.EnabledRules.HasFlag(ComplianceRuleKind.EntryRestricted),
        AnchoringProhibited: options.EnabledRules.HasFlag(ComplianceRuleKind.AnchoringOrStoppingProhibited),
        FishingProhibited: options.EnabledRules.HasFlag(ComplianceRuleKind.FishingProhibited),
        NavigationalWarning: options.EnabledRules.HasFlag(ComplianceRuleKind.NavigationalWarning),
        DimensionLimit: options.EnabledRules.HasFlag(ComplianceRuleKind.DimensionLimit),
        SpeedLimitMarginKnots: options.SpeedLimitMargin.TotalKnots,
        DefaultMpaSpeedLimitKnots: options.DefaultMpaSpeedLimit?.TotalKnots,
        AlertCautionWarnings: options.AlertCautionWarnings,
        ExemptServiceCraft: options.ExemptServiceCraft);

    public static ComplianceViolationDto Violation(
        ComplianceViolation violation,
        IReadOnlyDictionary<TargetId, string> vesselNames)
    {
        var name = !string.IsNullOrWhiteSpace(violation.VesselName)
            ? violation.VesselName
            : vesselNames.GetValueOrDefault(violation.VesselId);

        return new ComplianceViolationDto(
            Key: violation.ViolationKey.ToString(),
            Vessel: new WatchVesselDto(violation.VesselId.Value, ParseMmsi(violation.VesselId), name),
            ZoneId: violation.ZoneId,
            ZoneName: violation.ZoneName,
            ZoneKind: FormatZoneKind(violation.ZoneKind),
            Rule: FormatRuleKind(violation.Rule),
            Severity: FormatSeverity(violation.Severity),
            Position: WatchPositionDto.From(violation.Position),
            EnteredAt: violation.EnteredAt,
            RaisedAt: violation.RaisedAt,
            UpdatedAt: violation.UpdatedAt,
            Acknowledged: violation.IsAcknowledged,
            AcknowledgedAt: violation.AcknowledgedAt,
            ObservedSpeedKnots: violation.ObservedSpeed?.TotalKnots,
            SpeedLimitKnots: violation.SpeedLimit?.TotalKnots,
            ObservedCourseDegrees: violation.ObservedCourse?.TotalDegrees,
            ExpectedOrientationDegrees: violation.ExpectedOrientation?.TotalDegrees,
            CourseDeviationDegrees: violation.CourseDeviation?.TotalDegrees,
            ObservedDraughtMetres: violation.ObservedDraught?.TotalMetres,
            MaximumPermittedDraughtMetres: violation.MaximumPermittedDraught?.TotalMetres,
            ObservedLengthMetres: violation.ObservedLength?.TotalMetres,
            MaximumPermittedLengthMetres: violation.MaximumPermittedLength?.TotalMetres,
            Summary: violation.Summary,
            WatchAreaId: violation.Location?.Area.Id,
            WatchAreaName: violation.Location?.Area.Name,
            SectorId: violation.Location?.Sector?.Id,
            SectorName: violation.Location?.Sector?.Name,
            FleetIds: violation.FleetIds);
    }

    public static ComplianceZoneDto Zone(ComplianceZone zone)
    {
        var inferred = zone.InferRules();
        var ruleNames = new List<string>();
        foreach (var single in AllSingleRules)
        {
            if (inferred.HasFlag(single))
                ruleNames.Add(FormatRuleKind(single));
        }

        return new ComplianceZoneDto(
            Id: zone.Id,
            Kind: FormatZoneKind(zone.Kind),
            Name: zone.Name,
            SourceProduct: zone.SourceProduct,
            Source: zone.Source is { } link ? new WatchFeatureDto(link.DatasetId, link.FeatureId, link.FeatureType) : null,
            Rules: ruleNames,
            Bounds: WatchBoundsDto.From(zone.Bounds),
            OrientationDegrees: zone.Orientation?.TotalDegrees,
            IsOmnidirectional: zone.IsOmnidirectional,
            TrafficFlow: zone.TrafficFlow switch
            {
                TrafficFlow.Inbound => "inbound",
                TrafficFlow.Outbound => "outbound",
                TrafficFlow.OneWay => "one_way",
                TrafficFlow.TwoWay => "two_way",
                _ => null,
            },
            SpeedLimits: [.. zone.SpeedLimits.Select(s => new ComplianceSpeedLimitDto(s.MaximumSpeed.TotalKnots, s.VesselClass))],
            MaximumPermittedDraughtMetres: zone.MaximumPermittedDraught?.TotalMetres,
            MaximumPermittedLengthMetres: zone.MaximumPermittedLength?.TotalMetres,
            Restrictions: zone.Restrictions,
            Categories: zone.Categories,
            FixedDateRanges: [.. zone.FixedDateRanges.Select(DateRange)],
            PeriodicDateRanges: [.. zone.PeriodicDateRanges.Select(DateRange)],
            IsClosureWarning: zone.Kind == ComplianceZoneKind.NavigationalWarning ? zone.IsClosureWarning : null,
            NavwarnTypeCode: zone.NavwarnTypeCode,
            WarningLabel: zone.WarningLabel,
            Summary: zone.Summary);
    }

    public static string FormatZoneKind(ComplianceZoneKind kind) => kind switch
    {
        ComplianceZoneKind.TssLane => "tss_lane",
        ComplianceZoneKind.SeparationZone => "separation_zone",
        ComplianceZoneKind.TssCrossing => "tss_crossing",
        ComplianceZoneKind.TssRoundabout => "tss_roundabout",
        ComplianceZoneKind.PrecautionaryArea => "precautionary_area",
        ComplianceZoneKind.InshoreTrafficZone => "inshore_traffic_zone",
        ComplianceZoneKind.RestrictedArea => "restricted_area",
        ComplianceZoneKind.SpeedZone => "speed_zone",
        ComplianceZoneKind.MarineProtectedArea => "mpa",
        ComplianceZoneKind.NavigationalWarning => "navigational_warning",
        _ => kind.ToString().ToLowerInvariant(),
    };

    public static ComplianceZoneKind? ParseZoneKind(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "tss_lane" or "tsslane" => ComplianceZoneKind.TssLane,
        "separation_zone" or "separationzone" => ComplianceZoneKind.SeparationZone,
        "tss_crossing" or "tsscrossing" => ComplianceZoneKind.TssCrossing,
        "tss_roundabout" or "tssroundabout" => ComplianceZoneKind.TssRoundabout,
        "precautionary_area" or "precautionaryarea" => ComplianceZoneKind.PrecautionaryArea,
        "inshore_traffic_zone" or "inshoretrafficzone" => ComplianceZoneKind.InshoreTrafficZone,
        "restricted_area" or "restrictedarea" => ComplianceZoneKind.RestrictedArea,
        "speed_zone" or "speedzone" => ComplianceZoneKind.SpeedZone,
        "mpa" or "marine_protected_area" or "marineprotectedarea" => ComplianceZoneKind.MarineProtectedArea,
        "navigational_warning" or "navigationalwarning" or "navwarn" => ComplianceZoneKind.NavigationalWarning,
        _ => null,
    };

    public static string FormatRuleKind(ComplianceRuleKind rule) => rule switch
    {
        ComplianceRuleKind.TssWrongWay => "tss_wrong_way",
        ComplianceRuleKind.TssObliqueCrossing => "tss_oblique_crossing",
        ComplianceRuleKind.SeparationZoneIncursion => "separation_zone",
        ComplianceRuleKind.SpeedLimit => "speed_limit",
        ComplianceRuleKind.EntryProhibited => "entry_prohibited",
        ComplianceRuleKind.EntryRestricted => "entry_restricted",
        ComplianceRuleKind.AnchoringOrStoppingProhibited => "anchoring_prohibited",
        ComplianceRuleKind.FishingProhibited => "fishing_prohibited",
        ComplianceRuleKind.RestrictedArea => "restricted_area",
        ComplianceRuleKind.NavigationalWarning => "navigational_warning",
        ComplianceRuleKind.DimensionLimit => "dimension_limit",
        _ => rule.ToString().ToLowerInvariant(),
    };

    public static ComplianceRuleKind? ParseRuleKind(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "tss_wrong_way" or "tsswrongway" => ComplianceRuleKind.TssWrongWay,
        "tss_oblique_crossing" or "tssobliquecrossing" => ComplianceRuleKind.TssObliqueCrossing,
        "separation_zone" or "separation_zone_incursion" or "separationzoneincursion" => ComplianceRuleKind.SeparationZoneIncursion,
        "speed_limit" or "speedlimit" => ComplianceRuleKind.SpeedLimit,
        "entry_prohibited" or "entryprohibited" => ComplianceRuleKind.EntryProhibited,
        "entry_restricted" or "entryrestricted" => ComplianceRuleKind.EntryRestricted,
        "anchoring_prohibited" or "anchoring_or_stopping_prohibited" or "anchoringorstoppingprohibited" => ComplianceRuleKind.AnchoringOrStoppingProhibited,
        "fishing_prohibited" or "fishingprohibited" => ComplianceRuleKind.FishingProhibited,
        "restricted_area" or "restrictedarea" => ComplianceRuleKind.RestrictedArea,
        "navigational_warning" or "navigationalwarning" or "navwarn" => ComplianceRuleKind.NavigationalWarning,
        "dimension_limit" or "dimensionlimit" => ComplianceRuleKind.DimensionLimit,
        _ => null,
    };

    public static string FormatSeverity(ComplianceSeverity severity) => severity switch
    {
        ComplianceSeverity.Critical => "critical",
        ComplianceSeverity.Warning => "warning",
        _ => "caution",
    };

    public static ComplianceSeverity? ParseSeverity(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "caution" => ComplianceSeverity.Caution,
        "warning" => ComplianceSeverity.Warning,
        "critical" => ComplianceSeverity.Critical,
        _ => null,
    };

    private static ComplianceDateRangeDto DateRange(S100DateRange range) =>
        new(range.DateStart, range.DateEnd, range.TimeOfDayStart, range.TimeOfDayEnd);

    private static uint? ParseMmsi(TargetId id) =>
        id.Value.StartsWith(AisPrefix, StringComparison.Ordinal)
        && uint.TryParse(id.Value.AsSpan(AisPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var mmsi)
            ? mmsi
            : null;
}
