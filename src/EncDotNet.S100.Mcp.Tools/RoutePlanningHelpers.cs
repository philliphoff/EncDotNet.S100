using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Geometry;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Features;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Mcp.Tools;

/// <summary>
/// Shared helpers for <see cref="PlanRouteTool"/> and <see cref="RepairRouteTool"/>:
/// argument validation, preferred/directed chart feature extraction, water-level field
/// construction, polyline formatting and <c>check_route</c> summarisation.
/// </summary>
internal static class RoutePlanningHelpers
{
    // Conservative coastal detour factor and upper cap when estimating passage
    // duration for WaterLevelPeriodMinimum before the route has been planned.
    private const double CoastalDurationFactor = 1.3;
    private const double MaxEstimatedPassageHours = 168.0;

    private static readonly ConditionalWeakTable<S101Dataset, ChartRoutingFeatures> RoutingFeatures = new();

    internal static bool IsBadPoint(GeoPoint? p) =>
        p is null || !double.IsFinite(p.Latitude) || !double.IsFinite(p.Longitude)
        || p.Latitude < -90 || p.Latitude > 90 || p.Longitude < -180 || p.Longitude > 180;

    internal static InvalidArgument? ValidatePrefer(IReadOnlyList<string>? prefer)
    {
        foreach (var item in prefer ?? [])
        {
            if (item is null || PreferredType(item) is null)
            {
                return new InvalidArgument("prefer", $"'{item}' isn't one of fairways, dredged_areas or recommended_tracks");
            }
        }

        return null;
    }

    internal static InvalidArgument? ValidateAvoid(IReadOnlyList<string>? avoid)
    {
        foreach (var item in avoid ?? [])
        {
            if (item is null || AvoidKind(item) is null)
            {
                return new InvalidArgument("avoid", $"'{item}' isn't one of warnings, caution_areas, restricted_areas, anchorages or protected_areas");
            }
        }

        return null;
    }

    internal static InvalidArgument? ValidateAvoidZones(IReadOnlyList<PlanRouteAvoidZone>? avoidZones)
    {
        if (avoidZones is null)
        {
            return null;
        }

        for (var i = 0; i < avoidZones.Count; i++)
        {
            var zone = avoidZones[i];
            if (zone is null)
            {
                return new InvalidArgument($"avoidZones[{i}]", "give either vertices (polygon) or center + radiusMeters (circle)");
            }

            var hasVertices = zone.Vertices is not null;
            var hasCircle = zone.Center is not null || zone.RadiusMeters is not null;
            if (hasVertices == hasCircle)
            {
                return new InvalidArgument($"avoidZones[{i}]", hasVertices
                    ? "give either vertices or center + radiusMeters, not both"
                    : "give either vertices (at least 3 positions) or center + radiusMeters");
            }

            if (hasVertices)
            {
                var verts = zone.Vertices!;
                var uniqueCount = verts.Count > 1 && verts[0] == verts[^1] ? verts.Count - 1 : verts.Count;
                if (uniqueCount < 3)
                {
                    return new InvalidArgument($"avoidZones[{i}].vertices", "give at least 3 positions");
                }

                if (verts.Any(IsBadPoint))
                {
                    return new InvalidArgument($"avoidZones[{i}].vertices", "each vertex must be {\"latitude\":…,\"longitude\":…} or [lat, lon] in WGS-84 range");
                }
            }
            else
            {
                if (IsBadPoint(zone.Center))
                {
                    return new InvalidArgument($"avoidZones[{i}].center", "give {\"latitude\":…,\"longitude\":…} or [lat, lon] in WGS-84 range");
                }

                if (zone.RadiusMeters is not { } radius || !double.IsFinite(radius) || !(radius > 0))
                {
                    return new InvalidArgument($"avoidZones[{i}].radiusMeters", "must be a positive number of metres");
                }
            }

            if (zone.Mode is not null && ParseAvoidZoneMode(zone.Mode) is null)
            {
                return new InvalidArgument($"avoidZones[{i}].mode", $"'{zone.Mode}' isn't one of hard or soft");
            }
        }

        return null;
    }

