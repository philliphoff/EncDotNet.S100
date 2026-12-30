using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Navigation;

/// <summary>
/// Renders a <see cref="RouteFinding"/>'s <see cref="RouteFinding.Title"/>
/// and <see cref="RouteFinding.Meta"/> from its code and
/// <see cref="RouteFinding.Details"/>.
/// </summary>
/// <remarks>
/// <para>
/// The default wording is English, with numbers in <see cref="Culture"/>
/// (invariant unless given), depths in <see cref="DepthUnit"/> and times in
/// UTC (or <see cref="TimeZone"/>). A host with its own resources subclasses
/// it and overrides the wording; SoundCharts reads its <c>Strings.resx</c>.
/// Every phrase is a virtual member, and so are the pieces that format
/// depths, times and legs, and <see cref="Title"/> and <see cref="Meta"/>
/// themselves.
/// </para>
/// <para>
/// The checks render with the formatter in their options. To show findings
/// in another depth unit or time format, render them again with
/// <see cref="Render(RouteFinding)"/>; there is no need to check again.
/// </para>
/// <para>
/// Phrases that take a composite format are named <c>…Format</c>; their
/// arguments are listed on each. A depth argument is already formatted with
/// its unit (<see cref="FormatDepth"/>), and so is a time.
/// </para>
/// </remarks>
public class RouteFindingFormatter
{
    /// <summary>English, invariant culture, metres, UTC.</summary>
    public static RouteFindingFormatter Default { get; } = new();

    /// <summary>Creates a formatter.</summary>
    /// <param name="culture">The culture numbers and dates are formatted in; <c>null</c> for the invariant culture.</param>
    /// <param name="depthUnit">The unit depths are shown in.</param>
    /// <param name="timeZone">The zone times are shown in; <c>null</c> for UTC, marked "UTC".</param>
    public RouteFindingFormatter(CultureInfo? culture = null, DepthUnit depthUnit = DepthUnit.Metres, TimeZoneInfo? timeZone = null)
    {
        Culture = culture ?? CultureInfo.InvariantCulture;
        DepthUnit = depthUnit;
        TimeZone = timeZone;
    }

    /// <summary>The culture numbers and dates are formatted in.</summary>
    public CultureInfo Culture { get; }

    /// <summary>The unit depths are shown in.</summary>
    public DepthUnit DepthUnit { get; }

    /// <summary>The zone times are shown in, or <c>null</c> for UTC.</summary>
    public TimeZoneInfo? TimeZone { get; }

    /// <summary>A copy of a finding with its title and meta line rendered by this formatter.</summary>
    /// <param name="finding">The finding.</param>
    /// <returns>The copy.</returns>
    public RouteFinding Render(RouteFinding finding)
    {
        ArgumentNullException.ThrowIfNull(finding);
        return finding.WithText(Title(finding), Meta(finding));
    }

    /// <summary>Copies of findings with their text rendered by this formatter, in the same order.</summary>
    /// <param name="findings">The findings.</param>
    /// <returns>The copies.</returns>
    public IReadOnlyList<RouteFinding> Render(IEnumerable<RouteFinding> findings)
    {
        ArgumentNullException.ThrowIfNull(findings);
        return findings.Select(Render).ToList();
    }

    /// <summary>A finding's title, e.g. "Crosses drying ground".</summary>
    /// <param name="finding">The finding.</param>
    /// <returns>The title.</returns>
    public virtual string Title(RouteFinding finding)
    {
        ArgumentNullException.ThrowIfNull(finding);
        return finding.Category switch
        {
            RouteFindingCategory.Area when finding.Details is AreaDetails area => AreaTitle(finding, area),
            RouteFindingCategory.Area when finding.Details is AreaKindOffDetails => AreaKindOff,
            RouteFindingCategory.Warning when finding.Details is WarningDetails warning => WarningTitle(finding, warning),
            RouteFindingCategory.Clearance or RouteFindingCategory.Confidence => ClearanceTitle(finding),
            RouteFindingCategory.Data when finding.Details is UnreadDatasetsDetails unread => DatasetsNotRead(unread.Datasets.Count),
            RouteFindingCategory.Data when finding.Code != RouteFindingCodes.OutsideChartCoverage => ClearanceTitle(finding),
            RouteFindingCategory.Weather when finding.Details is WeatherDetails weather => WeatherTitle(finding, weather),
            RouteFindingCategory.Weather when finding.Details is TropicalCycloneDetails cyclone => CycloneTitle(cyclone),
            _ => ChartTitle(finding),
        };
    }

    /// <summary>A finding's meta line: where and why, e.g. "Leg 2 → 3 · 0.10 NM · DepthArea".</summary>
    /// <param name="finding">The finding.</param>
    /// <returns>The meta line.</returns>
    public virtual string Meta(RouteFinding finding)
    {
        ArgumentNullException.ThrowIfNull(finding);
        return finding.Category switch
        {
            RouteFindingCategory.Area when finding.Details is AreaDetails area => AreaMeta(finding, area),
            RouteFindingCategory.Area when finding.Details is AreaKindOffDetails off => AreaKindOffMeta(finding, off),
            RouteFindingCategory.Warning when finding.Details is WarningDetails warning => WarningMeta(warning),
            RouteFindingCategory.Clearance or RouteFindingCategory.Confidence => ClearanceMeta(finding),
            RouteFindingCategory.Data when finding.Details is UnreadDatasetsDetails unread => DatasetsNotReadMeta(unread),
            RouteFindingCategory.Data when finding.Code != RouteFindingCodes.OutsideChartCoverage => ClearanceMeta(finding),
            RouteFindingCategory.Weather when finding.Details is WeatherDetails weather => WeatherMeta(weather),
            RouteFindingCategory.Weather when finding.Details is TropicalCycloneDetails cyclone => CycloneMeta(cyclone),
            _ => ChartMeta(finding),
        };
    }

    // ---- Shared pieces ----

    /// <summary>Joins the parts of a meta line.</summary>
    protected virtual string Separator => " · ";

    /// <summary>Joins several restrictions or categories.</summary>
    protected virtual string ListSeparator => ", ";

    /// <summary>A leg, from its first waypoint number ({0}) to its last ({1}).</summary>
    protected virtual string LegFormat => "Leg {0} → {1}";

    /// <summary>Several legs, from the first waypoint number ({0}) to the last ({1}).</summary>
    protected virtual string LegsFormat => "Legs {0} → {1}";

    /// <summary>A length in nautical miles ({0}), as a chart finding's span.</summary>
    protected virtual string LengthFormat => "{0:0.00} NM";

    /// <summary>"Leg 6 → 7", or "Legs 5 → 7" for a span over more than one leg.</summary>
    /// <param name="firstLeg">The first leg's index.</param>
    /// <param name="lastLeg">The last leg's index.</param>
    /// <returns>The label.</returns>
    protected virtual string LegLabel(int firstLeg, int lastLeg) => firstLeg == lastLeg
        ? Format(LegFormat, firstLeg + 1, firstLeg + 2)
        : Format(LegsFormat, firstLeg + 1, lastLeg + 2);

    /// <summary>A depth with its unit, to a tenth: "7.6 m", "24.9 ft".</summary>
    /// <param name="depth">The depth.</param>
    /// <returns>The text.</returns>
    protected virtual string FormatDepth(Depth depth) => DepthText(depth, "0.0");

    /// <summary>A setting's depth with its unit, without a trailing zero: "10 m", "12.5 m".</summary>
    /// <param name="depth">The depth.</param>
    /// <returns>The text.</returns>
    protected virtual string FormatSetting(Depth depth) => DepthText(depth, "0.#");

