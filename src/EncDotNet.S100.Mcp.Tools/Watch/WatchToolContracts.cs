using System.ComponentModel;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Watch;

namespace EncDotNet.S100.Mcp.Tools.Watch;

// The shore watch tools (#2051, shore watch design note P8): the host seams
// and the JSON the tools return. The watch logic is Tracking.Watch's; the
// tools only read and translate it.

/// <summary>
/// The shore watch at one moment, as a host reads it for the watch tools:
/// the operator's areas and sectors, and what the library monitors found in
/// them. Every member is a <c>Tracking.Watch</c> type, so any host that runs
/// the monitors can offer the tools.
/// </summary>
public sealed class ShoreWatchSnapshot
{
    /// <summary>No areas, nothing found.</summary>
    public static ShoreWatchSnapshot Empty { get; } = new() { Time = DateTimeOffset.UnixEpoch };

    /// <summary>When the snapshot was taken, UTC.</summary>
    public required DateTimeOffset Time { get; init; }

    /// <summary>Whether AIS is on, so the monitors have vessels to watch.</summary>
    public bool IsWatching { get; init; }

    /// <summary>The operator's watch areas.</summary>
    public WatchAreaSet Areas { get; init; } = WatchAreaSet.Empty;

    /// <summary>The sectors the operator covers (My sectors).</summary>
    public WatchSectorSelection MySectors { get; init; } = WatchSectorSelection.None;

    /// <summary>Whether tug, pilot, port tender and towing pairs are quiet (decision Q7).</summary>
    public bool QuietServicePairs { get; init; } = true;

    /// <summary>The close approaches <see cref="AreaEncounterMonitor"/> listed: alerting pairs and quiet ones.</summary>
    public IReadOnlyList<AreaEncounter> Encounters { get; init; } = [];

    /// <summary>The pairs the operator ignored.</summary>
    public IReadOnlyList<IgnoredPair> IgnoredPairs { get; init; } = [];

    /// <summary>The reporting items <see cref="ReportingMonitor"/> keeps for the watched areas, open and answered, oldest first.</summary>
    public IReadOnlyList<ReportItem> Reports { get; init; } = [];

    /// <summary>The vessels <see cref="AnchorWatch"/> found at anchor in the watched areas.</summary>
    public IReadOnlyList<AnchoredVessel> Anchored { get; init; } = [];

    /// <summary>The vessels' names as last heard, by target; a vessel that never sent one is missing.</summary>
    public IReadOnlyDictionary<TargetId, string> VesselNames { get; init; } = new Dictionary<TargetId, string>();
}

/// <summary>A watch area the host made.</summary>
/// <param name="Area">The area, or <see langword="null"/> when there was nothing to make it from.</param>
/// <param name="DatasetsNotRead">
/// The charts the host has open in the area but couldn't read, so a calling-in
/// point may be missing; <see langword="null"/> when there are none.
/// </param>
public sealed record WatchAreaMade(WatchArea? Area, UnreadDatasets? DatasetsNotRead = null);

/// <summary>
/// The shore watch a host offers the watch tools: read what the monitors
/// found, add an area and answer a report. Changes are made as the host's own
/// controls make them (in SoundCharts, on the UI thread, saved).
/// </summary>
public interface IShoreWatch
{
    /// <summary>Reads the watch now.</summary>
    ShoreWatchSnapshot Read();

    /// <summary>Watches a charted area (Watch this area), or returns the area already made from it.</summary>
    /// <param name="datasetId">The dataset it is in, or <see langword="null"/> to look in every loaded chart.</param>
    /// <param name="featureId">The feature's id.</param>
    /// <param name="featureType">Its feature type code, or <see langword="null"/> when any will do.</param>
    /// <param name="limits">The limits to use, or <see langword="null"/> for the ones the charted water suggests.</param>
    /// <param name="ct">Cancels the wait.</param>
    /// <returns>The area; it has none when no loaded chart has such a feature with a surface.</returns>
    Task<WatchAreaMade> WatchFeatureAsync(string? datasetId, string featureId, string? featureType, WatchLimitsPreset? limits, CancellationToken ct = default);

    /// <summary>Adds a drawn area, with the reporting lines of the charted calling-in points in it.</summary>
    /// <param name="name">Its name, or <see langword="null"/> for the host's default.</param>
    /// <param name="ring">Its outline, at least three corners.</param>
    /// <param name="limits">The limits to use, or <see langword="null"/> for the ones the charted water suggests.</param>
    /// <param name="ct">Cancels the wait.</param>
    /// <returns>The area added.</returns>
    Task<WatchAreaMade> AddAreaAsync(string? name, IReadOnlyList<GeoPosition> ring, WatchLimitsPreset? limits, CancellationToken ct = default);

