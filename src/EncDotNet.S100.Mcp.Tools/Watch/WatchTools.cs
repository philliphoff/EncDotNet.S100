using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Watch;

namespace EncDotNet.S100.Mcp.Tools.Watch;

/// <summary>Lists the watch areas (MCP <c>list_watch_areas</c>).</summary>
/// <param name="watch">The host's shore watch.</param>
public sealed class ListWatchAreasTool(IShoreWatch watch)
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "list_watch_areas";

    private readonly IShoreWatch _watch = watch ?? throw new ArgumentNullException(nameof(watch));

    /// <summary>Lists them.</summary>
    /// <param name="includeGeometry">Whether to return each area's outlines.</param>
    public ToolResult<ListWatchAreasResult> Invoke(bool? includeGeometry)
    {
        var now = _watch.Read();
        return ToolResult<ListWatchAreasResult>.Ok(new ListWatchAreasResult(
            now.IsWatching,
            now.QuietServicePairs,
            [.. now.Areas.Areas.Select(a => WatchDtos.Area(a, now.MySectors, includeGeometry ?? false))]));
    }
}

/// <summary>Adds a watch area from a charted feature or a polygon (MCP <c>add_watch_area</c>).</summary>
/// <param name="watch">The host's shore watch.</param>
public sealed class AddWatchAreaTool(IShoreWatch watch)
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "add_watch_area";

    private readonly IShoreWatch _watch = watch ?? throw new ArgumentNullException(nameof(watch));

    /// <summary>Adds it.</summary>
    /// <param name="featureId">A charted feature's id; or give <paramref name="polygon"/>.</param>
    /// <param name="datasetId">The feature's dataset, or <see langword="null"/>.</param>
    /// <param name="featureType">The feature's type code, or <see langword="null"/>.</param>
    /// <param name="polygon">The outline's corners; or give <paramref name="featureId"/>.</param>
    /// <param name="name">A drawn area's name, or <see langword="null"/>.</param>
    /// <param name="limits">'harbour', 'standard' or 'coastal', or <see langword="null"/> for the suggested limits.</param>
    /// <param name="ct">Cancels the wait.</param>
    public async Task<ToolResult<AddWatchAreaResult>> InvokeAsync(
        string? featureId,
        string? datasetId,
        string? featureType,
        IReadOnlyList<GeoPosition>? polygon,
        string? name,
        string? limits,
        CancellationToken ct = default)
    {
        WatchLimitsPreset? preset = null;
        if (!string.IsNullOrWhiteSpace(limits))
        {
            preset = limits.Trim().ToLowerInvariant() switch
            {
                "harbour" or "harbor" => WatchLimitsPreset.Harbour,
                "standard" => WatchLimitsPreset.Standard,
                "coastal" => WatchLimitsPreset.Coastal,
                _ => null,
            };
            if (preset is null)
                return Err(new InvalidArgument("limits", "must be 'harbour', 'standard' or 'coastal'"));
        }

        var hasFeature = !string.IsNullOrWhiteSpace(featureId);
        if (hasFeature == polygon is not null)
            return Err(new InvalidArgument(hasFeature ? "polygon" : "featureId", "give either featureId or polygon"));

        var before = _watch.Read();
        if (hasFeature)
        {
            var id = featureId!.Trim();
            var made = await _watch.WatchFeatureAsync(
                string.IsNullOrWhiteSpace(datasetId) ? null : datasetId.Trim(),
                id,
                string.IsNullOrWhiteSpace(featureType) ? null : featureType.Trim(),
                preset,
                ct).ConfigureAwait(false);
            if (made.Area is not { } area)
                return Err(new WatchFeatureNotFound(id) { DatasetsNotRead = made.DatasetsNotRead });
            var after = _watch.Read();
            return Ok(before.Areas.Find(area.Id) is null, area, after.MySectors, made.DatasetsNotRead);
        }

        var ring = polygon!;
        if (ring.Count > 3 && ring[0] == ring[^1])
            ring = [.. ring.Take(ring.Count - 1)];
        if (ring.Count < 3)
            return Err(new InvalidArgument("polygon", "needs at least three corners"));
        if (ring.Any(p => p.Latitude is < -90 or > 90 || p.Longitude is < -180 or > 180))
            return Err(new InvalidArgument("polygon", "has a corner outside -90..90 latitude or -180..180 longitude"));

        WatchAreaMade added;
        try
        {
            added = await _watch.AddAreaAsync(string.IsNullOrWhiteSpace(name) ? null : name.Trim(), ring, preset, ct).ConfigureAwait(false);
        }
        catch (ArgumentException ex)
        {
            return Err(new InvalidArgument("polygon", ex.Message));
        }

        return added.Area is { } drawn
            ? Ok(true, drawn, _watch.Read().MySectors, added.DatasetsNotRead)
            : throw new InvalidOperationException("The host made no area.");
    }

    private static ToolResult<AddWatchAreaResult> Ok(bool added, WatchArea area, WatchSectorSelection mine, UnreadDatasets? unread) =>
        ToolResult<AddWatchAreaResult>.Ok(new AddWatchAreaResult(added, WatchDtos.Area(area, mine, includeGeometry: true), unread));

    private static ToolResult<AddWatchAreaResult> Err(ToolError error) => ToolResult<AddWatchAreaResult>.Err(error);
}

