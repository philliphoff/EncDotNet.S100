using System.Diagnostics.CodeAnalysis;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Navigation;

/// <summary>
/// The numbers behind a <see cref="RouteFinding"/>, by kind, so a client
/// gets the depth that fired or an area's restrictions without parsing its
/// text: <see cref="DangerDetails"/>, <see cref="ShoalDetails"/>,
/// <see cref="AreaDetails"/>, <see cref="WarningDetails"/>,
/// <see cref="ClearanceDetails"/>, <see cref="WeatherDetails"/> or <see cref="TropicalCycloneDetails"/>.
/// </summary>
/// <remarks>
/// Findings about land, drying ground and chart coverage carry no details:
/// their code, location and <see cref="RouteFinding.Feature"/> say it all.
/// </remarks>
public abstract class RouteFindingDetails
{
    private protected RouteFindingDetails()
    {
    }

    /// <summary>These details with their leg indexes moved on, for <see cref="RouteFinding.WithLegOffset"/>; the same ones when they name no leg.</summary>
    internal virtual RouteFindingDetails WithLegOffset(int offset) => this;
}

/// <summary>The depth a charted depth was found shallower than.</summary>
public enum RouteFindingThreshold
{
    /// <summary>The safety contour (<see cref="RouteCheckSettings.SafetyContour"/>).</summary>
    SafetyContour,

    /// <summary>The safety depth (<see cref="RouteCheckSettings.SafetyDepth"/>).</summary>
    SafetyDepth,

    /// <summary>The leg's draft + squat + required UKC.</summary>
    Keel,
}

/// <summary>Which side of the track something is on.</summary>
public enum RouteFindingSide
{
    /// <summary>The track passes over it.</summary>
    OnTrack,

    /// <summary>To port of the track.</summary>
    Port,

    /// <summary>To starboard of the track.</summary>
    Starboard,
}

/// <summary>
/// What kind of navigational hazard a feature is (#1127): what the mariner
/// asks about it. A feature type <see cref="RouteHazardClasses"/> doesn't
/// know is a <see cref="Structure"/>, so no hazard is lost.
/// </summary>
public enum RouteHazardClass
{
    /// <summary>A wreck, obstruction or rock: is there water over it for the keel?</summary>
    Danger,

    /// <summary>A buoy, beacon, daymark, light float or vessel, or AIS aid: is it passed on the right side?</summary>
    AidToNavigation,

    /// <summary>A pile, dolphin, platform, turbine, fishing facility and the like: is it kept clear of?</summary>
    Structure,

    /// <summary>A bridge, span, overhead cable or pipeline, or conveyor: does the vessel fit under it?</summary>
    Overhead,
}

/// <summary>Where something lies from the track (#1127).</summary>
public enum RouteFindingPosition
{
    /// <summary>Within the track clearance (<see cref="RouteCheckSettings.TrackClearance"/>) of the track line.</summary>
    OnTrack,

    /// <summary>Inside the cross-track limits.</summary>
    InCorridor,

    /// <summary>Beyond the limits, within the near band (<see cref="RouteCheckSettings.NearbyDistance"/>).</summary>
    Near,
}

/// <summary>
/// A charted navigational hazard other than a danger in or near the corridor:
/// an aid to navigation, a structure or an overhead feature whose S-101
/// portrayal raises the <c>NavHazard</c> alert (#1127).
/// </summary>
public sealed class HazardDetails : RouteFindingDetails
{
    /// <summary>The feature type, such as <c>LateralBuoy</c> or <c>Pile</c>.</summary>
    public required string FeatureType { get; init; }

    /// <summary>Its hazard class.</summary>
    public required RouteHazardClass HazardClass { get; init; }

    /// <summary>Where it lies from the track.</summary>
    public required RouteFindingPosition Position { get; init; }

    /// <summary>Which side of the track it's on.</summary>
    public RouteFindingSide Side { get; init; }

    /// <summary>How far it is from the track (zero on the track).</summary>
    public Length Offset { get; init; }