    /// <summary>Records the operator's answer to a report; an answered one can be answered again.</summary>
    /// <param name="itemId">The item's id.</param>
    /// <param name="answer">The answer.</param>
    /// <param name="ct">Cancels the wait.</param>
    /// <returns>The item as answered, or <see langword="null"/> when no item has that id.</returns>
    Task<ReportItem?> AnswerReportAsync(string itemId, ReportAnswer answer, CancellationToken ct = default);
}

/// <summary>How long a vessel's tags and note are kept.</summary>
public enum VesselTagLifetime
{
    /// <summary>Until the next shift change.</summary>
    EndOfShift,

    /// <summary>Twelve hours.</summary>
    TwelveHours,

    /// <summary>Until cleared.</summary>
    Never,
}

/// <summary>A tag the operator can give a vessel.</summary>
/// <param name="Id">The tag's id.</param>
/// <param name="Name">Its name.</param>
/// <param name="IsCustom">Whether the operator made it.</param>
[Description("A tag the operator can give a vessel.")]
public sealed record VesselTagInfo(
    [property: Description("The tag's id, such as 'dg' or 'custom:1a2b3c4d'.")] string Id,
    [property: Description("Its name, as the tag editor shows it.")] string Name,
    [property: Description("True for a tag the operator made.")] bool IsCustom);

/// <summary>A vessel's tags and note.</summary>
/// <param name="Mmsi">The vessel.</param>
/// <param name="Tags">The tags the operator gave it.</param>
/// <param name="Note">The note, or <see langword="null"/>.</param>
/// <param name="Expiry">How long they're kept.</param>
/// <param name="ExpiresAt">When they're forgotten, or <see langword="null"/> for never.</param>
public sealed record VesselTagEntryInfo(uint Mmsi, IReadOnlyList<VesselTagInfo> Tags, string? Note, VesselTagLifetime Expiry, DateTimeOffset? ExpiresAt);

/// <summary>A change to a vessel's tags and note: the whole new value.</summary>
/// <param name="TagIds">The ids of the existing tags it carries.</param>
/// <param name="NewTagNames">Tags to make for the operator, by name, which it carries too.</param>
/// <param name="Note">The note, or <see langword="null"/> for none.</param>
/// <param name="Expiry">How long they're kept.</param>
public sealed record VesselTagChange(IReadOnlyList<string> TagIds, IReadOnlyList<string> NewTagNames, string? Note, VesselTagLifetime Expiry);

/// <summary>
/// The operator's tags and notes on vessels, by MMSI (shore watch design
/// note P6). They're the host's own; automatic tags from AIS aren't here.
/// </summary>
public interface IVesselTagging
{
    /// <summary>The tags there are, built-in then the operator's.</summary>
    IReadOnlyList<VesselTagInfo> Tags { get; }

    /// <summary>A vessel's tags and note, or <see langword="null"/> when it has none.</summary>
    /// <param name="mmsi">The vessel.</param>
    VesselTagEntryInfo? Find(uint mmsi);

    /// <summary>Sets a vessel's tags and note; with no tags and no note it is forgotten.</summary>
    /// <param name="mmsi">The vessel.</param>
    /// <param name="change">The new value.</param>
    /// <param name="ct">Cancels the wait.</param>
    /// <returns>The vessel's entry now, or <see langword="null"/> when it was forgotten.</returns>
    Task<VesselTagEntryInfo?> SetAsync(uint mmsi, VesselTagChange change, CancellationToken ct = default);
}

/// <summary>A position.</summary>
[Description("A position, WGS-84 decimal degrees.")]
public sealed record WatchPositionDto(
    [property: Description("Latitude, decimal degrees.")] double Latitude,
    [property: Description("Longitude, decimal degrees.")] double Longitude)
{
    /// <summary>From a position.</summary>
    public static WatchPositionDto From(GeoPosition p) => new(p.Latitude, p.Longitude);
}

/// <summary>A bounding box.</summary>
[Description("A bounding box, WGS-84 decimal degrees.")]
public sealed record WatchBoundsDto(
    [property: Description("Southern edge, decimal degrees.")] double SouthLatitude,
    [property: Description("Western edge, decimal degrees.")] double WestLongitude,
    [property: Description("Northern edge, decimal degrees.")] double NorthLatitude,
    [property: Description("Eastern edge, decimal degrees.")] double EastLongitude)
{
    /// <summary>From a box.</summary>
    public static WatchBoundsDto From(Pipelines.BoundingBox b) => new(b.SouthLatitude, b.WestLongitude, b.NorthLatitude, b.EastLongitude);
}

