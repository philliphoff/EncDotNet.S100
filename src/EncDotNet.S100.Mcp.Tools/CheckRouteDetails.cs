using System.ComponentModel;
using EncDotNet.S100.Navigation;

namespace EncDotNet.S100.Mcp.Tools;

/// <summary>
/// The numbers behind a route finding (<see cref="RouteFinding.Details"/>):
/// one of its members is set, by the kind of finding.
/// </summary>
[Description("The numbers behind a finding, so they needn't be read from its text. One member is set, by the kind of finding.")]
public sealed record CheckRouteDetails(
    [property: Description("A charted danger in or near the corridor (route_check.danger_in_corridor, route_check.danger_near_route).")] CheckRouteDangerDetails? Danger = null,
    [property: Description("Water shallower than a safety setting: depth areas, soundings and S-102 shoals.")] CheckRouteShoalDetails? Shoal = null,
    [property: Description("A feature other than a depth area whose S-101 portrayal raises the SafetyContour alert (route_check.crosses_safety_contour, route_check.safety_contour_in_corridor): a structure such as a pontoon, floating dock or shoreline construction, an unsurveyed area, or land charted as a point or curve.")] CheckRouteSafetyContourFeatureDetails? SafetyContourFeature = null,
    [property: Description("The structures that raise the SafetyContour alert within the berth radius (except a non-berth structure the track line cuts) of the departure or arrival, in one finding (route_check.berth_structures).")] CheckRouteBerthStructuresDetails? BerthStructures = null,
    [property: Description("A regulated area: what it is, what it restricts and when it's in force.")] CheckRouteAreaDetails? Area = null,
    [property: Description("A finding of the clearance check: a stretch below your UKC setting, of lower confidence or of missing data.")] CheckRouteClearanceDetails? Clearance = null,
    [property: Description("Areas of a kind whose indication is off (route_check.area_kind_off): the kind and how many the route meets.")] CheckRouteAreaKindOffDetails? AreaKindOff = null,
    [property: Description("A navigational hazard other than a danger: an aid to navigation, structure or overhead feature whose S-101 portrayal raises the NavHazard alert (route_check.aid_to_navigation, route_check.structure_on_track, route_check.structure_in_corridor, route_check.overhead_on_route).")] CheckRouteHazardDetails? Hazard = null,
    [property: Description("A finding of the weather check: a stretch above a wind or wave limit, or not checked, with its time window.")] CheckRouteWeatherDetails? Weather = null,
    [property: Description("A finding of the weather check's tropical cyclone rule (weather.tc_*): a stretch inside a wind radius or the cone, the closest approach, or a stretch beyond the forecast.")] CheckRouteCycloneDetails? Cyclone = null,
    [property: Description("Datasets on the route the host has open but couldn't read, so what they chart isn't checked (data.datasets_not_read).")] CheckRouteUnreadDatasetsDetails? UnreadDatasets = null)
{
    /// <summary>
    /// Projects a finding's details, or returns <c>null</c> when it has none
    /// or they are an S-124 warning's (which <c>warning</c> carries).
    /// </summary>
    /// <param name="details">The details.</param>
    /// <returns>The DTO, or <c>null</c>.</returns>
    public static CheckRouteDetails? From(RouteFindingDetails? details) => details switch
    {
        DangerDetails d => new(Danger: new CheckRouteDangerDetails(
            d.FeatureType,
            d.Depth?.TotalMetres,
            d.DepthIsDefault,
            d.WaterLevelEffect,
            d.ThresholdKind is { } kind ? Threshold(kind) : null,
            d.Threshold?.TotalMetres,
            Side(d.Side),
            Math.Round(d.Offset.TotalMetres, 1))),
        HazardDetails h => new(Hazard: new CheckRouteHazardDetails(
            h.FeatureType,
            Snake(h.HazardClass.ToString()),
            Snake(h.Position.ToString()),
            Side(h.Side),
            Math.Round(h.Offset.TotalMetres, 1),
            CheckRouteResult.Round(h.VerticalClearance?.TotalMetres),
            CheckRouteResult.Round(h.ChartedVerticalClearance?.TotalMetres),
            CheckRouteResult.Round(h.SafetyHeight?.TotalMetres),
            h.WaterLevel is { } level
                ? new CheckRouteSpanWaterLevel(
                    Math.Round(level.HeightMeters, 2),
                    level.Source.VerticalDatum,
                    level.Source.DatasetId,
                    level.Source.StationId,
                    h.WaterLevelTime,
                    CheckRouteResult.Round(h.WaterLevelAboveClearanceDatum?.TotalMetres))
                : null,
            h.ClearanceAdjustment is { } status ? Snake(status.ToString()) : null)),
        ShoalDetails s => new(Shoal: new CheckRouteShoalDetails(
            s.LeastDepth.TotalMetres,
            Threshold(s.ThresholdKind),
            s.Threshold.TotalMetres,
            s.SoundingCount,
            s.Uncertainty?.TotalMetres,
            s.DatasetId,
            s.Cell,
            s.BelowSafetyDepth?.TotalMetres)),
        AreaDetails a => new(Area: new CheckRouteAreaDetails(
            a.Product == RouteAreaProduct.S122 ? "S-122" : "S-101",
            Snake(a.Kind.ToString()),
            a.FeatureType,
            a.Name,
            a.Restrictions,
            a.Categories,
            a.CategoryOfMarineProtectedArea,
            a.FixedDateRange is { } range ? DateRange(range) : null,
            a.PeriodicDateRanges.Select(DateRange).ToList(),
            a.Relation == RouteAreaRelation.Enters ? "enters" : "in_corridor",
            a.InForce,
            a.From.ToUniversalTime(),
            a.Until.ToUniversalTime(),
            a.AtEta,
            a.AreaKind is { } areaKind && RouteAreaKinds.Names.TryGetValue(areaKind, out var kindName) ? kindName : null)),
        SafetyContourFeatureDetails f => new(SafetyContourFeature: new CheckRouteSafetyContourFeatureDetails(f.FeatureType, f.IsStructure, f.IsBerth, f.CutByTrack)),
        BerthStructuresDetails b => new(BerthStructures: new CheckRouteBerthStructuresDetails(
            Snake(b.End.ToString()),
            b.Radius.TotalMetres,
            b.Features.Select(f => new CheckRouteBerthStructure(f.DatasetId, f.FeatureId, f.FeatureType)).ToList(),
            b.CrossingCount)),
        AreaKindOffDetails o => new(AreaKindOff: new CheckRouteAreaKindOffDetails(
            RouteAreaKinds.Names.TryGetValue(o.AreaKind, out var offName) ? offName : o.AreaKind.ToString(System.Globalization.CultureInfo.InvariantCulture),
            o.Count)),
        UnreadDatasetsDetails u => new(UnreadDatasets: new CheckRouteUnreadDatasetsDetails(u.Datasets)),
        ClearanceDetails c => new(Clearance: new CheckRouteClearanceDetails(
            c.Stretch is { } stretch ? Snake(stretch.ToString()) : "below_setting",
            c.FirstLegIndex,
            c.LastLegIndex,
            Math.Round(c.Length.TotalNauticalMiles, 4),
            c.StartTime.ToUniversalTime(),
            c.MinimumClearance?.TotalMetres,
            c.RequiredUkc?.TotalMetres,
            c.Margin?.TotalMetres,
            c.MinimumTime?.ToUniversalTime(),
            c.MinutesBelow is { } minutes ? Math.Round(minutes, 1) : null)),
        WeatherDetails w => new(Weather: new CheckRouteWeatherDetails(
            CheckRouteWeather.QuantityCode(w.Quantity),
            w.Gap is { } gap ? Snake(gap.ToString()) : "above_limit",
            w.FirstLegIndex,
            w.LastLegIndex,
            Math.Round(w.Length.TotalNauticalMiles, 4),
            w.StartTime.ToUniversalTime(),
            w.EndTime?.ToUniversalTime(),
            CheckRouteWeather.Unit(w.Quantity),
            w.Limit is { } limit ? CheckRouteWeather.Value(w.Quantity, limit) : null,
            w.LimitOrigin is { } origin ? (origin == WeatherLimitOrigin.Route ? "route" : "settings") : null,
            w.Maximum is { } max ? CheckRouteWeather.Value(w.Quantity, max) : null,
            w.MaximumTime?.ToUniversalTime(),
            w.MaximumStepTime?.ToUniversalTime(),
            w.DatasetId,
            w.ModelRun?.ToUniversalTime(),
            w.ForecastStart?.ToUniversalTime(),
            w.ForecastEnd?.ToUniversalTime())),
        TropicalCycloneDetails c => new(Cyclone: new CheckRouteCycloneDetails(
            Snake(c.Kind.ToString()),
            c.Storm.DatasetId,
            c.Storm.StormId,
            c.Storm.Name,
            c.Storm.Advisory,
            c.Radius is { } r ? (int)r : null,
            c.FirstLegIndex,
            c.LastLegIndex,
            Math.Round(c.Length.TotalNauticalMiles, 4),
            c.StartTime.ToUniversalTime(),
            c.EndTime?.ToUniversalTime(),
            c.ClosestDistance is { } d ? Math.Round(d.TotalNauticalMiles, 2) : null,
            c.StormAtClosest?.Centre.Latitude,
            c.StormAtClosest?.Centre.Longitude,
            c.StormAtClosest is { } at ? CheckRouteCycloneApproach.BasisCode(at.Basis) : null,
            c.ForecastEnd?.ToUniversalTime())),
        _ => null,
    };

    private static string Side(RouteFindingSide side) => side switch
    {
        RouteFindingSide.Port => "port",
        RouteFindingSide.Starboard => "starboard",
        _ => "on_track",
    };

    private static string Threshold(RouteFindingThreshold kind) => kind switch
    {
        RouteFindingThreshold.Keel => "keel",
        RouteFindingThreshold.SafetyDepth => "safety_depth",
        _ => "safety_contour",
    };

    private static CheckRouteDateRange DateRange(RouteAreaDateRange range) =>
        new(range.DateStart, range.DateEnd, range.TimeOfDayStart, range.TimeOfDayEnd);

    // "MilitaryPracticeArea" → "military_practice_area".
    private static string Snake(string name) => string.Concat(name.Select((ch, i) =>
        char.IsUpper(ch) ? (i > 0 ? "_" : string.Empty) + char.ToLowerInvariant(ch) : ch.ToString()));
}

