using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Navigation;

// The safety-contour checks (#955, #1127).
public sealed partial class ChartCheck
{
    private sealed partial class LegSweep
    {
        // The depth checks, run when the options carry depths. The features
        // reach DangerNearbyMeters beyond the corridor.
        private void CheckDepths(IReadOnlyList<RouteChartFeature> features, LegDepths depths)
        {
            var shallow = CheckSafetyContour(features, depths);
            CheckSafetyContourFeatures(features);
            CheckSoundings(features, depths, shallow);
            CheckBathymetry(depths);
            CheckDangers(features, depths);
        }

        // Depth, dredged and drying areas shallower than the safety contour
        // are one kind of area, like the safety contour an ECDIS draws
        // (DEPCNT03): the contour is the edge of the water shallower than it,
        // so the track crossing it, or such water reaching into the
        // corridor, is what matters. Drying ground is shallower than any
        // contour, so a bank with a drying core is one span. Returns the
        // shallow areas, for the soundings check.
        private List<RouteChartFeature> CheckSafetyContour(IReadOnlyList<RouteChartFeature> features, LegDepths depths)
        {
            var contour = depths.SafetyContourMeters;
            var shallow = new List<RouteChartFeature>();
            foreach (var feature in features)
            {
                if (feature.Kind is RouteChartFeatureKind.DepthArea or RouteChartFeatureKind.DredgedArea or RouteChartFeatureKind.DryingArea
                    && feature.DepthMeters is { } depth && depth < contour)
                {
                    shallow.Add(feature.Kind == RouteChartFeatureKind.DepthArea ? feature : feature with { Kind = RouteChartFeatureKind.DepthArea });
                }
            }

            if (shallow.Count > 0)
            {
                CheckAreas(shallow, RouteChartFeatureKind.DepthArea, RouteFindingCodes.CrossesSafetyContour, RouteFindingCodes.SafetyContourInCorridor,
                    (f, _) => new ShoalDetails
                    {
                        LeastDepth = Depth.FromMetres(f.DepthMeters!.Value),
                        ThresholdKind = RouteFindingThreshold.SafetyContour,
                        Threshold = Depth.FromMetres(contour),
                    });
            }

            return shallow;
        }

        // The other features whose S-101 portrayal raises the SafetyContour
        // alert (#1127): floating docks, hulks, pontoons, shoreline
        // constructions, unsurveyed areas, and land charted as points or
        // curves. The track must not pass them, so each is its own crossing
        // or corridor finding: an area as the shallow areas are, a point or
        // curve on the track when it's within the track clearance of it.
        // Structures near the departure and arrival are grouped later
        // (FindingList.GroupBerthStructures).
        private void CheckSafetyContourFeatures(IReadOnlyList<RouteChartFeature> features)
        {
            foreach (var feature in features)
            {
                if (feature.Kind != RouteChartFeatureKind.Alerted
                    || !feature.Alerts.Any(a => a.Alert == RouteFindingAlert.SafetyContour))
                {
                    continue;
                }

                _cancellationToken.ThrowIfCancellationRequested();
                var structure = IsStructure(feature.FeatureType);
                SafetyContourFeatureDetails Details(bool cut) => new()
                {
                    FeatureType = feature.FeatureType,
                    IsStructure = structure,
                    IsBerth = structure && IsBerth(feature),
                    CutByTrack = cut,
                };

                if (feature.Surfaces.Count > 0)
                {
                    CheckAreas([feature], RouteChartFeatureKind.Alerted, RouteFindingCodes.CrossesSafetyContour, RouteFindingCodes.SafetyContourInCorridor, (_, crosses) => Details(crosses));
                    continue;
                }

                var (projection, position) = Nearest(feature);
                var offset = Math.Abs(projection.Offset);
                if (offset > (projection.Offset > 0 ? _port : _starboard) || !InBand(_cellIndex[feature.Cell], Band(position)))
                {
                    continue;
                }

                _findings.Add(
                    offset <= _trackClearance ? RouteFindingCodes.CrossesSafetyContour : RouteFindingCodes.SafetyContourInCorridor,
                    _legIndex,
                    projection.Distance,
                    RouteFindingLocation.Point(position, projection.Distance),
                    feature,
                    Details(offset <= CutToleranceMeters));
            }
        }

        // A point or curve this close to the track line is cut by it; a curve
        // the track intersects is at 0.
        private const double CutToleranceMeters = 1;

        // Anything but water (an unsurveyed area) and land is a structure
        // that stands in the water (#1548).
        private static bool IsStructure(string featureType) =>
            SkinOfTheEarth.Classify(featureType) == SkinOfTheEarthClass.None
            && featureType is not (SkinOfTheEarth.Coastline or "LandRegion" or "LandElevation");