/// <summary>Lists the close approaches between vessels in the watch areas (MCP <c>list_encounters</c>).</summary>
/// <param name="watch">The host's shore watch.</param>
public sealed class ListEncountersTool(IShoreWatch watch)
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "list_encounters";

    private readonly IShoreWatch _watch = watch ?? throw new ArgumentNullException(nameof(watch));

    /// <summary>Lists them.</summary>
    /// <param name="includeQuiet">Whether to list quiet pairs (service craft, ignored) too.</param>
    /// <param name="mineOnly">Whether to list only those in the operator's sectors.</param>
    public ToolResult<ListEncountersResult> Invoke(bool? includeQuiet, bool? mineOnly)
    {
        var now = _watch.Read();
        var encounters = now.Encounters
            .Where(e => (includeQuiet ?? false) || e.Quiet == AreaEncounterQuiet.None)
            .Select(e => WatchDtos.Encounter(e, now))
            .Where(e => !(mineOnly ?? false) || e.Mine)
            .ToList();
        var alerting = now.Encounters.Count(e => e.Quiet == AreaEncounterQuiet.None && e.IsAlerting && now.MySectors.IsOperators(e.Location));
        return ToolResult<ListEncountersResult>.Ok(new ListEncountersResult(
            now.Time,
            now.IsWatching && now.Areas.Areas.Count > 0,
            alerting,
            encounters,
            [.. now.IgnoredPairs.Select(i => new IgnoredPairDto([WatchDtos.Vessel(i.Pair.First, now), WatchDtos.Vessel(i.Pair.Second, now)], i.AreaId, i.Until))]));
    }
}

/// <summary>Lists the reporting items (MCP <c>list_reports</c>).</summary>
/// <param name="watch">The host's shore watch.</param>
public sealed class ListReportsTool(IShoreWatch watch)
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "list_reports";

    private readonly IShoreWatch _watch = watch ?? throw new ArgumentNullException(nameof(watch));

    /// <summary>Lists them.</summary>
    /// <param name="state">'open', 'due', 'overdue', 'answered', 'reported', 'not_required' or 'all' (default).</param>
    /// <param name="mineOnly">Whether to list only those in the operator's sectors.</param>
    public ToolResult<ListReportsResult> Invoke(string? state, bool? mineOnly)
    {
        Func<ReportItem, bool>? keep = (state?.Trim().ToLowerInvariant() ?? "all") switch
        {
            "all" or "" => _ => true,
            "open" => i => i.IsOpen,
            "due" => i => i.State == ReportItemState.Due,
            "overdue" => i => i.State == ReportItemState.Overdue,
            "answered" => i => !i.IsOpen,
            "reported" => i => i.State == ReportItemState.Reported,
            "not_required" => i => i.State == ReportItemState.NotRequired,
            _ => null,
        };
        if (keep is null)
            return ToolResult<ListReportsResult>.Err(new InvalidArgument("state", "must be 'all', 'open', 'due', 'overdue', 'answered', 'reported' or 'not_required'"));

        var now = _watch.Read();
        var all = now.Reports.Select(i => (Item: i, Dto: WatchDtos.Report(i, now))).ToList();
        return ToolResult<ListReportsResult>.Ok(new ListReportsResult(
            now.Time,
            all.Count(r => r.Dto.Mine && r.Item.State == ReportItemState.Overdue),
            [.. all.Where(r => keep(r.Item) && (!(mineOnly ?? false) || r.Dto.Mine)).Select(r => r.Dto)]));
    }
}