/// <summary>A charted danger behind a finding.</summary>
public sealed record CheckRouteDangerDetails(
    [property: Description("Its feature type: Wreck, Obstruction or UnderwaterAwashRock.")] string FeatureType,
    [property: Description("Its charted depth (valueOfSounding) in metres, else the defaultClearanceDepth it was judged by (depthIsDefault), or null when unknown.")] double? DepthMeters,
    [property: Description("True when depthMeters is the S-101 defaultClearanceDepth rather than a sounding: a stand-in for judging the danger (such as -15 for a floating obstruction), not a charted depth.")] bool DepthIsDefault,
    [property: Description("Its waterLevelEffect code (1 or 2 above water, 3 always submerged, 4 covers and uncovers, 5 awash, 7 floating), or null.")] int? WaterLevelEffect,
    [property: Description("The threshold that made it a danger: safety_contour (its depth is no deeper than the safety contour) or keel (shallower than the leg's draft + squat + required UKC); null when its depth is unknown, which is always a danger.")] string? Threshold,
    [property: Description("The threshold in metres, or null.")] double? ThresholdMeters,
    [property: Description("Which side of the track it's on: on_track, port or starboard.")] string Side,
    [property: Description("How far it is from the track, metres.")] double OffsetMeters);

/// <summary>A navigational hazard other than a danger behind a finding (#1127).</summary>
public sealed record CheckRouteHazardDetails(
    [property: Description("Its S-101 feature type, such as LateralBuoy, Pile or CableOverhead.")] string FeatureType,
    [property: Description("Its hazard class: aid_to_navigation, structure or overhead.")] string HazardClass,
    [property: Description("Where it lies: on_track (within the track clearance of the track line), in_corridor (inside the cross-track limits) or near (within the near band beyond them).")] string Position,
    [property: Description("Which side of the track it's on: on_track, port or starboard.")] string Side,
    [property: Description("How far it is from the track, metres.")] double OffsetMeters,
    [property: Description("A bridge span's vertical clearance as compared with safetyHeightMeters, metres: the clearance at the water level at the ETA when clearanceAdjustment is adjusted, else the charted one; null when it charts none or isn't a span.")] double? VerticalClearanceMeters = null,
    [property: Description("A bridge span's charted vertical clearance above its clearance datum, metres; null when it charts none or isn't a span.")] double? ChartedVerticalClearanceMeters = null,
    [property: Description("The air draft plus air gap a span was judged against, metres; null without an air draft.")] double? SafetyHeightMeters = null,
    [property: Description("The water level read at a span at its ETA; null when none was read.")] CheckRouteSpanWaterLevel? WaterLevel = null,
    [property: Description("Whether the water level at the ETA was applied to a span's clearance: adjusted, or why not (no_eta, no_water_level, clearance_datum_not_declared, water_level_datum_not_declared, separation_not_given, water_level_datum_not_related, separation_inconsistent); null when there is no water level at the span, it charts no clearance or it isn't a span.")] string? ClearanceAdjustment = null);