    /// <summary>
    /// A bridge span's vertical clearance as compared with
    /// <see cref="SafetyHeight"/>: the clearance at the water level at the
    /// ETA when <see cref="ClearanceAdjustment"/> is
    /// <see cref="ClearanceAdjustmentStatus.Adjusted"/>, else the charted
    /// clearance; <c>null</c> when it charts none or isn't a span
    /// (<c>docs/design/clearance-water-level-adjustment.md</c> §2.6).
    /// </summary>
    public Length? VerticalClearance { get; init; }

    /// <summary>
    /// A bridge span's charted vertical clearance
    /// (<see cref="RouteChartFeature.VerticalClearanceMeters"/>), above its
    /// clearance datum; <c>null</c> when it charts none or isn't a span.
    /// </summary>
    public Length? ChartedVerticalClearance { get; init; }

    /// <summary>
    /// The water level read at the span for <see cref="WaterLevelTime"/>, on
    /// its own datum (<see cref="WaterLevelSourceInfo.VerticalDatum"/>);
    /// <c>null</c> when none was read.
    /// </summary>
    public AppliedWaterLevel? WaterLevel { get; init; }

    /// <summary>
    /// The time the span was judged at: the ETA at the span; <c>null</c>
    /// without one.
    /// </summary>
    public DateTimeOffset? WaterLevelTime { get; init; }

    /// <summary>
    /// The water level's height above the span's clearance datum, rounded up
    /// to 0.1 m, which <see cref="VerticalClearance"/> is reduced by; <c>null</c>
    /// unless <see cref="ClearanceAdjustment"/> is <see cref="ClearanceAdjustmentStatus.Adjusted"/>.
    /// </summary>
    public Length? WaterLevelAboveClearanceDatum { get; init; }

    /// <summary>
    /// Whether the water level at the ETA was applied to the span's charted
    /// clearance, and if not, why (<see cref="ClearanceAdjustmentText.Reason"/>);
    /// <c>null</c> when there is no water level at the span, it charts no
    /// clearance or it isn't a span.
    /// </summary>
    public ClearanceAdjustmentStatus? ClearanceAdjustment { get; init; }

    /// <summary>
    /// The air draft plus air gap the span was judged against
    /// (<see cref="PassagePlan.AirDraft"/>), or <c>null</c> when the plan has
    /// no air draft and the span is listed to check (D18).
    /// </summary>
    public Length? SafetyHeight { get; init; }
}

/// <summary>
/// A charted danger in or near the corridor (<see cref="RouteFindingCodes.DangerInCorridor"/>,
/// <see cref="RouteFindingCodes.DangerNearRoute"/>).
/// </summary>
public sealed class DangerDetails : RouteFindingDetails
{
    /// <summary>The danger's feature type: <c>Wreck</c>, <c>Obstruction</c> or <c>UnderwaterAwashRock</c>.</summary>
    public required string FeatureType { get; init; }

    /// <summary>
    /// Its charted depth (<c>valueOfSounding</c>), else the
    /// <c>defaultClearanceDepth</c> it was judged by (<see cref="DepthIsDefault"/>),
    /// or <c>null</c> when unknown.
    /// </summary>
    public Depth? Depth { get; init; }

    /// <summary>
    /// <c>true</c> when <see cref="Depth"/> is the S-101
    /// <c>defaultClearanceDepth</c> rather than a sounding (#1547): the
    /// danger was judged by it, but it isn't a depth to show.
    /// </summary>
    public bool DepthIsDefault { get; init; }

    /// <summary>
    /// Its <c>waterLevelEffect</c> code, which says why its depth is unknown
    /// or default (1 or 2 above water, 4 covers and uncovers, 5 awash, 7
    /// floating), or <c>null</c>.
    /// </summary>
    public int? WaterLevelEffect { get; init; }

    /// <summary>The threshold its depth is shallower than, or <c>null</c> when its depth is unknown (always a danger).</summary>
    public RouteFindingThreshold? ThresholdKind { get; init; }

    /// <summary>The value of <see cref="ThresholdKind"/>, or <c>null</c> when its depth is unknown.</summary>
    public Depth? Threshold { get; init; }

    /// <summary>Which side of the track it's on.</summary>
    public RouteFindingSide Side { get; init; }

    /// <summary>How far it is from the track (zero on the track).</summary>
    public Length Offset { get; init; }
}