    internal static InvalidArgument? ValidateLimits(PlanRouteLimits? limits)
    {
        if (limits is null)
        {
            return null;
        }

        if (Arguments.Negative(limits.BerthRadiusMeters))
        {
            return new InvalidArgument("limits.berthRadiusMeters", "must be zero or more metres");
        }

        if (Arguments.NotPositive(limits.SnapRadiusMeters) || limits.SnapRadiusMeters > NavigableSnap.MaxSearchRadiusMeters)
        {
            return new InvalidArgument("limits.snapRadiusMeters", $"must be more than 0 and at most {NavigableSnap.MaxSearchRadiusMeters:0} m");
        }

        if (Arguments.Negative(limits.ComfortMeters))
        {
            return new InvalidArgument("limits.comfortMeters", "must be zero or more metres");
        }

        if (limits.CellMeters is { } cell && !(cell >= 1 && double.IsFinite(cell)))
        {
            return new InvalidArgument("limits.cellMeters", "must be at least 1 m");
        }

        if (limits.AreaKindsOff is { } kindsOff)
        {
            foreach (var kind in kindsOff)
            {
                if (kind is null || RouteAreaKinds.Parse(kind) is null)
                {
                    return new InvalidArgument("limits.areaKindsOff", $"'{kind}' isn't a kind: {string.Join(", ", RouteAreaKinds.Names.Values)}");
                }
            }
        }

        return null;
    }

    internal static InvalidArgument? ValidateRouteName(string? routeName, IPassageRouteWriter? writer)
    {
        if (routeName is null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(routeName))
        {
            return new InvalidArgument("routeName", "give a name, or leave it out");
        }

        if (writer is null)
        {
            return new InvalidArgument("routeName", "this host has no routes to create (SoundCharts only); pass 'polyline' to check_route, or the waypoints to create_route and append_waypoint");
        }

        return null;
    }

    internal static string? PreferredType(string value) =>
        value.Trim().Replace("-", "_", StringComparison.Ordinal).Replace(" ", "_", StringComparison.Ordinal).ToLowerInvariant() switch
        {
            "fairways" or "fairway" => "Fairway",
            "dredged_areas" or "dredged_area" => "DredgedArea",
            "recommended_tracks" or "recommended_track" => "RecommendedTrack",
            _ => null,
        };

    internal static RoutePlanAvoidance? AvoidKind(string value) =>
        value.Trim().Replace("-", "_", StringComparison.Ordinal).Replace(" ", "_", StringComparison.Ordinal).ToLowerInvariant() switch
        {
            "warnings" or "warning" => RoutePlanAvoidance.Warnings,
            "caution_areas" or "caution_area" => RoutePlanAvoidance.CautionAreas,
            "restricted_areas" or "restricted_area" => RoutePlanAvoidance.RestrictedAreas,
            "anchorages" or "anchorage" or "anchorage_areas" or "anchorage_area" => RoutePlanAvoidance.Anchorages,
            "protected_areas" or "protected_area" => RoutePlanAvoidance.ProtectedAreas,
            _ => null,
        };

    internal static RoutePlanAvoidance ParseAvoid(IReadOnlyList<string> values)
    {
        var result = RoutePlanAvoidance.None;
        foreach (var value in values)
        {
            if (AvoidKind(value) is { } flag)
            {
                result |= flag;
            }
        }

        return result;
    }

    internal static RouteAvoidZoneMode? ParseAvoidZoneMode(string? value) =>
        value is null ? RouteAvoidZoneMode.Hard
        : value.Trim().ToLowerInvariant() switch
        {
            "" or "hard" => RouteAvoidZoneMode.Hard,
            "soft" => RouteAvoidZoneMode.Soft,
            _ => null,
        };

    internal static IReadOnlyList<RouteAvoidZone> ParseAvoidZones(IReadOnlyList<PlanRouteAvoidZone>? zones)
    {
        if (zones is not { Count: > 0 })
        {
            return [];
        }

        var result = new List<RouteAvoidZone>(zones.Count);
        foreach (var zone in zones)
        {
            var mode = ParseAvoidZoneMode(zone.Mode) ?? RouteAvoidZoneMode.Hard;
            if (zone.Vertices is { } verts)
            {
                var ring = verts.Select(p => new GeoPosition(p.Latitude, p.Longitude)).ToList();
                if (!ring[0].Equals(ring[^1]))
                {
                    ring.Add(ring[0]);
                }

                result.Add(RouteAvoidZone.FromSurface(new SurfacePart(ring, []), mode));
            }
            else if (zone.Center is { } center && zone.RadiusMeters is { } radius)
            {
                result.Add(RouteAvoidZone.FromCircle(new GeoPosition(center.Latitude, center.Longitude), radius, mode));
            }
        }

        return result;
    }

    internal static TimeSpan? EstimatePassageDuration(IReadOnlyList<GeoPosition> positions, double? speedKnots)
    {
        if (speedKnots is not { } knots || knots <= 0)
        {
            return null;
        }

        var straightMeters = 0.0;
        for (var i = 1; i < positions.Count; i++)
        {
            straightMeters += PassageGeodesy.RhumbDistanceMeters(positions[i - 1], positions[i]);
        }

        var estimatedHours = (straightMeters * CoastalDurationFactor) / PassageGeodesy.MetersPerNauticalMile / knots;
        return TimeSpan.FromHours(Math.Clamp(estimatedHours, 0, MaxEstimatedPassageHours));
    }

