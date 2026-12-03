using EncDotNet.S100.Validation;
using NetTopologySuite.Geometries;

namespace EncDotNet.S100.Datasets.S101.Validation;

// S-158:101 Ed 1.1.0 Error checks on cultural features and landmarks
// (S-101 DCEG §6–§7), issue #1826.
public static partial class S101DatasetRules
{
    // S-101 FC categoryOfPylon 4 (bridge pylon/tower) and 5 (bridge pier).
    private static readonly string[] BridgePylons = ["4", "5"];

    // S-101 FC waterLevelEffect 1 (partly submerged at high water), 2 (always
    // dry) and 6 (subject to inundation or flooding).
    private static readonly string[] DryPylonEffects = ["1", "2", "6"];

    // S-101 FC categoryOfLandmark 26 (bridge) and 27 (dam).
    private static readonly string[] BridgeOrDamLandmarks = ["26", "27"];

    // S-101 FC waterLevelEffect 7 (floating).
    private const string Floating = "7";

    // ── S-101 DCEG §6: cultural features ────────────────────────────────

    /// <summary>
    /// <c>S158-101-101_1137</c> (Error; S-101 DCEG §6.1.1): a BuiltUpArea
    /// lies in LandArea surfaces, or on a LandArea point.
    /// </summary>
    public static IValidationRule<S101DatasetView> BuiltUpAreaOnLand { get; } = Check(
        "101_1137", "A built-up area lies on land",
        (view, rule) => NotOnLand(view, rule, view.OfType("BuiltUpArea").ToList()));

    /// <summary>
    /// <c>S158-101-101_1143</c> (Error; S-101 DCEG §6.6.1): a
    /// PylonBridgeSupport in a BridgeAggregation has a known
    /// <c>categoryOfPylon</c> of 4 (bridge pylon/tower) or 5 (bridge pier).
    /// </summary>
    public static IValidationRule<S101DatasetView> BridgePylonCategory { get; } = Check(
        "101_1143", "A pylon of a bridge is a bridge pylon or pier",
        (view, rule) =>
        {
            var members = BridgeMembers(view);
            return view.OfType("PylonBridgeSupport")
                .Where(p => members.Contains(p.Raw.RecordId)
                    && Values(p, "categoryOfPylon") is { Count: > 0 } values
                    && !values.Overlaps(BridgePylons))
                .Select(p => rule.Finding(view, p,
                    $"{Describe(p)} is part of a BridgeAggregation but its categoryOfPylon isn't 4 (bridge pylon/tower) or 5 (bridge pier)."));
        });

    /// <summary>
    /// <c>S158-101-101_1146</c> (Error; S-101 DCEG §6.6.1): a Bridge with no
    /// geometry is part of a BridgeAggregation.
    /// </summary>
    public static IValidationRule<S101DatasetView> UnlocatedBridgeAggregated { get; } = Check(
        "101_1146", "A bridge with no geometry is part of a bridge aggregation",
        (view, rule) =>
        {
            var members = BridgeMembers(view);
            return view.OfType("Bridge")
                .Where(b => S101ValidationIndex.PrimitiveOf(b) == S101Primitive.None && !members.Contains(b.Raw.RecordId))
                .Select(b => rule.Finding(view, b, $"{Describe(b)} has no geometry and isn't part of a BridgeAggregation; encode it as a curve or surface."));
        });

    /// <summary>
    /// <c>S158-101-101_1147</c> (Error; S-101 DCEG §6.6.1): a Bridge that
    /// lies in or across a DepthArea, DredgedArea or UnsurveyedArea is part of
    /// a BridgeAggregation.
    /// </summary>
    public static IValidationRule<S101DatasetView> BridgeOverWaterAggregated { get; } = Check(
        "101_1147", "A bridge over navigable water is part of a bridge aggregation",
        (view, rule) =>
        {
            var bridges = view.OfType("Bridge").ToList();
            if (bridges.Count == 0) return [];
            var index = S101ValidationIndex.For(view);
            var water = S101ValidationIndex.Interior(index.SurfaceUnion(WaterAreas));
            var members = BridgeMembers(view);
            return bridges
                .Where(b => !members.Contains(b.Raw.RecordId) && index.Geometry(b) is { IsEmpty: false } g && water.Intersects(g))
                .Select(b => rule.Finding(view, b, $"{Describe(b)} lies over a DepthArea, DredgedArea or UnsurveyedArea but isn't part of a BridgeAggregation."));
        });