/// <summary>
/// Water shallower than a safety setting: depth areas across or inside the
/// safety contour, soundings no deeper than the safety contour, and S-102
/// shoals (<see cref="RouteFindingCodes.CrossesSafetyContour"/> and the like).
/// </summary>
public sealed class ShoalDetails : RouteFindingDetails
{
    /// <summary>The least depth in the span.</summary>
    public required Depth LeastDepth { get; init; }

    /// <summary>The setting it's shallower than.</summary>
    public required RouteFindingThreshold ThresholdKind { get; init; }

    /// <summary>The value of <see cref="ThresholdKind"/>.</summary>
    public required Depth Threshold { get; init; }

    /// <summary>How many soundings the finding stands for, or <c>null</c> when it isn't about soundings.</summary>
    public int? SoundingCount { get; init; }

    /// <summary>
    /// For soundings, the safety depth when the least depth is also shallower
    /// than it (the soundings the chart draws in bold), or <c>null</c>.
    /// </summary>
    public Depth? BelowSafetyDepth { get; init; }

    /// <summary>For an S-102 shoal, the uncertainty of the least depth, when the dataset gives one.</summary>
    public Depth? Uncertainty { get; init; }

    /// <summary>For an S-102 shoal, the dataset of the least depth.</summary>
    public string? DatasetId { get; init; }

    /// <summary>For an S-102 shoal, the grid cell of the least depth (<c>row,col</c>).</summary>
    public string? Cell { get; init; }
}

/// <summary>
/// A regulated area the route meets (<see cref="RouteFindingCategory.Area"/>):
/// what it is, what it restricts and when it's in force.
/// </summary>
public sealed class AreaDetails : RouteFindingDetails
{
    /// <summary>The product it comes from.</summary>
    public required RouteAreaProduct Product { get; init; }

    /// <summary>
    /// The name of the product it comes from, such as <c>S-122</c>,
    /// <c>S-101</c>, <c>S-401</c> or <c>S-57</c>: a cell translated to S-101
    /// keeps its own. When not set, <c>S-122</c> for
    /// <see cref="RouteAreaProduct.S122"/> and <c>S-101</c> otherwise.
    /// </summary>
    [AllowNull]
    public string ProductName
    {
        get => field ?? (Product == RouteAreaProduct.S122 ? "S-122" : "S-101");
        init;
    }

    /// <summary>Its alert-catalogue kind (<see cref="RouteArea.AreaKind"/>), or <c>null</c>.</summary>
    public int? AreaKind { get; init; }

    /// <summary>What it is.</summary>
    public required RouteAreaKind Kind { get; init; }

    /// <summary>Its feature type, such as <c>"RestrictedArea"</c>.</summary>
    public required string FeatureType { get; init; }

    /// <summary>Its name, or <c>null</c>.</summary>
    public string? Name { get; init; }

    /// <summary>Its <c>restriction</c> codes.</summary>
    public IReadOnlyList<int> Restrictions { get; init; } = [];

    /// <summary>Its category codes (<see cref="RouteArea.Categories"/>).</summary>
    public IReadOnlyList<int> Categories { get; init; } = [];

    /// <summary>An S-122 area's IUCN category code, or <c>null</c>.</summary>
    public int? CategoryOfMarineProtectedArea { get; init; }

    /// <summary>When it's valid, or <c>null</c> for always.</summary>
    public RouteAreaDateRange? FixedDateRange { get; init; }

    /// <summary>When it's active each year; empty for all year.</summary>
    public IReadOnlyList<RouteAreaDateRange> PeriodicDateRanges { get; init; } = [];

    /// <summary>How it relates to the route (never <see cref="RouteAreaRelation.Off"/>).</summary>
    public RouteAreaRelation Relation { get; init; }

    /// <summary>Whether it's in force while the vessel is there.</summary>
    public bool InForce { get; init; }

    /// <summary>When the vessel reaches it: the ETA, or the fallback time when <see cref="AtEta"/> is false.</summary>
    public DateTimeOffset From { get; init; }

    /// <summary>When the vessel leaves it; equal to <see cref="From"/> when <see cref="AtEta"/> is false.</summary>
    public DateTimeOffset Until { get; init; }

    /// <summary>Whether <see cref="From"/> and <see cref="Until"/> are ETAs rather than the fallback time.</summary>
    public bool AtEta { get; init; }
}