/// <summary>A vessel in a watch tool's result.</summary>
[Description("A vessel.")]
public sealed record WatchVesselDto(
    [property: Description("The tracking target id, such as 'ais:235012345'.")] string Id,
    [property: Description("Its MMSI, or null for a target that isn't an AIS vessel.")] uint? Mmsi,
    [property: Description("Its name as last heard, or null when it never sent one.")] string? Name);

/// <summary>An area's close-approach limits.</summary>
[Description("A watch area's close-approach limits.")]
public sealed record WatchLimitsDto(
    [property: Description("'harbour', 'standard', 'coastal' or 'custom'.")] string Preset,
    [property: Description("A pair alerts when its closest approach is nearer than this, metres.")] double MaxCpaMetres,
    [property: Description("… and comes within this many minutes.")] double MaxTcpaMinutes);

/// <summary>A sector of a watch area.</summary>
[Description("A sector of a watch area.")]
public sealed record WatchSectorDto(
    [property: Description("Its id, unique in its area.")] string Id,
    [property: Description("Its name.")] string Name,
    [property: Description("True when it's ticked in My sectors.")] bool Mine,
    [property: Description("Its bounding box.")] WatchBoundsDto Bounds);

/// <summary>A reporting line of a watch area.</summary>
[Description("A reporting line of a watch area.")]
public sealed record ReportingLineDto(
    [property: Description("Its id, unique in its area.")] string Id,
    [property: Description("Its name.")] string Name,
    [property: Description("True when it was made from a charted calling-in point's position and orientation (drawn dashed).")] bool FromPoint,
    [property: Description("Its positions, [[lat, lon], …].")] IReadOnlyList<double[]> Positions,
    [property: Description("The directions of travel it applies to (orientationValue), degrees true.")] IReadOnlyList<double> Directions,
    [property: Description("'inbound', 'outbound', 'one_way', 'two_way' or null.")] string? TrafficFlow,
    [property: Description("Vessels at least this long must report, metres; null when length doesn't decide.")] double? MinimumLengthMetres,
    [property: Description("AIS ship types (0-99) that must report; empty when type doesn't decide. With neither, every vessel reports.")] IReadOnlyList<int> ShipTypes,
    [property: Description("How long after a crossing a report is overdue, minutes.")] double OverdueAfterMinutes,
    [property: Description("The VTS call sign, or null.")] string? CallSign,
    [property: Description("The VHF channels to call on.")] IReadOnlyList<string> Channels,
    [property: Description("The charted feature it was made from, or null for a drawn line.")] WatchFeatureDto? Source);

/// <summary>A charted feature a watch area or line was made from.</summary>
[Description("A charted feature a watch area or reporting line was made from.")]
public sealed record WatchFeatureDto(
    [property: Description("The dataset it is in.")] string DatasetId,
    [property: Description("The feature's id in it.")] string FeatureId,
    [property: Description("Its feature type code, such as 'VesselTrafficServiceArea'.")] string FeatureType);

/// <summary>A watch area.</summary>
[Description("A watch area.")]
public sealed record WatchAreaDto(
    [property: Description("Its id.")] string Id,
    [property: Description("Its name.")] string Name,
    [property: Description("The charted feature it was made from, or null for a drawn area.")] WatchFeatureDto? Source,
    [property: Description("Its close-approach limits.")] WatchLimitsDto Limits,
    [property: Description("Its bounding box.")] WatchBoundsDto Bounds,
    [property: Description("Its outlines' exterior rings, [[[lat, lon], …], …]; only with includeGeometry.")] IReadOnlyList<IReadOnlyList<double[]>>? Outlines,
    [property: Description("Its sectors.")] IReadOnlyList<WatchSectorDto> Sectors,
    [property: Description("True when one of its sectors is ticked in My sectors, so only those are the operator's; false when the whole area is.")] bool HasMySectors,
    [property: Description("Its reporting lines.")] IReadOnlyList<ReportingLineDto> ReportingLines);