    /// <summary>
    /// <c>S158-101-101_1149</c> (Error; S-101 DCEG §6.6.1): a Bridge with no
    /// geometry is over navigable water. A Bridge with no geometry has the
    /// extent of the other members of its BridgeAggregation, so at least one
    /// of them lies in or across a DepthArea, DredgedArea or UnsurveyedArea.
    /// </summary>
    public static IValidationRule<S101DatasetView> UnlocatedBridgeOverWater { get; } = Check(
        "101_1149", "A bridge with no geometry is over navigable water",
        (view, rule) =>
        {
            var bridges = view.OfType("Bridge").Where(b => S101ValidationIndex.PrimitiveOf(b) == S101Primitive.None).ToList();
            if (bridges.Count == 0) return [];
            var index = S101ValidationIndex.For(view);
            var water = S101ValidationIndex.Interior(index.SurfaceUnion(WaterAreas));
            var parts = BridgeParts(index);
            return bridges
                .Where(b => !parts.TryGetValue(b.Raw.RecordId, out var list)
                    || !list.Any(p => index.Geometry(p) is { IsEmpty: false } g && water.Intersects(g)))
                .Select(b => rule.Finding(view, b,
                    $"{Describe(b)} has no geometry but no member of its BridgeAggregation lies over a DepthArea, DredgedArea or UnsurveyedArea; encode it as a curve or surface."));
        });

    /// <summary>
    /// <c>S158-101-101_1153</c> (Error; S-101 DCEG §6.7.1, §6.8.1): a
    /// SpanFixed or SpanOpening is part of a BridgeAggregation.
    /// </summary>
    public static IValidationRule<S101DatasetView> SpanAggregated { get; } = Check(
        "101_1153", "A bridge span is part of a bridge aggregation",
        (view, rule) =>
        {
            var members = BridgeMembers(view);
            return view.OfType("SpanFixed").Concat(view.OfType("SpanOpening"))
                .Where(s => !members.Contains(s.Raw.RecordId))
                .Select(s => rule.Finding(view, s, $"{Describe(s)} isn't part of a BridgeAggregation."));
        });