/// <summary>An S-124 finding's warning, and how it stands on the route.</summary>
public sealed class WarningDetails : RouteFindingDetails
{
    private int? _endLegIndex;

    /// <summary>The warning part's message.</summary>
    public required NavigationalWarningInfo Info { get; init; }

    /// <summary>How it relates to the route (never <see cref="RouteWarningRelation.Off"/>).</summary>
    public required RouteWarningRelation Relation { get; init; }

    /// <summary>Whether it applies while the vessel is there.</summary>
    public required RouteWarningStatus Status { get; init; }

    /// <summary>When the vessel reaches it (UTC): the ETA, or the fallback time when <see cref="AtEta"/> is false.</summary>
    public DateTimeOffset From { get; init; }

    /// <summary>When the vessel leaves it; equal to <see cref="From"/> for a crossing point or a near warning.</summary>
    public DateTimeOffset Until { get; init; }

    /// <summary>Whether <see cref="From"/> and <see cref="Until"/> are ETAs rather than the fallback time.</summary>
    public bool AtEta { get; init; }

    /// <summary>
    /// Whether the route goes through one of the warning's areas, rather
    /// than crossing its line: "Inside navigational warning" against
    /// "Crosses navigational warning".
    /// </summary>
    public bool InsideArea { get; init; }

    /// <summary>
    /// Why the warning is <see cref="RouteWarningStatus.Cancelled"/>: its
    /// cancellation date, the warning that cancels it, or the in-force
    /// bulletin that leaves it out (<see cref="NavigationalWarningSet.WithdrawnAt"/>).
    /// <c>null</c> for any other status.
    /// </summary>
    public NavigationalWarningState? Withdrawal { get; init; }

    /// <summary>
    /// The leg where the route leaves the warning, so a warning met on several
    /// legs reads "Crosses route on 2 legs"; <c>null</c> when it is the
    /// finding's <see cref="RouteFinding.LegIndex"/>.
    /// </summary>
    public int? EndLegIndex { get => _endLegIndex; init => _endLegIndex = value; }

    internal override RouteFindingDetails WithLegOffset(int offset)
    {
        var copy = (WarningDetails)MemberwiseClone();
        copy._endLegIndex += offset;
        return copy;
    }
}

/// <summary>
/// A finding of the clearance check: a stretch below your UKC setting
/// (<see cref="RouteFindingCodes.BelowSetting"/>), or a stretch of lower
/// confidence or missing data (<see cref="Stretch"/>).
/// </summary>
public sealed class ClearanceDetails : RouteFindingDetails
{
    private int _firstLegIndex;
    private int _lastLegIndex;

    /// <summary>The kind of stretch for a confidence or data finding; <c>null</c> for one below your UKC setting.</summary>
    public PassageStretchKind? Stretch { get; init; }

    /// <summary>The first leg of the stretch.</summary>
    public int FirstLegIndex { get => _firstLegIndex; init => _firstLegIndex = value; }

    /// <summary>The last leg of the stretch.</summary>
    public int LastLegIndex { get => _lastLegIndex; init => _lastLegIndex = value; }

    /// <summary>The stretch's length along the route.</summary>
    public Length Length { get; init; }

    /// <summary>When the vessel reaches the stretch (the departure without ETAs).</summary>
    public DateTimeOffset StartTime { get; init; }

    /// <summary>Below your UKC setting: the least clearance in the stretch, or <c>null</c>.</summary>
    public Depth? MinimumClearance { get; init; }

    /// <summary>Below your UKC setting: the required UKC where the least margin is.</summary>
    public Depth? RequiredUkc { get; init; }

    /// <summary>Below your UKC setting: the least clearance minus the required UKC (negative), or <c>null</c>.</summary>
    public Length? Margin { get; init; }

    /// <summary>Below your UKC setting: when the least margin is reached, or <c>null</c> without an ETA there.</summary>
    public DateTimeOffset? MinimumTime { get; init; }

    /// <summary>Below your UKC setting: minutes spent below it, or <c>null</c> when some of the stretch has no ETA.</summary>
    public double? MinutesBelow { get; init; }