/// <summary>The water level a bridge span's clearance was judged at.</summary>
public sealed record CheckRouteSpanWaterLevel(
    [property: Description("Height of the water above its own vertical datum, metres (S-104, positive up).")] double HeightMeters,
    [property: Description("S-100 vertical datum code of the water level, or null when undeclared.")] int? VerticalDatum,
    [property: Description("S-104 dataset id, or the tide station list's id for a prediction.")] string Dataset,
    [property: Description("Station identifier, for a station series or a prediction.")] string? Station,
    [property: Description("The ETA at the span the water level is for, UTC.")] DateTimeOffset? Time,
    [property: Description("The water level's height above the span's clearance datum, rounded up to 0.1 m, which the clearance is reduced by; null when not adjusted.")] double? AboveClearanceDatumMeters);

/// <summary>Shoal water behind a finding.</summary>
public sealed record CheckRouteShoalDetails(
    [property: Description("The least depth in the span, metres.")] double LeastDepthMeters,
    [property: Description("The setting it's judged against: safety_contour (shallower than it, or for soundings no deeper than it, as S-101 SOUNDG03 judges them).")] string Threshold,
    [property: Description("The setting in metres.")] double ThresholdMeters,
    [property: Description("How many soundings the finding stands for, or null when it isn't about soundings.")] int? SoundingCount,
    [property: Description("For an S-102 shoal, the uncertainty of the least depth in metres, or null.")] double? UncertaintyMeters,
    [property: Description("For an S-102 shoal, the dataset of the least depth, or null.")] string? DatasetId,
    [property: Description("For an S-102 shoal, the grid cell of the least depth (\"row,col\"), or null.")] string? Cell,
    [property: Description("For soundings, the safety depth when the least depth is also shallower than it (the soundings the chart draws in bold), or null.")] double? BelowSafetyDepthMeters = null);

