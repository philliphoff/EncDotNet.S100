using EncDotNet.S100.Validation;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using NetTopologySuite.Index.Strtree;

namespace EncDotNet.S100.Datasets.S101.Validation;

// S-158:101 Ed 1.1.0 Warning checks on natural features, cultural features,
// landmarks and ports (S-101 DCEG §5–§8), issue #1826.
public static partial class S101DatasetRules
{
    // The surfaces of navigable water (S-101 DCEG §6.6.1, checks 101_1123,
    // 101_1148 and 101_1154).
    private static readonly string[] NavigableWaterTypes = ["DepthArea", "DredgedArea", "UnsurveyedArea"];

    // The features a Building or Crane may stand on (S-101 DCEG §6.2.1,
    // §8.13.1, check 101_1141).
    private static readonly string[] BuildingSupportTypes =
    [
        "Bridge", "Coastline", "Dam", "Dolphin", "FloatingDock", "HarbourFacility", "LandArea", "OffshorePlatform", "Pile",
        "Pontoon", "PylonBridgeSupport", "ShorelineConstruction",
    ];

    // The water features of check 101_1138 (S-101 DCEG §6.1.1).
    private static readonly string[] InlandWaterTypes = ["River", "LockBasin", "DockArea", "Lake", "Canal"];

    // ── S-101 DCEG §5: natural features ─────────────────────────────────

