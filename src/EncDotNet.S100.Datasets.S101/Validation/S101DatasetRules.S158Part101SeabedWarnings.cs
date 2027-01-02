using EncDotNet.S100.Validation;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;

namespace EncDotNet.S100.Datasets.S101.Validation;

// S-158:101 Ed 1.1.0 Warning checks on water turbulence, depths and the
// seabed (S-101 DCEG §10–§12), issue #1826. Features that bound one another
// are found by the curve segments they share.
public static partial class S101DatasetRules
{
    // The features a DredgedArea may share a curve with (S-101 DCEG §11.4.1,
    // check 101_1203).
    private static readonly string[] DredgedAreaCurvePartners = ["Coastline", "ShorelineConstruction", "Lake", "River", "Canal", "DockArea", "LockBasin"];

    // The hazards whose valueOfSounding can be an isolated shallow area's
    // least depth (S-101 DCEG §11.7.3, check 101_1217).
    private static readonly string[] HazardTypes = ["UnderwaterAwashRock", "Wreck", "Obstruction"];

    // The features that end a drying area without a 0 m contour (S-101 DCEG
    // §11.6.1, check 101_1208).
    private static readonly string[] DryingAreaLimits = ["Dam", "Gate", "ShorelineConstruction", "LandArea"];

    // ── S-101 DCEG §10: water turbulence ────────────────────────────────