    internal static IWaterLevelField BuildWaterLevelField(
        IWaterLevelSource waterLevelSource,
        IReadOnlyList<GeoPosition> positions,
        double? speedKnots,
        DateTimeOffset departure)
    {
        if (EstimatePassageDuration(positions, speedKnots) is { } estimatedDuration)
        {
            return new WaterLevelPeriodMinimum(
                waterLevelSource,
                departure.UtcDateTime,
                (departure + estimatedDuration).UtcDateTime);
        }

        return new WaterLevelSnapshot(waterLevelSource, departure.UtcDateTime);
    }

    internal static RoutePlanWeather BuildWeatherPlan(
        WeatherCheckArguments weather,
        IReadOnlyList<GeoPosition> positions,
        double? speedKnots,
        DateTimeOffset departure) =>
        new()
        {
            MaxWindKnots = weather.MaxWindKnots,
            MaxWaveHeightMeters = weather.MaxWaveHeightMeters,
            Cyclones = CheckRouteTool.BuildCycloneSettings(weather.Cyclones),
            ForecastEnd = EstimatePassageDuration(positions, speedKnots) is { } duration
                ? departure + duration
                : null,
        };

    internal static PlanRouteWaterLevel DescribeWaterLevel(IWaterLevelField field)
    {
        var basis = field.Basis;
        var kind = basis.Kind switch
        {
            WaterLevelBasisKind.LowestOverPeriod => "lowest_over_period",
            WaterLevelBasisKind.HighestOverPeriod => "highest_over_period",
            _ => "at_time",
        };
        var sources = basis.Sources.Select(w => new CheckRouteWaterLevelSource(
            w.DatasetId,
            w.Kind switch
            {
                WaterLevelSourceKind.Grid => "grid",
                WaterLevelSourceKind.Prediction => "prediction",
                _ => "station",
            },
            w.StationId,
            w.StationName,
            w.ReferenceStationId,
            w.IsPredicted ? CheckRouteResult.PredictionCaveat : null)).ToList();
        return new PlanRouteWaterLevel(
            kind,
            new DateTimeOffset(basis.Start, TimeSpan.Zero),
            new DateTimeOffset(basis.End, TimeSpan.Zero),
            sources);
    }

    // The preferred areas/lines and directed traffic lanes of the loaded S-101 (and translated S-57) cells round the route.
    internal static (
        IReadOnlyList<SurfacePart> Areas,
        IReadOnlyList<IReadOnlyList<GeoPosition>> Lines,
        IReadOnlyList<RouteDirectedLane> DirectedLanes) ChartWater(
        IReadOnlyList<LoadedDataset> datasets,
        IReadOnlyList<string> prefer,
        IReadOnlyList<GeoPosition> positions)
    {
        var types = prefer.Select(PreferredType).OfType<string>().ToHashSet(StringComparer.Ordinal);

        // The positions' box, padded as far as the planner may look.
        const double pad = 0.5;
        var box = new BoundingBox(
            positions.Min(p => p.Latitude) - pad,
            positions.Min(p => p.Longitude) - pad,
            positions.Max(p => p.Latitude) + pad,
            positions.Max(p => p.Longitude) + pad);
        var areas = new List<SurfacePart>();
        var lines = new List<IReadOnlyList<GeoPosition>>();
        var directedLanes = new List<RouteDirectedLane>();
        foreach (var dataset in datasets)
        {
            if (dataset.Data is not S101DatasetData s101 || !Overlaps(dataset.Bounds, box))
            {
                continue;
            }

            var features = RoutingFeatures.GetValue(s101.Dataset, d => new ChartRoutingFeatures(d));
            if (types.Count > 0)
            {
                foreach (var (type, surfaces, curves) in features.Preferred)
                {
                    if (types.Contains(type))
                    {
                        areas.AddRange(surfaces);
                        lines.AddRange(curves);
                    }
                }
            }

            directedLanes.AddRange(features.DirectedLanes);
        }

        return (areas, lines, directedLanes);
    }