/// <summary>A regulated area behind a finding.</summary>
public sealed record CheckRouteAreaDetails(
    [property: Description("The product: S-101 or S-122.")] string Product,
    [property: Description("What it is: restricted_area, military_practice_area, caution_area, anchorage_area, separation_zone, precautionary_area, inshore_traffic_zone, submarine_transit_lane, offshore_production_area, seaplane_landing_area, marine_farm, other or marine_protected_area.")] string Kind,
    [property: Description("Its feature type, e.g. RestrictedArea.")] string FeatureType,
    [property: Description("Its name, or null.")] string? Name,
    [property: Description("Its restriction codes (S-101/S-122 Feature Catalogue), e.g. 7 entry prohibited, 14 area to be avoided.")] IReadOnlyList<int> Restrictions,
    [property: Description("Its category codes: categoryOfRestrictedArea, categoryOfMilitaryPracticeArea or categoryOfAnchorage, by kind.")] IReadOnlyList<int> Categories,
    [property: Description("An S-122 area's categoryOfMarineProtectedArea (IUCN category code), or null.")] int? IucnCategory,
    [property: Description("When it's valid (fixedDateRange), or null for always.")] CheckRouteDateRange? FixedDateRange,
    [property: Description("When it's active each year (periodicDateRange); empty for all year.")] IReadOnlyList<CheckRouteDateRange> PeriodicDateRanges,
    [property: Description("How it relates to the route: enters (the track enters it) or in_corridor (it only reaches inside the cross-track limits).")] string Relation,
    [property: Description("Whether it's in force while the vessel is there.")] bool InForce,
    [property: Description("When the vessel reaches it, ISO 8601 UTC: the ETA, or the check time when atEta is false.")] DateTimeOffset From,
    [property: Description("When the vessel leaves it, ISO 8601 UTC.")] DateTimeOffset Until,
    [property: Description("True when from and until are ETAs.")] bool AtEta,
    [property: Description("Its kind in the S-101 alert catalogue, which areaKindsOff names: traffic_separation_zone, inshore_traffic_zone, restricted_area, area_to_be_avoided, particularly_sensitive_sea_area, caution_area, offshore_production_area, user_area_to_be_avoided, military_practice_area, seaplane_landing_area, submarine_transit_lane, anchorage_area or marine_farm; null when it raises no ProhAre alert (S-122 areas, precautionary areas).")] string? AreaKind = null);

