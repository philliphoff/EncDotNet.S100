using EncDotNet.S100.Validation;
using NetTopologySuite.Geometries;
using NetTopologySuite.Index.Strtree;
using NetTopologySuite.Operation.Union;

namespace EncDotNet.S100.Datasets.S101.Validation;

// S-158:101 Ed 1.1.0 Error checks on natural features (S-101 DCEG §5),
// issue #1826.
public static partial class S101DatasetRules
{
    // The inland waters S-158:101 check 101_1110 names.
    private static readonly string[] InlandWaters = ["River", "Canal", "Lake", "DockArea", "DryDock", "LockBasin"];

    // The bathymetric areas S-158:101 check 101_1110 names.
    private static readonly string[] BathymetricAreas = ["DepthArea", "DredgedArea", "UnsurveyedArea"];

    // S-101 FC condition 1 (under construction), 3 (under reclamation) and 5 (planned construction).
    private static readonly string[] Unfinished = ["1", "3", "5"];

    // ── S-101 DCEG §5.3: coastline ──────────────────────────────────────

    /// <summary>
    /// <c>S158-101-101_1108</c> (Error; S-101 DCEG §5.3.1): a Coastline
    /// shares geometry with a LandArea.
    /// </summary>
    public static IValidationRule<S101DatasetView> CoastlineOnLandArea { get; } = Check(
        "101_1108", "A coastline coincides with a land area",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var coasts = Curves(index, view.OfType("Coastline")).ToList();
            if (coasts.Count == 0) return [];
            var land = Located(index, view.OfType("LandArea")).ToList();
            var shared = land.SelectMany(l => index.Segments(l.Feature)).Select(s => s.Curve).ToHashSet();
            return coasts
                .Where(c => !index.Segments(c.Feature).Any(s => shared.Contains(s.Curve))
                    && !land.Any(l => Coincident(index, c.Feature, c.Geometry, l.Feature, l.Geometry)))
                .Select(c => rule.Finding(view, c.Feature, $"{Describe(c.Feature)} shares no geometry with a LandArea."));
        });

    /// <summary>
    /// <c>S158-101-101_1109</c> (Error; S-101 DCEG §5.3.1, §8.1): a
    /// Coastline doesn't lie inside a LandArea surface, and doesn't run
    /// between two LandArea surfaces along a finished ShorelineConstruction or
    /// DryDock (<c>condition</c> not 1, 3 or 5).
    /// </summary>
    public static IValidationRule<S101DatasetView> CoastlineNotInland { get; } = Check(
        "101_1109", "A coastline doesn't lie inland",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var coasts = Curves(index, view.OfType("Coastline")).ToList();
            if (coasts.Count == 0) return [];
            var interior = S101ValidationIndex.Interior(index.SurfaceUnion("LandArea"));
            var lands = Located(index, view.OfType("LandArea").Where(l => S101ValidationIndex.PrimitiveOf(l) == S101Primitive.Surface)).ToList();
            var works = Located(index, view.OfType("ShorelineConstruction").Concat(view.OfType("DryDock"))
                .Where(w => !Values(w, "condition").Overlaps(Unfinished))).ToList();
            var findings = new List<ValidationFinding>();
            foreach (var coast in coasts)
            {
                if (interior.Covers(coast.Geometry))
                {
                    findings.Add(rule.Finding(view, coast.Feature, $"{Describe(coast.Feature)} lies inside a LandArea."));
                    continue;
                }
                var work = works.FirstOrDefault(w => Coincident(index, coast.Feature, coast.Geometry, w.Feature, w.Geometry));
                if (work.Feature is null) continue;
                var touching = lands.Where(l => Coincident(index, coast.Feature, coast.Geometry, l.Feature, l.Geometry)).ToList();
                var between = touching.SelectMany((a, i) => touching.Skip(i + 1).Select(b => (A: a, B: b)))
                    .Any(p => CoincidentWithBoth(index, coast, p.A, p.B));
                if (between)
                {
                    findings.Add(rule.Finding(view, coast.Feature,
                        $"{Describe(coast.Feature)} runs between two LandArea surfaces along {Describe(work.Feature)}, which is finished; the coastline is inland."));
                }
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1110</c> (Error; S-101 DCEG §5.3.1, §8.6.2): no curve
    /// of a Coastline or ShorelineConstruction curve is shared with a River,
    /// Canal, Lake, DockArea, DryDock or LockBasin and with no DepthArea,
    /// DredgedArea or UnsurveyedArea: such a curve bounds features on land.
    /// </summary>
    public static IValidationRule<S101DatasetView> ShorelineBoundsWater { get; } = Check(
        "101_1110", "A coastline or shoreline construction doesn't only bound inland water",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var lines = Curves(index, view.OfType("Coastline").Concat(view.OfType("ShorelineConstruction"))).ToList();
            if (lines.Count == 0) return [];
            var inland = Located(index, InlandWaters.SelectMany(view.OfType)).ToList();
            if (inland.Count == 0) return [];
            var bathymetry = Located(index, BathymetricAreas.SelectMany(view.OfType)).ToList();
            var findings = new List<ValidationFinding>();
            foreach (var (f, _) in lines)
            {
                foreach (var (curve, _) in index.Segments(f))
                {
                    if (index.CurveLine(curve) is not { IsEmpty: false } line) continue;
                    var water = inland.FirstOrDefault(w => SharesCurve(index, curve, line, w));
                    if (water.Feature is null || bathymetry.Any(b => SharesCurve(index, curve, line, b))) continue;
                    findings.Add(rule.Finding(view, f,
                        $"{Describe(f)} has curve {curve} on {Describe(water.Feature)} and on no DepthArea, DredgedArea or UnsurveyedArea; encode the edge of inland water without it."));
                    break;
                }
            }
            return findings;
        });

    // ── S-101 DCEG §5.4–§5.6: land area, island group, land elevation ───

    /// <summary>
    /// <c>S158-101-101_1116</c> (Error; S-101 DCEG §5.4.1): the boundary of a
    /// LandArea surface lies on the features of S-158:101 linked table
    /// <c>101_1116</c> (<see cref="S158Part101LinkedTables.LandAreaBoundaries"/>):
    /// a Coastline, ShorelineConstruction, Gate or Dam curve; a Gate, Dam,
    /// River, Tunnel, DryDock, Canal, Lake, LockBasin, DockArea or other
    /// LandArea surface; or a Causeway, ShorelineConstruction, Wreck,
    /// Obstruction or PylonBridgeSupport curve or surface that is dry at high
    /// water (<c>waterLevelEffect</c> 1, 2 or 6). The limit of the data
    /// coverage counts too: a cell cuts land there.
    /// </summary>
    public static IValidationRule<S101DatasetView> LandAreaEnclosed { get; } = Check(
        "101_1116", "A land area is bounded by coastline or other suitable features",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var lands = Located(index, view.OfType("LandArea").Where(l => S101ValidationIndex.PrimitiveOf(l) == S101Primitive.Surface)).ToList();
            if (lands.Count == 0) return [];

            // The curve segments of the bounding features, by curve, and
            // their lines in a spatial index for curves that aren't shared.
            var users = new Dictionary<uint, List<S101FeatureView>>();
            var tree = new STRtree<(S101FeatureView Feature, Geometry Line)>();
            var bounds = view.Features.Where(IsLandAreaBoundary).Concat(view.OfType("DataCoverage"));
            foreach (var f in bounds)
            {
                foreach (var curve in index.Segments(f).Select(s => s.Curve).Distinct())
                {
                    if (!users.TryGetValue(curve, out var list)) users[curve] = list = [];
                    list.Add(f);
                    if (index.CurveLine(curve) is { IsEmpty: false } line) tree.Insert(line.EnvelopeInternal, (f, line));
                }
            }

            var findings = new List<ValidationFinding>();
            foreach (var (land, _) in lands)
            {
                var open = 0.0;
                foreach (var curve in index.Segments(land).Select(s => s.Curve).Distinct())
                {
                    if (users.TryGetValue(curve, out var list) && list.Any(u => !ReferenceEquals(u, land))) continue;
                    if (index.CurveLine(curve) is not { IsEmpty: false } line) continue;
                    var near = tree.Query(Grow(line.EnvelopeInternal)).Where(n => !ReferenceEquals(n.Feature, land)).Select(n => n.Line).ToList();
                    open += near.Count == 0 ? line.Length : line.Difference(UnaryUnionOp.Union(near).Buffer(S101ValidationIndex.Tolerance)).Length;
                    if (open > CoincidentLength) break;
                }
                if (open <= CoincidentLength) continue;
                findings.Add(rule.Finding(view, land,
                    $"{Describe(land)} has more than {Number(CoincidentLength)} units of boundary on no coastline, shoreline construction or other feature that may bound land."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1117</c> (Error; S-101 DCEG §5.4.1): a LandArea point
    /// or curve inside a LandArea surface lies in a Canal, Lake or River
    /// surface (an island in inland water). A point or curve on the edge of
    /// the surface isn't inside it.
    /// </summary>
    public static IValidationRule<S101DatasetView> LandOnLandInWater { get; } = Check(
        "101_1117", "A land area point or curve on land lies in inland water",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var small = Located(index, view.OfType("LandArea").Where(l => S101ValidationIndex.PrimitiveOf(l) is S101Primitive.Point or S101Primitive.Curve)).ToList();
            if (small.Count == 0) return [];
            var land = S101ValidationIndex.Interior(index.SurfaceUnion("LandArea"));
            var water = S101ValidationIndex.Tolerant(index.SurfaceUnion("Canal", "Lake", "River"));
            return small
                .Where(s => land.Covers(s.Geometry) && !water.Covers(s.Geometry))
                .Select(s => rule.Finding(view, s.Feature, $"{Describe(s.Feature)} lies inside a LandArea surface and not in a Canal, Lake or River surface."));
        });

    /// <summary>
    /// <c>S158-101-101_1118</c> (Error; S-101 DCEG §5.5, §2.5.8): an
    /// IslandGroup doesn't have the <c>featureName.name</c> of a LandArea it
    /// aggregates (IslandAggregation).
    /// </summary>
    public static IValidationRule<S101DatasetView> IslandGroupNamedApart { get; } = Check(
        "101_1118", "An island group isn't named like one of its islands",
        (view, rule) =>
        {
            var findings = new List<ValidationFinding>();
            var index = S101ValidationIndex.For(view);
            foreach (var group in index.Associated("IslandAggregation", "theCollection").GroupBy(p => p.First.Raw.RecordId))
            {
                var collection = group.First().First;
                var names = FeatureNames(collection);
                if (names.Count == 0) continue;
                var island = group.Select(p => p.Second).FirstOrDefault(i => FeatureNames(i).Overlaps(names));
                if (island is null) continue;
                findings.Add(rule.Finding(view, collection,
                    $"{Describe(collection)} has the name '{FeatureNames(island).Intersect(names).First()}' of {Describe(island)}, which it aggregates."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1119</c> (Error; S-101 DCEG §5.6.1): a LandElevation
    /// curve lies in LandArea surfaces.
    /// </summary>
    public static IValidationRule<S101DatasetView> ContourOnLand { get; } = Check(
        "101_1119", "A land elevation curve lies on land",
        (view, rule) => NotInWater(view, rule, ["LandElevation"], ["LandArea"], f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Curve));

    /// <summary>
    /// <c>S158-101-101_1120</c> (Error; S-101 DCEG §5.6.1): a LandElevation
    /// point touches a LandArea of any primitive, or a Wreck that is dry at
    /// high water (<c>waterLevelEffect</c> 1 or 2).
    /// </summary>
    public static IValidationRule<S101DatasetView> SpotHeightOnLand { get; } = Check(
        "101_1120", "A land elevation point lies on land or on a dry wreck",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var points = Located(index, view.OfType("LandElevation").Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Point)).ToList();
            if (points.Count == 0) return [];
            var ground = Located(index, view.OfType("LandArea")
                .Concat(view.OfType("Wreck").Where(w => S101ValidationIndex.Number(w, "waterLevelEffect") is 1 or 2)))
                .Select(p => p.Geometry)
                .ToList();
            return points
                .Where(p => !ground.Any(g => g.IsWithinDistance(p.Geometry, S101ValidationIndex.Tolerance)))
                .Select(p => rule.Finding(view, p.Feature, $"{Describe(p.Feature)} touches no LandArea and no Wreck dry at high water (waterLevelEffect 1 or 2)."));
        });

    // ── S-101 DCEG §5.7–§5.16: rivers, lakes and other natural features ─

    /// <summary>
    /// <c>S158-101-101_1121</c> (Error; S-101 DCEG §5.7.1): a River doesn't
    /// have the extent of a SeaAreaNamedWaterArea.
    /// </summary>
    public static IValidationRule<S101DatasetView> RiverNotSeaArea { get; } = Check(
        "101_1121", "A river doesn't equal a named sea area",
        (view, rule) => EqualsSeaArea(view, rule, "River"));

    /// <summary>
    /// <c>S158-101-101_1122</c> (Error; S-101 DCEG §5.7.1, §5.10.1, §8.9.1):
    /// a River, Canal or Lake lies in LandArea surfaces.
    /// </summary>
    public static IValidationRule<S101DatasetView> InlandWaterOnLand { get; } = Check(
        "101_1122", "A river, canal or lake lies on land",
        (view, rule) => NotInWater(view, rule, ["River", "Canal", "Lake"], ["LandArea"], _ => true));

    /// <summary>
    /// <c>S158-101-101_1125</c> (Error; S-101 DCEG §5.9.1): a Waterfall lies
    /// in a LandArea surface, or on a LandArea point or curve.
    /// </summary>
    public static IValidationRule<S101DatasetView> WaterfallOnLand { get; } = Check(
        "101_1125", "A waterfall lies on land",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var falls = Located(index, view.OfType("Waterfall")).ToList();
            if (falls.Count == 0) return [];
            var land = S101ValidationIndex.Tolerant(index.SurfaceUnion("LandArea"));
            var lines = Located(index, view.OfType("LandArea").Where(l => S101ValidationIndex.PrimitiveOf(l) is S101Primitive.Point or S101Primitive.Curve)).ToList();
            return falls
                .Where(w => !land.Covers(w.Geometry)
                    && !lines.Any(l => l.Geometry.Buffer(S101ValidationIndex.Tolerance).Covers(w.Geometry)))
                .Select(w => rule.Finding(view, w.Feature, $"{Describe(w.Feature)} isn't covered by a LandArea."));
        });

    /// <summary>
    /// <c>S158-101-101_1127</c> (Error; S-101 DCEG §5.10.1): a Lake doesn't
    /// have the extent of a SeaAreaNamedWaterArea.
    /// </summary>
    public static IValidationRule<S101DatasetView> LakeNotSeaArea { get; } = Check(
        "101_1127", "A lake doesn't equal a named sea area",
        (view, rule) => EqualsSeaArea(view, rule, "Lake"));

    /// <summary>
    /// <c>S158-101-101_1129</c> (Error; S-101 DCEG §5.11.1.3): a Coastline
    /// that shares geometry with a lava flow (LandRegion with
    /// <c>categoryOfLandRegion</c> 14) has <c>natureOfSurface</c> 11 (lava).
    /// </summary>
    public static IValidationRule<S101DatasetView> LavaCoastline { get; } = Check(
        "101_1129", "A coastline along a lava flow is of lava",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var lava = Located(index, view.OfType("LandRegion").Where(r => Values(r, "categoryOfLandRegion").Contains("14"))).ToList();
            if (lava.Count == 0) return [];
            return Curves(index, view.OfType("Coastline"))
                .Where(c => !Values(c.Feature, "natureOfSurface").Contains("11")
                    && lava.Any(l => Coincident(index, c.Feature, c.Geometry, l.Feature, l.Geometry)))
                .Select(c => rule.Finding(view, c.Feature, $"{Describe(c.Feature)} runs along a lava flow (LandRegion, categoryOfLandRegion 14) but its natureOfSurface isn't 11 (lava)."));
        });

    /// <summary>
    /// <c>S158-101-101_1133</c> (Error; S-101 DCEG §5.13.1): an IceArea lies
    /// in LandArea, UnsurveyedArea and DepthArea surfaces.
    /// </summary>
    public static IValidationRule<S101DatasetView> IceAreaOnSkinOfTheEarth { get; } = Check(
        "101_1133", "An ice area lies on land, depth or unsurveyed areas",
        (view, rule) => NotInWater(view, rule, ["IceArea"], ["LandArea", "UnsurveyedArea", "DepthArea"], _ => true));

    /// <summary>
    /// <c>S158-101-101_1134</c> (Error; S-101 DCEG §5.14): a SlopingGround
    /// lies in LandArea surfaces.
    /// </summary>
    public static IValidationRule<S101DatasetView> SlopingGroundOnLand { get; } = Check(
        "101_1134", "Sloping ground lies on land",
        (view, rule) => NotInWater(view, rule, ["SlopingGround"], ["LandArea"], _ => true));

    /// <summary>
    /// <c>S158-101-101_1135</c> (Error; S-101 DCEG §5.15): a SlopeTopline
    /// lies in LandArea surfaces.
    /// </summary>
    public static IValidationRule<S101DatasetView> SlopeToplineOnLand { get; } = Check(
        "101_1135", "A slope topline lies on land",
        (view, rule) => NotInWater(view, rule, ["SlopeTopline"], ["LandArea"], _ => true));

    /// <summary>
    /// <c>S158-101-101_1136</c> (Error; S-101 DCEG §5.16.1): a Tideway lies
    /// in intertidal DepthAreas (<c>depthRangeMaximumValue</c> 0 m or less).
    /// </summary>
    public static IValidationRule<S101DatasetView> TidewayIntertidal { get; } = Check(
        "101_1136", "A tideway lies in intertidal areas",
        (view, rule) =>
        {
            var tideways = view.OfType("Tideway").ToList();
            if (tideways.Count == 0) return [];
            var index = S101ValidationIndex.For(view);
            var intertidal = S101ValidationIndex.Tolerant(index.SurfaceUnion(["DepthArea"], IsIntertidal));
            return tideways
                .Where(t => index.Geometry(t) is { IsEmpty: false } g && !intertidal.Covers(g))
                .Select(t => rule.Finding(view, t, $"{Describe(t)} isn't covered by DepthAreas with a depthRangeMaximumValue of 0 m or less."));
        });

    /// <summary>
    /// The S-158:101 Error checks on natural features (S-101 DCEG §5) in
    /// check-id order.
    /// </summary>
    private static IValidationRule<S101DatasetView>[] S158Part101NaturalFeatureErrorRules =>
    [
        CoastlineOnLandArea,
        CoastlineNotInland,
        ShorelineBoundsWater,
        LandAreaEnclosed,
        LandOnLandInWater,
        IslandGroupNamedApart,
        ContourOnLand,
        SpotHeightOnLand,
        RiverNotSeaArea,
        InlandWaterOnLand,
        WaterfallOnLand,
        LakeNotSeaArea,
        LavaCoastline,
        IceAreaOnSkinOfTheEarth,
        SlopingGroundOnLand,
        SlopeToplineOnLand,
        TidewayIntertidal,
    ];

    // ── helpers ─────────────────────────────────────────────────────────

    /// <summary>Whether a feature matches a row of S-158:101 linked table <c>101_1116</c>.</summary>
    private static bool IsLandAreaBoundary(S101FeatureView f)
    {
        var primitive = S101ValidationIndex.PrimitiveOf(f) switch
        {
            S101Primitive.Curve => S158Primitives.Curve,
            S101Primitive.Surface => S158Primitives.Surface,
            _ => S158Primitives.None,
        };
        if (primitive == S158Primitives.None || f.FeatureTypeAcronym is not { } type) return false;
        return S158Part101LinkedTables.LandAreaBoundaries.Any(row =>
            (row.Primitives & primitive) != 0
            && row.FeatureTypes.Contains(type, StringComparer.Ordinal)
            && (row.WaterLevelEffects is null
                || S101ValidationIndex.Number(f, "waterLevelEffect") is { } effect && row.WaterLevelEffects.Contains((int)effect)));
    }

    /// <summary>
    /// Whether curve <paramref name="curve"/> (<paramref name="line"/>) is
    /// shared with <paramref name="other"/>: the feature uses the curve, or
    /// its line work lies along more than <see cref="CoincidentLength"/> (or
    /// half, for a shorter curve) of the line.
    /// </summary>
    private static bool SharesCurve(S101ValidationIndex index, uint curve, Geometry line, (S101FeatureView Feature, Geometry Geometry) other)
    {
        if (!Grow(line.EnvelopeInternal).Intersects(other.Geometry.EnvelopeInternal)) return false;
        if (index.Segments(other.Feature).Any(s => s.Curve == curve)) return true;
        var shared = line.Intersection(Linework(other.Geometry).Buffer(S101ValidationIndex.Tolerance)).Length;
        return shared > Math.Min(CoincidentLength, line.Length / 2);
    }

    /// <summary>The known <c>featureName.name</c> values of a feature.</summary>
    private static HashSet<string> FeatureNames(S101FeatureView f)
        => [.. Children(f, 0, "featureName").SelectMany(n => ValuesUnder(f, n, "name"))];

    /// <summary>One finding for each <paramref name="type"/> surface with the extent of a SeaAreaNamedWaterArea.</summary>
    private static IEnumerable<ValidationFinding> EqualsSeaArea(S101DatasetView view, S158CheckRule rule, string type)
    {
        var index = S101ValidationIndex.For(view);
        var waters = Located(index, view.OfType(type).Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface)).ToList();
        if (waters.Count == 0) return [];
        var seas = Located(index, view.OfType("SeaAreaNamedWaterArea").Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface)).ToList();
        var findings = new List<ValidationFinding>();
        foreach (var (water, g) in waters)
        {
            var sea = seas.FirstOrDefault(s => s.Geometry.EnvelopeInternal.Intersects(g.EnvelopeInternal) && !S101ValidationIndex.DifferBeyondTolerance(g, s.Geometry));
            if (sea.Feature is not null)
                findings.Add(rule.Finding(view, water, $"{Describe(water)} has the extent of {Describe(sea.Feature)}; name the water on one feature."));
        }
        return findings;
    }
}