/// <summary>What list_watch_areas returns.</summary>
[Description("The operator's watch areas.")]
public sealed record ListWatchAreasResult(
    [property: Description("True when AIS is on, so the areas are being watched.")] bool Watching,
    [property: Description("True when tug, pilot, port tender and towing pairs are quiet.")] bool QuietServicePairs,
    [property: Description("The areas, in the Areas tab's order.")] IReadOnlyList<WatchAreaDto> Areas);

/// <summary>What add_watch_area returns.</summary>
[Description("The watch area added.")]
public sealed record AddWatchAreaResult(
    [property: Description("False when the feature was already watched and that area is returned.")] bool Added,
    [property: Description("The area.")] WatchAreaDto Area,
    [property: Description("Charts in the area the host has open but couldn't read, so a reporting line may be missing; null when there are none.")] UnreadDatasets? DatasetsNotRead = null);

/// <summary>A pair the operator ignored.</summary>
[Description("A pair the operator ignored.")]
public sealed record IgnoredPairDto(
    [property: Description("The two vessels.")] IReadOnlyList<WatchVesselDto> Vessels,
    [property: Description("The area it was ignored in; it ends when a vessel leaves it.")] string AreaId,
    [property: Description("When it ends at the latest, or null.")] DateTimeOffset? Until);

/// <summary>A close approach between two vessels in a watch area.</summary>
[Description("A close approach between two vessels in a watch area.")]
public sealed record EncounterDto(
    [property: Description("The two vessels; distances and times are between them.")] IReadOnlyList<WatchVesselDto> Vessels,
    [property: Description("The area whose limits apply (the tightest where areas overlap).")] string AreaId,
    [property: Description("Its name.")] string AreaName,
    [property: Description("The sector the closest approach falls in, or null.")] string? SectorId,
    [property: Description("Its name, or null.")] string? SectorName,
    [property: Description("True when the closest approach is in the operator's sectors, so it counts.")] bool Mine,
    [property: Description("'pending_alert', 'alerting', 'pending_clear' or 'clear'.")] string State,
    [property: Description("True while alerting or pending clear.")] bool Alerting,
    [property: Description("'none', 'service_craft' (a quiet tug, pilot, tender or tow pair) or 'ignored'.")] string Quiet,
    [property: Description("When it began alerting, or null.")] DateTimeOffset? TriggeredAt,
    [property: Description("Range now, metres.")] double RangeMetres,
    [property: Description("Distance at the closest approach, metres.")] double CpaMetres,
    [property: Description("Minutes to the closest approach; negative once past.")] double TcpaMinutes,
    [property: Description("Where the closest approach is, midway between the vessels.")] WatchPositionDto ClosestApproach,
    [property: Description("The limits it was judged by.")] WatchLimitsDto Limits);

/// <summary>What list_encounters returns.</summary>
[Description("The close approaches between vessels in the watch areas.")]
public sealed record ListEncountersResult(
    [property: Description("When the monitor last looked, UTC.")] DateTimeOffset Time,
    [property: Description("True when AIS is on and an area is watched.")] bool Watching,
    [property: Description("How many alert in the operator's sectors: the Encounters tab's count.")] int AlertingInMySectors,
    [property: Description("The encounters: alerting first, then the closest.")] IReadOnlyList<EncounterDto> Encounters,
    [property: Description("The pairs the operator ignored.")] IReadOnlyList<IgnoredPairDto> Ignored);

/// <summary>A reporting item.</summary>
[Description("A vessel's crossing of a reporting line and the report it called for.")]
public sealed record ReportDto(
    [property: Description("The item's id, for answer_report.")] string Id,
    [property: Description("The vessel.")] WatchVesselDto Vessel,
    [property: Description("The area.")] string AreaId,
    [property: Description("Its name.")] string AreaName,
    [property: Description("The line crossed.")] string LineId,
    [property: Description("Its name.")] string LineName,
    [property: Description("The sector it belongs to, or null.")] string? SectorId,
    [property: Description("The sector's name or, outside every sector, the area's.")] string Place,
    [property: Description("True when it's in the operator's sectors, so it counts.")] bool Mine,
    [property: Description("'due', 'overdue', 'reported' or 'not_required'.")] string State,
    [property: Description("True while due or overdue.")] bool Open,
    [property: Description("When the line was crossed.")] DateTimeOffset CrossedAt,
    [property: Description("When the report is overdue.")] DateTimeOffset DueBy,
    [property: Description("When the operator answered, or null.")] DateTimeOffset? AnsweredAt,
    [property: Description("Where the line was crossed.")] WatchPositionDto Position,
    [property: Description("The vessel's course across it, degrees true.")] double CourseDegrees,
    [property: Description("The side of the line it came from: 'left' or 'right', looking from its first position to its last.")] string From);

