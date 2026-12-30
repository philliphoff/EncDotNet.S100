using System.ComponentModel;
using System.Text.Json;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Mcp.Tools;
using EncDotNet.S100.Mcp.Tools.Watch;
using ModelContextProtocol.Server;

namespace EncDotNet.S100.Mcp.Watch;

/// <summary>
/// The shore watch and chart compliance tools a host registers (#2051, #2221):
/// <c>list_watch_areas</c>, <c>add_watch_area</c>, <c>list_encounters</c>,
/// <c>list_reports</c>, <c>answer_report</c>, <c>list_anchored</c>,
/// <c>tag_vessel</c>, <c>get_compliance_violations</c>,
/// <c>list_compliance_zones</c> and <c>set_compliance_rules</c>, the same in
/// every host that runs the <c>Tracking.Watch</c> monitors.
/// </summary>
public static class WatchMcpTools
{
    /// <summary>Creates the watch and compliance tools a host supports.</summary>
    /// <param name="watch">The host's shore watch; the area, encounter, report and anchor tools are left out when null.</param>
    /// <param name="tagging">The host's vessel tags; <c>tag_vessel</c> is left out when null.</param>
    /// <param name="compliance">The host's chart compliance monitor; the compliance tools are left out when null.</param>
    /// <returns>The tools, in the <c>watch</c> toolset.</returns>
    public static IReadOnlyList<McpServerTool> Create(IShoreWatch? watch, IVesselTagging? tagging, IComplianceHost? compliance = null)
    {
        var tools = new List<McpServerTool>();
        if (watch is not null)
        {
            tools.Add(Create(new ListWatchAreasTool(watch)));
            tools.Add(Create(new AddWatchAreaTool(watch)));
            tools.Add(Create(new ListEncountersTool(watch)));
            tools.Add(Create(new ListReportsTool(watch)));
            tools.Add(Create(new AnswerReportTool(watch)));
            tools.Add(Create(new ListAnchoredTool(watch)));
        }

        if (tagging is not null)
            tools.Add(Create(new TagVesselTool(tagging)));

        if (compliance is not null)
        {
            tools.Add(Create(new GetComplianceViolationsTool(compliance)));
            tools.Add(Create(new ListComplianceZonesTool(compliance)));
            tools.Add(Create(new SetComplianceRulesTool(compliance)));
        }

        return McpToolsets.Assign(McpToolsets.Watch, tools);
    }

    /// <summary>Creates <c>list_watch_areas</c>.</summary>
    /// <param name="inner">The tool.</param>
    public static McpServerTool Create(ListWatchAreasTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (
            [Description("True to return each area's outlines as [[[lat, lon], …], …]; default false.")] bool? includeGeometry = null) =>
            McpToolDispatch.Translate(inner.Invoke(includeGeometry));
        return Tool(del, ListWatchAreasTool.Name,
            "Lists the shore watch's areas, as the Watch panel's Areas tab does: each area's id, name, the charted feature it was "
            + "made from (datasetId, featureId, featureType; null for a drawn area), its close-approach limits (preset, maxCpaMetres, "
            + "maxTcpaMinutes), bounds, sectors (mine: ticked as the operator's in the Areas tab) and reporting lines (positions, directions, "
            + "trafficFlow, who must report, overdueAfterMinutes, call sign, channels). hasMySectors is false when the whole area is "
            + "the operator's. Read-only.");
    }

    /// <summary>Creates <c>add_watch_area</c>.</summary>
    /// <param name="inner">The tool.</param>
    public static McpServerTool Create(AddWatchAreaTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (
            [Description("A charted area's feature id, as identify_features or query_features returns it: a VTS area, ship reporting service area, anchorage, fairway or TSS part. Give this or polygon.")] string? featureId = null,
            [Description("The dataset the feature is in; omit to look in every loaded chart.")] string? datasetId = null,
            [Description("The feature's type code, such as 'VesselTrafficServiceArea'; omit when the id is enough.")] string? featureType = null,
            [Description("The outline of a drawn area, [[lat, lon], …], at least three corners. Give this or featureId.")] JsonElement? polygon = null,
            [Description("A drawn area's name; omit for 'Watch area N'.")] string? name = null,
            [Description("'harbour', 'standard' or 'coastal'; omit for the limits the charted water suggests.")] string? limits = null,
            CancellationToken ct = default) =>
            McpToolDispatch.DispatchAsync(() => ReadRing(polygon, out var ring) is { } bad
                ? Task.FromResult(ToolResult<AddWatchAreaResult>.Err(bad))
                : inner.InvokeAsync(featureId, datasetId, featureType, ring, name, limits, ct));
        return Tool(del, AddWatchAreaTool.Name,
            "Adds a watch area, as Watch this area on a picked feature or New area in the Watch panel does. From featureId it is "
            + "shaped and named after the charted feature; from polygon it is drawn. Either way the charted radio calling-in points "
            + "in it become its reporting lines, and its limits are the ones the charted water suggests unless limits is given. "
            + "Watching a feature that is already watched returns that area with added false. Saved, and watched whatever the view. "
            + "Returns the area as list_watch_areas does, with its outlines. Fails with watch_feature_not_found when no loaded chart "
            + "has such a feature with a surface.");
    }

