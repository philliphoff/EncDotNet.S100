using EncDotNet.S100.Validation;
using NetTopologySuite.Geometries;
using NetTopologySuite.Index.Strtree;
using NetTopologySuite.Operation.Union;

namespace EncDotNet.S100.Datasets.S101.Validation;

// S-158:101 Ed 1.1.0 Error checks on ports (S-101 DCEG §8), issue #1826.
public static partial class S101DatasetRules
{
    // S-101 FC waterLevelEffect 3 (always under water/submerged), 4 (covers
    // and uncovers) and 5 (awash).
    private static readonly string[] WetEffects = ["3", "4", "5"];

    // ── S-101 DCEG §8.1–§8.6: coastline, piles, dykes, shoreline ────────

    /// <summary>
    /// <c>S158-101-101_1172</c> (Error; S-101 DCEG §8.1): a Coastline doesn't
    /// run between two LandArea surfaces that are both finished: neither has
    /// <c>condition</c> 1 (under construction), 3 (under reclamation) or 5
    /// (planned construction).
    /// </summary>
    public static IValidationRule<S101DatasetView> CoastlineNotBetweenLand { get; } = Check(
        "101_1172", "A coastline doesn't run between two finished land areas",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var coasts = Curves(index, view.OfType("Coastline")).ToList();
            if (coasts.Count == 0) return [];

            // The curve segments of the finished LandArea surfaces, by curve,
            // and their lines in a spatial index for curves they don't share.
            var users = new Dictionary<uint, List<S101FeatureView>>();
            var tree = new STRtree<(S101FeatureView Land, Geometry Line)>();
            foreach (var land in view.OfType("LandArea")
                .Where(l => S101ValidationIndex.PrimitiveOf(l) == S101Primitive.Surface && !Values(l, "condition").Overlaps(Unfinished)))
            {
                foreach (var curve in index.Segments(land).Select(s => s.Curve).Distinct())
                {
                    if (!users.TryGetValue(curve, out var list)) users[curve] = list = [];
                    list.Add(land);
                    if (index.CurveLine(curve) is { IsEmpty: false } line) tree.Insert(line.EnvelopeInternal, (land, line));
                }
            }

            var findings = new List<ValidationFinding>();
            foreach (var (coast, _) in coasts)
            {
                (S101FeatureView A, S101FeatureView B)? pair = null;
                foreach (var curve in index.Segments(coast).Select(s => s.Curve).Distinct())
                {
                    // Two finished land areas that use this curve bound it on
                    // both sides; otherwise the stretch of the curve within
                    // the tolerance of both must be longer than CoincidentLength.
                    var topological = users.TryGetValue(curve, out var list) ? list.Distinct().ToList() : [];
                    if (topological.Count >= 2)
                    {
                        pair = (topological[0], topological[1]);
                        break;
                    }
                    if (index.CurveLine(curve) is not { IsEmpty: false } line) continue;
                    var near = tree.Query(Grow(line.EnvelopeInternal))
                        .GroupBy(n => n.Land)
                        .Where(n => !topological.Contains(n.Key))
                        .Select(n => (Land: n.Key, Along: line.Intersection(UnaryUnionOp.Union(n.Select(x => x.Line).ToList()).Buffer(S101ValidationIndex.Tolerance))))
                        .Where(n => n.Along.Length > CoincidentLength)
                        .ToList();
                    if (topological.Count == 1 && near.Count > 0) pair = (topological[0], near[0].Land);
                    for (var i = 0; i < near.Count && pair is null; i++)
                    {
                        for (var j = i + 1; j < near.Count && pair is null; j++)
                        {
                            if (near[i].Along.Intersection(near[j].Along.Buffer(S101ValidationIndex.Tolerance)).Length > CoincidentLength)
                                pair = (near[i].Land, near[j].Land);
                        }
                    }
                    if (pair is not null) break;
                }
                if (pair is not { } p) continue;
                findings.Add(rule.Finding(view, coast,
                    $"{Describe(coast)} runs between {Describe(p.A)} and {Describe(p.B)}, neither under construction, under reclamation or planned."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1174</c> (Error; S-101 DCEG §8.4.1): a Pile curve has
    /// <c>categoryOfPile</c> 5 (piling).
    /// </summary>
    public static IValidationRule<S101DatasetView> PilingCurve { get; } = Check(
        "101_1174", "A pile curve is a piling",
        (view, rule) => PileCategory(view, rule, S101Primitive.Curve, "5",
            pile => $"{Describe(pile)} is a curve but its categoryOfPile isn't 5 (piling)."));

    /// <summary>
    /// <c>S158-101-101_1175</c> (Error; S-101 DCEG §8.4.1): a Pile surface
    /// has <c>categoryOfPile</c> 6 (area of piles).
    /// </summary>
    public static IValidationRule<S101DatasetView> PileAreaSurface { get; } = Check(
        "101_1175", "A pile surface is an area of piles",
        (view, rule) => PileCategory(view, rule, S101Primitive.Surface, "6",
            pile => $"{Describe(pile)} is a surface but its categoryOfPile isn't 6 (area of piles)."));

    /// <summary>
    /// <c>S158-101-101_1176</c> (Error; S-101 DCEG §8.5.1): a Dyke surface
    /// lies in LandArea surfaces.
    /// </summary>
    public static IValidationRule<S101DatasetView> DykeOnLand { get; } = Check(
        "101_1176", "A dyke surface lies on land",
        (view, rule) => NotInWater(view, rule, ["Dyke"], ["LandArea"], f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface));

    /// <summary>
    /// <c>S158-101-101_1177</c> (Error; S-101 DCEG §8.5.1): a curve of a Dyke
    /// shared with a LandArea and with a DepthArea, DredgedArea or
    /// UnsurveyedArea surface is shared with a ShorelineConstruction curve
    /// without <c>categoryOfShorelineConstruction</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> DykeShoreline { get; } = Check(
        "101_1177", "A dyke between land and water has a shoreline construction",
        (view, rule) => EdgeWithoutShoreline(view, rule, "Dyke", WaterAreas));

    /// <summary>
    /// <c>S158-101-101_1178</c> (Error; S-101 DCEG §8.6.2): a
    /// ShorelineConstruction surface lies in LandArea, DepthArea and
    /// UnsurveyedArea surfaces.
    /// </summary>
    public static IValidationRule<S101DatasetView> ShorelineConstructionOnSkin { get; } = Check(
        "101_1178", "A shoreline construction surface lies on land, depth or unsurveyed areas",
        (view, rule) => NotInWater(view, rule, ["ShorelineConstruction"], ["LandArea", "DepthArea", "UnsurveyedArea"],
            f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface));

    /// <summary>
    /// <c>S158-101-101_1179</c> (Error; S-101 DCEG §8.6.2): a
    /// ShorelineConstruction surface with <c>waterLevelEffect</c> 3 (always
    /// under water), 4 (covers and uncovers) or 5 (awash) lies in DepthArea
    /// and UnsurveyedArea surfaces.
    /// </summary>
    public static IValidationRule<S101DatasetView> WetShorelineConstructionInWater { get; } = Check(
        "101_1179", "A shoreline construction surface that covers lies in depth or unsurveyed areas",
        (view, rule) => NotInWater(view, rule, ["ShorelineConstruction"], ["DepthArea", "UnsurveyedArea"],
            f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface && Values(f, "waterLevelEffect").Overlaps(WetEffects)));

    // ── S-101 DCEG §8.11–§8.20: gates, dams, docks, pontoons ────────────

    /// <summary>
    /// <c>S158-101-101_1181</c> (Error; S-101 DCEG §8.11.1): a Gate with a
    /// known <c>verticalDatum</c> has
    /// <c>verticalClearanceOpen.verticalClearanceValue</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> GateDatumHasClearance { get; } = Check(
        "101_1181", "A gate with a vertical datum has an open vertical clearance",
        (view, rule) => view.OfType("Gate")
            .Where(g => S101ValidationIndex.Attribute(g, "verticalDatum").Value is not null
                && !S101ValidationIndex.SubAttribute(g, "verticalClearanceOpen", "verticalClearanceValue").Present)
            .Select(g => rule.Finding(view, g, $"{Describe(g)} has verticalDatum but no verticalClearanceOpen.verticalClearanceValue.")));

    /// <summary>
    /// <c>S158-101-101_1184</c> (Error; S-101 DCEG §8.12.1): a curve of a
    /// Dam shared with a LandArea and with a DepthArea surface is shared with
    /// a ShorelineConstruction curve without
    /// <c>categoryOfShorelineConstruction</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> DamShoreline { get; } = Check(
        "101_1184", "The seaward edge of a dam has a shoreline construction",
        (view, rule) => EdgeWithoutShoreline(view, rule, "Dam", ["DepthArea"]));

    /// <summary>
    /// <c>S158-101-101_1186</c> (Error; S-101 DCEG §8.17.1): a DryDock lies
    /// in LandArea surfaces.
    /// </summary>
    public static IValidationRule<S101DatasetView> DryDockOnLand { get; } = Check(
        "101_1186", "A dry dock lies on land",
        (view, rule) => NotInWater(view, rule, ["DryDock"], ["LandArea"], _ => true));

    /// <summary>
    /// <c>S158-101-101_1187</c> (Error; S-101 DCEG §8.17.1): the boundary of a
    /// DryDock doesn't share geometry with a ShorelineConstruction or
    /// Coastline curve.
    /// </summary>
    public static IValidationRule<S101DatasetView> DryDockApartFromShoreline { get; } = Check(
        "101_1187", "A dry dock boundary isn't on a shoreline construction or coastline",
        (view, rule) => OnShoreline(view, rule, view.OfType("DryDock")));

    /// <summary>
    /// <c>S158-101-101_1188</c> (Error; S-101 DCEG §8.18.1): the boundary of a
    /// FloatingDock surface doesn't share geometry with a ShorelineConstruction
    /// or Coastline curve.
    /// </summary>
    public static IValidationRule<S101DatasetView> FloatingDockApartFromShoreline { get; } = Check(
        "101_1188", "A floating dock boundary isn't on a shoreline construction or coastline",
        (view, rule) => OnShoreline(view, rule, view.OfType("FloatingDock").Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface)));