/// <summary>What list_reports returns.</summary>
[Description("The reporting items of the watch areas.")]
public sealed record ListReportsResult(
    [property: Description("When the monitor last looked, UTC.")] DateTimeOffset Time,
    [property: Description("How many are overdue in the operator's sectors: the Reports tab's count.")] int OverdueInMySectors,
    [property: Description("The items, oldest first.")] IReadOnlyList<ReportDto> Reports);

/// <summary>What answer_report returns.</summary>
[Description("The reporting item as answered.")]
public sealed record AnswerReportResult(
    [property: Description("The item.")] ReportDto Report);

/// <summary>A vessel at anchor in a watch area.</summary>
[Description("A vessel at anchor in a watch area.")]
public sealed record AnchoredDto(
    [property: Description("The vessel.")] WatchVesselDto Vessel,
    [property: Description("The area it's in (in the operator's sectors where it can be).")] string AreaId,
    [property: Description("Its name.")] string AreaName,
    [property: Description("The sector, or null.")] string? SectorId,
    [property: Description("Its name, or null.")] string? SectorName,
    [property: Description("True when it's in the operator's sectors.")] bool Mine,
    [property: Description("Where it anchored.")] WatchPositionDto AnchorPosition,
    [property: Description("Where it is now.")] WatchPositionDto Position,
    [property: Description("When it anchored.")] DateTimeOffset AnchoredAt,
    [property: Description("The swing circle's radius, metres.")] double SwingRadiusMetres,
    [property: Description("True when the operator set the radius.")] bool SwingRadiusSet,
    [property: Description("How far it is from where it anchored, metres.")] double DistanceFromAnchorMetres,
    [property: Description("How far outside its swing circle, metres, or null inside.")] double? OutsideByMetres,
    [property: Description("True while it's dragging.")] bool Dragging,
    [property: Description("Since when, or null.")] DateTimeOffset? DraggingSince,
    [property: Description("True when it's in a charted anchorage.")] bool InAnchorage,
    [property: Description("The anchorage's name, or null.")] string? AnchorageName,
    [property: Description("True when it's outside every charted anchorage and the area's charts have anchorages.")] bool OutsideAnchorage,
    [property: Description("True when it's in a fairway or traffic separation scheme part.")] bool InFairway,
    [property: Description("The fairway's name, or null.")] string? FairwayName);

/// <summary>What list_anchored returns.</summary>
[Description("The vessels at anchor in the watch areas.")]
public sealed record ListAnchoredResult(
    [property: Description("When the watch last looked, UTC.")] DateTimeOffset Time,
    [property: Description("How many in the operator's sectors are dragging, outside an anchorage or in a fairway.")] int AlertingInMySectors,
    [property: Description("The vessels, in the Anchored tab's order.")] IReadOnlyList<AnchoredDto> Vessels);

/// <summary>What tag_vessel returns.</summary>
[Description("A vessel's tags and note.")]
public sealed record TagVesselResult(
    [property: Description("The vessel's MMSI.")] uint Mmsi,
    [property: Description("The tags the operator gave it (automatic tags from AIS aren't listed).")] IReadOnlyList<VesselTagInfo> Tags,
    [property: Description("Its note, or null.")] string? Note,
    [property: Description("How long they're kept: 'end_of_shift', 'twelve_hours' or 'never'; null when it has none.")] string? Expiry,
    [property: Description("When they're forgotten, or null.")] DateTimeOffset? ExpiresAt,
    [property: Description("The tags made for this call from names no tag had.")] IReadOnlyList<VesselTagInfo> Created,
    [property: Description("Every tag there is, for the next call.")] IReadOnlyList<VesselTagInfo> Available);

/// <summary>No loaded chart has a watchable feature with the id.</summary>
[Description("Raised when no loaded chart has a feature with that id that a watch area can be made from (a VTS area, ship reporting service area, anchorage, fairway or TSS part with a surface).")]
public sealed record WatchFeatureNotFound(
    [property: Description("The feature id asked for.")] string FeatureId) : ToolError(
    "watch_feature_not_found",
    $"No loaded chart has a watchable area with feature id '{FeatureId}'.");

/// <summary>No reporting item has the id.</summary>
[Description("Raised when no reporting item has that id (call list_reports).")]
public sealed record ReportNotFound(
    [property: Description("The id asked for.")] string Id) : ToolError(
    "report_not_found",
    $"No reporting item has id '{Id}'.");
