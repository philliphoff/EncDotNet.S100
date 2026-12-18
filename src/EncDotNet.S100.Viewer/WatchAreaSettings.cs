using System.Text.Json.Serialization;
using EncDotNet.S100.Tracking.Watch;

namespace EncDotNet.S100.Viewer;

/// <summary>
/// A watch area's outline colour (shore watch design note P1). The set leaves
/// out alert red and amber and the vessel tag colours (<c>VesselMarkColour</c>),
/// so an area never reads as an alert or a tag.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<WatchAreaColour>))]
internal enum WatchAreaColour
{
    /// <summary>Indigo, the first area's.</summary>
    Indigo,

    /// <summary>Magenta.</summary>
    Magenta,

    /// <summary>Brown.</summary>
    Brown,

    /// <summary>Rose.</summary>
    Rose,
}

/// <summary>A position in a saved watch area, in decimal degrees (WGS 84).</summary>
internal sealed record SavedWatchPoint
{
    /// <summary>The latitude.</summary>
    public double Latitude { get; set; }

    /// <summary>The longitude.</summary>
    public double Longitude { get; set; }
}

/// <summary>One surface of a saved watch area or sector: its outline and holes.</summary>
internal sealed record SavedWatchSurface
{
    /// <summary>The outline.</summary>
    public IReadOnlyList<SavedWatchPoint> Exterior { get; set; } = [];

    /// <summary>The holes, if any.</summary>
    public IReadOnlyList<IReadOnlyList<SavedWatchPoint>> Holes { get; set; } = [];
}

/// <summary>A saved sector of a watch area.</summary>
internal sealed record SavedWatchSector
{
    /// <summary>The sector's id, unique within its area.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Its name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Its surfaces.</summary>
    public IReadOnlyList<SavedWatchSurface> Surfaces { get; set; } = [];
}

/// <summary>The chart feature a saved watch area was made from.</summary>
internal sealed record SavedWatchFeatureLink
{
    /// <summary>The dataset's id, as the catalog names it.</summary>
    public string DatasetId { get; set; } = string.Empty;

    /// <summary>The feature's id in the dataset.</summary>
    public string FeatureId { get; set; } = string.Empty;

    /// <summary>The feature type code, such as <c>VesselTrafficServiceArea</c>.</summary>
    public string FeatureType { get; set; } = string.Empty;
}

/// <summary>A saved watch area: its shape, sectors, limits, colour and source.</summary>
internal sealed record SavedWatchArea
{
    /// <summary>The area's id.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Its name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Its outline colour.</summary>
    public WatchAreaColour Colour { get; set; }

    /// <summary>Its surfaces.</summary>
    public IReadOnlyList<SavedWatchSurface> Surfaces { get; set; } = [];

    /// <summary>Its sectors.</summary>
    public IReadOnlyList<SavedWatchSector> Sectors { get; set; } = [];

    /// <summary>Its limits' preset.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<WatchLimitsPreset>))]
    public WatchLimitsPreset Limits { get; set; } = WatchLimitsPreset.Standard;

    /// <summary>With <see cref="WatchLimitsPreset.Custom"/>, the closest approach to alert at, in nautical miles.</summary>
    public double CustomDistanceNauticalMiles { get; set; } = 0.5;

    /// <summary>With <see cref="WatchLimitsPreset.Custom"/>, the time to it to alert within, in minutes.</summary>
    public double CustomTimeMinutes { get; set; } = 15;

    /// <summary>Its reporting lines.</summary>
    public IReadOnlyList<SavedWatchReportingLine> ReportingLines { get; set; } = [];

    /// <summary>The chart feature it was made from; <see langword="null"/> when drawn.</summary>
    public SavedWatchFeatureLink? Source { get; set; }
}

/// <summary>A saved reporting line of a watch area.</summary>
internal sealed record SavedWatchReportingLine
{
    /// <summary>The line's id, unique within its area.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Its name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Its vertices.</summary>
    public IReadOnlyList<SavedWatchPoint> Positions { get; set; } = [];