    /// <summary>
    /// <c>S158-101-101_1194</c> (Warning; S-101 DCEG §10.4.1): a
    /// WaterTurbulence surface lies in DepthArea, DredgedArea or
    /// UnsurveyedArea surfaces.
    /// </summary>
    public static IValidationRule<S101DatasetView> TurbulenceOnWater { get; } = Check(
        "101_1194", "Water turbulence lies in water areas",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var turbulence = Located(index, view.OfType("WaterTurbulence").Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface)).ToList();
            if (turbulence.Count == 0) return [];
            var water = NavigableWater(index, view);
            return turbulence.Where(t => !CoveredByUnion(water, t.Geometry))
                .Select(t => rule.Finding(view, t.Feature, $"{Describe(t.Feature)} doesn't lie in DepthArea, DredgedArea or UnsurveyedArea surfaces."));
        });

    // ── S-101 DCEG §11: depths ──────────────────────────────────────────

    /// <summary>
    /// <c>S158-101-101_1202</c> (Warning; S-101 DCEG §11.4.1): a DredgedArea's
    /// known <c>depthRangeMaximumValue</c> differs from its
    /// <c>depthRangeMinimumValue</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> DredgedRangeNotEmpty { get; } = Check(
        "101_1202", "A dredged area's depth range isn't a single depth",
        (view, rule) => view.OfType("DredgedArea")
            .Where(d => S101ValidationIndex.Number(d, "depthRangeMaximumValue") is { } maximum
                && S101ValidationIndex.Number(d, "depthRangeMinimumValue") == maximum)
            .Select(d => rule.Finding(view, d, $"{Describe(d)} has depthRangeMaximumValue equal to its depthRangeMinimumValue.")));

    /// <summary>
    /// <c>S158-101-101_1203</c> (Warning; S-101 DCEG §11.4.1): a curve segment
    /// of a DredgedArea that a curve feature uses is also used by a Coastline,
    /// ShorelineConstruction, Lake, River, Canal, DockArea or LockBasin.
    /// </summary>
    public static IValidationRule<S101DatasetView> DredgedEdgeShared { get; } = Check(
        "101_1203", "A dredged area shares its edge only with shore and inland water features",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var dredged = index.CurveUsers(["DredgedArea"]);
            if (dredged.Count == 0) return [];
            var users = CurveFeatureUsers(index, view);
            var findings = new List<ValidationFinding>();
            foreach (var curve in dredged.Keys.Order())
            {
                if (!users.TryGetValue(curve, out var list)) continue;
                var curves = list.Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Curve).ToList();
                if (curves.Count == 0 || list.Any(f => DredgedAreaCurvePartners.Contains(f.FeatureTypeAcronym))) continue;
                findings.Add(rule.SpatialFinding(view, 120, curve,
                    $"Curve {curve} of a DredgedArea is shared with {Describe(curves[0])}, not with a shore or inland water feature."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1208</c> (Warning; S-101 DCEG §11.6.1): a curve
    /// segment between a drying DepthArea or DredgedArea
    /// (<c>depthRangeMaximumValue</c> 0 m or less) and one that is never dry
    /// (<c>depthRangeMinimumValue</c> 0 m or more) or an UnsurveyedArea, which
    /// a SeabedArea that covers and uncovers (<c>waterLevelEffect</c> 4) also
    /// uses, has a 0 m DepthContour, unless a Dam, Gate,
    /// ShorelineConstruction or LandArea uses it.
    /// </summary>
    public static IValidationRule<S101DatasetView> ZeroContourAtDryingLine { get; } = Check(
        "101_1208", "The edge of a drying area has a 0 m depth contour",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var users = CurveFeatureUsers(index, view);
            var findings = new List<ValidationFinding>();
            foreach (var (curve, list) in users.OrderBy(u => u.Key))
            {
                if (!list.Any(f => f.FeatureTypeAcronym == "SeabedArea" && S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface
                    && S101ValidationIndex.Attribute(f, "waterLevelEffect").Value == "4"))
                    continue;
                var areas = list.Where(f => f.FeatureTypeAcronym is "DepthArea" or "DredgedArea").ToList();
                if (!areas.Any(a => S101ValidationIndex.Number(a, "depthRangeMaximumValue") is <= 0)) continue;
                if (!areas.Any(a => S101ValidationIndex.Number(a, "depthRangeMinimumValue") is >= 0) && !list.Any(f => f.FeatureTypeAcronym == "UnsurveyedArea")) continue;
                if (list.Any(f => DryingAreaLimits.Contains(f.FeatureTypeAcronym))) continue;
                if (list.Any(f => f.FeatureTypeAcronym == "DepthContour" && S101ValidationIndex.Number(f, "valueOfDepthContour") == 0)) continue;
                findings.Add(rule.SpatialFinding(view, 120, curve, $"Curve {curve} bounds a drying area that covers and uncovers but has no 0 m DepthContour."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1211</c> (Warning; S-101 DCEG §11.6): a DepthContour
    /// lies between two skin of the earth features, unless it lies in an
    /// UnsurveyedArea or DredgedArea. Each of its curve segments is shared by
    /// two, or failing that the contour shares line work with two (more than
    /// 20 units within one unit of their boundaries).
    /// </summary>
    public static IValidationRule<S101DatasetView> ContourBetweenAreas { get; } = Check(
        "101_1211", "A depth contour lies between two skin of the earth features",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var contours = Curves(index, view.OfType("DepthContour")).ToList();
            if (contours.Count == 0) return [];
            var skin = index.CurveUsers(SkinOfTheEarth);
            var areas = Located(index, SkinOfTheEarth.SelectMany(view.OfType).Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface)).ToList();
            var excluded = Located(index, view.OfType("UnsurveyedArea").Concat(view.OfType("DredgedArea"))).Select(a => a.Geometry).ToList();
            return contours
                .Where(c => index.Segments(c.Feature).Any(s => !skin.TryGetValue(s.Curve, out var list) || list.Count < 2)
                    && areas.Count(a => Coincident(index, c.Feature, c.Geometry, a.Feature, a.Geometry)) < 2
                    && !CoveredByUnion(excluded, c.Geometry))
                .Select(c => rule.Finding(view, c.Feature, $"{Describe(c.Feature)} doesn't lie between two skin of the earth features."));
        });

    /// <summary>
    /// <c>S158-101-101_1212</c> (Warning; S-101 DCEG §11.7.2): a curve
    /// segment of a DepthArea on the limit of the data coverage isn't used by
    /// a curve feature.
    /// </summary>
    public static IValidationRule<S101DatasetView> NoCurveOnCoverageEdge { get; } = Check(
        "101_1212", "No curve feature lies on a depth area's coverage edge",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var users = CurveFeatureUsers(index, view);
            var depth = index.CurveUsers(["DepthArea"]);
            var coverage = index.CurveUsers(["DataCoverage"]);
            var limit = S101ValidationIndex.Tolerant(index.SurfaceUnion("DataCoverage").Boundary);
            var findings = new List<ValidationFinding>();
            var reported = new HashSet<uint>();
            foreach (var curve in depth.Keys.Order())
            {
                if (!users.TryGetValue(curve, out var list) || list.FirstOrDefault(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Curve) is not { } feature) continue;
                if (!coverage.ContainsKey(curve) && (index.CurveLine(curve) is not { } line || !limit.Covers(line))) continue;
                if (!reported.Add(feature.Raw.RecordId)) continue;
                findings.Add(rule.Finding(view, feature, $"{Describe(feature)} lies on the edge of the data coverage, along a DepthArea."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1213</c> (Warning; S-101 DCEG §11.7.3): the
    /// <c>depthRangeMinimumValue</c> of a DepthArea that isn't an isolated
    /// shallow area is the value of a DepthContour in the cell, or shallower
    /// than every one.
    /// </summary>
    public static IValidationRule<S101DatasetView> MinimumDepthOnContour { get; } = Check(
        "101_1213", "A depth area's minimum depth is a contour value",
        (view, rule) => DepthRangeOnContours(view, rule, "depthRangeMinimumValue", isolated: false));

    /// <summary>
    /// <c>S158-101-101_1214</c> (Warning; S-101 DCEG §11.7.3): a DepthContour
    /// curve segment between two DepthAreas has the smaller of their
    /// <c>depthRangeMaximumValue</c>s.
    /// </summary>
    public static IValidationRule<S101DatasetView> ContourBetweenDepths { get; } = Check(
        "101_1214", "A depth contour has the depth that separates its two depth areas",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var depth = index.CurveUsers(["DepthArea"]);
            var findings = new List<ValidationFinding>();
            foreach (var contour in view.OfType("DepthContour"))
            {
                if (S101ValidationIndex.Number(contour, "valueOfDepthContour") is not { } value) continue;
                foreach (var (curve, _) in index.Segments(contour))
                {
                    if (!depth.TryGetValue(curve, out var areas) || areas.Count != 2) continue;
                    var maxima = areas.Select(a => S101ValidationIndex.Number(a, "depthRangeMaximumValue")).ToList();
                    if (maxima.Any(m => m is null) || Math.Min(maxima[0] ?? 0, maxima[1] ?? 0) == value) continue;
                    findings.Add(rule.Finding(view, contour,
                        $"{Describe(contour)} has valueOfDepthContour {value:0.###} m between depth areas with depthRangeMaximumValue {(maxima[0] ?? 0):0.###} m and {(maxima[1] ?? 0):0.###} m."));
                    break;
                }
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1215</c> (Warning; S-101 DCEG §11.7.3): a DepthArea
    /// that isn't an isolated shallow area has a depth range, not one depth.
    /// </summary>
    public static IValidationRule<S101DatasetView> DepthRangeNotEmpty { get; } = Check(
        "101_1215", "A depth area's depth range isn't a single depth",
        (view, rule) =>
        {
            var isolated = IsolatedShallowAreas(view);
            return view.OfType("DepthArea")
                .Where(a => !isolated.Contains(a.Raw.RecordId)
                    && S101ValidationIndex.Number(a, "depthRangeMinimumValue") is { } minimum
                    && S101ValidationIndex.Number(a, "depthRangeMaximumValue") == minimum)
                .Select(a => rule.Finding(view, a, $"{Describe(a)} has depthRangeMinimumValue equal to its depthRangeMaximumValue."));
        });

    /// <summary>
    /// <c>S158-101-101_1216</c> (Warning; S-101 DCEG §11.7.3): the
    /// <c>depthRangeMaximumValue</c> of a DepthArea that isn't an isolated deep
    /// area is the value of a DepthContour in the cell, or the deepest
    /// maximum in the cell.
    /// </summary>
    public static IValidationRule<S101DatasetView> MaximumDepthOnContour { get; } = Check(
        "101_1216", "A depth area's maximum depth is a contour value",
        (view, rule) => DepthRangeOnContours(view, rule, "depthRangeMaximumValue", isolated: false));

    /// <summary>
    /// <c>S158-101-101_1217</c> (Warning; S-101 DCEG §11.7.3): the
    /// <c>depthRangeMinimumValue</c> of an isolated shallow area is the value
    /// of a DepthContour in the cell, shallower than every one, or the
    /// shallowest sounding in it (a Sounding, or the <c>valueOfSounding</c> of
    /// an UnderwaterAwashRock, Wreck or Obstruction).
    /// </summary>
    public static IValidationRule<S101DatasetView> ShoalMinimumDepth { get; } = Check(
        "101_1217", "An isolated shallow area's minimum depth is a contour value or its shoalest sounding",
        (view, rule) => DepthRangeOnContours(view, rule, "depthRangeMinimumValue", isolated: true));

    /// <summary>
    /// <c>S158-101-101_1218</c> (Warning; S-101 DCEG §11.7.3): the
    /// <c>depthRangeMaximumValue</c> of an isolated deep area is the value of
    /// a DepthContour in the cell, the deepest maximum in the cell, or the
    /// deepest sounding in it.
    /// </summary>
    public static IValidationRule<S101DatasetView> HoleMaximumDepth { get; } = Check(
        "101_1218", "An isolated deep area's maximum depth is a contour value or its deepest sounding",
        (view, rule) => DepthRangeOnContours(view, rule, "depthRangeMaximumValue", isolated: true));

    // ── S-101 DCEG §12: seabed ──────────────────────────────────────────

    /// <summary>
    /// <c>S158-101-101_1222</c> (Warning; S-101 DCEG §12.1.1): a curve
    /// SeabedArea doesn't run along the boundary of a surface SeabedArea.
    /// </summary>
    public static IValidationRule<S101DatasetView> SeabedCurveNotOnSurface { get; } = Check(
        "101_1222", "A seabed curve doesn't run along a seabed surface",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var surfaces = Located(index, view.OfType("SeabedArea").Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface)).ToList();
            if (surfaces.Count == 0) return [];
            return Curves(index, view.OfType("SeabedArea"))
                .Select(c => (c.Feature, Surface: surfaces.FirstOrDefault(s => Coincident(index, c.Feature, c.Geometry, s.Feature, s.Geometry)).Feature))
                .Where(c => c.Surface is not null)
                .Select(c => rule.Finding(view, c.Feature, $"{Describe(c.Feature)} runs along the boundary of {Describe(c.Surface)}."));
        });

    /// <summary>
    /// <c>S158-101-101_1223</c> (Warning; S-101 DCEG §12.1.1): a SeabedArea
    /// doesn't reach into a LandArea surface.
    /// </summary>
    public static IValidationRule<S101DatasetView> SeabedOffLand { get; } = Check(
        "101_1223", "A seabed area doesn't reach onto land",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var seabed = Located(index, view.OfType("SeabedArea")).ToList();
            if (seabed.Count == 0) return [];
            var land = Located(index, view.OfType("LandArea").Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface)).Select(l => l.Geometry).ToList();
            var interiors = new IPreparedGeometry?[land.Count];
            var findings = new List<ValidationFinding>();
            foreach (var (f, g) in seabed)
            {
                var hit = Enumerable.Range(0, land.Count).FirstOrDefault(i => land[i].EnvelopeInternal.Intersects(g.EnvelopeInternal)
                    && (interiors[i] ??= S101ValidationIndex.Interior(land[i])).Intersects(g), -1);
                if (hit >= 0) findings.Add(rule.Finding(view, f, $"{Describe(f)} reaches into a LandArea."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1224</c> (Warning; S-101 DCEG §12.1.1): of the
    /// <c>surfaceCharacteristics</c> of a SeabedArea, only the deepest layer
    /// (the highest <c>underlyingLayer</c>) is rock (<c>natureOfSurface</c> 9).
    /// </summary>
    public static IValidationRule<S101DatasetView> RockOnlyUnderneath { get; } = Check(
        "101_1224", "Only the deepest seabed layer is rock",
        (view, rule) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var f in view.OfType("SeabedArea"))
            {
                var layers = Children(f, 0, "surfaceCharacteristics")
                    .Select(c => (Layer: ValuesUnder(f, c, "underlyingLayer").Select(ParseNumber).FirstOrDefault() ?? 0, Rock: ValuesUnder(f, c, "natureOfSurface").Contains("9")))
                    .ToList();
                if (layers.Count < 2) continue;
                var deepest = layers.Max(l => l.Layer);
                if (layers.Any(l => l.Rock && l.Layer < deepest))
                    findings.Add(rule.Finding(view, f, $"{Describe(f)} has rock (natureOfSurface 9) above its deepest layer."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1225</c> (Warning; S-101 DCEG §12.1.1): a SeabedArea
    /// surface in DepthAreas that dry (<c>depthRangeMinimumValue</c> below
    /// 0 m or unknown) has <c>waterLevelEffect</c> 4 (covers and uncovers).
    /// </summary>
    public static IValidationRule<S101DatasetView> IntertidalSeabedCovers { get; } = Check(
        "101_1225", "An intertidal seabed area covers and uncovers",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var seabed = Located(index, view.OfType("SeabedArea").Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface
                && S101ValidationIndex.Attribute(f, "waterLevelEffect").Value != "4")).ToList();
            if (seabed.Count == 0) return [];
            var drying = Located(index, view.OfType("DepthArea").Where(a => S101ValidationIndex.Number(a, "depthRangeMinimumValue") is null or < 0))
                .Select(a => a.Geometry).ToList();
            return seabed.Where(s => drying.Count > 0 && CoveredByUnion(drying, s.Geometry))
                .Select(s => rule.Finding(view, s.Feature, $"{Describe(s.Feature)} lies in drying DepthAreas but its waterLevelEffect isn't 4 (covers and uncovers)."));
        });

    /// <summary>
    /// <c>S158-101-101_1226</c> (Warning; S-101 DCEG §12.1.1): each known
    /// pair of <c>surfaceCharacteristics.natureOfSurface</c> and
    /// <c>natureOfSurfaceQualifyingTerms</c> of a SeabedArea is one the
    /// check's linked table lists.
    /// </summary>
    public static IValidationRule<S101DatasetView> NatureOfSurfacePairs { get; } = Check(
        "101_1226", "Nature of surface and its qualifying terms go together",
        (view, rule) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var f in view.OfType("SeabedArea"))
            {
                var pair = Children(f, 0, "surfaceCharacteristics")
                    .SelectMany(c => ValuesUnder(f, c, "natureOfSurface").SelectMany(n => ValuesUnder(f, c, "natureOfSurfaceQualifyingTerms").Select(q => (n, q))))
                    .Select(p => (Text: p, Nature: ParseNumber(p.n), Term: ParseNumber(p.q)))
                    .FirstOrDefault(p => p.Nature is { } n && p.Term is { } q && !S158Part101LinkedTables.IsLogicalNatureOfSurface((int)n, (int)q));
                if (pair.Nature is not null)
                    findings.Add(rule.Finding(view, f, $"{Describe(f)} has natureOfSurface {pair.Text.n} with natureOfSurfaceQualifyingTerms {pair.Text.q}, which don't go together."));
            }
            return findings;
        });

    /// <summary>
    /// The Warning checks on water turbulence, depths and the seabed, of
    /// S-101 DCEG §10–§12, in check-id order.
    /// </summary>
    private static IValidationRule<S101DatasetView>[] S158Part101SeabedWarningRules =>
    [
        TurbulenceOnWater,
        DredgedRangeNotEmpty,
        DredgedEdgeShared,
        ZeroContourAtDryingLine,
        ContourBetweenAreas,
        NoCurveOnCoverageEdge,
        MinimumDepthOnContour,
        ContourBetweenDepths,
        DepthRangeNotEmpty,
        MaximumDepthOnContour,
        ShoalMinimumDepth,
        HoleMaximumDepth,
        SeabedCurveNotOnSurface,
        SeabedOffLand,
        RockOnlyUnderneath,
        IntertidalSeabedCovers,
        NatureOfSurfacePairs,
    ];

    // ── helpers ─────────────────────────────────────────────────────────

    /// <summary>
    /// For every curve segment, the distinct curve and surface features that
    /// use it.
    /// </summary>
    private static Dictionary<uint, List<S101FeatureView>> CurveFeatureUsers(S101ValidationIndex index, S101DatasetView view)
    {
        var users = new Dictionary<uint, List<S101FeatureView>>();
        foreach (var f in view.Features)
        {
            if (S101ValidationIndex.PrimitiveOf(f) is not (S101Primitive.Curve or S101Primitive.Surface)) continue;
            foreach (var (curve, _) in index.Segments(f).DistinctBy(s => s.Curve))
            {
                if (!users.TryGetValue(curve, out var list)) users[curve] = list = [];
                list.Add(f);
            }
        }
        return users;
    }

    /// <summary>Whether the union of the <paramref name="areas"/> near <paramref name="g"/> covers it, within the tolerance.</summary>
    private static bool CoveredByUnion(List<Geometry> areas, Geometry g)
    {
        var near = areas.Where(a => Grow(a.EnvelopeInternal).Intersects(g.EnvelopeInternal)).ToList();
        if (near.Count == 0) return false;
        if (near.Any(a => a.EnvelopeInternal.Covers(g.EnvelopeInternal) && S101ValidationIndex.Tolerant(a).Covers(g))) return true;
        return near.Count > 1 && S101ValidationIndex.Tolerant(g.Factory.BuildGeometry(near).Union()).Covers(g);
    }

    /// <summary>
    /// The DepthArea surfaces that are isolated deep areas: every skin of the
    /// earth feature they share a curve with is a shallower DepthArea or
    /// DredgedArea.
    /// </summary>
    private static HashSet<uint> IsolatedDeepAreas(S101DatasetView view)
    {
        var index = S101ValidationIndex.For(view);
        var users = index.CurveUsers(SkinOfTheEarth);
        var isolated = new HashSet<uint>();
        foreach (var area in view.OfType("DepthArea"))
        {
            if (S101ValidationIndex.Number(area, "depthRangeMinimumValue") is not { } minimum) continue;
            var neighbours = index.Segments(area)
                .SelectMany(s => users.TryGetValue(s.Curve, out var list) ? list : [])
                .Where(n => !ReferenceEquals(n, area))
                .ToList();
            if (neighbours.Count > 0 && neighbours.All(n => n.FeatureTypeAcronym is "DepthArea" or "DredgedArea"
                && S101ValidationIndex.Number(n, "depthRangeMaximumValue") is { } maximum && maximum <= minimum))
            {
                isolated.Add(area.Raw.RecordId);
            }
        }
        return isolated;
    }

    /// <summary>
    /// The DepthAreas (isolated shallow or deep ones when
    /// <paramref name="isolated"/>, the others otherwise) whose
    /// <paramref name="attribute"/> isn't a DepthContour value in the cell,
    /// beyond the contours (shallower than all for the minimum, the cell's
    /// deepest maximum for the maximum) or, for isolated areas, the extreme
    /// sounding in them.
    /// </summary>
    private static List<ValidationFinding> DepthRangeOnContours(S101DatasetView view, S158CheckRule rule, string attribute, bool isolated)
    {
        var contours = view.OfType("DepthContour").Select(c => S101ValidationIndex.Number(c, "valueOfDepthContour")).OfType<double>().ToHashSet();
        if (contours.Count == 0) return [];
        var minimum = attribute == "depthRangeMinimumValue";
        var isolatedAreas = minimum ? IsolatedShallowAreas(view) : IsolatedDeepAreas(view);
        var shallowestContour = contours.Min();
        var deepestMaximum = view.OfType("DepthArea").Select(a => S101ValidationIndex.Number(a, "depthRangeMaximumValue")).OfType<double>().DefaultIfEmpty().Max();
        var index = S101ValidationIndex.For(view);
        var findings = new List<ValidationFinding>();
        foreach (var area in view.OfType("DepthArea"))
        {
            if (isolatedAreas.Contains(area.Raw.RecordId) != isolated || S101ValidationIndex.Number(area, attribute) is not { } value) continue;
            if (contours.Contains(value) || (minimum ? value < shallowestContour : value == deepestMaximum)) continue;
            if (isolated && index.Geometry(area) is { IsEmpty: false } g)
            {
                var area1 = S101ValidationIndex.Tolerant(g);
                var depths = view.OfType("Sounding").SelectMany(s => SoundingPoints(view, s))
                    .Where(p => p.Depth is not null && g.EnvelopeInternal.Covers(p.At) && area1.Covers(g.Factory.CreatePoint(p.At)))
                    .Select(p => p.Depth ?? 0)
                    .Concat(Located(index, HazardTypes.SelectMany(view.OfType))
                        .Where(h => g.EnvelopeInternal.Intersects(h.Geometry.EnvelopeInternal) && area1.Covers(h.Geometry))
                        .Select(h => S101ValidationIndex.Number(h.Feature, "valueOfSounding")).OfType<double>())
                    .ToList();
                if (depths.Count > 0 && Math.Abs((minimum ? depths.Min() : depths.Max()) - value) < 0.001) continue;
            }
            findings.Add(rule.Finding(view, area, $"{Describe(area)} has {attribute} {value:0.###} m, which isn't the value of a DepthContour in the cell."));
        }
        return findings;
    }
}