    internal static PlanRouteCheck Summarise(CheckRouteResult report, IReadOnlyList<double> stopDistancesNm, double berthRadiusMeters)
    {
        var berthNm = berthRadiusMeters / 1852;
        bool Away(CheckRouteFinding f) =>
            f.Location is { } location
                ? stopDistancesNm.All(s => location.EndNm < s - berthNm || location.StartNm > s + berthNm)
                : f.DistanceNm is not { } d || stopDistancesNm.All(s => Math.Abs(d - s) > berthNm);

        var must = report.Findings.Where(f => f.Group == "must_review").ToList();
        var away = must.Where(Away).ToList();
        var worst = away
            .Concat(must.Except(away))
            .Concat(report.Findings.Where(f => f.Group == "check"))
            .Take(5)
            .Select(f => new PlanRouteFinding(f.Code, f.Group, f.Title, f.Meta, f.DistanceNm))
            .ToList();
        return new PlanRouteCheck(
            report.Verdict.Kind,
            report.Verdict.Title,
            report.Summary.MustReview,
            away.Count,
            report.Summary.Check,
            report.Summary.Info,
            worst,
            [.. report.Checks.Where(c => c.State != "ran").Select(c => $"{c.Name}: {c.Reason ?? c.State}")]);
    }

    internal static string PolylineJson(IReadOnlyList<GeoPosition> points)
    {
        var text = new StringBuilder("{\"vertices\":[");
        for (var k = 0; k < points.Count; k++)
        {
            if (k > 0)
            {
                text.Append(',');
            }

            text.Append(CultureInfo.InvariantCulture, $"[{Math.Round(points[k].Latitude, 6)},{Math.Round(points[k].Longitude, 6)}]");
        }

        return text.Append("]}").ToString();
    }

    internal static double Nm(double meters) => Math.Round(meters / 1852, 2);

    private static bool Overlaps(BoundingBox a, BoundingBox b) =>
        a.SouthLatitude <= b.NorthLatitude && a.NorthLatitude >= b.SouthLatitude
        && a.WestLongitude <= b.EastLongitude && a.EastLongitude >= b.WestLongitude;

    // A cell's Fairway, DredgedArea, RecommendedTrack and directed traffic lane geometry, read once.
    // S-101 Ed 2.0.0/2.1.0 TrafficSeparationSchemeLanePart (S-57 TSSLPT) and
    // RecommendedTrafficLanePart (S-57 RCTLPT) carry traffic flow in orientationValue (S-57 ORIENT).
    private sealed class ChartRoutingFeatures(S101Dataset dataset)
    {
        private readonly Lazy<(
            List<(string Type, IReadOnlyList<SurfacePart> Surfaces, IReadOnlyList<IReadOnlyList<GeoPosition>> Curves)> Preferred,
            List<RouteDirectedLane> DirectedLanes)> _items = new(() =>
        {
            var preferred = new List<(string, IReadOnlyList<SurfacePart>, IReadOnlyList<IReadOnlyList<GeoPosition>>)>();
            var lanes = new List<RouteDirectedLane>();
            foreach (var feature in new S101VectorSource(dataset).GetFeatures())
            {
                if (feature is not IS100Feature s100)
                {
                    continue;
                }

                if (feature.FeatureType is "Fairway" or "DredgedArea" or "RecommendedTrack")
                {
                    preferred.Add((feature.FeatureType, s100.Surfaces, s100.Curves));
                }
                else if (feature.FeatureType is "TrafficSeparationSchemeLanePart" or "RecommendedTrafficLanePart" or "TSSLPT" or "RCTLPT"
                    && TryReadOrientation(feature.Attributes, out var orientation))
                {
                    foreach (var surface in s100.Surfaces)
                    {
                        lanes.Add(new RouteDirectedLane(surface, orientation));
                    }
                }
            }

            return (preferred, lanes);
        });

        public List<(string Type, IReadOnlyList<SurfacePart> Surfaces, IReadOnlyList<IReadOnlyList<GeoPosition>> Curves)> Preferred => _items.Value.Preferred;

        public List<RouteDirectedLane> DirectedLanes => _items.Value.DirectedLanes;

        private static bool TryReadOrientation(IReadOnlyDictionary<string, object?> attributes, out double degrees)
        {
            if ((attributes.TryGetValue("orientationValue", out var raw) || attributes.TryGetValue("ORIENT", out raw))
                && raw is not null)
            {
                switch (raw)
                {
                    case double d when double.IsFinite(d):
                        degrees = d;
                        return true;
                    case float f when float.IsFinite(f):
                        degrees = f;
                        return true;
                    case string s when double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && double.IsFinite(parsed):
                        degrees = parsed;
                        return true;
                    case IConvertible c:
                        var converted = c.ToDouble(CultureInfo.InvariantCulture);
                        if (double.IsFinite(converted))
                        {
                            degrees = converted;
                            return true;
                        }

                        break;
                }
            }

            degrees = 0;
            return false;
        }
    }
}