    /// <summary>
    /// <c>S158-101-101_1156</c> (Error; S-101 DCEG §6.10.1): a CableOverhead
    /// with <c>verticalDatum</c> has <c>verticalClearanceFixed</c> or
    /// <c>verticalClearanceSafe</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> CableDatumHasClearance { get; } = Check(
        "101_1156", "An overhead cable with a vertical datum has a vertical clearance",
        (view, rule) => view.OfType("CableOverhead")
            .Where(c => S101ValidationIndex.Attribute(c, "verticalDatum").Present
                && !S101ValidationIndex.Attribute(c, "verticalClearanceFixed").Present
                && !S101ValidationIndex.Attribute(c, "verticalClearanceSafe").Present)
            .Select(c => rule.Finding(view, c, $"{Describe(c)} has verticalDatum but neither verticalClearanceFixed nor verticalClearanceSafe.")));

    /// <summary>
    /// <c>S158-101-101_1160</c> (Error; S-101 DCEG §6.12.1): a
    /// PylonBridgeSupport with <c>waterLevelEffect</c> 1 (partly submerged at
    /// high water), 2 (always dry) or 6 (subject to inundation or flooding)
    /// lies in LandArea surfaces.
    /// </summary>
    public static IValidationRule<S101DatasetView> DryPylonOnLand { get; } = Check(
        "101_1160", "A dry pylon lies on land",
        (view, rule) => NotInWater(view, rule, ["PylonBridgeSupport"], ["LandArea"],
            p => Values(p, "waterLevelEffect").Overlaps(DryPylonEffects)));

    /// <summary>
    /// <c>S158-101-101_1162</c> (Error; S-101 DCEG §6.16.1): a Tunnel that
    /// covers a Canal has no <c>horizontalClearanceFixed</c> or
    /// <c>verticalClearanceFixed</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> CanalTunnelClearance { get; } = Check(
        "101_1162", "A tunnel over a canal has no clearances",
        (view, rule) =>
        {
            var tunnels = view.OfType("Tunnel")
                .Where(t => S101ValidationIndex.Attribute(t, "horizontalClearanceFixed").Present
                    || S101ValidationIndex.Attribute(t, "verticalClearanceFixed").Present)
                .ToList();
            if (tunnels.Count == 0) return [];
            var index = S101ValidationIndex.For(view);
            var canals = Located(index, view.OfType("Canal")).Select(c => c.Geometry).ToList();
            if (canals.Count == 0) return [];
            var findings = new List<ValidationFinding>();
            foreach (var (tunnel, g) in Located(index, tunnels))
            {
                var covers = S101ValidationIndex.Tolerant(g);
                if (canals.Any(c => c.EnvelopeInternal.Intersects(g.EnvelopeInternal) && covers.Covers(c)))
                {
                    findings.Add(rule.Finding(view, tunnel,
                        $"{Describe(tunnel)} covers a Canal but has horizontalClearanceFixed or verticalClearanceFixed."));
                }
            }
            return findings;
        });

    // ── S-101 DCEG §7: landmarks ────────────────────────────────────────

    /// <summary>
    /// <c>S158-101-101_1163</c> (Error; S-101 DCEG §7.1): only a Landmark
    /// with <c>categoryOfLandmark</c> 18 (windmill) has <c>condition</c> 4
    /// (wingless).
    /// </summary>
    public static IValidationRule<S101DatasetView> WinglessWindmill { get; } = Check(
        "101_1163", "Only a windmill is wingless",
        (view, rule) => view.OfType("Landmark")
            .Where(l => Values(l, "condition").Contains("4") && !Values(l, "categoryOfLandmark").Contains("18"))
            .Select(l => rule.Finding(view, l, $"{Describe(l)} has condition 4 (wingless) but its categoryOfLandmark isn't 18 (windmill).")));

    /// <summary>
    /// <c>S158-101-101_1165</c> (Error; S-101 DCEG §7.2.1): a Landmark with
    /// <c>categoryOfLandmark</c> 26 (bridge) or 27 (dam) is a point that
    /// doesn't lie inside DepthArea, DredgedArea and UnsurveyedArea surfaces;
    /// a point on their edge, at the shoreline, isn't inside them.
    /// </summary>
    public static IValidationRule<S101DatasetView> BridgeOrDamLandmark { get; } = Check(
        "101_1165", "A bridge or dam landmark is a point out of navigable water",
        (view, rule) =>
        {
            var landmarks = view.OfType("Landmark").Where(l => Values(l, "categoryOfLandmark").Overlaps(BridgeOrDamLandmarks)).ToList();
            if (landmarks.Count == 0) return [];
            var index = S101ValidationIndex.For(view);
            var water = S101ValidationIndex.Interior(index.SurfaceUnion(WaterAreas));
            var findings = new List<ValidationFinding>();
            foreach (var l in landmarks)
            {
                if (S101ValidationIndex.PrimitiveOf(l) != S101Primitive.Point)
                    findings.Add(rule.Finding(view, l, $"{Describe(l)} is a bridge or dam landmark (categoryOfLandmark 26 or 27) but isn't a point."));
                else if (index.Geometry(l) is { IsEmpty: false } g && water.Covers(g))
                    findings.Add(rule.Finding(view, l, $"{Describe(l)} is a bridge or dam landmark (categoryOfLandmark 26 or 27) covered by a DepthArea, DredgedArea or UnsurveyedArea."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1167</c> (Error; S-101 DCEG §7.4.1): a WindTurbine
    /// with <c>elevation</c> lies in LandArea surfaces, or on a LandArea
    /// point.
    /// </summary>
    public static IValidationRule<S101DatasetView> WindTurbineElevationOnLand { get; } = Check(
        "101_1167", "A wind turbine with an elevation lies on land",
        (view, rule) => NotOnLand(view, rule,
            view.OfType("WindTurbine").Where(w => S101ValidationIndex.Attribute(w, "elevation").Present).ToList()));

    /// <summary>
    /// <c>S158-101-101_1169</c> (Error; S-101 DCEG §7.4.1): a floating
    /// WindTurbine (<c>inTheWater</c> true, <c>waterLevelEffect</c> 7) has no
    /// <c>height</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> FloatingTurbineHeight { get; } = Check(
        "101_1169", "A floating offshore wind turbine has no height",
        (view, rule) => view.OfType("WindTurbine")
            .Where(w => InTheWater(w) && Values(w, "waterLevelEffect").Contains(Floating)
                && S101ValidationIndex.Attribute(w, "height").Present)
            .Select(w => rule.Finding(view, w, $"{Describe(w)} is a floating offshore wind turbine (waterLevelEffect 7) but has height.")));

    /// <summary>
    /// <c>S158-101-101_1170</c> (Error; S-101 DCEG §7.4.1): a fixed offshore
    /// WindTurbine (<c>inTheWater</c> true, <c>waterLevelEffect</c> not 7) has
    /// no <c>verticalLength</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> FixedTurbineVerticalLength { get; } = Check(
        "101_1170", "A fixed offshore wind turbine has no vertical length",
        (view, rule) => view.OfType("WindTurbine")
            .Where(w => InTheWater(w) && !Values(w, "waterLevelEffect").Contains(Floating)
                && S101ValidationIndex.Attribute(w, "verticalLength").Present)
            .Select(w => rule.Finding(view, w, $"{Describe(w)} is a fixed offshore wind turbine (waterLevelEffect not 7) but has verticalLength.")));

    /// <summary>
    /// The S-158:101 Error checks on cultural features and landmarks (S-101
    /// DCEG §6–§7) in check-id order.
    /// </summary>
    private static IValidationRule<S101DatasetView>[] S158Part101CulturalErrorRules =>
    [
        BuiltUpAreaOnLand,
        BridgePylonCategory,
        UnlocatedBridgeAggregated,
        BridgeOverWaterAggregated,
        UnlocatedBridgeOverWater,
        SpanAggregated,
        CableDatumHasClearance,
        DryPylonOnLand,
        CanalTunnelClearance,
        WinglessWindmill,
        BridgeOrDamLandmark,
        WindTurbineElevationOnLand,
        FloatingTurbineHeight,
        FixedTurbineVerticalLength,
    ];

    // ── helpers ─────────────────────────────────────────────────────────

    /// <summary>The record ids of the features in either role of a BridgeAggregation.</summary>
    private static HashSet<uint> BridgeMembers(S101DatasetView view)
    {
        var pairs = S101ValidationIndex.For(view).Associated("BridgeAggregation", "theCollection");
        return [.. pairs.SelectMany(p => new[] { p.First.Raw.RecordId, p.Second.Raw.RecordId })];
    }

    /// <summary>The components of each BridgeAggregation, by the record id of its collection.</summary>
    private static Dictionary<uint, List<S101FeatureView>> BridgeParts(S101ValidationIndex index)
        => index.Associated("BridgeAggregation", "theCollection")
            .GroupBy(p => p.First.Raw.RecordId)
            .ToDictionary(g => g.Key, g => g.Select(p => p.Second).ToList());

    private static bool InTheWater(S101FeatureView f) => IsTrue(S101ValidationIndex.Attribute(f, "inTheWater").Value);

    /// <summary>
    /// One finding for each of <paramref name="features"/> that LandArea
    /// surfaces don't cover and, for a point, that lies on no LandArea point.
    /// </summary>
    private static IEnumerable<ValidationFinding> NotOnLand(S101DatasetView view, S158CheckRule rule, List<S101FeatureView> features)
    {
        if (features.Count == 0) return [];
        var index = S101ValidationIndex.For(view);
        var land = S101ValidationIndex.Tolerant(index.SurfaceUnion("LandArea"));
        var spots = Located(index, view.OfType("LandArea").Where(l => S101ValidationIndex.PrimitiveOf(l) == S101Primitive.Point))
            .Select(p => p.Geometry).ToList();
        return Located(index, features)
            .Where(f => !land.Covers(f.Geometry)
                && !(f.Geometry is Point && spots.Any(s => s.IsWithinDistance(f.Geometry, S101ValidationIndex.Tolerance))))
            .Select(f => rule.Finding(view, f.Feature, $"{Describe(f.Feature)} isn't covered by a LandArea surface or on a LandArea point."));
    }
}