    /// <summary>Creates <c>list_encounters</c>.</summary>
    /// <param name="inner">The tool.</param>
    public static McpServerTool Create(ListEncountersTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (
            [Description("True to list quiet pairs too: service craft (tug, pilot, port tender, tow) and ignored pairs, listed while dangerous. Default false.")] bool? includeQuiet = null,
            [Description("True to list only those whose closest approach is in the operator's sectors.")] bool? mineOnly = null) =>
            McpToolDispatch.Translate(inner.Invoke(includeQuiet, mineOnly));
        return Tool(del, ListEncountersTool.Name,
            "Lists close approaches between vessels in the watch areas, as the Watch panel's Encounters tab does: pairs whose "
            + "closest approach falls inside an area and is nearer and sooner than that area's limits (the tightest where areas "
            + "overlap), alerting first, then the closest. Each has the two vessels (id, mmsi, name), the area and sector, mine, "
            + "state, quiet, triggeredAt, rangeMetres, cpaMetres, tcpaMinutes, the closestApproach position and the limits. "
            + "alertingInMySectors is the tab's count. Also returns the pairs the operator ignored. Read-only.");
    }

    /// <summary>Creates <c>list_reports</c>.</summary>
    /// <param name="inner">The tool.</param>
    public static McpServerTool Create(ListReportsTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (
            [Description("'all' (default), 'open' (due or overdue), 'due', 'overdue', 'answered', 'reported' or 'not_required'.")] string? state = null,
            [Description("True to list only those in the operator's sectors.")] bool? mineOnly = null) =>
            McpToolDispatch.Translate(inner.Invoke(state, mineOnly));
        return Tool(del, ListReportsTool.Name,
            "Lists the reporting items of the watch areas, as the Watch panel's Reports tab does: one per vessel that crossed a "
            + "reporting line it must report on, oldest first. Each has its id (for answer_report), the vessel, area, line, sector "
            + "and place, mine, state ('due' until dueBy, then 'overdue'; 'reported' or 'not_required' once answered), crossedAt, "
            + "dueBy, answeredAt, the crossing position, courseDegrees and the side it came from. overdueInMySectors is the tab's "
            + "count. Items are kept for this session only. Read-only.");
    }

    /// <summary>Creates <c>answer_report</c>.</summary>
    /// <param name="inner">The tool.</param>
    public static McpServerTool Create(AnswerReportTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (
            [Description("The item's id from list_reports, such as 'report-3'.")] string id,
            [Description("'reported' (the vessel called in) or 'not_required'.")] string answer,
            CancellationToken ct = default) =>
            McpToolDispatch.DispatchAsync(() => inner.InvokeAsync(id, answer, ct));
        return Tool(del, AnswerReportTool.Name,
            "Answers a reporting item, as its Reported and Not required buttons do; an answered item can be answered again to "
            + "correct it. The answer goes in the traffic log. Returns the item as list_reports does. Fails with report_not_found "
            + "for an unknown id.");
    }

    /// <summary>Creates <c>list_anchored</c>.</summary>
    /// <param name="inner">The tool.</param>
    public static McpServerTool Create(ListAnchoredTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (
            [Description("True to list only those in the operator's sectors.")] bool? mineOnly = null) =>
            McpToolDispatch.Translate(inner.Invoke(mineOnly));
        return Tool(del, ListAnchoredTool.Name,
            "Lists the vessels at anchor in the watch areas, as the Watch panel's Anchored tab does: each with the vessel, area, "
            + "sector, mine, anchorPosition, position, anchoredAt, the swing circle (swingRadiusMetres, swingRadiusSet), "
            + "distanceFromAnchorMetres, outsideByMetres, dragging and draggingSince, the charted anchorage it is in (or "
            + "outsideAnchorage) and any fairway or TSS part it is in. alertingInMySectors counts those in the operator's sectors "
            + "that are dragging, outside an anchorage or in a fairway. Read-only.");
    }