    /// <summary>
    /// <c>S158-101-101_1190</c> (Error; S-101 DCEG §8.19.1): a Pontoon lies in
    /// DepthArea, DredgedArea and UnsurveyedArea surfaces.
    /// </summary>
    public static IValidationRule<S101DatasetView> PontoonInWater { get; } = Check(
        "101_1190", "A pontoon lies in bathymetric areas",
        (view, rule) => NotInWater(view, rule, ["Pontoon"], WaterAreas, _ => true));

    /// <summary>
    /// <c>S158-101-101_1192</c> (Error; S-101 DCEG §8.20.1): the boundary of a
    /// DockArea doesn't share geometry with a ShorelineConstruction or
    /// Coastline curve.
    /// </summary>
    public static IValidationRule<S101DatasetView> DockAreaApartFromShoreline { get; } = Check(
        "101_1192", "A dock area boundary isn't on a shoreline construction or coastline",
        (view, rule) => OnShoreline(view, rule, view.OfType("DockArea")));

    /// <summary>
    /// The S-158:101 Error checks on ports (S-101 DCEG §8) in check-id order.
    /// </summary>
    private static IValidationRule<S101DatasetView>[] S158Part101PortErrorRules =>
    [
        CoastlineNotBetweenLand,
        PilingCurve,
        PileAreaSurface,
        DykeOnLand,
        DykeShoreline,
        ShorelineConstructionOnSkin,
        WetShorelineConstructionInWater,
        GateDatumHasClearance,
        DamShoreline,
        DryDockOnLand,
        DryDockApartFromShoreline,
        FloatingDockApartFromShoreline,
        PontoonInWater,
        DockAreaApartFromShoreline,
    ];