/// <summary>Answers a reporting item (MCP <c>answer_report</c>).</summary>
/// <param name="watch">The host's shore watch.</param>
public sealed class AnswerReportTool(IShoreWatch watch)
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "answer_report";

    private readonly IShoreWatch _watch = watch ?? throw new ArgumentNullException(nameof(watch));

    /// <summary>Answers it.</summary>
    /// <param name="id">The item's id.</param>
    /// <param name="answer">'reported' or 'not_required'.</param>
    /// <param name="ct">Cancels the wait.</param>
    public async Task<ToolResult<AnswerReportResult>> InvokeAsync(string? id, string? answer, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id))
            return ToolResult<AnswerReportResult>.Err(new InvalidArgument("id", "is required; take it from list_reports"));
        ReportAnswer? parsed = answer?.Trim().ToLowerInvariant() switch
        {
            "reported" => ReportAnswer.Reported,
            "not_required" or "not required" or "notrequired" => ReportAnswer.NotRequired,
            _ => null,
        };
        if (parsed is not { } value)
            return ToolResult<AnswerReportResult>.Err(new InvalidArgument("answer", "must be 'reported' or 'not_required'"));

        var item = await _watch.AnswerReportAsync(id.Trim(), value, ct).ConfigureAwait(false);
        if (item is null)
            return ToolResult<AnswerReportResult>.Err(new ReportNotFound(id.Trim()));
        return ToolResult<AnswerReportResult>.Ok(new AnswerReportResult(WatchDtos.Report(item, _watch.Read())));
    }
}

/// <summary>Lists the vessels at anchor in the watch areas (MCP <c>list_anchored</c>).</summary>
/// <param name="watch">The host's shore watch.</param>
public sealed class ListAnchoredTool(IShoreWatch watch)
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "list_anchored";

    private readonly IShoreWatch _watch = watch ?? throw new ArgumentNullException(nameof(watch));

    /// <summary>Lists them.</summary>
    /// <param name="mineOnly">Whether to list only those in the operator's sectors.</param>
    public ToolResult<ListAnchoredResult> Invoke(bool? mineOnly)
    {
        var now = _watch.Read();
        var vessels = now.Anchored.Select(v => (Vessel: v, Dto: WatchDtos.Anchored(v, now))).ToList();
        return ToolResult<ListAnchoredResult>.Ok(new ListAnchoredResult(
            now.Time,
            vessels.Count(v => v.Dto.Mine && (v.Vessel.IsDragging || v.Vessel.IsOutsideAnchorage || v.Vessel.Fairway is not null)),
            [.. vessels.Where(v => !(mineOnly ?? false) || v.Dto.Mine).Select(v => v.Dto)]));
    }
}