    /// <summary>Creates <c>tag_vessel</c>.</summary>
    /// <param name="inner">The tool.</param>
    public static McpServerTool Create(TagVesselTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (
            [Description("The vessel's MMSI.")] long mmsi,
            [Description("Its tags, by id or name (such as 'dg', 'watch' or 'Pilot required'); a name no tag has makes a new tag. Replaces the vessel's tags; omit to keep them, [] to remove them.")] string[]? tags = null,
            [Description("Its note; '' removes it, omit to keep it.")] string? note = null,
            [Description("How long they're kept: 'end_of_shift', 'twelve_hours' or 'never'; omit to keep the vessel's, else end of shift.")] string? expiry = null,
            [Description("True to forget the vessel's tags and note.")] bool? clear = null,
            CancellationToken ct = default) =>
            McpToolDispatch.DispatchAsync(() => inner.InvokeAsync(mmsi, tags, note, expiry, clear, ct));
        return Tool(del, TagVesselTool.Name,
            "Sets a vessel's tags and note, as its tag editor does, kept by MMSI until they expire. With no tags and no note the "
            + "vessel is forgotten. Returns its tags, note, expiry and expiresAt, the tags made for this call (created) and every "
            + "tag there is (available). Automatic tags from AIS (dangerous cargo, deep draught, tow) aren't set here.");
    }

    /// <summary>Creates <c>get_compliance_violations</c>.</summary>
    /// <param name="inner">The tool.</param>
    public static McpServerTool Create(GetComplianceViolationsTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (
            [Description("Scope filter: 'all' (default), 'watch_areas' (only violations inside a watch area), or 'fleet' (only fleet vessels).")] string? scope = null,
            [Description("Filter to violations for vessels belonging to this fleet id.")] string? fleetId = null,
            [Description("Filter to violations occurring inside this watch area id.")] string? watchAreaId = null,
            [Description("Filter to a specific rule: 'tss_wrong_way', 'tss_oblique_crossing', 'separation_zone', 'speed_limit', 'entry_prohibited', 'entry_restricted', 'anchoring_prohibited', 'fishing_prohibited', 'restricted_area', 'navigational_warning', or 'dimension_limit'.")] string? ruleKind = null,
            [Description("Minimum severity: 'caution', 'warning', or 'critical'. Omit for all severities.")] string? minSeverity = null,
            CancellationToken ct = default) =>
            McpToolDispatch.DispatchAsync(() => inner.InvokeAsync(scope, fleetId, watchAreaId, ruleKind, minSeverity, ct));
        return Tool(del, GetComplianceViolationsTool.Name,
            "Lists active chart-driven compliance violations (COLREGs TSS lanes and separation zones, speed limits, prohibited or "
            + "restricted areas, anchoring/fishing prohibitions, dimension limits, and active S-124 navigational warnings), worst "
            + "severity first. Filterable by scope ('all', 'watch_areas', 'fleet'), fleetId, watchAreaId, ruleKind, and minSeverity. "
            + "Returns the matching violations, counts, and the currently active rule summary. Read-only.");
    }

    /// <summary>Creates <c>list_compliance_zones</c>.</summary>
    /// <param name="inner">The tool.</param>
    public static McpServerTool Create(ListComplianceZonesTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (
            [Description("Optional WGS-84 bounding box formatted as 'south,west,north,east'.")] string? bbox = null,
            [Description("Optional zone kind filter: 'tss_lane', 'separation_zone', 'tss_crossing', 'tss_roundabout', 'precautionary_area', 'inshore_traffic_zone', 'restricted_area', 'speed_zone', 'mpa', or 'navigational_warning'.")] string? kind = null,
            [Description("Optional ISO-8601 UTC timestamp to filter zones by temporal validity (fixed/periodic date ranges and S-124 warning withdrawal).")] string? inForceAt = null,
            [Description("Maximum number of zones to return (default 100, capped at 500).")] int? maxResults = null,
            CancellationToken ct = default) =>
            McpToolDispatch.DispatchAsync(() => inner.InvokeAsync(bbox, kind, inForceAt, maxResults, ct));
        return Tool(del, ListComplianceZonesTool.Name,
            "Lists chart-driven compliance zones extracted from the loaded S-101, S-122 (MPA), and S-124 (navigational warning) "
            + "datasets: TSS lanes (with orientation and omnidirectional flag), separation zones, speed zones and charted vessel "
            + "speed limits, restricted areas, MPAs, and active navigational warnings. Works even when no AIS feeds are active. "
            + "Filterable by bbox ('south,west,north,east'), kind, inForceAt (ISO-8601), and maxResults. Read-only.");
    }