    // ── helpers ─────────────────────────────────────────────────────────

    /// <summary>One finding for each Pile of <paramref name="primitive"/> whose <c>categoryOfPile</c> isn't <paramref name="category"/>.</summary>
    private static IEnumerable<ValidationFinding> PileCategory(
        S101DatasetView view, S158CheckRule rule, S101Primitive primitive, string category, Func<S101FeatureView, ValidationMessage> message)
        => view.OfType("Pile")
            .Where(p => S101ValidationIndex.PrimitiveOf(p) == primitive && !Values(p, "categoryOfPile").Contains(category))
            .Select(p => rule.Finding(view, p, message(p)));

    /// <summary>
    /// One finding for each <paramref name="type"/> feature with a curve
    /// shared with a LandArea surface and with a surface of
    /// <paramref name="waters"/>, but with no ShorelineConstruction curve
    /// without <c>categoryOfShorelineConstruction</c>.
    /// </summary>
    private static IEnumerable<ValidationFinding> EdgeWithoutShoreline(
        S101DatasetView view, S158CheckRule rule, string type, string[] waters)
    {
        var index = S101ValidationIndex.For(view);
        var features = Located(index, view.OfType(type)).ToList();
        if (features.Count == 0) return [];
        var lands = Located(index, view.OfType("LandArea").Where(l => S101ValidationIndex.PrimitiveOf(l) == S101Primitive.Surface)).ToList();
        var water = Located(index, waters.SelectMany(view.OfType).Where(w => S101ValidationIndex.PrimitiveOf(w) == S101Primitive.Surface)).ToList();
        if (lands.Count == 0 || water.Count == 0) return [];
        var shores = Curves(index, view.OfType("ShorelineConstruction")
            .Where(s => !S101ValidationIndex.Attribute(s, "categoryOfShorelineConstruction").Present)).ToList();
        var findings = new List<ValidationFinding>();
        foreach (var (f, _) in features)
        {
            foreach (var (curve, _) in index.Segments(f).DistinctBy(s => s.Curve))
            {
                if (index.CurveLine(curve) is not { IsEmpty: false } line) continue;
                if (!lands.Any(l => SharesCurve(index, curve, line, l))) continue;
                if (!water.Any(w => SharesCurve(index, curve, line, w))) continue;
                if (shores.Any(s => SharesCurve(index, curve, line, s))) continue;
                findings.Add(rule.Finding(view, f,
                    $"{Describe(f)} has curve {curve} between a LandArea and {string.Join(", ", waters)} that no ShorelineConstruction curve without categoryOfShorelineConstruction shares."));
                break;
            }
        }
        return findings;
    }

    /// <summary>
    /// One finding for each of <paramref name="features"/> that shares
    /// geometry with a ShorelineConstruction or Coastline curve.
    /// </summary>
    private static IEnumerable<ValidationFinding> OnShoreline(S101DatasetView view, S158CheckRule rule, IEnumerable<S101FeatureView> features)
    {
        var index = S101ValidationIndex.For(view);
        var candidates = Located(index, features).ToList();
        if (candidates.Count == 0) return [];
        var shores = Curves(index, view.OfType("ShorelineConstruction").Concat(view.OfType("Coastline"))).ToList();
        var findings = new List<ValidationFinding>();
        foreach (var (f, g) in candidates)
        {
            var shore = shores.FirstOrDefault(s => Coincident(index, f, g, s.Feature, s.Geometry));
            if (shore.Feature is not null)
                findings.Add(rule.Finding(view, f, $"{Describe(f)} shares its boundary with {Describe(shore.Feature)}."));
        }
        return findings;
    }
}