    /// <summary>The state of the stretch: <see cref="UkcState.BelowSetting"/> for a finding below your UKC setting, otherwise <c>null</c>.</summary>
    public UkcState? State { get; init; }

    /// <summary>
    /// The predicted stations the stretch's water level comes from, nearest
    /// the start first, for <see cref="RouteFindingCodes.WaterLevelPredicted"/>
    /// and <see cref="RouteFindingCodes.TightOnPredicted"/>; empty otherwise.
    /// Each has no <see cref="WaterLevelSourceInfo.DistanceMeters"/>.
    /// </summary>
    public IReadOnlyList<WaterLevelSourceInfo> WaterLevelSources { get; init; } = [];

    /// <summary>
    /// The products the stretch's charted depth comes from, such as
    /// <c>S-57</c>, nearest the start first, for
    /// <see cref="RouteFindingCodes.ChartedDepthFromS101"/>; empty otherwise.
    /// </summary>
    public IReadOnlyList<string> DepthProducts { get; init; } = [];

    internal override RouteFindingDetails WithLegOffset(int offset)
    {
        var copy = (ClearanceDetails)MemberwiseClone();
        copy._firstLegIndex += offset;
        copy._lastLegIndex += offset;
        return copy;
    }
}

/// <summary>
/// A feature other than a depth area whose S-101 portrayal raises the
/// <c>SafetyContour</c> alert (#1127): a pontoon, floating dock, hulk or
/// shoreline construction, an unsurveyed area, or land charted as a point or
/// curve, across the track (<see cref="RouteFindingCodes.CrossesSafetyContour"/>)
/// or inside the cross-track limits (<see cref="RouteFindingCodes.SafetyContourInCorridor"/>).
/// </summary>
public sealed class SafetyContourFeatureDetails : RouteFindingDetails
{
    /// <summary>The feature type, such as <c>Pontoon</c> or <c>UnsurveyedArea</c>.</summary>
    public required string FeatureType { get; init; }

    /// <summary>
    /// <c>true</c> for a structure (#1548): anything but an unsurveyed area
    /// or land. Its finding is titled for the structure, not for depth.
    /// </summary>
    public bool IsStructure { get; init; }

    /// <summary>
    /// <c>true</c> for a structure a vessel lies against at a berth (#1548):
    /// a pontoon, a floating dock, or a pier, wharf, landing steps or fender
    /// that isn't ruined, under water, covering and uncovering or awash. Near
    /// the departure and arrival, these are grouped into
    /// <see cref="RouteFindingCodes.BerthStructures"/> even when the track
    /// cuts them; any other structure only when it doesn't
    /// (<see cref="CutByTrack"/>).
    /// </summary>
    public bool IsBerth { get; init; }

    /// <summary>
    /// <c>true</c> when the track line itself cuts the feature: it crosses
    /// the area, or passes within 1 m of the point or curve. <c>false</c>
    /// when the track only passes within the track clearance or the
    /// cross-track limits of it.
    /// </summary>
    public bool CutByTrack { get; init; }
}

/// <summary>Which end of a route a finding is at.</summary>
public enum RouteEnd
{
    /// <summary>The departure: the first waypoint.</summary>
    Departure,

    /// <summary>The arrival: the last waypoint.</summary>
    Arrival,
}

/// <summary>
/// The structures that raise the <c>SafetyContour</c> alert within the berth
/// radius (<see cref="RouteCheckSettings.BerthRadius"/>) of the departure or
/// arrival (<see cref="RouteFindingCodes.BerthStructures"/>, #1548): the
/// pontoons, floating docks and piers a route that starts or ends at a berth
/// always touches, in one finding.
/// </summary>
public sealed class BerthStructuresDetails : RouteFindingDetails
{
    /// <summary>The end of the route they are at.</summary>
    public required RouteEnd End { get; init; }

    /// <summary>The berth radius they are within.</summary>
    public required Length Radius { get; init; }

    /// <summary>The structures, in route order, each once.</summary>
    public required IReadOnlyList<RouteFindingFeature> Features { get; init; }

    /// <summary>How many crossing findings they stand for (<see cref="RouteFindingCodes.CrossesSafetyContour"/>).</summary>
    public int CrossingCount { get; init; }