        // A structure a vessel lies against at a berth (#1548): a pontoon, a
        // floating dock, or a shoreline construction that is a pier, wharf,
        // landing steps or fender. Breakwaters, moles, groynes, training and
        // sea walls guard a harbour rather than berth in it, and a ruined
        // structure or one that is under water, covers and uncovers or is
        // awash is a hazard: the track must not cut those even at the berth.
        private static bool IsBerth(RouteChartFeature feature)
        {
            if (feature.Condition == RuinedCondition
                || feature.WaterLevelEffect is AlwaysUnderWater or CoversAndUncovers or Awash)
            {
                return false;
            }

            return feature.FeatureType switch
            {
                "Pontoon" or "FloatingDock" => true,
                "ShorelineConstruction" => feature.ShorelineConstructionCategory is { } category && BerthCategories.Contains(category),
                _ => false,
            };
        }

        // categoryOfShorelineConstruction (S-57 CATSLC): 4 pier (jetty), 5
        // promenade pier, 6 wharf (quay), 11 landing steps, 14 fender, 15
        // solid face wharf, 16 open face wharf.
        private static readonly HashSet<int> BerthCategories = [4, 5, 6, 11, 14, 15, 16];
        private const int RuinedCondition = 2;
        private const int AlwaysUnderWater = 3;
        private const int CoversAndUncovers = 4;
        private const int Awash = 5;

        // Soundings no deeper than the safety contour inside the cross-track
        // limits, from the finest cell where they are: the soundings the
        // S-101 portrayal's SOUNDG03 raises NavHazard for. A sounding inside
        // an area already shallower than the safety contour adds nothing to
        // that area's finding, so only soundings in deeper water count.
        // Soundings closer together along the route than
        // ShoalMergeGapMeters make one finding, which notes when its least
        // depth is also shallower than the safety depth.
        private void CheckSoundings(IReadOnlyList<RouteChartFeature> features, LegDepths depths, List<RouteChartFeature> shallow)
        {
            var contour = depths.SafetyContourMeters;
            var safetyDepth = depths.SafetyDepthMeters;
            var hits = new List<(double Distance, RouteChartFeature Feature)>();
            foreach (var feature in features)
            {
                if (feature.Kind != RouteChartFeatureKind.Sounding || feature.Points.Count == 0
                    || feature.DepthMeters is not { } depth || !(depth <= contour))
                {
                    continue;
                }

                var position = feature.Points[0];
                var projection = Project(position);
                if (!InsideLimits(projection.Offset) || !InBand(_cellIndex[feature.Cell], Band(position)) || InShallowArea(position, shallow))
                {
                    continue;
                }

                hits.Add((projection.Distance, feature));
            }

            hits.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            foreach (var group in Groups(hits, h => h.Distance, _run.Options.ShoalMergeGapMeters))
            {
                var start = group[0].Distance;
                var end = group[^1].Distance;
                var least = group.MinBy(h => h.Feature.DepthMeters!.Value).Feature;
                var leastDepth = least.DepthMeters!.Value;
                _findings.Add(RouteFindingCodes.SoundingsBelowSafetyContour, _legIndex, start,
                    group.Count == 1 ? RouteFindingLocation.Point(least.Points[0], start) : Location(start, end),
                    least,
                    new ShoalDetails
                    {
                        LeastDepth = Depth.FromMetres(leastDepth),
                        ThresholdKind = RouteFindingThreshold.SafetyContour,
                        Threshold = Depth.FromMetres(contour),
                        SoundingCount = group.Count,
                        BelowSafetyDepth = leastDepth < safetyDepth ? Depth.FromMetres(safetyDepth) : null,
                    });
            }
        }

        private bool InShallowArea(GeoPosition position, List<RouteChartFeature> shallow)
        {
            IReadOnlyList<int>? band = null;
            foreach (var area in shallow)
            {
                if (GeoGeometry.Contains(area.Surfaces, position) && InBand(_cellIndex[area.Cell], band ??= Band(position)))
                {
                    return true;
                }
            }

            return false;
        }