    /// <summary>A time, such as a validity or an ETA: <c>yyyy-MM-dd HH:mm UTC</c>, or in <see cref="TimeZone"/>.</summary>
    /// <param name="time">The time.</param>
    /// <returns>The text.</returns>
    protected virtual string FormatTime(DateTimeOffset time) => TimeZone is { } zone
        ? TimeZoneInfo.ConvertTime(time, zone).ToString("yyyy-MM-dd HH:mm", Culture)
        : time.UtcDateTime.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);

    /// <summary>
    /// When the vessel is somewhere: an ETA, or the time a finding is judged
    /// at. <see cref="FormatTime"/> by default; a host can show it more
    /// compactly against the departure.
    /// </summary>
    /// <param name="time">The time.</param>
    /// <returns>The text.</returns>
    protected virtual string FormatEta(DateTimeOffset time) => FormatTime(time);

    /// <summary>A day of a fixed date range: <c>d MMM yyyy</c>.</summary>
    /// <param name="date">The day.</param>
    /// <returns>The text.</returns>
    protected virtual string FormatDate(DateOnly date) => date.ToString("d MMM yyyy", Culture);

    /// <summary>A day of a season: <c>d MMM</c>.</summary>
    /// <param name="month">The month.</param>
    /// <param name="day">The day.</param>
    /// <returns>The text.</returns>
    protected virtual string FormatDayOfYear(int month, int day) => new DateTime(2000, month, day).ToString("d MMM", Culture);

    /// <summary>Formats a phrase in <see cref="Culture"/>.</summary>
    /// <param name="format">The composite format.</param>
    /// <param name="args">Its arguments.</param>
    /// <returns>The text.</returns>
    protected string Format(string format, params object?[] args) => string.Format(Culture, format, args);

    // ---- Chart and depth findings ----

    /// <summary>The title of <see cref="RouteFindingCodes.CrossesLand"/>.</summary>
    protected virtual string CrossesLand => "Crosses land";

    /// <summary>The title of <see cref="RouteFindingCodes.LandInCorridor"/>.</summary>
    protected virtual string LandInCorridor => "Land inside the cross-track limits";

    /// <summary>The title of <see cref="RouteFindingCodes.CrossesDrying"/>.</summary>
    protected virtual string CrossesDrying => "Crosses drying ground";

    /// <summary>The title of <see cref="RouteFindingCodes.DryingInCorridor"/>.</summary>
    protected virtual string DryingInCorridor => "Drying ground inside the cross-track limits";

    /// <summary>The title of <see cref="RouteFindingCodes.OutsideChartCoverage"/>.</summary>
    protected virtual string OutsideChartCoverage => "Leaves chart coverage";

    /// <summary>The title of <see cref="RouteFindingCodes.DatasetsNotRead"/>.</summary>
    /// <param name="count">How many datasets.</param>
    /// <returns>The title.</returns>
    protected virtual string DatasetsNotRead(int count) => count == 1
        ? Format("{0} dataset on the route wasn't read", count)
        : Format("{0} datasets on the route weren't read", count);

    /// <summary>How many more datasets there are than <see cref="DatasetsNotReadMeta"/> names ({0}).</summary>
    protected virtual string MoreDatasetsFormat => "and {0} more";

    /// <summary>The meta line of <see cref="RouteFindingCodes.DatasetsNotRead"/>: the first few datasets' names.</summary>
    /// <param name="unread">The details.</param>
    /// <returns>The meta line.</returns>
    protected virtual string DatasetsNotReadMeta(UnreadDatasetsDetails unread)
    {
        ArgumentNullException.ThrowIfNull(unread);
        const int named = 3;
        var names = string.Join(ListSeparator, unread.Datasets.Take(named));
        return unread.Datasets.Count > named
            ? names + Separator + Format(MoreDatasetsFormat, unread.Datasets.Count - named)
            : names;
    }

    /// <summary>The title of <see cref="RouteFindingCodes.DangerInCorridor"/>: the danger's kind ({0}, such as <see cref="Wreck"/>).</summary>
    protected virtual string DangerInCorridorFormat => "{0} in the corridor";

    /// <summary>The title of <see cref="RouteFindingCodes.DangerNearRoute"/>: the danger's kind ({0}).</summary>
    protected virtual string DangerNearRouteFormat => "{0} near the route";

    /// <summary>The title of a hazard on the track (#1127): its kind ({0}, from <see cref="HazardKind"/>).</summary>
    protected virtual string HazardOnTrackFormat => "{0} on the track";

    /// <summary>The title of a hazard elsewhere in the corridor: its kind ({0}).</summary>
    protected virtual string HazardInCorridorFormat => "{0} in the corridor";

    /// <summary>The title of a hazard near the route: its kind ({0}).</summary>
    protected virtual string HazardNearRouteFormat => "{0} near the route";

    /// <summary>The title of an overhead feature over the track: its kind ({0}).</summary>
    protected virtual string OverheadOverTrackFormat => "{0} over the track";

    /// <summary>The kind of a <c>Wreck</c>, in a danger's title.</summary>
    protected virtual string Wreck => "Wreck";

    /// <summary>The kind of an <c>Obstruction</c>, in a danger's title.</summary>
    protected virtual string Obstruction => "Obstruction";

    /// <summary>The kind of an <c>UnderwaterAwashRock</c>, in a danger's title.</summary>
    protected virtual string Rock => "Rock";

    /// <summary>The title of <see cref="RouteFindingCodes.CrossesSafetyContour"/>.</summary>
    protected virtual string CrossesSafetyContour => "Crosses the safety contour";

    /// <summary>The title of <see cref="RouteFindingCodes.SafetyContourInCorridor"/>.</summary>
    protected virtual string SafetyContourInCorridor => "Shallower than the safety contour inside the cross-track limits";

    /// <summary>The title of <see cref="RouteFindingCodes.CrossesSafetyContour"/> for a structure (<see cref="SafetyContourFeatureDetails.IsStructure"/>, #1548).</summary>
    protected virtual string CrossesStructure => "Crosses a structure";

    /// <summary>The title of <see cref="RouteFindingCodes.SafetyContourInCorridor"/> for a structure (#1548).</summary>
    protected virtual string StructureInsideLimits => "Structure inside the cross-track limits";

    /// <summary>Why a structure's or another feature's finding fires: its portrayal raises the <c>SafetyContour</c> alert (#1548).</summary>
    protected virtual string SafetyContourAlert => "safety contour alert";

    /// <summary>The title of <see cref="RouteFindingCodes.BerthStructures"/> at the departure.</summary>
    protected virtual string DepartureBerthStructures => "Structures at the departure berth";

    /// <summary>The title of <see cref="RouteFindingCodes.BerthStructures"/> at the arrival.</summary>
    protected virtual string ArrivalBerthStructures => "Structures at the arrival berth";

    /// <summary>How many structures are at a berth.</summary>
    /// <param name="count">How many.</param>
    /// <param name="radiusMetres">The berth radius, in metres.</param>
    protected virtual string BerthStructuresCount(int count, double radiusMetres) => Format("{0} within {1:0} m", count, radiusMetres);

    /// <summary>The title of <see cref="RouteFindingCodes.SoundingsBelowSafetyContour"/>.</summary>
    protected virtual string SoundingsBelowSafetyContour => "Soundings no deeper than the safety contour";

    /// <summary>The title of <see cref="RouteFindingCodes.CrossesS102Shoal"/>.</summary>
    protected virtual string CrossesS102Shoal => "Crosses S-102 depths shallower than the safety contour";

    /// <summary>The title of <see cref="RouteFindingCodes.S102ShoalInCorridor"/>.</summary>
    protected virtual string S102ShoalInCorridor => "S-102 depths shallower than the safety contour inside the cross-track limits";

    /// <summary>How far a danger is to port of the track, in metres ({0}).</summary>
    protected virtual string ToPortFormat => "{0:0} m to port";

    /// <summary>A bridge span's charted vertical clearance ({0}, with its unit), in a hazard's meta line.</summary>
    protected virtual string VerticalClearanceFormat => "clearance {0}";

    /// <summary>A bridge span that charts no vertical clearance, in a hazard's meta line.</summary>
    protected virtual string NoVerticalClearance => "no charted clearance";

    /// <summary>
    /// A bridge span's clearance at the water level at the ETA ({0}), the
    /// ETA ({1}, <see cref="FormatEta"/>) and its charted clearance ({2}), in
    /// a hazard's meta line (<c>docs/design/clearance-water-level-adjustment.md</c> §2.6).
    /// </summary>
    protected virtual string AdjustedClearanceFormat => "clearance {0} at {1} (charted {2})";

    /// <summary>Follows <see cref="AdjustedClearanceFormat"/> when the clearance is at or below the air draft plus air gap ({0}).</summary>
    protected virtual string BelowSafetyHeightFormat => "below air draft + gap {0}";

    /// <summary>
    /// Follows <see cref="AdjustedClearanceFormat"/> when the charted
    /// clearance is at or below the air draft plus air gap ({0}) but the
    /// clearance at the ETA is above it.
    /// </summary>
    protected virtual string ClearsOnlyWithWaterLevelFormat => "clears air draft + gap {0} only with this water level";

    /// <summary>Why a water level at a span wasn't applied to its clearance ({0}, <see cref="ClearanceAdjustmentReason"/>).</summary>
    protected virtual string WaterLevelNotAppliedFormat => "water level not applied: {0}";

    /// <summary>Why a water level wasn't applied to a clearance; <see cref="ClearanceAdjustmentText.Reason"/> by default.</summary>
    /// <param name="status">The status, other than <see cref="ClearanceAdjustmentStatus.Adjusted"/>.</param>
    /// <returns>The reason, in lower case.</returns>
    protected virtual string ClearanceAdjustmentReason(ClearanceAdjustmentStatus status) => ClearanceAdjustmentText.Reason(status);

    // A span's clearance in a hazard's meta line: the charted one, or the one
    // at the ETA with how it compares with the air draft plus air gap (§2.6).
    private void AddClearance(List<string> parts, HazardDetails hazard)
    {
        if (hazard.VerticalClearance is not { } clearance)
        {
            if (RouteHazardClasses.IsSpan(hazard.FeatureType))
            {
                parts.Add(NoVerticalClearance);
            }

            return;
        }

        if (hazard is { ClearanceAdjustment: ClearanceAdjustmentStatus.Adjusted, ChartedVerticalClearance: { } charted, WaterLevelTime: { } at })
        {
            var text = Format(AdjustedClearanceFormat, FormatDepth(Depth.FromMetres(clearance.TotalMetres)), FormatEta(at), FormatDepth(Depth.FromMetres(charted.TotalMetres)));
            if (hazard.SafetyHeight is { } height)
            {
                var gap = FormatDepth(Depth.FromMetres(height.TotalMetres));
                if (clearance.TotalMetres <= height.TotalMetres)
                {
                    text += ", " + Format(BelowSafetyHeightFormat, gap);
                }
                else if (charted.TotalMetres <= height.TotalMetres)
                {
                    text += ", " + Format(ClearsOnlyWithWaterLevelFormat, gap);
                }
            }

            parts.Add(text);
            return;
        }

        parts.Add(Format(VerticalClearanceFormat, FormatDepth(Depth.FromMetres(clearance.TotalMetres))));
        if (hazard.ClearanceAdjustment is { } status and not ClearanceAdjustmentStatus.Adjusted)
        {
            parts.Add(Format(WaterLevelNotAppliedFormat, ClearanceAdjustmentReason(status)));
        }
    }

    /// <summary>How far a danger is to starboard of the track, in metres ({0}).</summary>
    protected virtual string ToStarboardFormat => "{0:0} m to starboard";

    /// <summary>A danger the track passes over.</summary>
    protected virtual string OnTrack => "on the track";

    /// <summary>The least of several charted depths ({0}).</summary>
    protected virtual string LeastDepthFormat => "least {0}";

    /// <summary>A number of soundings, 2 or more.</summary>
    /// <param name="count">How many.</param>
    protected virtual string SoundingCount(int count) => Format("{0} soundings", count);

    /// <summary>An S-102 depth ({0}) with its uncertainty ({1}), and its grid cell ({2}, as <c>row,col</c>) in a dataset ({3}).</summary>
    protected virtual string S102CellWithUncertaintyFormat => "least {0} ± {1} at cell {2} of {3}";

    /// <summary>An S-102 depth ({0}) without an uncertainty, and its grid cell ({2}) in a dataset ({3}).</summary>
    protected virtual string S102CellFormat => "least {0} at cell {2} of {3}";

    /// <summary>A danger of unknown depth.</summary>
    protected virtual string DepthUnknown => "depth unknown";

    /// <summary>A danger that is awash (<c>waterLevelEffect</c> 5).</summary>
    protected virtual string Awash => "awash";

    /// <summary>A danger that covers and uncovers (<c>waterLevelEffect</c> 4).</summary>
    protected virtual string CoversAndUncovers => "covers and uncovers";

    /// <summary>A danger that shows above water (<c>waterLevelEffect</c> 1 or 2).</summary>
    protected virtual string AboveWater => "above water";

    /// <summary>A danger that floats (<c>waterLevelEffect</c> 7), such as a log boom.</summary>
    protected virtual string Floating => "floating";

    /// <summary>The safety-depth threshold fired ({0}).</summary>
    protected virtual string BelowSafetyDepthFormat => "shallower than safety depth {0}";

    /// <summary>The draft + squat + required UKC threshold fired ({0}).</summary>
    protected virtual string BelowKeelFormat => "shallower than draft + squat + UKC ({0})";

    /// <summary>The safety-contour threshold fired ({0}).</summary>
    protected virtual string BelowSafetyContourFormat => "shallower than safety contour {0}";

    /// <summary>A danger's safety-contour threshold fired ({0}): a danger at the contour counts too.</summary>
    protected virtual string DangerSafetyContourFormat => "no deeper than safety contour {0}";

    /// <summary>The title of a chart or depth finding.</summary>
    /// <param name="finding">The finding.</param>
    /// <returns>The title.</returns>
    protected virtual string ChartTitle(RouteFinding finding)
    {
        var code = finding.Code;
        if (code == RouteFindingCodes.DangerInCorridor || code == RouteFindingCodes.DangerNearRoute)
        {
            var type = (finding.Details as DangerDetails)?.FeatureType ?? finding.Feature?.FeatureType ?? string.Empty;
            return Format(code == RouteFindingCodes.DangerInCorridor ? DangerInCorridorFormat : DangerNearRouteFormat, DangerKind(type));
        }

        switch (finding.Details)
        {
            case SafetyContourFeatureDetails { IsStructure: true }:
                return code == RouteFindingCodes.CrossesSafetyContour ? CrossesStructure : StructureInsideLimits;
            case BerthStructuresDetails berth:
                return berth.End == RouteEnd.Departure ? DepartureBerthStructures : ArrivalBerthStructures;
        }

        if (finding.Details is HazardDetails hazard)
        {
            return Format(
                hazard.Position switch
                {
                    RouteFindingPosition.OnTrack when hazard.HazardClass == RouteHazardClass.Overhead => OverheadOverTrackFormat,
                    RouteFindingPosition.OnTrack => HazardOnTrackFormat,
                    RouteFindingPosition.InCorridor => HazardInCorridorFormat,
                    _ => HazardNearRouteFormat,
                },
                HazardKind(hazard.FeatureType));
        }

        return code.Value switch
        {
            "route_check.crosses_land" => CrossesLand,
            "route_check.land_in_corridor" => LandInCorridor,
            "route_check.crosses_drying" => CrossesDrying,
            "route_check.drying_in_corridor" => DryingInCorridor,
            "data.outside_chart_coverage" => OutsideChartCoverage,
            "route_check.crosses_safety_contour" => CrossesSafetyContour,
            "route_check.safety_contour_in_corridor" => SafetyContourInCorridor,
            "route_check.soundings_below_safety_contour" => SoundingsBelowSafetyContour,
            "route_check.crosses_s102_shoal" => CrossesS102Shoal,
            "route_check.s102_shoal_in_corridor" => S102ShoalInCorridor,
            _ => code.Value,
        };
    }

    /// <summary>
    /// The meta line of a chart or depth finding: the leg, the span's length,
    /// the feature type, and what fired.
    /// </summary>
    /// <param name="finding">The finding.</param>
    /// <returns>The meta line.</returns>
    protected virtual string ChartMeta(RouteFinding finding)
    {
        var parts = new List<string>(5);
        if (finding.LegIndex is { } leg)
        {
            parts.Add(LegLabel(leg, leg));
        }

        if (finding.Location is { } location && location.EndDistanceMeters - location.StartDistanceMeters is > 0 and var length)
        {
            parts.Add(Format(LengthFormat, length / PassageGeodesy.MetersPerNauticalMile));
        }

        if (finding.Details is BerthStructuresDetails berth)
        {
            parts.Add(BerthStructuresCount(berth.Features.Count, berth.Radius.TotalMetres));
            parts.Add(string.Join(", ", berth.FeatureTypes));
            return string.Join(Separator, parts);
        }

        if (finding.Feature?.FeatureType is { } featureType)
        {
            parts.Add(featureType);
        }

        switch (finding.Details)
        {
            case SafetyContourFeatureDetails:
                parts.Add(SafetyContourAlert);
                break;
            case HazardDetails hazard:
                parts.Add(hazard.Side == RouteFindingSide.OnTrack
                    ? OnTrack
                    : Format(hazard.Side == RouteFindingSide.Port ? ToPortFormat : ToStarboardFormat, hazard.Offset.TotalMetres));
                AddClearance(parts, hazard);

                break;
            case DangerDetails danger:
                parts.Add(danger.Side == RouteFindingSide.OnTrack
                    ? OnTrack
                    : Format(danger.Side == RouteFindingSide.Port ? ToPortFormat : ToStarboardFormat, danger.Offset.TotalMetres));
                if (danger.Depth is not { } depth || danger.DepthIsDefault)
                {
                    // A default clearance depth is a stand-in for judging the
                    // danger, not a depth to show (#1547): say what the
                    // water level does to it instead.
                    parts.Add(danger.WaterLevelEffect switch
                    {
                        1 or 2 => AboveWater,
                        4 => CoversAndUncovers,
                        5 => Awash,
                        7 => Floating,
                        _ => DepthUnknown,
                    });
                }
                else
                {
                    parts.Add(FormatDepth(depth));
                }

                if (danger is { ThresholdKind: { } kind, Threshold: { } threshold })
                {
                    parts.Add(kind == RouteFindingThreshold.SafetyContour
                        ? Format(DangerSafetyContourFormat, FormatSetting(threshold))
                        : Below(kind, threshold));
                }

                break;
            case ShoalDetails shoal when finding.Code == RouteFindingCodes.CrossesS102Shoal || finding.Code == RouteFindingCodes.S102ShoalInCorridor:
                parts.Add(Format(
                    shoal.Uncertainty is null ? S102CellFormat : S102CellWithUncertaintyFormat,
                    FormatDepth(shoal.LeastDepth),
                    shoal.Uncertainty is { } uncertainty ? FormatDepth(uncertainty) : null,
                    shoal.Cell,
                    shoal.DatasetId));
                parts.Add(Below(shoal.ThresholdKind, shoal.Threshold));
                break;
            case ShoalDetails shoal:
                if (shoal.SoundingCount is > 1 and var count)
                {
                    parts.Add(SoundingCount(count));
                }

                parts.Add(Format(LeastDepthFormat, FormatDepth(shoal.LeastDepth)));
                if (shoal.SoundingCount is not null && shoal.ThresholdKind == RouteFindingThreshold.SafetyContour)
                {
                    // SOUNDG03 counts a sounding at the contour too.
                    parts.Add(Format(DangerSafetyContourFormat, FormatSetting(shoal.Threshold)));
                    if (shoal.BelowSafetyDepth is { } safetyDepth)
                    {
                        parts.Add(Below(RouteFindingThreshold.SafetyDepth, safetyDepth));
                    }
                }
                else
                {
                    parts.Add(Below(shoal.ThresholdKind, shoal.Threshold));
                }

                break;
        }

        return string.Join(Separator, parts);
    }

    /// <summary>
    /// The kind of a hazard in its title (#1127): its feature type in words,
    /// such as "Lateral buoy" for <c>LateralBuoy</c> and "Virtual AIS aid to
    /// navigation" for <c>VirtualAISAidToNavigation</c>.
    /// </summary>
    /// <param name="featureType">The S-101 feature type.</param>
    /// <returns>The kind.</returns>
    protected virtual string HazardKind(string featureType)
    {
        var words = new List<string>();
        var start = 0;
        for (var i = 1; i <= featureType.Length; i++)
        {
            if (i == featureType.Length
                || (char.IsUpper(featureType[i]) && (char.IsLower(featureType[i - 1])
                    || (i + 1 < featureType.Length && char.IsLower(featureType[i + 1]) && char.IsUpper(featureType[i - 1])))))
            {
                var word = featureType[start..i];
                words.Add(words.Count == 0 || word.All(char.IsUpper) ? word : word.ToLowerInvariant());
                start = i;
            }
        }

        return string.Join(' ', words);
    }

    /// <summary>A danger's kind in its title, from its feature type.</summary>
    /// <param name="featureType">The feature type.</param>
    /// <returns>The kind.</returns>
    protected virtual string DangerKind(string featureType) => featureType switch
    {
        "Wreck" => Wreck,
        "Obstruction" => Obstruction,
        "UnderwaterAwashRock" => Rock,
        _ => featureType,
    };

    private string Below(RouteFindingThreshold kind, Depth threshold) => Format(
        kind switch
        {
            RouteFindingThreshold.Keel => BelowKeelFormat,
            RouteFindingThreshold.SafetyDepth => BelowSafetyDepthFormat,
            _ => BelowSafetyContourFormat,
        },
        FormatSetting(threshold));

    // ---- Area findings ----

    /// <summary>Title when the track enters an area where entry is prohibited ({0}: the area's name or kind).</summary>
    protected virtual string AreaEntersFormat => "Enters {0}";

    /// <summary>Title when the track crosses any other area ({0}: the area's name or kind).</summary>
    protected virtual string AreaCrossesFormat => "Crosses {0}";

    /// <summary>Title when the area only reaches inside the cross-track limits ({0}: the area's name or kind).</summary>
    protected virtual string AreaInCorridorFormat => "{0} inside the cross-track limits";

    /// <summary>Title when the area isn't in force while the vessel is there, judged at ETAs ({0}: the area's name or kind).</summary>
    protected virtual string AreaNotInForceFormat => "{0} not in force during the passage";

    /// <summary>Title when the area isn't in force at the fallback time ({0}: the area's name or kind; {1}: the time).</summary>
    protected virtual string AreaNotInForceAtFormat => "{0} not in force at {1}";

    /// <summary>An IUCN category of a marine protected area ({0}: the category, such as <c>IV</c>).</summary>
    protected virtual string IucnCategoryFormat => "IUCN {0}";

    /// <summary>A code with no label ({0}: the code).</summary>
    protected virtual string UnknownCodeFormat => "code {0}";

    /// <summary>A season, date range or span of ETAs with both ends ({0} start, {1} end).</summary>
    protected virtual string RangeFormat => "{0}–{1}";

    /// <summary>A date range with no end ({0} start).</summary>
    protected virtual string FromFormat => "from {0}";

    /// <summary>A date range with no start ({0} end).</summary>
    protected virtual string UntilFormat => "until {0}";

    /// <summary>What an area is, in a title or meta line: "restricted area", "caution area", ….</summary>
    /// <param name="kind">The kind.</param>
    /// <returns>The label.</returns>
    protected virtual string AreaKindLabel(RouteAreaKind kind) => kind switch
    {
        RouteAreaKind.RestrictedArea => "restricted area",
        RouteAreaKind.MilitaryPracticeArea => "military practice area",
        RouteAreaKind.CautionArea => "caution area",
        RouteAreaKind.AnchorageArea => "anchorage area",
        RouteAreaKind.SeparationZone => "traffic separation zone",
        RouteAreaKind.PrecautionaryArea => "precautionary area",
        RouteAreaKind.InshoreTrafficZone => "inshore traffic zone",
        RouteAreaKind.SubmarineTransitLane => "submarine transit lane",
        RouteAreaKind.OffshoreProductionArea => "offshore production area",
        RouteAreaKind.SeaplaneLandingArea => "seaplane landing area",
        RouteAreaKind.MarineFarm => "marine farm",
        RouteAreaKind.Other => "area with special conditions",
        _ => "marine protected area",
    };

    /// <summary>
    /// The title of <see cref="RouteFindingCodes.AreaKindOff"/>: the S-101
    /// alert catalogue's <c>ProhAreHighlightOffMsg</c>.
    /// </summary>
    protected virtual string AreaKindOff => "Indication of some prohibited areas or areas with special conditions is Off";

    /// <summary>The meta line's count of areas of a kind that's off ({0}: the kind; {1}: how many).</summary>
    protected virtual string AreaKindOffFormat => "{0} · {1} on the route";

    /// <summary>A kind of prohibited area or area with special conditions (<see cref="RouteAreaKinds"/>), in words.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns>The label.</returns>
    protected virtual string AlertAreaKindLabel(int kind) => kind switch
    {
        RouteAreaKinds.TrafficSeparationZone => "traffic separation zone",
        RouteAreaKinds.InshoreTrafficZone => "inshore traffic zone",
        RouteAreaKinds.RestrictedArea => "restricted area",
        RouteAreaKinds.AreaToBeAvoided => "area to be avoided",
        RouteAreaKinds.ParticularlySensitiveSeaArea => "particularly sensitive sea area",
        RouteAreaKinds.CautionArea => "caution area",
        RouteAreaKinds.OffshoreProductionArea => "offshore production area",
        RouteAreaKinds.UserAreaToBeAvoided => "user area to be avoided",
        RouteAreaKinds.MilitaryPracticeArea => "military practice area",
        RouteAreaKinds.SeaplaneLandingArea => "seaplane landing area",
        RouteAreaKinds.SubmarineTransitLane => "submarine transit lane",
        RouteAreaKinds.AnchorageArea => "anchorage area",
        RouteAreaKinds.MarineFarm => "marine farm",
        _ => kind.ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>The meta line of <see cref="RouteFindingCodes.AreaKindOff"/>: the leg, the kind and how many areas of it.</summary>
    /// <param name="finding">The finding.</param>
    /// <param name="off">Its details.</param>
    /// <returns>The meta line.</returns>
    protected virtual string AreaKindOffMeta(RouteFinding finding, AreaKindOffDetails off)
    {
        var label = AlertAreaKindLabel(off.AreaKind);
        var kind = label.Length == 0 ? label : char.ToUpper(label[0], Culture) + label[1..];
        var text = Format(AreaKindOffFormat, kind, off.Count);
        return finding.LegIndex is { } leg ? LegLabel(leg, leg) + Separator + text : text;
    }

    /// <summary>A <c>restriction</c> code's label (from the S-101 Edition 2.0.0 Feature Catalogue).</summary>
    /// <param name="code">The code.</param>
    /// <returns>The label.</returns>
    protected virtual string RestrictionLabel(int code) => Label(RouteAreaLabels.Restrictions, code);

    /// <summary>
    /// A category code's label: <c>categoryOfMilitaryPracticeArea</c>,
    /// <c>categoryOfAnchorage</c> or <c>categoryOfRestrictedArea</c>, by the
    /// area's kind (from the S-101 Edition 2.0.0 Feature Catalogue).
    /// </summary>
    /// <param name="kind">The area's kind.</param>
    /// <param name="code">The code.</param>
    /// <returns>The label.</returns>
    protected virtual string CategoryLabel(RouteAreaKind kind, int code) => Label(
        kind switch
        {
            RouteAreaKind.MilitaryPracticeArea => RouteAreaLabels.MilitaryPracticeAreaCategories,
            RouteAreaKind.AnchorageArea => RouteAreaLabels.AnchorageCategories,
            _ => RouteAreaLabels.RestrictedAreaCategories,
        },
        code);

    /// <summary>The title of an area finding.</summary>
    /// <param name="finding">The finding.</param>
    /// <param name="area">Its details.</param>
    /// <returns>The title.</returns>
    protected virtual string AreaTitle(RouteFinding finding, AreaDetails area)
    {
        var subject = string.IsNullOrWhiteSpace(area.Name) ? AreaKindLabel(area.Kind) : area.Name.Trim();
        var title = !area.InForce
            ? area.AtEta ? Format(AreaNotInForceFormat, subject) : Format(AreaNotInForceAtFormat, subject, FormatEta(area.From))
            : area.Relation == RouteAreaRelation.InCorridor ? Format(AreaInCorridorFormat, subject)
            : Format(finding.Code == RouteFindingCodes.EntersProhibitedArea ? AreaEntersFormat : AreaCrossesFormat, subject);
        title = title.Trim();
        return title.Length == 0 || char.IsUpper(title[0]) ? title : char.ToUpper(title[0], Culture) + title[1..];
    }

    /// <summary>
    /// The meta line of an area finding: "Leg 1 → 2 · S-122 marine protected
    /// area · speed restricted · seal sanctuary · IUCN IV · 1 Mar–31 May · 06:11–06:14".
    /// </summary>
    /// <param name="finding">The finding.</param>
    /// <param name="area">Its details.</param>
    /// <returns>The meta line.</returns>
    protected virtual string AreaMeta(RouteFinding finding, AreaDetails area)
    {
        var parts = new List<string>();
        if (finding.LegIndex is { } leg)
        {
            parts.Add(LegLabel(leg, leg));
        }

        parts.Add(string.IsNullOrWhiteSpace(area.Name) ? area.ProductName : area.ProductName + " " + AreaKindLabel(area.Kind));
        if (area.Restrictions.Count > 0)
        {
            parts.Add(string.Join(ListSeparator, area.Restrictions.Select(RestrictionLabel)));
        }

        var categories = area.Categories.Select(c => CategoryLabel(area.Kind, c)).ToList();
        if (area.CategoryOfMarineProtectedArea is { } iucn)
        {
            categories.Add(Format(IucnCategoryFormat, Iucn(iucn) ?? iucn.ToString(CultureInfo.InvariantCulture)));
        }

        if (categories.Count > 0)
        {
            parts.Add(string.Join(ListSeparator, categories));
        }

        if (area.FixedDateRange is { } range && DateRange(range, yearly: false) is { } fixedText)
        {
            parts.Add(fixedText);
        }

        var seasons = area.PeriodicDateRanges.Select(r => DateRange(r, yearly: true)).OfType<string>().ToList();
        if (seasons.Count > 0)
        {
            parts.Add(string.Join(ListSeparator, seasons));
        }

        if (area.AtEta)
        {
            parts.Add(area.Until - area.From < TimeSpan.FromSeconds(30)
                ? FormatEta(area.From)
                : Format(RangeFormat, FormatEta(area.From), FormatEta(area.Until)));
        }

        return string.Join(Separator, parts);
    }

    private string? DateRange(RouteAreaDateRange range, bool yearly)
    {
        string? Day(string? value)
        {
            if (yearly)
            {
                return AreaCheck.DayOfYear(value) is { } d ? FormatDayOfYear(d.Month, d.Day) : value;
            }

            return S100DateTimes.Combine(value, null) is { } moment ? FormatDate(DateOnly.FromDateTime(moment.UtcDateTime)) : value;
        }

        return (Day(range.DateStart), Day(range.DateEnd)) switch
        {
            ({ } s, { } e) => Format(RangeFormat, s, e),
            ({ } s, null) => Format(FromFormat, s),
            (null, { } e) => Format(UntilFormat, e),
            _ => null,
        };
    }

    private string Label(IReadOnlyDictionary<int, string> labels, int code) =>
        labels.TryGetValue(code, out var label) ? label : Format(UnknownCodeFormat, code);

    // The IUCN category of a categoryOfMarineProtectedArea code (1 Ia … 7 VI).
    private static string? Iucn(int code) => code switch
    {
        1 => "Ia",
        2 => "Ib",
        3 => "II",
        4 => "III",
        5 => "IV",
        6 => "V",
        7 => "VI",
        _ => null,
    };

    // ---- Warning findings ----

    /// <summary>Title when the route goes through the warning's area ({0}: the warning's number).</summary>
    protected virtual string WarningInsideAreaFormat => "Inside navigational warning {0}";

    /// <summary>Title when the route crosses the warning's line ({0}: the warning's number).</summary>
    protected virtual string WarningCrossesLineFormat => "Crosses navigational warning {0}";

    /// <summary>Title when the warning is near the route ({0}: the warning's number).</summary>
    protected virtual string WarningNearFormat => "Navigational warning {0} near the route";

    /// <summary>Title when the warning isn't in force while the vessel is there ({0}: the warning's number).</summary>
    protected virtual string WarningNotInForceFormat => "Navigational warning {0} not in force";

    /// <summary>Title when the warning is cancelled by then ({0}: the warning's number).</summary>
    protected virtual string WarningCancelledFormat => "Navigational warning {0} cancelled";

    /// <summary>
    /// Title when the latest in-force bulletin leaves the warning out
    /// ({0}: the warning's number, {1}: the bulletin's series and number).
    /// </summary>
    protected virtual string WarningNotInBulletinFormat => "Navigational warning {0} not in in-force bulletin {1}";

    /// <summary>The meta line's status when in force ({0}: the time).</summary>
    protected virtual string WarningInForceAtFormat => "In force at {0}";

    /// <summary>The meta line's status when not in force ({0}: the time).</summary>
    protected virtual string WarningNotInForceAtFormat => "Not in force at {0}";

    /// <summary>The meta line's status when cancelled.</summary>
    protected virtual string WarningCancelledStatus => "Cancelled";

    /// <summary>The meta line's status when the latest in-force bulletin leaves it out ({0}: the bulletin).</summary>
    protected virtual string WarningNotInBulletinStatusFormat => "Cancelled — not in in-force bulletin {0}";

    /// <summary>A validity range with both ends ({0} start, {1} end).</summary>
    protected virtual string ValidityRangeFormat => "{0}–{1}";

    /// <summary>A validity range with no end ({0} start).</summary>
    protected virtual string ValidityFromFormat => "from {0}";

    /// <summary>A validity range with no start ({0} end).</summary>
    protected virtual string ValidityUntilFormat => "until {0}";

    /// <summary>The validity when the part gives no range.</summary>
    protected virtual string ValidityOpen => "until cancelled";

    /// <summary>The title of an S-124 finding.</summary>
    /// <param name="finding">The finding.</param>
    /// <param name="warning">Its details.</param>
    /// <returns>The title.</returns>
    protected virtual string WarningTitle(RouteFinding finding, WarningDetails warning)
    {
        var number = warning.Info.Number ?? warning.Info.Title ?? string.Empty;
        var bulletin = Bulletin(warning);
        var code = finding.Code;
        var format = code == RouteFindingCodes.WarningOnRoute ? (warning.InsideArea ? WarningInsideAreaFormat : WarningCrossesLineFormat)
            : code == RouteFindingCodes.WarningNearRoute ? WarningNearFormat
            : code == RouteFindingCodes.WarningCancelled ? (bulletin is null ? WarningCancelledFormat : WarningNotInBulletinFormat)
            : WarningNotInForceFormat;
        return Format(format, number, bulletin).Trim();
    }

    /// <summary>The meta line of an S-124 finding: "NAVAREA I 012/26 · Dover Strait · 1 Mar 05:00–08:00 · In force at 06:08".</summary>
    /// <param name="warning">Its details.</param>
    /// <returns>The meta line.</returns>
    protected virtual string WarningMeta(WarningDetails warning)
    {
        var info = warning.Info;
        var parts = new List<string>();
        if (info.Label is { } label)
        {
            parts.Add(label);
        }

        if ((info.Locality ?? info.GeneralArea) is { } locality)
        {
            parts.Add(locality);
        }

        parts.Add(info.Validity.Count == 0
            ? ValidityOpen
            : string.Join(", ", info.Validity.Select(r => (r.Start, r.End) switch
            {
                ({ } s, { } e) => Format(ValidityRangeFormat, FormatTime(s), FormatTime(e)),
                ({ } s, null) => Format(ValidityFromFormat, FormatTime(s)),
                (null, { } e) => Format(ValidityUntilFormat, FormatTime(e)),
                _ => ValidityOpen,
            })));
        var bulletin = Bulletin(warning);
        parts.Add(warning.Status switch
        {
            RouteWarningStatus.InForce => Format(WarningInForceAtFormat, FormatEta(warning.From)),
            RouteWarningStatus.NotInForce => Format(WarningNotInForceAtFormat, FormatEta(warning.From)),
            _ => bulletin is null ? WarningCancelledStatus : Format(WarningNotInBulletinStatusFormat, bulletin),
        });
        return string.Join(Separator, parts);
    }

    private static string? Bulletin(WarningDetails warning) =>
        warning.Withdrawal is { Reason: NavigationalWarningStatusReason.NotInBulletin, By: { } by }
            ? by.Label ?? by.Title ?? string.Empty
            : null;

    // ---- Clearance, confidence and data findings ----

    /// <summary>Title below your UKC setting, with ETAs ({0}: whole minutes).</summary>
    protected virtual string BelowMinutesFormat => "Below your UKC setting for {0} min";

    /// <summary>Title below your UKC setting, without ETAs ({0}: nautical miles).</summary>
    protected virtual string BelowDistanceFormat => "Below your UKC setting for {0:0.0} NM";

    /// <summary>The least clearance ({0}) and when ({1}).</summary>
    protected virtual string MinAtFormat => "min {0} at {1}";

    /// <summary>The least clearance ({0}) without an ETA.</summary>
    protected virtual string MinFormat => "min {0}";

    /// <summary>A clearance that isn't known.</summary>
    protected virtual string NoValue => "—";

    /// <summary>The title of <see cref="RouteFindingCodes.ChartedDepthFromS101"/> ({0}: the products, as "S-101" or "S-57, S-101").</summary>
    protected virtual string ChartedDepthFromFormat => "Charted depth from {0} only";

    /// <summary>The meta of <see cref="RouteFindingCodes.ChartedDepthFromS101"/> ({0}: nautical miles).</summary>
    protected virtual string OutsideS102Format => "{0:0.0} NM outside S-102 coverage";

    /// <summary>The title of <see cref="RouteFindingCodes.DatumUnconfirmed"/>.</summary>
    protected virtual string DatumUnconfirmed => "Vertical datums unconfirmed";

    /// <summary>The meta of <see cref="RouteFindingCodes.DatumUnconfirmed"/> ({0}: nautical miles).</summary>
    protected virtual string DatumUnconfirmedMetaFormat => "{0:0.0} NM · a depth or water-level datum isn't declared";

    /// <summary>The title of <see cref="RouteFindingCodes.WaterLevelPredicted"/> ({0}: nautical miles).</summary>
    protected virtual string WaterLevelPredictedFormat => "Water level predicted for {0:0.0} NM";

    /// <summary>The title of <see cref="RouteFindingCodes.TightOnPredicted"/> ({0}: nautical miles).</summary>
    protected virtual string TightOnPredictedFormat => "Tight on predicted water level for {0:0.0} NM";

    /// <summary>The stations a predicted water level comes from ({0}: the stations, as "Seattle 9447130, Edmonds 9447427").</summary>
    protected virtual string PredictedStationsFormat => "Predicted · {0}";

    /// <summary>More predicted stations than are named ({0}: how many more).</summary>
    protected virtual string MoreStationsFormat => "+{0}";

    /// <summary>The caveat on a predicted water level.</summary>
    protected virtual string NotAForecast => "not a forecast";

    /// <summary>The title of <see cref="RouteFindingCodes.WaterLevelEnds"/>.</summary>
    protected virtual string WaterLevelEnds => "Water-level data ends before arrival";

    /// <summary>The title of <see cref="RouteFindingCodes.WaterLevelStartsLate"/>.</summary>
    protected virtual string WaterLevelStartsLate => "Water-level data starts after departure";

    /// <summary>The title of <see cref="RouteFindingCodes.NoWaterLevelCoverage"/>.</summary>
    protected virtual string NoWaterLevelCoverage => "Outside water-level coverage";

    /// <summary>The title of <see cref="RouteFindingCodes.NoCurrentCoverage"/>.</summary>
    protected virtual string NoCurrentCoverage => "No current at the ETA";

    /// <summary>Why a stretch's ETA has no current applied.</summary>
    protected virtual string SpeedOverGround => "speed taken as over the ground";

    /// <summary>The title of <see cref="RouteFindingCodes.WaterLevelNoData"/>.</summary>
    protected virtual string WaterLevelNoData => "No water-level value";

    /// <summary>The title of <see cref="RouteFindingCodes.DatumMismatch"/>.</summary>
    protected virtual string DatumMismatch => "Water-level datum differs from the chart datum";

    /// <summary>The title of <see cref="RouteFindingCodes.NoChartedDepth"/>.</summary>
    protected virtual string NoChartedDepth => "No charted depth";

    /// <summary>When a gap starts ({0}: the time).</summary>
    protected virtual string StretchFromFormat => "from {0}";

    /// <summary>A stretch's length ({0}: nautical miles).</summary>
    protected virtual string StretchLengthFormat => "{0:0.0} NM";

    /// <summary>The water level isn't applied for a length ({0}: nautical miles).</summary>
    protected virtual string TideNotAppliedForFormat => "water level not applied for {0:0.0} NM";

    /// <summary>The water level isn't applied.</summary>
    protected virtual string TideNotApplied => "water level not applied";

    /// <summary>Why there's no charted depth.</summary>
    protected virtual string NoDepthSource => "no S-102 or S-101 coverage";

    /// <summary>The title of a clearance, confidence or data finding of the clearance check.</summary>
    /// <param name="finding">The finding.</param>
    /// <returns>The title.</returns>
    protected virtual string ClearanceTitle(RouteFinding finding)
    {
        var details = finding.Details as ClearanceDetails;
        return finding.Code.Value switch
        {
            "clearance.below_setting" => details?.MinutesBelow is { } minutes
                ? Format(BelowMinutesFormat, Math.Max(1, (int)Math.Round(minutes)))
                : Format(BelowDistanceFormat, Nm(details?.Length ?? Length.Zero)),
            "confidence.charted_depth_from_s101" => Format(
                ChartedDepthFromFormat,
                details is { DepthProducts.Count: > 0 } ? string.Join(ListSeparator, details.DepthProducts) : "S-101"),
            "confidence.datum_unconfirmed" => DatumUnconfirmed,
            "confidence.water_level_predicted" => Format(WaterLevelPredictedFormat, Nm(details?.Length ?? Length.Zero)),
            "clearance.tight_on_predicted" => Format(TightOnPredictedFormat, Nm(details?.Length ?? Length.Zero)),
            "data.water_level_ends" => WaterLevelEnds,
            "data.water_level_starts_late" => WaterLevelStartsLate,
            "data.no_water_level_coverage" => NoWaterLevelCoverage,
            "data.water_level_no_data" => WaterLevelNoData,
            "data.datum_mismatch" => DatumMismatch,
            "data.no_charted_depth" => NoChartedDepth,
            "data.no_current_coverage" => NoCurrentCoverage,
            _ => finding.Code.Value,
        };
    }

    /// <summary>The meta line of a clearance, confidence or data finding of the clearance check.</summary>
    /// <param name="finding">The finding.</param>
    /// <returns>The meta line.</returns>
    protected virtual string ClearanceMeta(RouteFinding finding)
    {
        if (finding.Details is not ClearanceDetails details)
        {
            return finding.LegIndex is { } only ? LegLabel(only, only) : string.Empty;
        }

        if (finding.Code == RouteFindingCodes.BelowSetting)
        {
            var leg = finding.LegIndex ?? details.FirstLegIndex;
            var clearance = details.MinimumClearance is { } c ? FormatDepth(c) : NoValue;
            var min = details.MinimumTime is { } at ? Format(MinAtFormat, clearance, FormatEta(at)) : Format(MinFormat, clearance);
            return Join(LegLabel(leg, leg), min);
        }

        if (finding.Code == RouteFindingCodes.TightOnPredicted)
        {
            var leg = finding.LegIndex ?? details.FirstLegIndex;
            var clearance = details.MinimumClearance is { } c ? FormatDepth(c) : NoValue;
            var min = details.MinimumTime is { } at ? Format(MinAtFormat, clearance, FormatEta(at)) : Format(MinFormat, clearance);
            return Join(LegLabel(leg, leg), min, PredictedStations(details.WaterLevelSources));
        }

        var legs = LegLabel(details.FirstLegIndex, details.LastLegIndex);
        var nm = Nm(details.Length);
        var length = Format(StretchLengthFormat, nm);
        return finding.Code.Value switch
        {
            "confidence.charted_depth_from_s101" => Join(legs, Format(OutsideS102Format, nm)),
            "confidence.datum_unconfirmed" => Join(legs, Format(DatumUnconfirmedMetaFormat, nm)),
            "confidence.water_level_predicted" => Join(legs, PredictedStations(details.WaterLevelSources), NotAForecast),
            "data.water_level_ends" => Join(legs, Format(StretchFromFormat, FormatEta(details.StartTime)), Format(TideNotAppliedForFormat, nm)),
            "data.water_level_starts_late" => Join(legs, Format(TideNotAppliedForFormat, nm)),
            "data.no_charted_depth" => Join(legs, length, NoDepthSource),
            "data.no_current_coverage" => Join(legs, length, SpeedOverGround),
            _ => Join(legs, length, TideNotApplied),
        };
    }

    /// <summary>
    /// "Predicted · Seattle 9447130, Edmonds 9447427": the predicted stations
    /// a finding's water level comes from, the first three by name.
    /// </summary>
    /// <param name="sources">The stations.</param>
    /// <returns>The text, or an empty string without stations.</returns>
    protected virtual string PredictedStations(IReadOnlyList<WaterLevelSourceInfo> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        const int named = 3;
        var labels = sources.Select(s => s.StationLabel).OfType<string>().ToList();
        if (labels.Count == 0)
        {
            return string.Empty;
        }

        var text = string.Join(", ", labels.Take(named));
        if (labels.Count > named)
        {
            text = $"{text}, {Format(MoreStationsFormat, labels.Count - named)}";
        }

        return Format(PredictedStationsFormat, text);
    }

    // ---- Weather findings ----

    /// <summary>Title above the wind limit ({0}: the limit), with the time spent above it ({1}: from <see cref="FormatDuration"/>).</summary>
    protected virtual string WindAboveForFormat => "Wind above {0} for {1}";

    /// <summary>Title above the wave limit ({0}: the limit), with the time spent above it ({1}).</summary>
    protected virtual string WavesAboveForFormat => "Waves above {0} for {1}";

    /// <summary>Title above the wind limit ({0}: the limit) without ETAs, with the stretch's length ({1}: nautical miles).</summary>
    protected virtual string WindAboveDistanceFormat => "Wind above {0} for {1:0.0} NM";

    /// <summary>Title above the wave limit ({0}: the limit) without ETAs, with the stretch's length ({1}: nautical miles).</summary>
    protected virtual string WavesAboveDistanceFormat => "Waves above {0} for {1:0.0} NM";

    /// <summary>Wind, as the subject of a "not checked" title.</summary>
    protected virtual string WindNoun => "Wind";

    /// <summary>Waves, as the subject of a "not checked" title.</summary>
    protected virtual string WavesNoun => "Waves";

    /// <summary>Title of <see cref="RouteFindingCodes.WeatherForecastEnds"/> ({0}: <see cref="WindNoun"/> or <see cref="WavesNoun"/>).</summary>
    protected virtual string WeatherForecastEndsFormat => "{0} not checked: forecast ends before arrival";

    /// <summary>Title of <see cref="RouteFindingCodes.WeatherForecastStartsLate"/> ({0}: the quantity).</summary>
    protected virtual string WeatherForecastStartsLateFormat => "{0} not checked: forecast starts later";

    /// <summary>Title of <see cref="RouteFindingCodes.NoWeatherCoverage"/> ({0}: the quantity).</summary>
    protected virtual string NoWeatherCoverageFormat => "{0} not checked: outside forecast coverage";

    /// <summary>Title of <see cref="RouteFindingCodes.WeatherNoData"/> ({0}: the quantity).</summary>
    protected virtual string WeatherNoDataFormat => "{0} not checked: no forecast value";

    /// <summary>The highest value in a stretch ({0}) and when the vessel is there ({1}).</summary>
    protected virtual string WeatherMaxAtFormat => "max {0} at {1}";

    /// <summary>The highest value in a stretch ({0}) without an ETA.</summary>
    protected virtual string WeatherMaxFormat => "max {0}";

    /// <summary>The time window the vessel is in a stretch, from ({0}) to ({1}).</summary>
    protected virtual string TimeWindowFormat => "{0}–{1}";

    /// <summary>When the forecast ends ({0}: the time of its last step).</summary>
    protected virtual string ForecastEndsAtFormat => "forecast ends {0}";

    /// <summary>When the forecast starts ({0}: the time of its first step).</summary>
    protected virtual string ForecastStartsAtFormat => "forecast starts {0}";

    /// <summary>A time spent somewhere in whole minutes ({0}), under an hour.</summary>
    protected virtual string MinutesFormat => "{0} min";

    /// <summary>A time spent somewhere in hours ({0}, to a tenth).</summary>
    protected virtual string HoursFormat => "{0:0.#} h";

    /// <summary>A wind speed with its unit: knots to the whole knot, "25 kn".</summary>
    /// <param name="metresPerSecond">The speed.</param>
    /// <returns>The text.</returns>
    protected virtual string FormatWind(double metresPerSecond) =>
        Speed.FromMetresPerSecond(metresPerSecond).TotalKnots.ToString("0", Culture) + " kn";

    /// <summary>A wave height with its unit: metres to a tenth, or feet to the whole foot when <see cref="DepthUnit"/> isn't metres.</summary>
    /// <param name="metres">The height.</param>
    /// <returns>The text.</returns>
    protected virtual string FormatWaveHeight(double metres) => DepthUnit == DepthUnit.Metres
        ? metres.ToString("0.0", Culture) + " m"
        : Length.FromMetres(metres).TotalFeet.ToString("0", Culture) + " ft";

    /// <summary>A time spent somewhere: whole minutes under an hour, hours to a tenth beyond.</summary>
    /// <param name="duration">The time.</param>
    /// <returns>The text.</returns>
    protected virtual string FormatDuration(TimeSpan duration) => duration < TimeSpan.FromMinutes(59.5)
        ? Format(MinutesFormat, Math.Max(1, (int)Math.Round(duration.TotalMinutes)))
        : Format(HoursFormat, Math.Round(duration.TotalHours, 1));

    /// <summary>The title of a weather finding.</summary>
    /// <param name="finding">The finding.</param>
    /// <param name="details">Its details.</param>
    /// <returns>The title.</returns>
    protected virtual string WeatherTitle(RouteFinding finding, WeatherDetails details)
    {
        var wind = details.Quantity == WeatherQuantity.WindSpeed;
        if (details.Gap is not { } gap)
        {
            var limit = details.Limit is { } l ? WeatherValue(details.Quantity, l) : NoValue;
            return details.EndTime is { } end
                ? Format(wind ? WindAboveForFormat : WavesAboveForFormat, limit, FormatDuration(end - details.StartTime))
                : Format(wind ? WindAboveDistanceFormat : WavesAboveDistanceFormat, limit, Nm(details.Length));
        }

        var noun = wind ? WindNoun : WavesNoun;
        return gap switch
        {
            WeatherSampleState.ForecastEnds => Format(WeatherForecastEndsFormat, noun),
            WeatherSampleState.ForecastStartsLate => Format(WeatherForecastStartsLateFormat, noun),
            WeatherSampleState.NoCoverage => Format(NoWeatherCoverageFormat, noun),
            _ => Format(WeatherNoDataFormat, noun),
        };
    }

    /// <summary>The meta line of a weather finding: "Legs 4 → 6 · max 31 kn at 15:00 · 14:00–17:00".</summary>
    /// <param name="details">The finding's details.</param>
    /// <returns>The meta line.</returns>
    protected virtual string WeatherMeta(WeatherDetails details)
    {
        var legs = LegLabel(details.FirstLegIndex, details.LastLegIndex);
        var window = details.EndTime is { } end
            ? Format(TimeWindowFormat, FormatEta(details.StartTime), FormatEta(end))
            : null;
        if (details.Gap is not { } gap)
        {
            var max = details.Maximum is { } m ? WeatherValue(details.Quantity, m) : NoValue;
            var peak = details.MaximumTime is { } at ? Format(WeatherMaxAtFormat, max, FormatEta(at)) : Format(WeatherMaxFormat, max);
            return Join(legs, peak, window);
        }

        var edge = gap switch
        {
            WeatherSampleState.ForecastEnds when details.ForecastEnd is { } e => Format(ForecastEndsAtFormat, FormatTime(e)),
            WeatherSampleState.ForecastStartsLate when details.ForecastStart is { } s => Format(ForecastStartsAtFormat, FormatTime(s)),
            _ => null,
        };
        return Join(legs, Format(StretchFromFormat, FormatEta(details.StartTime)), edge, Format(StretchLengthFormat, Nm(details.Length)));
    }

    // ---- Tropical cyclone findings (#1299) ----

    /// <summary>Title inside a wind radius ({0}: its knots, 34, 50 or 64).</summary>
    protected virtual string CycloneRadiusFormat => "Inside the {0} kt radius";

    /// <summary>Title inside the forecast cone.</summary>
    protected virtual string CycloneConeTitle => "Inside the forecast cone";

    /// <summary>Title of the closest approach ({0}: the distance in nautical miles).</summary>
    protected virtual string CycloneClosestFormat => "Closest approach {0:0} NM";

    /// <summary>Title of a stretch after the forecast ends ({0}: the storm's name).</summary>
    protected virtual string CycloneBeyondFormat => "{0} not checked: beyond the forecast";

    /// <summary>The storm and its advisory ({0}: the name, {1}: the advisory number), "ZELDA adv 17".</summary>
    protected virtual string CycloneStormFormat => "{0} adv {1}";

    /// <summary>The storm position is an estimate between two forecast points.</summary>
    protected virtual string CycloneEstimated => "est. position";

    /// <summary>The storm position is on the best track, before the advisory.</summary>
    protected virtual string CycloneBestTrack => "best track";

    /// <summary>The title of a tropical cyclone finding.</summary>
    /// <param name="details">Its details.</param>
    /// <returns>The title.</returns>
    protected virtual string CycloneTitle(TropicalCycloneDetails details) => details.Kind switch
    {
        TropicalCycloneFindingKind.Radius => Format(CycloneRadiusFormat, (int)(details.Radius ?? TropicalCycloneRadius.Knots34)),
        TropicalCycloneFindingKind.Cone => CycloneConeTitle,
        TropicalCycloneFindingKind.ClosestApproach => Format(CycloneClosestFormat, details.ClosestDistance is { } d ? Nm(d) : 0),
        _ => Format(CycloneBeyondFormat, details.Storm.Name),
    };

    /// <summary>The meta line of a tropical cyclone finding: "Leg 2 → 4 · 02:00–07:00 · ZELDA adv 17".</summary>
    /// <param name="details">The finding's details.</param>
    /// <returns>The meta line.</returns>
    protected virtual string CycloneMeta(TropicalCycloneDetails details)
    {
        var legs = LegLabel(details.FirstLegIndex, details.LastLegIndex);
        var storm = Format(CycloneStormFormat, details.Storm.Name, details.Storm.Advisory);
        switch (details.Kind)
        {
            case TropicalCycloneFindingKind.ClosestApproach:
                var basis = details.StormAtClosest?.Basis switch
                {
                    RouteCycloneBasis.Estimated => CycloneEstimated,
                    RouteCycloneBasis.BestTrack => CycloneBestTrack,
                    _ => null,
                };
                return Join(FormatEta(details.StartTime), legs, storm, basis);
            case TropicalCycloneFindingKind.BeyondForecast:
                return Join(
                    legs,
                    Format(StretchFromFormat, FormatEta(details.StartTime)),
                    details.ForecastEnd is { } e ? Format(ForecastEndsAtFormat, FormatTime(e)) : null,
                    storm);
            default:
                var window = details.EndTime is { } end
                    ? Format(TimeWindowFormat, FormatEta(details.StartTime), FormatEta(end))
                    : Format(StretchFromFormat, FormatEta(details.StartTime));
                return Join(legs, window, storm);
        }
    }

    private string WeatherValue(WeatherQuantity quantity, double value) =>
        quantity == WeatherQuantity.WindSpeed ? FormatWind(value) : FormatWaveHeight(value);

    private string Join(params string?[] parts) =>
        string.Join(Separator, parts.Where(p => !string.IsNullOrEmpty(p)));

    private static double Nm(Length length) => length.TotalMetres / PassageGeodesy.MetersPerNauticalMile;

    private string DepthText(Depth depth, string format)
    {
        if (DepthUnit == DepthUnit.FathomsFeet)
        {
            return DepthFormatting.Format(depth.TotalMetres, DepthUnit);
        }

        return DepthFormatting.ToDisplay(depth.TotalMetres, DepthUnit).ToString(format, Culture) + " " + DepthFormatting.UnitAbbreviation(DepthUnit);
    }
}