    /// <summary>Their feature types, each once, in route order.</summary>
    public IReadOnlyList<string> FeatureTypes => Features.Select(f => f.FeatureType).OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
}

/// <summary>
/// Areas of a kind the settings turn off (<see cref="RouteCheckSettings.AreaKindsOff"/>)
/// that the route meets (<see cref="RouteFindingCodes.AreaKindOff"/>, #1127):
/// their indication is off, so the mariner is told so.
/// </summary>
public sealed class AreaKindOffDetails : RouteFindingDetails
{
    /// <summary>The kind (<see cref="RouteAreaKinds"/>).</summary>
    public required int AreaKind { get; init; }

    /// <summary>How many areas of the kind the route meets.</summary>
    public required int Count { get; init; }
}

/// <summary>
/// Datasets on the route that the host couldn't read
/// (<see cref="RouteFindingCodes.DatasetsNotRead"/>): what they chart isn't checked.
/// </summary>
public sealed class UnreadDatasetsDetails : RouteFindingDetails
{
    /// <summary>The datasets' names (<see cref="RouteCheckSettings.UnreadDatasets"/>).</summary>
    public required IReadOnlyList<string> Datasets { get; init; }
}

/// <summary>
/// A finding of the weather check: a stretch where wind or waves are above
/// the limit at the ETA (<see cref="RouteFindingCodes.WindAboveLimit"/>,
/// <see cref="RouteFindingCodes.WavesAboveLimit"/>), or a stretch the
/// forecast doesn't check (<see cref="Gap"/>).
/// </summary>
/// <remarks>Weather model data isn't official S-100 data. These findings are advisory and aren't for navigation.</remarks>
public sealed class WeatherDetails : RouteFindingDetails
{
    private int _firstLegIndex;
    private int _lastLegIndex;

    /// <summary>What was checked: wind or waves.</summary>
    public required WeatherQuantity Quantity { get; init; }

    /// <summary>Why a stretch isn't checked, for a gap finding; <c>null</c> for one above the limit.</summary>
    public WeatherSampleState? Gap { get; init; }

    /// <summary>The first leg of the stretch.</summary>
    public int FirstLegIndex { get => _firstLegIndex; init => _firstLegIndex = value; }

    /// <summary>The last leg of the stretch.</summary>
    public int LastLegIndex { get => _lastLegIndex; init => _lastLegIndex = value; }

    /// <summary>The stretch's length along the route.</summary>
    public Length Length { get; init; }

    /// <summary>When the vessel reaches the stretch (the departure without ETAs).</summary>
    public DateTimeOffset StartTime { get; init; }

    /// <summary>When the vessel leaves the stretch, or <c>null</c> without ETAs there.</summary>
    public DateTimeOffset? EndTime { get; init; }

    /// <summary>Above the limit: the limit, in the quantity's SI unit (m/s, m).</summary>
    public double? Limit { get; init; }

    /// <summary>Above the limit: where it came from.</summary>
    public WeatherLimitOrigin? LimitOrigin { get; init; }

    /// <summary>Above the limit: the highest value in the stretch, in the quantity's SI unit.</summary>
    public double? Maximum { get; init; }

    /// <summary>Above the limit: the forecast time step the highest value is from.</summary>
    public DateTimeOffset? MaximumStepTime { get; init; }

    /// <summary>Above the limit: when the vessel is at the highest value, or <c>null</c> without an ETA there.</summary>
    public DateTimeOffset? MaximumTime { get; init; }

    /// <summary>The weather dataset the values come from (the highest value's, for a stretch above the limit), or <c>null</c> for a stretch no dataset covers.</summary>
    public string? DatasetId { get; init; }

    /// <summary>That dataset's model run, or <c>null</c>.</summary>
    public DateTimeOffset? ModelRun { get; init; }

    /// <summary>For <see cref="WeatherSampleState.ForecastStartsLate"/>: the forecast's first step; otherwise <c>null</c>.</summary>
    public DateTimeOffset? ForecastStart { get; init; }

    /// <summary>For <see cref="WeatherSampleState.ForecastEnds"/>: the forecast's last step; otherwise <c>null</c>.</summary>
    public DateTimeOffset? ForecastEnd { get; init; }

