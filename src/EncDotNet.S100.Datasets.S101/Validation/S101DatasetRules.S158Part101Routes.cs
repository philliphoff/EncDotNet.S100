using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Validation;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using NetTopologySuite.Index.Strtree;

namespace EncDotNet.S100.Datasets.S101.Validation;

// S-158:101 Ed 1.1.0 Error checks on tracks and routeing measures (S-101
// DCEG §15), issue #1826.
public static partial class S101DatasetRules
{
    // S-101 DCEG §15.4: categoryOfNavigationLine 3, leading line bearing a
    // recommended track.
    private const string LeadingLine = "3";

    // The feature types a RecommendedTrack can't cross whatever their water
    // level effect, when they are curves or surfaces (S-158:101 check 101_1288).
    private static readonly HashSet<string> TrackBarriers = new(StringComparer.Ordinal) { "LandArea", "Pontoon", "Hulk", "FloatingDock" };

    // ── S-101 DCEG §15.4–§15.6: navigation lines, tracks, range systems ─

    /// <summary>
    /// <c>S158-101-101_1280</c> (Error; S-101 DCEG §15.4.1, §15.5.1): a
    /// NavigationLine that shares its geometry with a RecommendedTrack has
    /// the track's orientation or its reciprocal.
    /// </summary>
    public static IValidationRule<S101DatasetView> NavigationLineAndTrackOrientationAgree { get; } = Check(
        "101_1280", "A navigation line and the recommended track it shares geometry with agree in orientation",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var tracks = Curves(index, view.OfType("RecommendedTrack")).Where(t => Orientation(t.Feature) is not null).ToList();
            if (tracks.Count == 0) return [];
            var findings = new List<ValidationFinding>();
            foreach (var (line, lineGeometry) in Curves(index, view.OfType("NavigationLine")))
            {
                if (Orientation(line) is not { } lineOrientation) continue;
                foreach (var (track, trackGeometry) in tracks)
                {
                    if (Orientation(track) is not { } trackOrientation || !Coincident(index, line, lineGeometry, track, trackGeometry)) continue;
                    if (Math.Min(AngleBetween(lineOrientation, trackOrientation), AngleBetween(lineOrientation + 180, trackOrientation)) <= OrientationSlack) continue;
                    findings.Add(rule.Finding(view, line,
                        $"{Describe(line)} has orientation {Degrees(lineOrientation)}, neither the {Degrees(trackOrientation)} of {Describe(track)} it shares geometry with nor its reciprocal."));
                    break;
                }
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1281</c> (Error; S-101 DCEG §15.4.1, §15.5.1): a
    /// NavigationLine that is a leading line bearing a recommended track
    /// (<c>categoryOfNavigationLine</c> 3) shares its geometry with a
    /// RecommendedTrack based on fixed marks (<c>basedOnFixedMarks</c> true).
    /// </summary>
    public static IValidationRule<S101DatasetView> LeadingLineHasTrack { get; } = Check(
        "101_1281", "A leading line bearing a recommended track shares geometry with a track based on fixed marks",
        (view, rule) => WithoutCoincident(view, rule,
            "NavigationLine", f => Values(f, "categoryOfNavigationLine").Contains(LeadingLine),
            "RecommendedTrack", BasedOnFixedMarks,
            "is a leading line bearing a recommended track (categoryOfNavigationLine 3) but shares no geometry with a RecommendedTrack based on fixed marks"));

    /// <summary>
    /// <c>S158-101-101_1282</c> (Error; S-101 DCEG §15.4.1, §15.5.1): a
    /// RecommendedTrack based on fixed marks (<c>basedOnFixedMarks</c> true)
    /// shares its geometry with a NavigationLine that is a leading line
    /// bearing a recommended track (<c>categoryOfNavigationLine</c> 3).
    /// </summary>
    /// <remarks>
    /// S-158:101 words this check with the S-57 <c>categoryOfRecommendedTrack</c>
    /// 1; S-101 records it as the Boolean <c>basedOnFixedMarks</c>.
    /// </remarks>
    public static IValidationRule<S101DatasetView> FixedMarksTrackHasLeadingLine { get; } = Check(
        "101_1282", "A recommended track based on fixed marks shares geometry with a leading line",
        (view, rule) => WithoutCoincident(view, rule,
            "RecommendedTrack", BasedOnFixedMarks,
            "NavigationLine", f => Values(f, "categoryOfNavigationLine").Contains(LeadingLine),
            "is based on fixed marks but shares no geometry with a NavigationLine with categoryOfNavigationLine 3"));

    /// <summary>
    /// <c>S158-101-101_1285</c> (Error; S-101 DCEG §15.4, §15.5): a
    /// NavigationLine, and a RecommendedTrack based on fixed marks, is a
    /// straight line: its vertices lie on the line between its ends drawn
    /// straight in latitude and longitude, on the rhumb line or on the
    /// geodesic, within two dataset units or a thousandth of the line's
    /// length, whichever is more.
    /// </summary>
    /// <remarks>
    /// Producers draw these lines straight in their own projection, so a
    /// vertex of a line kilometres long sits up to a metre off the rhumb line
    /// and the geodesic. A thousandth of the length (a bend of about 0.1° at a
    /// vertex in the middle) passes those and still finds a line with a
    /// kink.
    /// </remarks>
    public static IValidationRule<S101DatasetView> TrackAndLineStraight { get; } = Check(
        "101_1285", "A navigation line or a track based on fixed marks is straight",
        (view, rule) =>
        {
            var cmf = S101SpatialGeometry.EffectiveCmf(view.Raw.StructureInfo);
            var findings = new List<ValidationFinding>();
            foreach (var f in view.OfType("NavigationLine").Concat(view.OfType("RecommendedTrack").Where(BasedOnFixedMarks)))
            {
                if (S101ValidationIndex.PrimitiveOf(f) != S101Primitive.Curve) continue;
                var path = new List<(int Y, int X)>();
                foreach (var sa in f.SpatialAssociations)
                    S101SpatialGeometry.AppendCurvePath(view.Raw, sa.RecordName, sa.RecordId, sa.Orientation == 2, path);
                if (path.Count < 3 || path[0] == path[^1]) continue;
                if (OffEncodedLine(path) <= 2 * S101ValidationIndex.Tolerance) continue;
                var positions = path.Select(p => S101SpatialGeometry.ToGeoPosition(p, cmf)).ToArray();
                var (north, east) = Wgs84Geodesy.MetresPerDegree(positions[0].Latitude);
                var length = Wgs84Geodesy.GeodesicDistanceMetres(positions[0], positions[^1]);
                var slack = Math.Max(2 * S101ValidationIndex.Tolerance * Math.Max(north / cmf.CmfY, east / cmf.CmfX), length / 1000);
                var rhumb = OffLine(positions, rhumb: true);
                if (rhumb <= slack) continue;
                var geodesic = OffLine(positions, rhumb: false);
                if (geodesic <= slack) continue;
                findings.Add(rule.Finding(view, f,
                    $"{Describe(f)} isn't straight: a vertex is {Math.Min(rhumb, geodesic).ToString("0.##", CultureInfo.InvariantCulture)} m off the {length.ToString("0", CultureInfo.InvariantCulture)} m line between its ends."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1288</c> (Error; S-101 DCEG §15.5): a RecommendedTrack
    /// doesn't cross land or anything that dries: a LandArea, Pontoon, Hulk
    /// or FloatingDock curve or surface, or any feature that is partly
    /// submerged at high water or always dry (<c>waterLevelEffect</c> 1 or
    /// 2). A track may end on a surface's edge.
    /// </summary>
    public static IValidationRule<S101DatasetView> TrackAvoidsLand { get; } = Check(
        "101_1288", "A recommended track doesn't cross land or features that dry",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var tracks = Curves(index, view.OfType("RecommendedTrack")).ToList();
            if (tracks.Count == 0) return [];
            var barriers = new STRtree<(S101FeatureView Feature, Geometry Geometry)>();
            var any = false;
            foreach (var f in view.Features)
            {
                if (f.FeatureTypeAcronym is not { } type || type == "RecommendedTrack") continue;
                var primitive = S101ValidationIndex.PrimitiveOf(f);
                var barrier = (TrackBarriers.Contains(type) && primitive is S101Primitive.Curve or S101Primitive.Surface)
                    || S101ValidationIndex.Number(f, "waterLevelEffect") is 1 or 2;
                if (!barrier || index.Geometry(f) is not { IsEmpty: false } g) continue;
                barriers.Insert(g.EnvelopeInternal, (f, g));
                any = true;
            }
            if (!any) return [];
            var findings = new List<ValidationFinding>();
            foreach (var (track, line) in tracks)
            {
                foreach (var (barrier, g) in barriers.Query(line.EnvelopeInternal).OrderBy(b => b.Feature.Raw.RecordId))
                {
                    if (!line.Intersects(g)) continue;
                    if (g.Dimension == Dimension.Surface && !S101ValidationIndex.Interior(g).Intersects(line)) continue;
                    findings.Add(rule.Finding(view, track, $"{Describe(track)} crosses {Describe(barrier)}, over which navigation isn't possible."));
                    break;
                }
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1290</c> (Error; S-101 DCEG §15.4.2, §15.6.1): a
    /// NavigationLine that marks a measured distance (<c>measuredDistance</c>
    /// present) is a component of a RangeSystem through a
    /// RangeSystemAggregation.
    /// </summary>
    /// <remarks>
    /// S-158:101 asks that the whole measured distance, beacons and transit
    /// lines, be grouped. The beacons can't be told apart from other marks
    /// without the group, so this checks the transit lines only.
    /// </remarks>
    public static IValidationRule<S101DatasetView> MeasuredDistanceInRangeSystem { get; } = Check(
        "101_1290", "A measured-distance transit line is part of a range system",
        (view, rule) =>
        {
            var lines = view.OfType("NavigationLine").Where(f => S101ValidationIndex.Attribute(f, "measuredDistance").Present).ToList();
            if (lines.Count == 0) return [];
            var grouped = S101ValidationIndex.For(view).Associated("RangeSystemAggregation", "theCollection")
                .Where(p => p.First.FeatureTypeAcronym == "RangeSystem")
                .Select(p => p.Second.Raw.RecordId)
                .ToHashSet();
            return lines
                .Where(f => !grouped.Contains(f.Raw.RecordId))
                .Select(f => rule.Finding(view, f, $"{Describe(f)} marks a measured distance but isn't part of a RangeSystem through a RangeSystemAggregation."));
        });

    // ── S-101 DCEG §15.7–§15.14: fairways and deep water routes ─────────

    /// <summary>
    /// <c>S158-101-101_1291</c> (Error; S-101 DCEG §15.7.1): a Fairway that
    /// is part of a FairwaySystem has no <c>maximumPermittedDraught</c>; the
    /// system carries it.
    /// </summary>
    public static IValidationRule<S101DatasetView> FairwayInSystemHasNoDraught { get; } = Check(
        "101_1291", "A fairway in a fairway system leaves the maximum permitted draught to the system",
        (view, rule) => S101ValidationIndex.For(view).Associated("FairwayAggregation", "theCollection")
            .Where(p => p.First.FeatureTypeAcronym == "FairwaySystem" && p.Second.FeatureTypeAcronym == "Fairway"
                && S101ValidationIndex.Attribute(p.Second, "maximumPermittedDraught").Present)
            .DistinctBy(p => p.Second.Raw.RecordId)
            .Select(p => rule.Finding(view, p.Second,
                $"{Describe(p.Second)} is part of {Describe(p.First)} and has a maximumPermittedDraught; give it on the FairwaySystem.")));

    /// <summary>
    /// <c>S158-101-101_1292</c> (Error; S-101 DCEG §15.8.1): a FairwaySystem
    /// aggregates at least two Fairway features through a FairwayAggregation.
    /// </summary>
    public static IValidationRule<S101DatasetView> FairwaySystemHasTwoFairways { get; } = Check(
        "101_1292", "A fairway system aggregates at least two fairways",
        (view, rule) =>
        {
            var systems = view.OfType("FairwaySystem").ToList();
            if (systems.Count == 0) return [];
            var fairways = S101ValidationIndex.For(view).Associated("FairwayAggregation", "theCollection")
                .Where(p => p.Second.FeatureTypeAcronym == "Fairway")
                .GroupBy(p => p.First.Raw.RecordId)
                .ToDictionary(g => g.Key, g => g.Select(p => p.Second.Raw.RecordId).Distinct().Count());
            return systems
                .Select(s => (System: s, Count: fairways.GetValueOrDefault(s.Raw.RecordId)))
                .Where(s => s.Count < 2)
                .Select(s => rule.Finding(view, s.System, $"{Describe(s.System)} aggregates {s.Count} Fairway feature{(s.Count == 1 ? string.Empty : "s")}; a FairwaySystem has at least two."));
        });

    /// <summary>
    /// <c>S158-101-101_1298</c> (Error; S-101 DCEG §15.14.1): a
    /// DeepWaterRoutePart is covered by DepthArea and DredgedArea features.
    /// </summary>
    public static IValidationRule<S101DatasetView> DeepWaterRouteInSurveyedWater { get; } = Check(
        "101_1298", "A deep water route part lies on depth and dredged areas",
        (view, rule) => NotInWater(view, rule, ["DeepWaterRoutePart"], ["DepthArea", "DredgedArea"], _ => true));

    // ── S-101 DCEG §15.19–§15.22: traffic separation schemes ───────────

    /// <summary>
    /// <c>S158-101-101_1300</c> (Error; S-101 DCEG §15.19.1): a
    /// SeparationZoneOrLine separates routeing measures. The features whose
    /// edges it shares are one TrafficSeparationSchemeRoundabout and nothing
    /// else, two or more TrafficSeparationSchemeLanePart features, two or
    /// more DeepWaterRoutePart features, or a pair of a
    /// TrafficSeparationSchemeLanePart and an InshoreTrafficZone, a
    /// TrafficSeparationSchemeRoundabout and a DeepWaterRoutePart, or a
    /// TrafficSeparationSchemeRoundabout and an InshoreTrafficZone.
    /// </summary>
    public static IValidationRule<S101DatasetView> SeparationSeparatesRouteing { get; } = Check(
        "101_1300", "A separation zone or line separates routeing measures",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var separations = Located(index, view.OfType("SeparationZoneOrLine")).ToList();
            if (separations.Count == 0) return [];
            var neighbours = Located(index, new[] { Roundabout, LanePart, DeepWaterPart, InshoreZone }.SelectMany(view.OfType)).ToList();
            var findings = new List<ValidationFinding>();
            foreach (var (separation, g) in separations)
            {
                var touching = neighbours.Where(n => Coincident(index, separation, g, n.Feature, n.Geometry)).Select(n => n.Feature.FeatureTypeAcronym).ToList();
                int roundabouts = touching.Count(t => t == Roundabout), lanes = touching.Count(t => t == LanePart),
                    deepWater = touching.Count(t => t == DeepWaterPart), inshore = touching.Count(t => t == InshoreZone);
                var separates = (roundabouts == 1 && touching.Count == 1)
                    || lanes >= 2 || deepWater >= 2
                    || (lanes >= 1 && inshore >= 1)
                    || (roundabouts >= 1 && (deepWater >= 1 || inshore >= 1));
                if (separates) continue;
                var found = touching.Count == 0
                    ? "shares no edge with a routeing measure"
                    : $"shares edges only with {string.Join(", ", touching.GroupBy(t => t).OrderBy(t => t.Key, StringComparer.Ordinal).Select(t => $"{t.Count()} {t.Key}"))}";
                findings.Add(rule.Finding(view, separation, $"{Describe(separation)} {found}, so it separates no traffic."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1301</c> (Error; S-101 DCEG §15.20.1): a
    /// TrafficSeparationSchemeBoundary lies on the outer limit of a
    /// TrafficSeparationSchemeRoundabout or TrafficSeparationSchemeLanePart.
    /// </summary>
    public static IValidationRule<S101DatasetView> TssBoundaryOnScheme { get; } = Check(
        "101_1301", "A traffic separation scheme boundary lies on the limit of the scheme",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var boundaries = Located(index, view.OfType("TrafficSeparationSchemeBoundary")).ToList();
            if (boundaries.Count == 0) return [];
            var scheme = Located(index, new[] { Roundabout, LanePart }.SelectMany(view.OfType)).ToList();
            return boundaries
                .Where(b => !scheme.Any(s => Coincident(index, b.Feature, b.Geometry, s.Feature, s.Geometry)))
                .Select(b => rule.Finding(view, b.Feature,
                    $"{Describe(b.Feature)} doesn't lie on the limit of a TrafficSeparationSchemeRoundabout or TrafficSeparationSchemeLanePart."));
        });

    /// <summary>
    /// <c>S158-101-101_1302</c> (Error; S-101 DCEG §15.20.1): a
    /// TrafficSeparationSchemeBoundary isn't on the limit between a
    /// SeparationZoneOrLine and a TrafficSeparationSchemeRoundabout,
    /// TrafficSeparationSchemeLanePart or InshoreTrafficZone; that limit
    /// belongs to the separation zone.
    /// </summary>
    public static IValidationRule<S101DatasetView> TssBoundaryNotOnSeparation { get; } = Check(
        "101_1302", "A traffic separation scheme boundary isn't on a separation zone's limit",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var boundaries = Located(index, view.OfType("TrafficSeparationSchemeBoundary")).ToList();
            if (boundaries.Count == 0) return [];
            var separations = Located(index, view.OfType("SeparationZoneOrLine")).ToList();
            var routeing = Located(index, new[] { Roundabout, LanePart, InshoreZone }.SelectMany(view.OfType)).ToList();
            var findings = new List<ValidationFinding>();
            foreach (var b in boundaries)
            {
                var pair = (from s in separations
                            where Coincident(index, b.Feature, b.Geometry, s.Feature, s.Geometry)
                            from r in routeing
                            where Coincident(index, b.Feature, b.Geometry, r.Feature, r.Geometry) && CoincidentWithBoth(index, b, s, r)
                            select (Separation: s.Feature, Other: r.Feature)).FirstOrDefault();
                if (pair.Separation is null) continue;
                findings.Add(rule.Finding(view, b.Feature,
                    $"{Describe(b.Feature)} lies on the limit between {Describe(pair.Separation)} and {Describe(pair.Other)}; a scheme boundary is only the outer limit."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1303</c> (Error; S-101 DCEG §15.21.1): a
    /// TrafficSeparationSchemeCrossing shares edges with four or more
    /// TrafficSeparationSchemeLanePart or TwoWayRoutePart features.
    /// </summary>
    public static IValidationRule<S101DatasetView> TssCrossingOfFourLanes { get; } = Check(
        "101_1303", "A traffic separation scheme crossing meets four or more lanes",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var crossings = Located(index, view.OfType("TrafficSeparationSchemeCrossing")).ToList();
            if (crossings.Count == 0) return [];
            var lanes = Located(index, new[] { LanePart, "TwoWayRoutePart" }.SelectMany(view.OfType)).ToList();
            var findings = new List<ValidationFinding>();
            foreach (var (crossing, g) in crossings)
            {
                var count = lanes.Count(l => Coincident(index, crossing, g, l.Feature, l.Geometry));
                if (count < 4)
                    findings.Add(rule.Finding(view, crossing, $"{Describe(crossing)} meets {count} lane part{(count == 1 ? string.Empty : "s")}; a crossing meets four or more."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1304</c> (Error; S-101 DCEG §15.21.1): a
    /// TrafficSeparationSchemeCrossing doesn't overlap, contain or lie in a
    /// SeparationZoneOrLine.
    /// </summary>
    public static IValidationRule<S101DatasetView> TssCrossingClearOfSeparation { get; } = Check(
        "101_1304", "A traffic separation scheme crossing doesn't overlap a separation zone or line",
        (view, rule) => OverlapsAny(view, rule, "TrafficSeparationSchemeCrossing", "SeparationZoneOrLine"));

    /// <summary>
    /// <c>S158-101-101_1305</c> (Error; S-101 DCEG §15.22.1): a
    /// TrafficSeparationSchemeRoundabout doesn't overlap, contain or lie in a
    /// SeparationZoneOrLine.
    /// </summary>
    public static IValidationRule<S101DatasetView> TssRoundaboutClearOfSeparation { get; } = Check(
        "101_1305", "A traffic separation scheme roundabout doesn't overlap a separation zone or line",
        (view, rule) => OverlapsAny(view, rule, "TrafficSeparationSchemeRoundabout", "SeparationZoneOrLine"));

    /// <summary>The Error rules on tracks and routeing measures, in check-id order.</summary>
    private static IValidationRule<S101DatasetView>[] S158Part101RouteErrorRules =>
    [
        NavigationLineAndTrackOrientationAgree,
        LeadingLineHasTrack,
        FixedMarksTrackHasLeadingLine,
        TrackAndLineStraight,
        TrackAvoidsLand,
        MeasuredDistanceInRangeSystem,
        FairwayInSystemHasNoDraught,
        FairwaySystemHasTwoFairways,
        DeepWaterRouteInSurveyedWater,
        SeparationSeparatesRouteing,
        TssBoundaryOnScheme,
        TssBoundaryNotOnSeparation,
        TssCrossingOfFourLanes,
        TssCrossingClearOfSeparation,
        TssRoundaboutClearOfSeparation,
    ];

    // ── Helpers ─────────────────────────────────────────────────────────

    private const string Roundabout = "TrafficSeparationSchemeRoundabout";
    private const string LanePart = "TrafficSeparationSchemeLanePart";
    private const string DeepWaterPart = "DeepWaterRoutePart";
    private const string InshoreZone = "InshoreTrafficZone";

    // Orientations are given to a tenth of a degree (S-101 DCEG §2.4.4); allow
    // for rounding when comparing two of them.
    private const double OrientationSlack = 0.05;

    private static bool BasedOnFixedMarks(S101FeatureView f) => IsTrue(S101ValidationIndex.Attribute(f, "basedOnFixedMarks").Value);

    private static string Degrees(double value) => $"{value.ToString("0.#", CultureInfo.InvariantCulture)}°";

    /// <summary>The features of <paramref name="features"/> that have a geometry, with it.</summary>
    private static IEnumerable<(S101FeatureView Feature, Geometry Geometry)> Located(S101ValidationIndex index, IEnumerable<S101FeatureView> features)
    {
        foreach (var f in features)
        {
            if (index.Geometry(f) is { IsEmpty: false } g) yield return (f, g);
        }
    }

    /// <summary>The curve features of <paramref name="features"/>, with their lines.</summary>
    private static IEnumerable<(S101FeatureView Feature, Geometry Geometry)> Curves(S101ValidationIndex index, IEnumerable<S101FeatureView> features)
        => Located(index, features.Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Curve));

    // The length of line work two features must share, in dataset units, to
    // count as coincident without a common curve segment. Two lines that
    // cross share 2/sin(angle) units within the tolerance of each other, so
    // this ignores crossings at more than about 6°.
    private const double CoincidentLength = 20 * S101ValidationIndex.Tolerance;

    /// <summary>
    /// Whether two features share geometry: they use a common curve segment,
    /// or more than <see cref="CoincidentLength"/> of the line work of one (a
    /// curve, or a surface's boundary) lies within the tolerance of the
    /// other's.
    /// </summary>
    private static bool Coincident(S101ValidationIndex index, S101FeatureView a, Geometry ga, S101FeatureView b, Geometry gb)
    {
        if (ReferenceEquals(a, b) || !Grow(ga.EnvelopeInternal).Intersects(gb.EnvelopeInternal)) return false;
        var curves = index.Segments(b).Select(s => s.Curve).ToHashSet();
        if (index.Segments(a).Any(s => curves.Contains(s.Curve))) return true;
        return Linework(ga).Intersection(Linework(gb).Buffer(S101ValidationIndex.Tolerance)).Length > CoincidentLength;
    }

    /// <summary>
    /// Whether some stretch of <paramref name="a"/> is shared with both
    /// <paramref name="b"/> and <paramref name="c"/>: a curve segment all
    /// three use, or more than <see cref="CoincidentLength"/> of
    /// <paramref name="a"/> within the tolerance of both.
    /// </summary>
    private static bool CoincidentWithBoth(
        S101ValidationIndex index, (S101FeatureView Feature, Geometry Geometry) a,
        (S101FeatureView Feature, Geometry Geometry) b, (S101FeatureView Feature, Geometry Geometry) c)
    {
        var inB = index.Segments(b.Feature).Select(s => s.Curve).ToHashSet();
        var inC = index.Segments(c.Feature).Select(s => s.Curve).ToHashSet();
        if (index.Segments(a.Feature).Any(s => inB.Contains(s.Curve) && inC.Contains(s.Curve))) return true;
        var shared = Linework(a.Geometry)
            .Intersection(Linework(b.Geometry).Buffer(S101ValidationIndex.Tolerance))
            .Intersection(Linework(c.Geometry).Buffer(S101ValidationIndex.Tolerance));
        return shared.Length > CoincidentLength;
    }

    private static Geometry Linework(Geometry g) => g.Dimension == Dimension.Surface ? g.Boundary : g;

    /// <summary>
    /// One finding for each <paramref name="type"/> feature that
    /// <paramref name="select"/> accepts and that shares no geometry with an
    /// <paramref name="otherType"/> feature that <paramref name="otherSelect"/>
    /// accepts.
    /// </summary>
    private static IEnumerable<ValidationFinding> WithoutCoincident(
        S101DatasetView view, S158CheckRule rule,
        string type, Func<S101FeatureView, bool> select,
        string otherType, Func<S101FeatureView, bool> otherSelect,
        string problem)
    {
        var index = S101ValidationIndex.For(view);
        var candidates = Curves(index, view.OfType(type).Where(select)).ToList();
        if (candidates.Count == 0) return [];
        var others = Curves(index, view.OfType(otherType).Where(otherSelect)).ToList();
        return candidates
            .Where(c => !others.Any(o => Coincident(index, c.Feature, c.Geometry, o.Feature, o.Geometry)))
            .Select(c => rule.Finding(view, c.Feature, $"{Describe(c.Feature)} {problem}."));
    }

    /// <summary>
    /// The largest distance in dataset units of a vertex of
    /// <paramref name="path"/> from the straight segment between its ends in
    /// encoded coordinates.
    /// </summary>
    private static double OffEncodedLine(List<(int Y, int X)> path)
    {
        var segment = new LineSegment(path[0].X, path[0].Y, path[^1].X, path[^1].Y);
        var worst = 0.0;
        for (int i = 1; i < path.Count - 1; i++)
            worst = Math.Max(worst, segment.Distance(new Coordinate(path[i].X, path[i].Y)));
        return worst;
    }

    /// <summary>
    /// The largest distance in metres of a vertex of <paramref name="positions"/>
    /// from the rhumb line (<paramref name="rhumb"/>) or the geodesic between
    /// its ends.
    /// </summary>
    private static double OffLine(GeoPosition[] positions, bool rhumb)
    {
        var start = positions[0];
        var end = positions[^1];
        var bearing = rhumb ? Wgs84Geodesy.RhumbBearingDegrees(start, end) : Wgs84Geodesy.GeodesicInitialBearingDegrees(start, end);
        var worst = 0.0;
        for (int i = 1; i < positions.Length - 1; i++)
        {
            var distance = rhumb ? Wgs84Geodesy.RhumbDistanceMetres(start, positions[i]) : Wgs84Geodesy.GeodesicDistanceMetres(start, positions[i]);
            if (distance == 0) continue;
            var toVertex = rhumb ? Wgs84Geodesy.RhumbBearingDegrees(start, positions[i]) : Wgs84Geodesy.GeodesicInitialBearingDegrees(start, positions[i]);
            var off = AngleBetween(bearing, toVertex);
            // A vertex behind the start, or past the end, is off the segment.
            var across = off >= 90 ? distance : distance * Math.Sin(off * Math.PI / 180);
            worst = Math.Max(worst, across);
        }
        return worst;
    }

    /// <summary>
    /// One finding for each <paramref name="type"/> surface whose interior a
    /// feature of <paramref name="otherType"/> shares: a surface overlapping
    /// it beyond the tolerance, containing it or lying in it, or a curve or
    /// point inside it.
    /// </summary>
    private static IEnumerable<ValidationFinding> OverlapsAny(S101DatasetView view, S158CheckRule rule, string type, string otherType)
    {
        var index = S101ValidationIndex.For(view);
        var areas = Located(index, view.OfType(type).Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface)).ToList();
        if (areas.Count == 0) return [];
        var others = Located(index, view.OfType(otherType)).ToList();
        var findings = new List<ValidationFinding>();
        foreach (var (area, g) in areas)
        {
            var interior = new Lazy<IPreparedGeometry>(() => S101ValidationIndex.Interior(g));
            foreach (var (other, og) in others)
            {
                if (!g.EnvelopeInternal.Intersects(og.EnvelopeInternal)) continue;
                var clash = og.Dimension == Dimension.Surface
                    ? S101ValidationIndex.OverlapBeyondTolerance(g, og)
                    : interior.Value.Intersects(og);
                if (!clash) continue;
                findings.Add(rule.Finding(view, area, $"{Describe(area)} overlaps {Describe(other)}."));
                break;
            }
        }
        return findings;
    }
}
