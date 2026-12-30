using System.Text.Json.Serialization;
using EncDotNet.S100.Quantities;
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

/// <summary>
/// Persisted chart-driven watch compliance monitoring preferences (#2220),
/// stored under <see cref="ViewerSettings.WatchCompliance"/>.
/// </summary>
/// <remarks>The properties have setters, not <c>init</c>: source-generated JSON would otherwise drop their defaults.</remarks>
internal sealed record ComplianceSettings
{
    /// <summary>Smallest speed limit margin, in knots.</summary>
    public const double MinSpeedLimitMarginKnots = 0.0;

    /// <summary>Largest speed limit margin, in knots.</summary>
    public const double MaxSpeedLimitMarginKnots = 10.0;

    /// <summary>Smallest default MPA speed limit, in knots.</summary>
    public const double MinDefaultMpaSpeedLimitKnots = 0.5;

    /// <summary>Largest default MPA speed limit, in knots.</summary>
    public const double MaxDefaultMpaSpeedLimitKnots = 50.0;

    /// <summary>Master switch for chart-driven compliance monitoring. Default <see langword="true"/>.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Monitor vessels proceeding against traffic flow in TSS lanes. Default <see langword="true"/>.</summary>
    public bool TssWrongWay { get; set; } = true;

    /// <summary>Monitor vessels crossing TSS lanes at an oblique angle. Default <see langword="true"/>.</summary>
    public bool TssObliqueCrossing { get; set; } = true;

    /// <summary>Monitor vessels entering traffic separation zones. Default <see langword="true"/>.</summary>
    public bool SeparationZoneIncursion { get; set; } = true;

    /// <summary>Monitor charted and preset speed limits. Default <see langword="true"/>.</summary>
    public bool SpeedLimit { get; set; } = true;

    /// <summary>Monitor entry-prohibited areas and areas to be avoided. Default <see langword="true"/>.</summary>
    public bool EntryProhibited { get; set; } = true;

    /// <summary>Monitor anchoring or stopping where prohibited. Default <see langword="true"/>.</summary>
    public bool AnchoringOrStoppingProhibited { get; set; } = true;

    /// <summary>Monitor fishing or trawling where prohibited. Default <see langword="true"/>.</summary>
    public bool FishingProhibited { get; set; } = true;

    /// <summary>Monitor active S-124 navigational warning areas. Default <see langword="true"/>.</summary>
    public bool NavigationalWarning { get; set; } = true;

    /// <summary>Monitor charted maximum permitted vessel draught and length limits. Default <see langword="true"/>.</summary>
    public bool DimensionLimit { get; set; } = true;

    /// <summary>Monitor entry-restricted areas (S-101 <c>restriction=8</c>). Off by default to reduce advisory noise.</summary>
    public bool EntryRestricted { get; set; }

    /// <summary>Additive margin above a charted speed limit before alerting, in knots. Default 0.5 kn.</summary>
    public double SpeedLimitMarginKnots { get; set; } = 0.5;

    /// <summary>Optional preset speed limit (knots) for speed-restricted MPAs that omit a numeric limit.</summary>
    public double? DefaultMpaSpeedLimitKnots { get; set; }

    /// <summary>Whether non-closure S-124 navigational warnings raise caution alerts. Default <see langword="true"/>.</summary>
    public bool AlertCautionWarnings { get; set; } = true;

    /// <summary>Whether service craft (AIS types 50–58) are exempt from TSS and separation-zone rules. Default <see langword="true"/>.</summary>
    public bool ExemptServiceCraft { get; set; } = true;

    /// <summary>Builds <see cref="ComplianceOptions"/> matching these settings.</summary>
    public ComplianceOptions ToOptions()
    {
        var marginKnots = double.IsFinite(SpeedLimitMarginKnots)
            ? Math.Clamp(SpeedLimitMarginKnots, MinSpeedLimitMarginKnots, MaxSpeedLimitMarginKnots)
            : 0.5;

        Speed? defaultMpaSpeed = DefaultMpaSpeedLimitKnots is { } mpa && double.IsFinite(mpa) && mpa > 0
            ? Speed.FromKnots(Math.Clamp(mpa, MinDefaultMpaSpeedLimitKnots, MaxDefaultMpaSpeedLimitKnots))
            : null;

        if (!Enabled)
        {
            return new ComplianceOptions
            {
                EnabledRules = ComplianceRuleKind.None,
                SpeedLimitMargin = Speed.FromKnots(marginKnots),
                DefaultMpaSpeedLimit = defaultMpaSpeed,
                AlertCautionWarnings = AlertCautionWarnings,
                ExemptServiceCraft = ExemptServiceCraft,
            };
        }

        var rules = ComplianceRuleKind.None;
        if (TssWrongWay) rules |= ComplianceRuleKind.TssWrongWay;
        if (TssObliqueCrossing) rules |= ComplianceRuleKind.TssObliqueCrossing;
        if (SeparationZoneIncursion) rules |= ComplianceRuleKind.SeparationZoneIncursion;
        if (SpeedLimit) rules |= ComplianceRuleKind.SpeedLimit;
        if (EntryProhibited) rules |= ComplianceRuleKind.EntryProhibited;
        if (AnchoringOrStoppingProhibited) rules |= ComplianceRuleKind.AnchoringOrStoppingProhibited;
        if (FishingProhibited) rules |= ComplianceRuleKind.FishingProhibited;
        if (NavigationalWarning) rules |= ComplianceRuleKind.NavigationalWarning;
        if (DimensionLimit) rules |= ComplianceRuleKind.DimensionLimit;
        if (EntryRestricted) rules |= ComplianceRuleKind.EntryRestricted;

        return new ComplianceOptions
        {
            EnabledRules = rules,
            SpeedLimitMargin = Speed.FromKnots(marginKnots),
            DefaultMpaSpeedLimit = defaultMpaSpeed,
            AlertCautionWarnings = AlertCautionWarnings,
            ExemptServiceCraft = ExemptServiceCraft,
        };
    }
}