    internal override RouteFindingDetails WithLegOffset(int offset)
    {
        var copy = (WeatherDetails)MemberwiseClone();
        copy._firstLegIndex += offset;
        copy._lastLegIndex += offset;
        return copy;
    }
}

/// <summary>What a tropical cyclone finding is about (<see cref="TropicalCycloneDetails.Kind"/>).</summary>
public enum TropicalCycloneFindingKind
{
    /// <summary>A stretch inside a wind radius (<see cref="TropicalCycloneDetails.Radius"/>).</summary>
    Radius,

    /// <summary>A stretch inside the forecast cone.</summary>
    Cone,

    /// <summary>The route's closest approach to the storm's centre.</summary>
    ClosestApproach,

    /// <summary>A stretch the vessel reaches after the last forecast point: not checked.</summary>
    BeyondForecast,
}

/// <summary>
/// A finding of the weather check's tropical cyclone rule (#1299, design
/// note V38): a stretch inside a wind radius
/// (<see cref="RouteFindingCodes.CycloneRadius34"/> and stronger) or the
/// forecast cone (<see cref="RouteFindingCodes.CycloneCone"/>) at the ETA,
/// the closest approach (<see cref="RouteFindingCodes.CycloneClosestApproach"/>),
/// or a stretch after the forecast ends
/// (<see cref="RouteFindingCodes.CycloneBeyondForecast"/>).
/// </summary>
/// <remarks>Tropical cyclone advisories aren't official S-100 data. These findings are advisory and aren't for navigation.</remarks>
public sealed class TropicalCycloneDetails : RouteFindingDetails
{
    private int _firstLegIndex;
    private int _lastLegIndex;

    /// <summary>What the finding is about.</summary>
    public required TropicalCycloneFindingKind Kind { get; init; }

    /// <summary>The advisory.</summary>
    public required RouteCycloneInfo Storm { get; init; }

    /// <summary>For <see cref="TropicalCycloneFindingKind.Radius"/>: the wind radius; otherwise <c>null</c>.</summary>
    public TropicalCycloneRadius? Radius { get; init; }

    /// <summary>The first leg of the stretch (the leg of the closest approach).</summary>
    public int FirstLegIndex { get => _firstLegIndex; init => _firstLegIndex = value; }

    /// <summary>The last leg of the stretch (the leg of the closest approach).</summary>
    public int LastLegIndex { get => _lastLegIndex; init => _lastLegIndex = value; }

    /// <summary>The stretch's length along the route; zero for the closest approach.</summary>
    public Length Length { get; init; }

    /// <summary>When the vessel reaches the stretch, or is at the closest approach (the departure without ETAs).</summary>
    public DateTimeOffset StartTime { get; init; }

    /// <summary>When the vessel leaves the stretch, or <c>null</c> without ETAs there (and for the closest approach).</summary>
    public DateTimeOffset? EndTime { get; init; }

    /// <summary>Whether <see cref="StartTime"/> and <see cref="EndTime"/> are ETAs rather than the departure.</summary>
    public bool HasEta { get; init; }

    /// <summary>For <see cref="TropicalCycloneFindingKind.ClosestApproach"/>: the distance from the route to the storm's centre; otherwise <c>null</c>.</summary>
    public Length? ClosestDistance { get; init; }

    /// <summary>
    /// For <see cref="TropicalCycloneFindingKind.ClosestApproach"/>: the storm
    /// at that time (its centre, radii and where it comes from), drawn as the
    /// storm-at-ETA ghost; otherwise <c>null</c>.
    /// </summary>
    public RouteCycloneAt? StormAtClosest { get; init; }

    /// <summary>For <see cref="TropicalCycloneFindingKind.ClosestApproach"/>: the position on the route; otherwise <c>null</c>.</summary>
    public GeoPosition? RoutePosition { get; init; }

    /// <summary>For <see cref="TropicalCycloneFindingKind.BeyondForecast"/>: the time of the last forecast point; otherwise <c>null</c>.</summary>
    public DateTimeOffset? ForecastEnd { get; init; }

    internal override RouteFindingDetails WithLegOffset(int offset)
    {
        var copy = (TropicalCycloneDetails)MemberwiseClone();
        copy._firstLegIndex += offset;
        copy._lastLegIndex += offset;
        return copy;
    }
}