/// <summary>Areas of a kind whose indication is off, behind a finding (#1127).</summary>
public sealed record CheckRouteAreaKindOffDetails(
    [property: Description("The kind, as areaKindsOff names it.")] string AreaKind,
    [property: Description("How many areas of the kind the route meets.")] int Count);

/// <summary>Datasets on the route that couldn't be read, behind a finding.</summary>
public sealed record CheckRouteUnreadDatasetsDetails(
    [property: Description("The datasets' names.")] IReadOnlyList<string> Datasets);

/// <summary>A feature that raises the SafetyContour alert, behind a finding.</summary>
public sealed record CheckRouteSafetyContourFeatureDetails(
    [property: Description("Its feature type, such as Pontoon, ShorelineConstruction or UnsurveyedArea.")] string FeatureType,
    [property: Description("True for a structure (anything but an unsurveyed area or land): its finding is titled for the structure, not for depth.")] bool IsStructure,
    [property: Description("True for a berthing structure (pontoon, floating dock, pier, wharf, landing steps or fender, not ruined, submerged or awash): grouped as route_check.berth_structures near the departure and arrival even when the track cuts it.")] bool IsBerth,
    [property: Description("True when the track line itself cuts the feature (crosses the area, or passes within 1 m of the point or curve), not just passes within the track clearance. Near the departure and arrival, a structure that isn't a berth stays a crossing only when this is true.")] bool CutByTrack);

/// <summary>The structures at a berth, behind a finding.</summary>
public sealed record CheckRouteBerthStructuresDetails(
    [property: Description("Which end of the route: departure or arrival.")] string End,
    [property: Description("The berth radius they are within, metres.")] double RadiusMeters,
    [property: Description("The structures, in route order.")] IReadOnlyList<CheckRouteBerthStructure> Features,
    [property: Description("How many of their findings crossed the track (would have been route_check.crosses_safety_contour).")] int CrossingCount);

/// <summary>One structure at a berth.</summary>
public sealed record CheckRouteBerthStructure(
    [property: Description("The dataset that holds it.")] string DatasetId,
    [property: Description("Its feature id in the dataset.")] string FeatureId,
    [property: Description("Its feature type.")] string? FeatureType);

/// <summary>An S-100 date range, as the dataset writes it.</summary>
public sealed record CheckRouteDateRange(
    [property: Description("dateStart (an S100_TruncatedDate, e.g. 2026-03-01 or --03-01), or null when open.")] string? DateStart,
    [property: Description("dateEnd, or null when open.")] string? DateEnd,
    [property: Description("timeOfDayStart, or null.")] string? TimeOfDayStart,
    [property: Description("timeOfDayEnd, or null.")] string? TimeOfDayEnd);

/// <summary>A clearance-check stretch behind a finding.</summary>
public sealed record CheckRouteClearanceDetails(
    [property: Description("The stretch: below_setting, or for confidence and data findings charted_depth_from_s101, datum_unconfirmed, water_level_after_end, water_level_before_start, no_water_level_coverage, water_level_no_data, datum_mismatch or no_charted_depth.")] string Stretch,
    [property: Description("Zero-based first leg of the stretch.")] int FirstLegIndex,
    [property: Description("Zero-based last leg of the stretch.")] int LastLegIndex,
    [property: Description("The stretch's length, nautical miles.")] double LengthNm,
    [property: Description("When the vessel reaches the stretch, ISO 8601 UTC (the departure without ETAs).")] DateTimeOffset StartTime,
    [property: Description("Below the setting: the least clearance in metres, or null.")] double? MinimumClearanceMeters,
    [property: Description("Below the setting: the required UKC where the margin is least, metres.")] double? RequiredUkcMeters,
    [property: Description("Below the setting: the least clearance minus the required UKC, metres (negative).")] double? MarginMeters,
    [property: Description("Below the setting: when the margin is least, ISO 8601 UTC, or null without an ETA.")] DateTimeOffset? MinimumTime,
    [property: Description("Below the setting: minutes below it, or null when part of the stretch has no ETA.")] double? MinutesBelow);