    /// <summary>
    /// <c>S158-101-101_1111</c> (Warning; S-101 DCEG §5.3.2): a Coastline
    /// doesn't share line work with a curve ShorelineConstruction; where a
    /// shoreline construction is the shore, there is no coastline.
    /// </summary>
    public static IValidationRule<S101DatasetView> CoastlineNotOnCurveConstruction { get; } = Check(
        "101_1111", "A coastline doesn't run along a shoreline construction curve",
        (view, rule) => CoastlinesAlong(view, rule, _ => true,
            view.OfType("ShorelineConstruction").Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Curve),
            (coast, other) => $"{Describe(coast)} runs along {Describe(other)}."));

    /// <summary>
    /// <c>S158-101-101_1112</c> (Warning; S-101 DCEG §5.3.2): a Coastline
    /// doesn't run along the edge of a surface ShorelineConstruction on land
    /// (in a LandArea surface) whose <c>waterLevelEffect</c> is 1 (partly
    /// submerged at high water), 2 (always dry) or unknown.
    /// </summary>
    public static IValidationRule<S101DatasetView> CoastlineNotOnLandConstruction { get; } = Check(
        "101_1112", "A coastline doesn't run along a shoreline construction on land",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var land = Located(index, view.OfType("LandArea").Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface))
                .Select(l => (l.Geometry, Area: S101ValidationIndex.Tolerant(l.Geometry)))
                .ToList();
            var constructions = Located(index, view.OfType("ShorelineConstruction")
                    .Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface
                        && S101ValidationIndex.Attribute(f, "waterLevelEffect").Value is null or "" or "1" or "2"))
                .Where(c => land.Any(l => l.Geometry.EnvelopeInternal.Covers(c.Geometry.EnvelopeInternal) && l.Area.Covers(c.Geometry)))
                .Select(c => c.Feature);
            return CoastlinesAlong(view, rule, _ => true, constructions,
                (coast, other) => $"{Describe(coast)} runs along the edge of {Describe(other)}.");
        });

    /// <summary>
    /// <c>S158-101-101_1113</c> (Warning; S-101 DCEG §5.3.2, §5.11.1.1): a
    /// Coastline along a marsh LandRegion (<c>categoryOfLandRegion</c> 2) has
    /// <c>categoryOfCoastline</c> 8 (marshy shore) and a SpatialQuality with
    /// <c>qualityOfHorizontalMeasurement</c> 4 (approximate).
    /// </summary>
    public static IValidationRule<S101DatasetView> MarshCoastlineMarshy { get; } = Check(
        "101_1113", "A coastline along a marsh is a marshy shore of approximate position",
        (view, rule) =>
        {
            var doc = view.Raw;
            return CoastlinesAlong(view, rule,
                c => !Values(c, "categoryOfCoastline").Contains("8")
                    || !SpatialQualityRows(doc, c).Any(r => Nested(r, null, "qualityOfHorizontalMeasurement").Contains("4")),
                view.OfType("LandRegion").Where(f => Values(f, "categoryOfLandRegion").Contains("2")),
                (coast, other) => $"{Describe(coast)} runs along the marsh {Describe(other)} but isn't a marshy shore (8) with an approximate (4) qualityOfHorizontalMeasurement.");
        });

    /// <summary>
    /// <c>S158-101-101_1114</c> (Warning; S-101 DCEG §5.3.2): a cliff
    /// SlopeTopline (<c>categoryOfSlope</c> 6) doesn't share line work with a
    /// Coastline; the coastline is the cliff's edge.
    /// </summary>
    public static IValidationRule<S101DatasetView> CliffToplineNotOnCoastline { get; } = Check(
        "101_1114", "A cliff top line doesn't run along a coastline",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var coasts = Curves(index, view.OfType("Coastline")).ToList();
            return Curves(index, view.OfType("SlopeTopline").Where(f => Values(f, "categoryOfSlope").Contains("6")))
                .Select(t => (t.Feature, Coast: coasts.FirstOrDefault(c => Coincident(index, t.Feature, t.Geometry, c.Feature, c.Geometry)).Feature))
                .Where(t => t.Coast is not null)
                .Select(t => rule.Finding(view, t.Feature, $"{Describe(t.Feature)} is a cliff top line along {Describe(t.Coast)}."));
        });

    /// <summary>
    /// <c>S158-101-101_1115</c> (Warning; S-101 DCEG §5.3.2, §5.13.1): a
    /// Coastline along a glacier IceArea (<c>categoryOfIce</c> 5) has
    /// <c>categoryOfCoastline</c> 6 (glacier, seaward end).
    /// </summary>
    public static IValidationRule<S101DatasetView> GlacierCoastline { get; } = Check(
        "101_1115", "A coastline along a glacier is a glacier's seaward end",
        (view, rule) => CoastlinesAlong(view, rule, c => !Values(c, "categoryOfCoastline").Contains("6"),
            view.OfType("IceArea").Where(f => Values(f, "categoryOfIce").Contains("5")),
            (coast, other) => $"{Describe(coast)} runs along the glacier {Describe(other)} but its categoryOfCoastline isn't 6 (glacier, seaward end)."));

    /// <summary>
    /// <c>S158-101-101_1123</c> (Warning; S-101 DCEG §5.8.1, §5.9.1): a
    /// Rapids or Waterfall lies on a River or touches navigable water (a
    /// DepthArea, DredgedArea or UnsurveyedArea).
    /// </summary>
    public static IValidationRule<S101DatasetView> RapidsOnRiverOrWater { get; } = Check(
        "101_1123", "Rapids and waterfalls lie on a river or by navigable water",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var rivers = Located(index, view.OfType("River")).Select(r => (r.Geometry, Area: S101ValidationIndex.Tolerant(r.Geometry))).ToList();
            var water = Located(index, NavigableWaterTypes.SelectMany(view.OfType)).ToList();
            return Located(index, view.OfType("Rapids").Concat(view.OfType("Waterfall")))
                .Where(f => !rivers.Any(r => r.Geometry.EnvelopeInternal.Intersects(f.Geometry.EnvelopeInternal) && r.Area.Covers(f.Geometry))
                    && !water.Any(w => Grow(w.Geometry.EnvelopeInternal).Intersects(f.Geometry.EnvelopeInternal)
                        && w.Geometry.IsWithinDistance(f.Geometry, S101ValidationIndex.Tolerance)))
                .Select(f => rule.Finding(view, f.Feature, $"{Describe(f.Feature)} isn't on a River and doesn't touch navigable water."));
        });

    /// <summary>
    /// <c>S158-101-101_1124</c> (Warning; S-101 DCEG §5.8.1): Rapids lie in
    /// LandArea or UnsurveyedArea surfaces.
    /// </summary>
    public static IValidationRule<S101DatasetView> RapidsOnLand { get; } = Check(
        "101_1124", "Rapids lie on land or in unsurveyed water",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var rapids = Located(index, view.OfType("Rapids")).ToList();
            if (rapids.Count == 0) return [];
            var cover = S101ValidationIndex.Tolerant(index.SurfaceUnion("LandArea", "UnsurveyedArea"));
            return rapids.Where(r => !cover.Covers(r.Geometry))
                .Select(r => rule.Finding(view, r.Feature, $"{Describe(r.Feature)} doesn't lie in a LandArea or UnsurveyedArea."));
        });

    /// <summary>
    /// <c>S158-101-101_1126</c> (Warning; S-101 DCEG §5.9.1): a Waterfall
    /// lies on a River.
    /// </summary>
    public static IValidationRule<S101DatasetView> WaterfallOnRiver { get; } = Check(
        "101_1126", "A waterfall lies on a river",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var rivers = Located(index, view.OfType("River")).Select(r => (r.Geometry, Area: S101ValidationIndex.Tolerant(r.Geometry))).ToList();
            return Located(index, view.OfType("Waterfall"))
                .Where(f => !rivers.Any(r => r.Geometry.EnvelopeInternal.Intersects(f.Geometry.EnvelopeInternal) && r.Area.Covers(f.Geometry)))
                .Select(f => rule.Finding(view, f.Feature, $"{Describe(f.Feature)} doesn't lie on a River."));
        });

    /// <summary>
    /// <c>S158-101-101_1128</c> (Warning; S-101 DCEG §5.11.1.2): a Coastline
    /// along a salt pan LandRegion (<c>categoryOfLandRegion</c> 15) has
    /// <c>categoryOfCoastline</c> 2 (flat coast).
    /// </summary>
    public static IValidationRule<S101DatasetView> SaltPanCoastlineFlat { get; } = Check(
        "101_1128", "A coastline along a salt pan is a flat coast",
        (view, rule) => CoastlinesAlong(view, rule, c => !Values(c, "categoryOfCoastline").Contains("2"),
            view.OfType("LandRegion").Where(f => Values(f, "categoryOfLandRegion").Contains("15")),
            (coast, other) => $"{Describe(coast)} runs along the salt pan {Describe(other)} but its categoryOfCoastline isn't 2 (flat coast)."));

    /// <summary>
    /// <c>S158-101-101_1130</c> (Warning; S-101 DCEG §5.11.1): a LandRegion
    /// meets a LandArea.
    /// </summary>
    public static IValidationRule<S101DatasetView> LandRegionOnLand { get; } = Check(
        "101_1130", "A land region meets a land area",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var land = Located(index, view.OfType("LandArea")).ToList();
            return Located(index, view.OfType("LandRegion"))
                .Where(r => !land.Any(l => Grow(l.Geometry.EnvelopeInternal).Intersects(r.Geometry.EnvelopeInternal)
                    && l.Geometry.IsWithinDistance(r.Geometry, S101ValidationIndex.Tolerance)))
                .Select(r => rule.Finding(view, r.Feature, $"{Describe(r.Feature)} doesn't meet a LandArea."));
        });

    /// <summary>
    /// <c>S158-101-101_1131</c> (Warning; S-101 DCEG §5.11.1): a LandRegion
    /// doesn't repeat a name (with its language) of the LandArea surface it
    /// lies in or overlaps.
    /// </summary>
    public static IValidationRule<S101DatasetView> LandRegionNameOwn { get; } = Check(
        "101_1131", "A land region doesn't repeat the name of its land area",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var land = Located(index, view.OfType("LandArea").Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface))
                .Select(l => (l.Feature, l.Geometry, Names: NamesWithLanguage(l.Feature)))
                .Where(l => l.Names.Count > 0)
                .ToList();
            if (land.Count == 0) return [];
            var findings = new List<ValidationFinding>();
            foreach (var (region, g) in Located(index, view.OfType("LandRegion")))
            {
                var names = NamesWithLanguage(region);
                if (names.Count == 0) continue;
                var match = land.FirstOrDefault(l => l.Names.Overlaps(names) && l.Geometry.EnvelopeInternal.Intersects(g.EnvelopeInternal)
                    && S101ValidationIndex.Interior(l.Geometry).Intersects(g));
                if (match.Feature is not null)
                    findings.Add(rule.Finding(view, region, $"{Describe(region)} has the name of {Describe(match.Feature)} that it lies in."));
            }
            return findings;
        });

    // ── S-101 DCEG §6 and §7: cultural features and landmarks ───────────

    /// <summary>
    /// <c>S158-101-101_1138</c> (Warning; S-101 DCEG §6.1.1): a River,
    /// LockBasin, DockArea, Lake or Canal surface doesn't lie in or overlap a
    /// BuiltUpArea surface.
    /// </summary>
    public static IValidationRule<S101DatasetView> WaterOutsideBuiltUpArea { get; } = Check(
        "101_1138", "Inland water doesn't overlap a built-up area",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var towns = Located(index, view.OfType("BuiltUpArea").Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface)).ToList();
            if (towns.Count == 0) return [];
            var findings = new List<ValidationFinding>();
            foreach (var (water, g) in Located(index, InlandWaterTypes.SelectMany(view.OfType).Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface)))
            {
                var town = towns.FirstOrDefault(t => S101ValidationIndex.OverlapBeyondTolerance(g, t.Geometry));
                if (town.Feature is not null)
                    findings.Add(rule.Finding(view, water, $"{Describe(water)} lies in or overlaps {Describe(town.Feature)}."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1139</c> (Warning; S-101 DCEG §6.1.1): two
    /// BuiltUpArea surfaces with the same attribute values don't share a
    /// boundary; they could be one.
    /// </summary>
    public static IValidationRule<S101DatasetView> BuiltUpAreaNotSplit { get; } = Check(
        "101_1139", "A built-up area isn't split into two with the same attributes",
        (view, rule) => SplitSurfaces(view, rule, "BuiltUpArea"));

    /// <summary>
    /// <c>S158-101-101_1141</c> (Warning; S-101 DCEG §6.2.1, §8.13.1): a
    /// Building or Crane lies on land or on a structure that can carry it
    /// (a Bridge, Coastline, Dam, Dolphin, FloatingDock, HarbourFacility,
    /// LandArea, OffshorePlatform, Pile, Pontoon, PylonBridgeSupport or
    /// ShorelineConstruction).
    /// </summary>
    public static IValidationRule<S101DatasetView> BuildingSupported { get; } = Check(
        "101_1141", "Buildings and cranes stand on land or a supporting structure",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var buildings = Located(index, view.OfType("Building").Concat(view.OfType("Crane"))).ToList();
            if (buildings.Count == 0) return [];
            var supports = Located(index, BuildingSupportTypes.SelectMany(view.OfType)).Select(s => s.Geometry).ToList();
            var tree = new STRtree<int>();
            for (int i = 0; i < supports.Count; i++) tree.Insert(Grow(supports[i].EnvelopeInternal), i);
            var tolerant = new IPreparedGeometry?[supports.Count];
            var findings = new List<ValidationFinding>();
            foreach (var (building, g) in buildings)
            {
                var candidates = tree.Query(g.EnvelopeInternal);
                if (candidates.Any(i => (tolerant[i] ??= S101ValidationIndex.Tolerant(supports[i])).Covers(g))) continue;
                if (candidates.Count > 1
                    && S101ValidationIndex.Tolerant(g.Factory.BuildGeometry(candidates.Select(i => supports[i])).Union()).Covers(g))
                    continue;
                findings.Add(rule.Finding(view, building, $"{Describe(building)} doesn't stand on land or a supporting structure."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1142A</c> (Warning; S-101 DCEG §6.2, §7.2): a
    /// Building or Landmark that is the structure of a LightAllAround (other
    /// than a flood or strip light, <c>categoryOfLight</c> 8 or 9) has
    /// <c>function</c> 33 (light support).
    /// </summary>
    public static IValidationRule<S101DatasetView> AllAroundLightSupport { get; } = Check(
        "101_1142A", "A building or landmark carrying a light is a light support",
        (view, rule) => LightSupports(view, rule, "LightAllAround", light => !Values(light, "categoryOfLight").Overlaps(["8", "9"])));

    /// <summary>
    /// <c>S158-101-101_1142B</c> (Warning; S-101 DCEG §6.2, §7.2): a
    /// Building or Landmark that is the structure of a LightSectored has
    /// <c>function</c> 33 (light support).
    /// </summary>
    public static IValidationRule<S101DatasetView> SectoredLightSupport { get; } = Check(
        "101_1142B", "A building or landmark carrying a sectored light is a light support",
        (view, rule) => LightSupports(view, rule, "LightSectored", _ => true));

    /// <summary>
    /// <c>S158-101-101_1144</c> (Warning; S-101 DCEG §6.6.1, §6.8.1): a
    /// Bridge with a SpanOpening in its BridgeAggregation has
    /// <c>openingBridge</c> true.
    /// </summary>
    public static IValidationRule<S101DatasetView> OpeningBridgeFlagged { get; } = Check(
        "101_1144", "A bridge with an opening span is an opening bridge",
        (view, rule) => BridgeSpans(view)
            .Where(b => b.Spans.Contains("SpanOpening") && !IsTrue(S101ValidationIndex.Attribute(b.Bridge, "openingBridge").Value))
            .Select(b => rule.Finding(view, b.Bridge, $"{Describe(b.Bridge)} has a SpanOpening but openingBridge isn't true.")));

    /// <summary>
    /// <c>S158-101-101_1145</c> (Warning; S-101 DCEG §6.6.1, §6.7.1): a
    /// Bridge whose BridgeAggregation has a SpanFixed and no SpanOpening has
    /// <c>openingBridge</c> false.
    /// </summary>
    public static IValidationRule<S101DatasetView> FixedBridgeFlagged { get; } = Check(
        "101_1145", "A bridge with only fixed spans isn't an opening bridge",
        (view, rule) => BridgeSpans(view)
            .Where(b => b.Spans.Contains("SpanFixed") && !b.Spans.Contains("SpanOpening")
                && S101ValidationIndex.Attribute(b.Bridge, "openingBridge").Value is not ("0" or "false" or "False"))
            .Select(b => rule.Finding(view, b.Bridge, $"{Describe(b.Bridge)} has only fixed spans but openingBridge isn't false.")));

    /// <summary>
    /// <c>S158-101-101_1148</c> (Warning; S-101 DCEG §6.6.1): a Bridge in a
    /// BridgeAggregation lies over navigable water (a DepthArea, DredgedArea
    /// or UnsurveyedArea). A Bridge without geometry is placed by its
    /// components.
    /// </summary>
    public static IValidationRule<S101DatasetView> AggregatedBridgeOverWater { get; } = Check(
        "101_1148", "An aggregated bridge crosses navigable water",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var water = NavigableWater(index, view);
            var findings = new List<ValidationFinding>();
            foreach (var (bridgeId, parts) in BridgeParts(index))
            {
                var bridge = view.Features.First(f => f.Raw.RecordId == bridgeId);
                var geometries = (index.Geometry(bridge) is { IsEmpty: false } own ? [own] : parts.Select(index.Geometry))
                    .OfType<Geometry>().Where(g => !g.IsEmpty).ToList();
                if (geometries.Count == 0 || geometries.Any(g => OverWater(water, g))) continue;
                findings.Add(rule.Finding(view, bridge, $"{Describe(bridge)} is in a BridgeAggregation but doesn't cross navigable water."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1152</c> (Warning; S-101 DCEG §6.7.1–§6.11.1,
    /// §8.7.1): a vertical clearance of 10 m or more is given in whole metres.
    /// </summary>
    public static IValidationRule<S101DatasetView> LargeClearanceWholeMetres { get; } = Check(
        "101_1152", "A vertical clearance of 10 m or more is in whole metres",
        (view, rule) => view.Features
            .Select(f => (Feature: f, Value: VerticalClearances.SelectMany(c => Nested(f.Attributes, c, "verticalClearanceValue"))
                .FirstOrDefault(v => v.Contains('.', StringComparison.Ordinal) && ParseNumber(v) is >= 10)))
            .Where(c => c.Value is not null)
            .Select(c => rule.Finding(view, c.Feature, $"{Describe(c.Feature)} has verticalClearanceValue {c.Value}, a clearance of 10 m or more with decimals.")));

    /// <summary>
    /// <c>S158-101-101_1154</c> (Warning; S-101 DCEG §6.7.1, §6.8.2): a
    /// SpanFixed or SpanOpening lies over navigable water (a DepthArea,
    /// DredgedArea or UnsurveyedArea).
    /// </summary>
    public static IValidationRule<S101DatasetView> SpanOverWater { get; } = Check(
        "101_1154", "A bridge span lies over navigable water",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var spans = Located(index, view.OfType("SpanFixed").Concat(view.OfType("SpanOpening"))).ToList();
            if (spans.Count == 0) return [];
            var water = NavigableWater(index, view);
            return spans.Where(s => !OverWater(water, s.Geometry))
                .Select(s => rule.Finding(view, s.Feature, $"{Describe(s.Feature)} isn't over navigable water."));
        });

    /// <summary>
    /// <c>S158-101-101_1158</c> (Warning; S-101 DCEG §6.11.1): a disused
    /// PipelineOverhead (<c>status</c> 4, not in use) has no
    /// <c>categoryOfPipelinePipe</c> or <c>product</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> DisusedPipelineHasNoProduct { get; } = Check(
        "101_1158", "A disused overhead pipeline has no pipe category or product",
        (view, rule) => view.OfType("PipelineOverhead")
            .Where(p => Values(p, "status").Contains("4")
                && (Values(p, "categoryOfPipelinePipe").Count > 0 || Values(p, "product").Count > 0))
            .Select(p => rule.Finding(view, p, $"{Describe(p)} isn't in use but has categoryOfPipelinePipe or product.")));

    /// <summary>
    /// <c>S158-101-101_1161</c> (Warning; S-101 DCEG §6.12.1, §7.4, §8,
    /// §13–§14): a surface that is always dry (<c>waterLevelEffect</c> 2)
    /// lies on LandArea surfaces.
    /// </summary>
    public static IValidationRule<S101DatasetView> DrySurfaceOnLand { get; } = Check(
        "101_1161", "An always dry surface lies on land",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var dry = Located(index, view.Features.Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface
                && !string.Equals(f.FeatureTypeAcronym, "LandArea", StringComparison.OrdinalIgnoreCase)
                && S101ValidationIndex.Attribute(f, "waterLevelEffect").Value == "2")).ToList();
            if (dry.Count == 0) return [];
            var land = Located(index, view.OfType("LandArea").Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface)).Select(l => l.Geometry).ToList();
            var findings = new List<ValidationFinding>();
            foreach (var (f, g) in dry)
            {
                var under = land.Where(l => l.EnvelopeInternal.Intersects(g.EnvelopeInternal)).ToList();
                if (under.Count > 0 && S101ValidationIndex.Tolerant(under.Count == 1 ? under[0] : g.Factory.BuildGeometry(under).Union()).Covers(g)) continue;
                findings.Add(rule.Finding(view, f, $"{Describe(f)} is always dry but doesn't lie on a LandArea surface."));
            }
            return findings;
        });

    // ── S-101 DCEG §8: ports ────────────────────────────────────────────

    /// <summary>
    /// <c>S158-101-101_1173</c> (Warning; S-101 DCEG §8.3.1, §8.18.1,
    /// §8.19.1): an edge of a Pontoon, Hulk or FloatingDock surface that a
    /// Coastline or curve ShorelineConstruction runs along is also the edge
    /// of a LandArea surface.
    /// </summary>
    public static IValidationRule<S101DatasetView> FloatingEdgeOnLand { get; } = Check(
        "101_1173", "A floating structure's shore edge is on land",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var floating = Located(index, new[] { "Pontoon", "Hulk", "FloatingDock" }.SelectMany(view.OfType)
                .Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface)).ToList();
            if (floating.Count == 0) return [];
            var shores = Curves(index, view.OfType("Coastline").Concat(view.OfType("ShorelineConstruction"))).ToList();
            var land = Located(index, view.OfType("LandArea").Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface)).ToList();
            var findings = new List<ValidationFinding>();
            foreach (var (f, _) in floating)
            {
                foreach (var curve in index.Segments(f).Select(s => s.Curve).Distinct())
                {
                    if (index.CurveLine(curve) is not { } line) continue;
                    if (!shores.Any(s => SharesCurve(index, curve, line, s)) || land.Any(l => SharesCurve(index, curve, line, l))) continue;
                    findings.Add(rule.Finding(view, f, $"{Describe(f)} has an edge on the shore line that isn't the edge of a LandArea."));
                    break;
                }
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1180</c> (Warning; S-101 DCEG §8.9.1): a Canal
    /// surface doesn't have the extent of a SeaAreaNamedWaterArea.
    /// </summary>
    public static IValidationRule<S101DatasetView> CanalNotSeaArea { get; } = Check(
        "101_1180", "A canal doesn't repeat a named sea area",
        (view, rule) => EqualsSeaArea(view, rule, "Canal"));

    /// <summary>
    /// <c>S158-101-101_1191</c> (Warning; S-101 DCEG §8.20.1, §9.1.1): a
    /// DockArea doesn't have the extent of a SeaAreaNamedWaterArea.
    /// </summary>
    public static IValidationRule<S101DatasetView> DockNotSeaArea { get; } = Check(
        "101_1191", "A dock area doesn't repeat a named sea area",
        (view, rule) => EqualsSeaArea(view, rule, "DockArea"));

    /// <summary>
    /// <c>S158-101-101_1193</c> (Warning; S-101 DCEG §8.22.1, §9.1.1): a
    /// LockBasin doesn't have the extent of a SeaAreaNamedWaterArea.
    /// </summary>
    public static IValidationRule<S101DatasetView> LockBasinNotSeaArea { get; } = Check(
        "101_1193", "A lock basin doesn't repeat a named sea area",
        (view, rule) => EqualsSeaArea(view, rule, "LockBasin"));

    /// <summary>
    /// The Warning checks on natural features, cultural features, landmarks
    /// and ports, of S-101 DCEG §5–§8, in check-id order.
    /// </summary>
    private static IValidationRule<S101DatasetView>[] S158Part101FeatureWarningRules =>
    [
        CoastlineNotOnCurveConstruction,
        CoastlineNotOnLandConstruction,
        MarshCoastlineMarshy,
        CliffToplineNotOnCoastline,
        GlacierCoastline,
        RapidsOnRiverOrWater,
        RapidsOnLand,
        WaterfallOnRiver,
        SaltPanCoastlineFlat,
        LandRegionOnLand,
        LandRegionNameOwn,
        WaterOutsideBuiltUpArea,
        BuiltUpAreaNotSplit,
        BuildingSupported,
        AllAroundLightSupport,
        SectoredLightSupport,
        OpeningBridgeFlagged,
        FixedBridgeFlagged,
        AggregatedBridgeOverWater,
        LargeClearanceWholeMetres,
        SpanOverWater,
        DisusedPipelineHasNoProduct,
        DrySurfaceOnLand,
        FloatingEdgeOnLand,
        CanalNotSeaArea,
        DockNotSeaArea,
        LockBasinNotSeaArea,
    ];

    // ── helpers ─────────────────────────────────────────────────────────

    /// <summary>
    /// One finding for each Coastline that <paramref name="select"/> accepts
    /// and that shares line work with one of <paramref name="others"/>.
    /// </summary>
    private static List<ValidationFinding> CoastlinesAlong(
        S101DatasetView view, S158CheckRule rule, Func<S101FeatureView, bool> select, IEnumerable<S101FeatureView> others,
        Func<S101FeatureView, S101FeatureView, ValidationMessage> message)
    {
        var index = S101ValidationIndex.For(view);
        var targets = Located(index, others).ToList();
        if (targets.Count == 0) return [];
        var findings = new List<ValidationFinding>();
        foreach (var (coast, g) in Curves(index, view.OfType("Coastline").Where(select)))
        {
            var target = targets.FirstOrDefault(t => Coincident(index, coast, g, t.Feature, t.Geometry));
            if (target.Feature is not null)
                findings.Add(rule.Finding(view, coast, message(coast, target.Feature)));
        }
        return findings;
    }

    /// <summary>The <c>featureName</c> instances of a feature as name and language (English when unknown).</summary>
    private static HashSet<(string Name, string Language)> NamesWithLanguage(S101FeatureView f)
        => [.. Children(f, 0, "featureName")
            .SelectMany(n => ValuesUnder(f, n, "name").Select(name => (name, ValuesUnder(f, n, "language").FirstOrDefault() ?? "eng")))];

    /// <summary>
    /// One finding for each <paramref name="type"/> surface that shares a
    /// boundary with an earlier one with the same attribute values.
    /// </summary>
    private static List<ValidationFinding> SplitSurfaces(S101DatasetView view, S158CheckRule rule, string type)
    {
        var index = S101ValidationIndex.For(view);
        var surfaces = Located(index, view.OfType(type).Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface)).ToList();
        var findings = new List<ValidationFinding>();
        for (int i = 1; i < surfaces.Count; i++)
        {
            var (f, g) = surfaces[i];
            var signature = AttributeSignature(f);
            var other = surfaces.Take(i).FirstOrDefault(c => AttributeSignature(c.Feature) == signature && Coincident(index, f, g, c.Feature, c.Geometry));
            if (other.Feature is not null)
                findings.Add(rule.Finding(view, f, $"{Describe(f)} shares a boundary with {Describe(other.Feature)}, which has the same attribute values."));
        }
        return findings;
    }

    /// <summary>
    /// One finding for each Building or Landmark that is the structure of a
    /// <paramref name="lightType"/> that <paramref name="select"/> accepts
    /// and has no <c>function</c> 33 (light support).
    /// </summary>
    private static IEnumerable<ValidationFinding> LightSupports(S101DatasetView view, S158CheckRule rule, string lightType, Func<S101FeatureView, bool> select)
        => S101ValidationIndex.For(view).Associated("StructureEquipment", "theStructure")
            .Where(p => p.First.FeatureTypeAcronym is "Building" or "Landmark"
                && string.Equals(p.Second.FeatureTypeAcronym, lightType, StringComparison.OrdinalIgnoreCase) && select(p.Second)
                && !Values(p.First, "function").Contains("33"))
            .DistinctBy(p => p.First.Raw.RecordId)
            .Select(p => rule.Finding(view, p.First, $"{Describe(p.First)} carries {Describe(p.Second)} but its function isn't 33 (light support)."));

    /// <summary>Each Bridge with the feature types of its BridgeAggregation components.</summary>
    private static IEnumerable<(S101FeatureView Bridge, HashSet<string> Spans)> BridgeSpans(S101DatasetView view)
        => S101ValidationIndex.For(view).Associated("BridgeAggregation", "theCollection")
            .Where(p => string.Equals(p.First.FeatureTypeAcronym, "Bridge", StringComparison.OrdinalIgnoreCase))
            .GroupBy(p => p.First.Raw.RecordId)
            .Select(g => (g.First().First, g.Select(p => p.Second.FeatureTypeAcronym ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase)));

    /// <summary>The navigable water surfaces (<see cref="NavigableWaterTypes"/>).</summary>
    private static List<Geometry> NavigableWater(S101ValidationIndex index, S101DatasetView view)
        => [.. Located(index, NavigableWaterTypes.SelectMany(view.OfType).Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface)).Select(w => w.Geometry)];

    /// <summary>
    /// Whether <paramref name="g"/> lies over one of <paramref name="water"/>:
    /// a point in it, or more than the tolerance of a line or surface in it.
    /// </summary>
    private static bool OverWater(List<Geometry> water, Geometry g)
        => water.Any(w => Grow(w.EnvelopeInternal).Intersects(g.EnvelopeInternal) && g.Dimension switch
        {
            Dimension.Point => w.IsWithinDistance(g, S101ValidationIndex.Tolerance),
            Dimension.Curve => w.Intersection(g).Length > S101ValidationIndex.Tolerance,
            _ => S101ValidationIndex.OverlapBeyondTolerance(g, w),
        });
}