/// <summary>Sets a vessel's tags and note (MCP <c>tag_vessel</c>).</summary>
/// <param name="tagging">The host's vessel tags.</param>
public sealed class TagVesselTool(IVesselTagging tagging)
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "tag_vessel";

    private readonly IVesselTagging _tagging = tagging ?? throw new ArgumentNullException(nameof(tagging));

    /// <summary>Sets them; an omitted argument keeps what the vessel has.</summary>
    /// <param name="mmsi">The vessel.</param>
    /// <param name="tags">Tag ids or names; a name no tag has makes a new tag. <see langword="null"/> keeps the vessel's tags.</param>
    /// <param name="note">The note; empty clears it, <see langword="null"/> keeps it.</param>
    /// <param name="expiry">'end_of_shift', 'twelve_hours' or 'never'; <see langword="null"/> keeps the vessel's, else end of shift.</param>
    /// <param name="clear">Forgets the vessel's tags and note.</param>
    /// <param name="ct">Cancels the wait.</param>
    public async Task<ToolResult<TagVesselResult>> InvokeAsync(
        long? mmsi,
        IReadOnlyList<string>? tags,
        string? note,
        string? expiry,
        bool? clear,
        CancellationToken ct = default)
    {
        if (mmsi is not { } number || number is < 1 or > 999_999_999)
            return Err(new InvalidArgument("mmsi", "must be a vessel's MMSI, 1 to 999999999"));
        var vessel = (uint)number;

        VesselTagLifetime? lifetime = null;
        if (!string.IsNullOrWhiteSpace(expiry))
        {
            lifetime = expiry.Trim().ToLowerInvariant() switch
            {
                "end_of_shift" => VesselTagLifetime.EndOfShift,
                "twelve_hours" or "12h" => VesselTagLifetime.TwelveHours,
                "never" => VesselTagLifetime.Never,
                _ => null,
            };
            if (lifetime is null)
                return Err(new InvalidArgument("expiry", "must be 'end_of_shift', 'twelve_hours' or 'never'"));
        }

        var existing = _tagging.Find(vessel);
        var available = _tagging.Tags;
        List<string> ids = [];
        List<string> names = [];
        if (clear ?? false)
        {
            note = null;
        }
        else if (tags is null)
        {
            ids.AddRange(existing?.Tags.Select(t => t.Id) ?? []);
        }
        else
        {
            foreach (var raw in tags)
            {
                if (string.IsNullOrWhiteSpace(raw))
                    continue;
                var text = raw.Trim();
                var tag = available.FirstOrDefault(t => string.Equals(t.Id, text, StringComparison.Ordinal))
                    ?? available.FirstOrDefault(t => string.Equals(t.Name, text, StringComparison.OrdinalIgnoreCase));
                if (tag is not null)
                {
                    if (!ids.Contains(tag.Id, StringComparer.Ordinal))
                        ids.Add(tag.Id);
                }
                else if (!names.Contains(text, StringComparer.OrdinalIgnoreCase))
                {
                    names.Add(text);
                }
            }
        }

        var keptNote = (clear ?? false) ? null : note is null ? existing?.Note : note.Trim();
        var change = new VesselTagChange(
            ids,
            names,
            string.IsNullOrWhiteSpace(keptNote) ? null : keptNote,
            lifetime ?? existing?.Expiry ?? VesselTagLifetime.EndOfShift);
        var entry = await _tagging.SetAsync(vessel, change, ct).ConfigureAwait(false);
        var now = _tagging.Tags;
        var created = now.Where(t => names.Contains(t.Name, StringComparer.OrdinalIgnoreCase) && available.All(a => a.Id != t.Id)).ToList();
        return ToolResult<TagVesselResult>.Ok(new TagVesselResult(
            vessel,
            entry?.Tags ?? [],
            entry?.Note,
            entry is null ? null : WatchDtos.Name(entry.Expiry),
            entry?.ExpiresAt,
            created,
            now));
    }

    private static ToolResult<TagVesselResult> Err(ToolError error) => ToolResult<TagVesselResult>.Err(error);
}

/// <summary>Turns the <c>Tracking.Watch</c> types into the tools' JSON.</summary>
internal static class WatchDtos
{
    private const string AisPrefix = "ais:";

    public static WatchAreaDto Area(WatchArea area, WatchSectorSelection mine, bool includeGeometry) => new(
        area.Id,
        area.Name,
        Feature(area.Source),
        Limits(area.Limits),
        WatchBoundsDto.From(area.Bounds),
        includeGeometry ? [.. area.Surfaces.Select(s => (IReadOnlyList<double[]>)[.. s.ExteriorRing.Select(Pair)])] : null,
        [.. area.Sectors.Select(s => new WatchSectorDto(s.Id, s.Name, mine.IsTicked(area, s), WatchBoundsDto.From(s.Bounds)))],
        mine.HasTicksIn(area),
        [.. area.ReportingLines.Select(Line)]);

    public static WatchLimitsDto Limits(WatchLimits limits) => new(
        Name(limits.Preset),
        limits.Thresholds.MaxCpa.TotalMetres,
        limits.Thresholds.MaxTcpa.TotalMinutes);

    public static EncounterDto Encounter(AreaEncounter e, ShoreWatchSnapshot now) => new(
        [Vessel(e.Pair.First, now), Vessel(e.Pair.Second, now)],
        e.Area.Id,
        e.Area.Name,
        e.Sector?.Id,
        e.Sector?.Name,
        now.MySectors.IsOperators(e.Location),
        e.State switch
        {
            EncounterAlertState.PendingAlert => "pending_alert",
            EncounterAlertState.Alerting => "alerting",
            EncounterAlertState.PendingClear => "pending_clear",
            _ => "clear",
        },
        e.IsAlerting,
        e.Quiet switch
        {
            AreaEncounterQuiet.ServiceCraft => "service_craft",
            AreaEncounterQuiet.Ignored => "ignored",
            _ => "none",
        },
        e.TriggeredAt,
        e.Assessment.CurrentRange.TotalMetres,
        e.Assessment.Cpa.TotalMetres,
        e.Assessment.Tcpa.TotalMinutes,
        WatchPositionDto.From(e.ClosestApproachPosition),
        Limits(e.Limits));