        // S-102 cells shallower than the safety contour, sampled the way the
        // passage check (#900) samples them: at half the finest grid cell
        // along the track, and across the corridor at the same spacing, so
        // no cell the corridor covers is stepped over. Samples on the track
        // make crossings (MUST REVIEW); samples only off it make corridor
        // findings (CHECK). Shoal samples closer together along the route
        // than ShoalMergeGapMeters make one finding. Chunks of the leg that
        // no S-102 surface overlaps aren't sampled.
        private void CheckBathymetry(LegDepths depths)
        {
            if (_run.Bathymetry is not { } bathymetry
                || bathymetry.FinestGridSpacingMeters(_extent) is not { } grid
                || !(grid > 0))
            {
                return;
            }

            var contour = depths.SafetyContourMeters;
            var options = _run.Options;
            var length = _stations[^1].Distance - _stations[0].Distance;
            var step = Math.Max(grid / 2, length / Math.Max(1, options.MaxStationsPerLeg));
            var across = Math.Clamp((int)Math.Ceiling((_port + _starboard) / step), 1, MaxSamplesAcross);
            var onTrack = new List<(double Distance, ChartedDepth Depth)>();
            var offTrack = new List<(double Distance, ChartedDepth Depth)>();
            var covered = new bool?[_chunks.Length];
            for (var k = 0; k < _stations.Count - 1; k++)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                var chunk = k / ChunkSize;
                var box = _chunks[chunk];
                covered[chunk] ??= bathymetry.FinestGridSpacingMeters(box) is not null;
                if (covered[chunk] != true)
                {
                    continue;
                }

                var a = _stations[k];
                var b = _stations[k + 1];
                var n = Math.Max(1, (int)Math.Ceiling((b.Distance - a.Distance) / step));
                for (var t = k == 0 ? 0 : 1; t <= n; t++)
                {
                    var u = (double)t / n;
                    var distance = Lerp(a.Distance, b.Distance, u);
                    var centre = Lerp(a.Centre, b.Centre, u);
                    if (Shoal(bathymetry, centre, contour) is { } depth)
                    {
                        onTrack.Add((distance, depth));
                        continue;
                    }

                    // From the port limit to the starboard limit.
                    var port = _port > 0 ? Lerp(a.Port, b.Port, u) : centre;
                    var starboard = _starboard > 0 ? Lerp(a.Starboard, b.Starboard, u) : centre;
                    ChartedDepth? shoalest = null;
                    for (var c = 0; c <= across; c++)
                    {
                        var f = (double)c / across;
                        if (Shoal(bathymetry, Lerp(port, starboard, f), contour) is { } d && (shoalest is null || d.DepthMeters < shoalest.DepthMeters))
                        {
                            shoalest = d;
                        }
                    }

                    if (shoalest is not null)
                    {
                        offTrack.Add((distance, shoalest));
                    }
                }
            }

            var gap = Math.Max(options.ShoalMergeGapMeters, 2 * step);
            var crossings = new List<(double Start, double End)>();
            foreach (var group in Groups(onTrack, h => h.Distance, gap))
            {
                var (start, end) = SampleSpan(group[0].Distance, group[^1].Distance, step);
                crossings.Add((start, end));
                AddBathymetry(RouteFindingCodes.CrossesS102Shoal, start, end, group, contour);
            }

            // Off-track shoals next to a crossing are the same shoal seen from the limits.
            offTrack.RemoveAll(h => crossings.Any(c => h.Distance >= c.Start - gap && h.Distance <= c.End + gap));
            foreach (var group in Groups(offTrack, h => h.Distance, gap))
            {
                var (start, end) = SampleSpan(group[0].Distance, group[^1].Distance, step);
                AddBathymetry(RouteFindingCodes.S102ShoalInCorridor, start, end, group, contour);
            }
        }

        private void AddBathymetry(RouteFindingCode code, double start, double end, List<(double Distance, ChartedDepth Depth)> samples, double contour)
        {
            var least = samples.MinBy(s => s.Depth.DepthMeters).Depth;
            _findings.Add(code, _legIndex, start, Location(start, end), feature: null, new ShoalDetails
            {
                LeastDepth = Depth.FromMetres(least.DepthMeters),
                ThresholdKind = RouteFindingThreshold.SafetyContour,
                Threshold = Depth.FromMetres(contour),
                Uncertainty = least.UncertaintyMeters is { } uncertainty ? Depth.FromMetres(uncertainty) : null,
                DatasetId = least.DatasetId,
                Cell = least.Reference,
            });
        }

        // A sample stands for half a step either side of it, within the leg.
        private (double Start, double End) SampleSpan(double first, double last, double step) =>
            (Math.Max(_stations[0].Distance, first - step / 2), Math.Min(_stations[^1].Distance, last + step / 2));

        private static ChartedDepth? Shoal(IChartedDepthSource bathymetry, GeoPosition position, double contour) =>
            bathymetry.SampleBathymetry(position) is { } depth && depth.DepthMeters < contour
                ? depth
                : null;

        // Runs of items, in order, whose keys are no more than gap apart.
        private static IEnumerable<List<T>> Groups<T>(List<T> items, Func<T, double> key, double gap)
        {
            List<T>? group = null;
            foreach (var item in items)
            {
                if (group is not null && key(item) - key(group[^1]) > gap)
                {
                    yield return group;
                    group = null;
                }

                (group ??= new List<T>()).Add(item);
            }

            if (group is not null)
            {
                yield return group;
            }
        }
    }

    // How many samples the S-102 check takes across a corridor at most.
    private const int MaxSamplesAcross = 64;
}