    /// <summary>Whether it was made from a calling-in point rather than charted or drawn as a line.</summary>
    public bool IsFromPoint { get; set; }

    /// <summary>The charted directions of traffic, in degrees from true north.</summary>
    public IReadOnlyList<double> DirectionsDegrees { get; set; } = [];

    /// <summary>The charted traffic flow, if any.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<TrafficFlow>))]
    public TrafficFlow? TrafficFlow { get; set; }

    /// <summary>The length from which vessels must report, in metres, if length counts.</summary>
    public double? MinimumLengthMetres { get; set; }

    /// <summary>The AIS ship types that must report. With no length either, every vessel must.</summary>
    public IReadOnlyList<int> ShipTypes { get; set; } = [];

    /// <summary>How long a report may wait before it's overdue, in minutes.</summary>
    public double OverdueAfterMinutes { get; set; } = 5;

    /// <summary>The channels to expect the report on, as charted.</summary>
    public IReadOnlyList<string> CommunicationChannels { get; set; } = [];

    /// <summary>The call sign vessels call, if charted.</summary>
    public string? CallSign { get; set; }

    /// <summary>The calling-in point it was made from; <see langword="null"/> when drawn.</summary>
    public SavedWatchFeatureLink? Source { get; set; }
}

/// <summary>A ticked sector in My sectors.</summary>
internal sealed record SavedWatchSectorKey
{
    /// <summary>The area's id.</summary>
    public string AreaId { get; set; } = string.Empty;

    /// <summary>The sector's id.</summary>
    public string SectorId { get; set; } = string.Empty;
}

/// <summary>
/// The user's watch areas, their sectors and My sectors (shore watch design
/// note P1, <c>docs/design/vts-watch-ux.md</c>). Persisted under
/// <see cref="ViewerSettings.Watch"/>; read and change it through
/// <see cref="Services.Watch.WatchAreaState"/>.
/// </summary>
/// <remarks>The properties have setters, not <c>init</c>: source-generated JSON would otherwise drop their defaults.</remarks>
internal sealed record WatchAreaSettings
{
    /// <summary>The smallest custom distance limit, in nautical miles.</summary>
    public const double MinDistanceNauticalMiles = VesselTrafficSettings.MinDistanceNauticalMiles;

    /// <summary>The largest custom distance limit, in nautical miles.</summary>
    public const double MaxDistanceNauticalMiles = VesselTrafficSettings.MaxDistanceNauticalMiles;

    /// <summary>The shortest custom time limit, in minutes.</summary>
    public const double MinTimeMinutes = VesselTrafficSettings.MinTimeMinutes;

    /// <summary>The longest custom time limit, in minutes.</summary>
    public const double MaxTimeMinutes = VesselTrafficSettings.MaxTimeMinutes;

    /// <summary>The shortest time a report may wait before it's overdue, in minutes.</summary>
    public const double MinOverdueMinutes = 1;

    /// <summary>The longest time a report may wait before it's overdue, in minutes.</summary>
    public const double MaxOverdueMinutes = 120;

    /// <summary>The largest length a reporting rule can start at, in metres.</summary>
    public const double MaxReportLengthMetres = 500;

    /// <summary>The watch areas, in the order the Areas tab lists them.</summary>
    public IReadOnlyList<SavedWatchArea> Areas { get; set; } = [];

    /// <summary>The sectors the operator covers. An area with none ticked is the operator's in full.</summary>
    public IReadOnlyList<SavedWatchSectorKey> MySectors { get; set; } = [];

    /// <summary>Whether the map draws the watch areas (the Layer stack's Watch areas row).</summary>
    public bool ShowOnMap { get; set; } = true;

    /// <summary>Whether tugs, pilots and tows are quiet near other vessels, in every area.</summary>
    public bool QuietServicePairs { get; set; } = true;

    /// <summary>Whether the map draws every anchored vessel's swing circle.</summary>
    public bool ShowSwingCircles { get; set; } = true;
}