    public static ReportDto Report(ReportItem item, ShoreWatchSnapshot now)
    {
        // The area as watched now; an item outlives a change to it.
        var area = now.Areas.Find(item.Area.Id) ?? item.Area;
        // A line across an area's edge can be crossed just outside the sector it belongs to.
        var sector = item.Sector is { } crossed ? area.FindSector(crossed.Id) ?? crossed : area.SectorAt(item.Line.Midpoint);
        return new ReportDto(
            item.Id,
            new WatchVesselDto(item.Vessel.Id.Value, Mmsi(item.Vessel.Id), now.VesselNames.GetValueOrDefault(item.Vessel.Id) ?? item.Vessel.Name),
            area.Id,
            area.Name,
            item.Line.Id,
            item.Line.Name,
            sector?.Id,
            sector?.Name ?? area.Name,
            now.MySectors.IsOperators(new WatchLocation(area, sector)),
            item.State switch
            {
                ReportItemState.Due => "due",
                ReportItemState.Overdue => "overdue",
                ReportItemState.Reported => "reported",
                _ => "not_required",
            },
            item.IsOpen,
            item.CrossedAt,
            item.DueBy,
            item.AnsweredAt,
            WatchPositionDto.From(item.Position),
            item.Course.TotalDegrees,
            item.From == LineSide.Left ? "left" : "right");
    }

    public static AnchoredDto Anchored(AnchoredVessel v, ShoreWatchSnapshot now)
    {
        var mine = v.Locations.Any(now.MySectors.IsOperators);
        var location = mine ? v.Locations.First(now.MySectors.IsOperators) : v.Locations[0];
        var id = v.Id;
        return new AnchoredDto(
            new WatchVesselDto(id.Value, Mmsi(id), now.VesselNames.GetValueOrDefault(id) ?? v.Report.Vessel.Name),
            location.Area.Id,
            location.Area.Name,
            location.Sector?.Id,
            location.Sector?.Name,
            mine,
            WatchPositionDto.From(v.AnchorPosition),
            WatchPositionDto.From(v.Report.Position),
            v.AnchoredAt,
            v.SwingRadius.TotalMetres,
            v.IsSwingRadiusSet,
            v.DistanceFromAnchor.TotalMetres,
            v.OutsideBy?.TotalMetres,
            v.IsDragging,
            v.DraggingSince,
            v.Anchorage is not null,
            v.Anchorage?.Name,
            v.IsOutsideAnchorage,
            v.Fairway is not null,
            v.Fairway?.Name);
    }

    public static WatchVesselDto Vessel(TargetId id, ShoreWatchSnapshot now) =>
        new(id.Value, Mmsi(id), now.VesselNames.GetValueOrDefault(id));

    public static string Name(VesselTagLifetime lifetime) => lifetime switch
    {
        VesselTagLifetime.TwelveHours => "twelve_hours",
        VesselTagLifetime.Never => "never",
        _ => "end_of_shift",
    };

    private static uint? Mmsi(TargetId id) =>
        id.Value.StartsWith(AisPrefix, StringComparison.Ordinal)
        && uint.TryParse(id.Value.AsSpan(AisPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var mmsi)
            ? mmsi
            : null;

    private static string Name(WatchLimitsPreset preset) => preset switch
    {
        WatchLimitsPreset.Harbour => "harbour",
        WatchLimitsPreset.Coastal => "coastal",
        WatchLimitsPreset.Custom => "custom",
        _ => "standard",
    };

    private static WatchFeatureDto? Feature(WatchFeatureLink? link) =>
        link is null ? null : new(link.DatasetId, link.FeatureId, link.FeatureType);

    private static ReportingLineDto Line(ReportingLine line) => new(
        line.Id,
        line.Name,
        line.IsFromPoint,
        [.. line.Positions.Select(Pair)],
        [.. line.Directions.Select(d => d.TotalDegrees)],
        line.TrafficFlow switch
        {
            TrafficFlow.Inbound => "inbound",
            TrafficFlow.Outbound => "outbound",
            TrafficFlow.OneWay => "one_way",
            TrafficFlow.TwoWay => "two_way",
            _ => null,
        },
        line.Rule.MinimumLength?.TotalMetres,
        line.Rule.ShipTypes,
        line.OverdueAfter.TotalMinutes,
        line.CallSign,
        line.CommunicationChannels,
        Feature(line.Source));

    private static double[] Pair(GeoPosition p) => [p.Latitude, p.Longitude];
}