    /// <summary>Creates <c>set_compliance_rules</c>.</summary>
    /// <param name="inner">The tool.</param>
    public static McpServerTool Create(SetComplianceRulesTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (
            [Description("Master enable/disable switch for compliance monitoring; omit to keep current.")] bool? enabled = null,
            [Description("Enable or disable TSS wrong-way alerts (COLREGs Rule 10(b)); omit to keep current.")] bool? tssWrongWay = null,
            [Description("Enable or disable TSS oblique-crossing alerts (COLREGs Rule 10(c)); omit to keep current.")] bool? tssObliqueCrossing = null,
            [Description("Enable or disable separation zone incursion alerts (COLREGs Rule 10(e)); omit to keep current.")] bool? separationZone = null,
            [Description("Enable or disable speed limit alerts; omit to keep current.")] bool? speedLimit = null,
            [Description("Enable or disable entry-prohibited alerts; omit to keep current.")] bool? entryProhibited = null,
            [Description("Enable or disable entry-restricted (S-100 restriction=8) alerts; omit to keep current.")] bool? entryRestricted = null,
            [Description("Enable or disable anchoring/stopping prohibited alerts; omit to keep current.")] bool? anchoringProhibited = null,
            [Description("Enable or disable fishing/trawling prohibited alerts; omit to keep current.")] bool? fishingProhibited = null,
            [Description("Enable or disable S-124 navigational warning alerts; omit to keep current.")] bool? navigationalWarning = null,
            [Description("Enable or disable dimension limit (draught/length) alerts; omit to keep current.")] bool? dimensionLimit = null,
            [Description("Additive speed margin above a zone's limit before alerting, knots (non-negative); omit to keep current.")] double? speedLimitMarginKnots = null,
            [Description("Optional default speed limit for speed-restricted MPAs without a numeric limit, knots (non-negative); omit to keep current.")] double? defaultMpaSpeedLimitKnots = null,
            [Description("True to clear defaultMpaSpeedLimitKnots back to null.")] bool? clearDefaultMpaSpeedLimit = null,
            [Description("True to raise caution alerts for non-closure S-124 warnings; omit to keep current.")] bool? alertCautionWarnings = null,
            [Description("True to exempt service craft (AIS ship types 50-58) from TSS and separation-zone rules; omit to keep current.")] bool? exemptServiceCraft = null,
            CancellationToken ct = default) =>
            McpToolDispatch.DispatchAsync(() => inner.InvokeAsync(
                new SetComplianceRulesRequest
                {
                    Enabled = enabled,
                    TssWrongWay = tssWrongWay,
                    TssObliqueCrossing = tssObliqueCrossing,
                    SeparationZone = separationZone,
                    SpeedLimit = speedLimit,
                    EntryProhibited = entryProhibited,
                    EntryRestricted = entryRestricted,
                    AnchoringProhibited = anchoringProhibited,
                    FishingProhibited = fishingProhibited,
                    NavigationalWarning = navigationalWarning,
                    DimensionLimit = dimensionLimit,
                    SpeedLimitMarginKnots = speedLimitMarginKnots,
                    DefaultMpaSpeedLimitKnots = defaultMpaSpeedLimitKnots,
                    ClearDefaultMpaSpeedLimit = clearDefaultMpaSpeedLimit,
                    AlertCautionWarnings = alertCautionWarnings,
                    ExemptServiceCraft = exemptServiceCraft,
                },
                ct));
        return Tool(del, SetComplianceRulesTool.Name,
            "Updates chart-driven compliance monitoring rules, tolerances, and exemptions. Only the supplied fields change; "
            + "omitted fields keep their current values. Returns the resulting compliance rule configuration.");
    }

    private static InvalidArgument? ReadRing(JsonElement? polygon, out IReadOnlyList<GeoPosition>? ring)
    {
        ring = null;
        if (polygon is not { } value || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;
        if (value.ValueKind == JsonValueKind.String)
        {
            try
            {
                using var doc = JsonDocument.Parse(value.GetString() ?? string.Empty);
                return ReadRing(doc.RootElement.Clone(), out ring);
            }
            catch (JsonException)
            {
                return new InvalidArgument("polygon", "expected [[lat, lon], …]");
            }
        }

        if (value.ValueKind != JsonValueKind.Array)
            return new InvalidArgument("polygon", "expected [[lat, lon], …]");
        var corners = new List<GeoPosition>();
        foreach (var corner in value.EnumerateArray())
        {
            if (!PositionArguments.TryRead(corner, out var latitude, out var longitude))
                return new InvalidArgument("polygon", "each corner must be [lat, lon] or {\"latitude\":…,\"longitude\":…}");
            corners.Add(new GeoPosition(latitude, longitude));
        }

        ring = corners;
        return null;
    }

    private static McpServerTool Tool(Delegate del, string name, string description) =>
        McpServerTool.Create(del, new McpServerToolCreateOptions
        {
            Name = name,
            Description = description,
            SerializerOptions = McpJson.Options,
        });
}