/// <summary>A weather-check stretch behind a finding.</summary>
public sealed record CheckRouteWeatherDetails(
    [property: Description("wind_speed or significant_wave_height.")] string Quantity,
    [property: Description("above_limit, or why the stretch isn't checked: forecast_ends, forecast_starts_late, no_coverage or no_data.")] string State,
    [property: Description("Zero-based first leg of the stretch.")] int FirstLegIndex,
    [property: Description("Zero-based last leg of the stretch.")] int LastLegIndex,
    [property: Description("The stretch's length, nautical miles.")] double LengthNm,
    [property: Description("When the vessel reaches the stretch, ISO 8601 UTC (the departure without ETAs).")] DateTimeOffset StartTime,
    [property: Description("When the vessel leaves the stretch, ISO 8601 UTC; null without ETAs.")] DateTimeOffset? EndTime,
    [property: Description("Unit of limit and maximum: kn for wind, m for waves.")] string Unit,
    [property: Description("Above the limit: the limit, in unit.")] double? Limit,
    [property: Description("Above the limit: settings or route (RTZ vesselMaxWind/vesselMaxWave).")] string? LimitOrigin,
    [property: Description("Above the limit: the highest value in the stretch, in unit.")] double? Maximum,
    [property: Description("Above the limit: ETA at the highest value, ISO 8601 UTC; null without one.")] DateTimeOffset? MaximumTime,
    [property: Description("Above the limit: the forecast time step the highest value is from, ISO 8601 UTC.")] DateTimeOffset? MaximumStepTime,
    [property: Description("The weather dataset read, or null for a stretch no grid covers.")] string? DatasetId,
    [property: Description("That dataset's model run, ISO 8601 UTC, or null.")] DateTimeOffset? ModelRun,
    [property: Description("forecast_starts_late: the forecast's first step, ISO 8601 UTC.")] DateTimeOffset? ForecastStart,
    [property: Description("forecast_ends: the forecast's last step, ISO 8601 UTC.")] DateTimeOffset? ForecastEnd);

/// <summary>A tropical cyclone finding's numbers (#1299).</summary>
public sealed record CheckRouteCycloneDetails(
    [property: Description("radius, cone, closest_approach or beyond_forecast.")] string Kind,
    [property: Description("The advisory's dataset id.")] string DatasetId,
    [property: Description("The storm's ATCF id.")] string StormId,
    [property: Description("The storm's name.")] string Name,
    [property: Description("The advisory number.")] string Advisory,
    [property: Description("radius: the wind radius, knots (34, 50 or 64); otherwise null.")] int? RadiusKnots,
    [property: Description("Zero-based first leg of the stretch (the closest approach's leg).")] int FirstLegIndex,
    [property: Description("Zero-based last leg of the stretch.")] int LastLegIndex,
    [property: Description("The stretch's length, nautical miles (0 for the closest approach).")] double LengthNm,
    [property: Description("When the vessel reaches the stretch, or is at the closest approach, ISO 8601 UTC (the departure without ETAs).")] DateTimeOffset StartTime,
    [property: Description("When the vessel leaves the stretch, ISO 8601 UTC; null without ETAs.")] DateTimeOffset? EndTime,
    [property: Description("closest_approach: the distance to the storm's centre, nautical miles.")] double? ClosestNm,
    [property: Description("closest_approach: latitude of the storm's centre then.")] double? StormLatitude,
    [property: Description("closest_approach: longitude of the storm's centre then.")] double? StormLongitude,
    [property: Description("closest_approach: forecast, estimated or best_track.")] string? Basis,
    [property: Description("beyond_forecast: the storm's last forecast point, ISO 8601 UTC.")] DateTimeOffset? ForecastEnd);
