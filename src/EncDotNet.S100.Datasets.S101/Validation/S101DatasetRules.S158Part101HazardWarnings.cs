using EncDotNet.S100.Validation;
using NetTopologySuite.Geometries.Prepared;

namespace EncDotNet.S100.Datasets.S101.Validation;

// S-158:101 Ed 1.1.0 Warning checks on hazards, cables and pipelines (S-101
// DCEG §13–§14), issue #1826.
public static partial class S101DatasetRules
{
    // The point features whose shallowest one a surface Wreck or Obstruction
    // repeats (S-101 DCEG §13.5.1, §13.6.1, check 101_1248).
    private static readonly string[] PointDangerTypes = ["MarineFarmCulture", "Obstruction", "UnderwaterAwashRock", "Wreck"];

    // The attributes check 101_1248 compares.
    private static readonly string[] DangerAttributes = ["expositionOfSounding", "qualityOfVerticalMeasurement", "valueOfSounding", "waterLevelEffect"];

    // ── S-101 DCEG §13: hazards ─────────────────────────────────────────

    /// <summary>
    /// <c>S158-101-101_1236</c> (Warning; S-101 DCEG §13.4.1): an
    /// UnderwaterAwashRock's <c>valueOfSounding</c>,
    /// <c>qualityOfVerticalMeasurement</c>, <c>waterLevelEffect</c> and
    /// <c>techniqueOfVerticalMeasurement</c> match a row of the check's linked
    /// table.
    /// </summary>
    public static IValidationRule<S101DatasetView> RockAttributesLogical { get; } = Check(
        "101_1236", "A rock's sounding attributes go together",
        (view, rule) => CombinationFindings(view, rule, "UnderwaterAwashRock", S158Part101LinkedTables.UnderwaterAwashRockCombinations));

    /// <summary>
    /// <c>S158-101-101_1237</c> (Warning; S-101 DCEG §13.4.1): an
    /// UnderwaterAwashRock shoaler than its surroundings
    /// (<c>expositionOfSounding</c> 2) has a known <c>valueOfSounding</c> no
    /// deeper than the known <c>depthRangeMinimumValue</c> of the DepthArea or
    /// DredgedArea it lies in.
    /// </summary>
    public static IValidationRule<S101DatasetView> ShoalRockShoalerThanArea { get; } = Check(
        "101_1237", "A rock shoaler than its surroundings is no deeper than its depth area",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var rocks = Located(index, view.OfType("UnderwaterAwashRock")
                .Where(r => S101ValidationIndex.Attribute(r, "expositionOfSounding").Value == "2" && S101ValidationIndex.Number(r, "valueOfSounding") is not null)).ToList();
            if (rocks.Count == 0) return [];
            var areas = Located(index, view.OfType("DepthArea").Concat(view.OfType("DredgedArea"))
                    .Where(a => S101ValidationIndex.PrimitiveOf(a) == S101Primitive.Surface && S101ValidationIndex.Number(a, "depthRangeMinimumValue") is not null))
                .Select(a => (a.Feature, a.Geometry, Area: S101ValidationIndex.Tolerant(a.Geometry)))
                .ToList();
            var findings = new List<ValidationFinding>();
            foreach (var (rock, g) in rocks)
            {
                var depth = S101ValidationIndex.Number(rock, "valueOfSounding") ?? 0;
                var area = areas.FirstOrDefault(a => a.Geometry.EnvelopeInternal.Covers(g.EnvelopeInternal) && a.Area.Covers(g)
                    && depth > (S101ValidationIndex.Number(a.Feature, "depthRangeMinimumValue") ?? 0));
                if (area.Feature is not null)
                    findings.Add(rule.Finding(view, rock,
                        $"{Describe(rock)} is shoaler than its surroundings at {depth:0.###} m, deeper than the depthRangeMinimumValue {(S101ValidationIndex.Number(area.Feature, "depthRangeMinimumValue") ?? 0):0.###} m of {Describe(area.Feature)}."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1247</c> (Warning; S-101 DCEG §13.5.1): a Wreck's
    /// <c>valueOfSounding</c>, <c>waterLevelEffect</c>, <c>categoryOfWreck</c>,
    /// <c>qualityOfVerticalMeasurement</c>, <c>height</c> and
    /// <c>techniqueOfVerticalMeasurement</c> match a row of the check's linked
    /// table.
    /// </summary>
    public static IValidationRule<S101DatasetView> WreckAttributesLogical { get; } = Check(
        "101_1247", "A wreck's sounding attributes go together",
        (view, rule) => CombinationFindings(view, rule, "Wreck", S158Part101LinkedTables.WreckCombinations));

    /// <summary>
    /// <c>S158-101-101_1248</c> (Warning; S-101 DCEG §13.5.1, §13.6.1): a
    /// surface Wreck or Obstruction has the <c>expositionOfSounding</c>,
    /// <c>qualityOfVerticalMeasurement</c>, vertical uncertainty
    /// (<c>verticalUncertainty.uncertaintyFixed</c>, on the feature or a
    /// SpatialQuality), <c>valueOfSounding</c> and <c>waterLevelEffect</c> of
    /// the shallowest point MarineFarmCulture, Obstruction,
    /// UnderwaterAwashRock or Wreck in it.
    /// </summary>
    public static IValidationRule<S101DatasetView> DangerAreaFromShoalest { get; } = Check(
        "101_1248", "A wreck or obstruction area repeats its shoalest danger",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var surfaces = Located(index, view.OfType("Wreck").Concat(view.OfType("Obstruction"))
                .Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface)).ToList();
            if (surfaces.Count == 0) return [];
            var points = Located(index, PointDangerTypes.SelectMany(view.OfType)
                    .Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Point && S101ValidationIndex.Number(f, "valueOfSounding") is not null))
                .ToList();
            var findings = new List<ValidationFinding>();
            foreach (var (area, g) in surfaces)
            {
                var cover = S101ValidationIndex.Tolerant(g);
                var shoalest = points.Where(p => g.EnvelopeInternal.Covers(p.Geometry.EnvelopeInternal) && cover.Covers(p.Geometry))
                    .OrderBy(p => S101ValidationIndex.Number(p.Feature, "valueOfSounding"))
                    .FirstOrDefault();
                if (shoalest.Feature is null) continue;
                var differs = DangerAttributes.FirstOrDefault(a => !DangerValues(view, area, a).SetEquals(DangerValues(view, shoalest.Feature, a)));
                differs ??= DangerValues(view, area, "uncertaintyFixed").SetEquals(DangerValues(view, shoalest.Feature, "uncertaintyFixed")) ? null : "verticalUncertainty";
                if (differs is not null)
                    findings.Add(rule.Finding(view, area, $"{Describe(area)} has a different {differs} from {Describe(shoalest.Feature)}, the shoalest danger in it."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1249</c> (Warning; S-101 DCEG §13.5.1): a Wreck with a
    /// known <c>height</c> is partly submerged at high water or always dry
    /// (<c>waterLevelEffect</c> 1 or 2).
    /// </summary>
    public static IValidationRule<S101DatasetView> WreckHeightAboveWater { get; } = Check(
        "101_1249", "A wreck with a height shows above water",
        (view, rule) => view.OfType("Wreck")
            .Where(w => S101ValidationIndex.Number(w, "height") is not null && S101ValidationIndex.Attribute(w, "waterLevelEffect").Value is not ("1" or "2"))
            .Select(w => rule.Finding(view, w, $"{Describe(w)} has a height but its waterLevelEffect isn't 1 or 2.")));

    /// <summary>
    /// <c>S158-101-101_1253</c> (Warning; S-101 DCEG §13.6.1.1, §24.5.1): a
    /// mangrove Obstruction surface (<c>categoryOfObstruction</c> 23) that
    /// doesn't share line work with a Coastline has a SpatialQuality with
    /// <c>qualityOfHorizontalMeasurement</c> 4 (approximate).
    /// </summary>
    public static IValidationRule<S101DatasetView> MangroveApproximate { get; } = Check(
        "101_1253", "A mangrove area is of approximate position",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var doc = view.Raw;
            var mangroves = Located(index, view.OfType("Obstruction").Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface
                && Values(f, "categoryOfObstruction").Contains("23")
                && !SpatialQualityRows(doc, f).Any(r => Nested(r, null, "qualityOfHorizontalMeasurement").Contains("4")))).ToList();
            if (mangroves.Count == 0) return [];
            var coasts = Curves(index, view.OfType("Coastline")).ToList();
            return mangroves.Where(m => !coasts.Any(c => Coincident(index, m.Feature, m.Geometry, c.Feature, c.Geometry)))
                .Select(m => rule.Finding(view, m.Feature, $"{Describe(m.Feature)} is mangrove but has no SpatialQuality with qualityOfHorizontalMeasurement 4 (approximate)."));
        });

    /// <summary>
    /// <c>S158-101-101_1261</c> (Warning; S-101 DCEG §13.6.1): an
    /// Obstruction's <c>valueOfSounding</c>, <c>waterLevelEffect</c>,
    /// <c>qualityOfVerticalMeasurement</c>, <c>height</c> and
    /// <c>techniqueOfVerticalMeasurement</c> match a row of the check's linked
    /// table.
    /// </summary>
    public static IValidationRule<S101DatasetView> ObstructionAttributesLogical { get; } = Check(
        "101_1261", "An obstruction's sounding attributes go together",
        (view, rule) => CombinationFindings(view, rule, "Obstruction", S158Part101LinkedTables.ObstructionCombinations));

    /// <summary>
    /// <c>S158-101-101_1262</c> (Warning; S-101 DCEG §13.6.1): an Obstruction
    /// with a <c>product</c> is a wellhead or diffuser
    /// (<c>categoryOfObstruction</c> 2 or 3).
    /// </summary>
    public static IValidationRule<S101DatasetView> ObstructionProductCategory { get; } = Check(
        "101_1262", "An obstruction with a product is a wellhead or diffuser",
        (view, rule) => view.OfType("Obstruction")
            .Where(o => S101ValidationIndex.Attribute(o, "product").Present && !Values(o, "categoryOfObstruction").Overlaps(["2", "3"]))
            .Select(o => rule.Finding(view, o, $"{Describe(o)} has a product but isn't a wellhead or diffuser (categoryOfObstruction 2 or 3).")));

    /// <summary>
    /// <c>S158-101-101_1263</c> (Warning; S-101 DCEG §13.6.1): an Obstruction
    /// that is partly submerged at high water or always dry
    /// (<c>waterLevelEffect</c> 1 or 2) has a <c>height</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> DryObstructionHasHeight { get; } = Check(
        "101_1263", "An obstruction above water has a height",
        (view, rule) => view.OfType("Obstruction")
            .Where(o => S101ValidationIndex.Attribute(o, "waterLevelEffect").Value is "1" or "2" && !S101ValidationIndex.Attribute(o, "height").Present)
            .Select(o => rule.Finding(view, o, $"{Describe(o)} shows above water but has no height.")));

    /// <summary>
    /// <c>S158-101-101_1264</c> (Warning; S-101 DCEG §13.6.1): a floating
    /// Obstruction (<c>waterLevelEffect</c> 7) has <c>height</c> encoded as
    /// unknown (present with an empty value).
    /// </summary>
    public static IValidationRule<S101DatasetView> FloatingObstructionHeightUnknown { get; } = Check(
        "101_1264", "A floating obstruction's height is unknown",
        (view, rule) => view.OfType("Obstruction")
            .Where(o => S101ValidationIndex.Attribute(o, "waterLevelEffect").Value == "7"
                && S101ValidationIndex.Attribute(o, "height") is not (true, null or ""))
            .Select(o => rule.Finding(view, o, $"{Describe(o)} is floating but its height isn't encoded as unknown.")));

    /// <summary>
    /// <c>S158-101-101_1267</c> (Warning; S-101 DCEG §13.6): a curve
    /// Obstruction doesn't run along the boundary of a surface Obstruction.
    /// </summary>
    public static IValidationRule<S101DatasetView> ObstructionCurveNotOnSurface { get; } = Check(
        "101_1267", "An obstruction curve doesn't run along an obstruction surface",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var surfaces = Located(index, view.OfType("Obstruction").Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface)).ToList();
            if (surfaces.Count == 0) return [];
            return Curves(index, view.OfType("Obstruction"))
                .Select(c => (c.Feature, Surface: surfaces.FirstOrDefault(s => Coincident(index, c.Feature, c.Geometry, s.Feature, s.Geometry)).Feature))
                .Where(c => c.Surface is not null)
                .Select(c => rule.Finding(view, c.Feature, $"{Describe(c.Feature)} runs along the boundary of {Describe(c.Surface)}."));
        });

    /// <summary>
    /// <c>S158-101-101_1272</c> (Warning; S-101 DCEG §13.10.1): a
    /// MarineFarmCulture's <c>waterLevelEffect</c>, <c>valueOfSounding</c>,
    /// <c>qualityOfVerticalMeasurement</c>, <c>height</c> and
    /// <c>techniqueOfVerticalMeasurement</c> match a row of the check's linked
    /// table.
    /// </summary>
    public static IValidationRule<S101DatasetView> MarineFarmAttributesLogical { get; } = Check(
        "101_1272", "A marine farm's sounding attributes go together",
        (view, rule) => CombinationFindings(view, rule, "MarineFarmCulture", S158Part101LinkedTables.MarineFarmCultureCombinations));

    // ── S-101 DCEG §14: cables and pipelines ────────────────────────────

    /// <summary>
    /// <c>S158-101-101_1274</c> (Warning; S-101 DCEG §14.2.1): a
    /// CableSubmarine doesn't run onto a LandArea surface.
    /// </summary>
    public static IValidationRule<S101DatasetView> SubmarineCableOffLand { get; } = Check(
        "101_1274", "A submarine cable doesn't run onto land",
        (view, rule) => OntoLand(view, rule, view.OfType("CableSubmarine"),
            (cable, land) => $"{Describe(cable)} runs onto {Describe(land)}."));

    /// <summary>
    /// <c>S158-101-101_1275</c> (Warning; S-101 DCEG §14.2.1): a disused
    /// CableSubmarine (<c>status</c> 4) has no <c>categoryOfCable</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> DisusedCableHasNoCategory { get; } = Check(
        "101_1275", "A disused submarine cable has no cable category",
        (view, rule) => view.OfType("CableSubmarine")
            .Where(c => Values(c, "status").Contains("4") && S101ValidationIndex.Attribute(c, "categoryOfCable").Present)
            .Select(c => rule.Finding(view, c, $"{Describe(c)} isn't in use but has categoryOfCable.")));

    /// <summary>
    /// <c>S158-101-101_1276</c> (Warning; S-101 DCEG §14.3.1): a CableArea
    /// doesn't lie in or overlap a LandArea surface.
    /// </summary>
    public static IValidationRule<S101DatasetView> CableAreaOffLand { get; } = Check(
        "101_1276", "A cable area doesn't overlap land",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var cableAreas = Located(index, view.OfType("CableArea").Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface)).ToList();
            if (cableAreas.Count == 0) return [];
            var land = Located(index, view.OfType("LandArea").Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface)).ToList();
            var findings = new List<ValidationFinding>();
            foreach (var (area, g) in cableAreas)
            {
                var hit = land.FirstOrDefault(l => S101ValidationIndex.OverlapBeyondTolerance(g, l.Geometry));
                if (hit.Feature is not null) findings.Add(rule.Finding(view, area, $"{Describe(area)} lies in or overlaps {Describe(hit.Feature)}."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1277</c> (Warning; S-101 DCEG §14.4.1): a disused
    /// PipelineSubmarineOnLand or SubmarinePipelineArea (<c>status</c> 4) has
    /// no <c>categoryOfPipelinePipe</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> DisusedPipelineHasNoCategory { get; } = Check(
        "101_1277", "A disused submarine pipeline has no pipe category",
        (view, rule) => view.OfType("PipelineSubmarineOnLand").Concat(view.OfType("SubmarinePipelineArea"))
            .Where(p => Values(p, "status").Contains("4") && S101ValidationIndex.Attribute(p, "categoryOfPipelinePipe").Present)
            .Select(p => rule.Finding(view, p, $"{Describe(p)} isn't in use but has categoryOfPipelinePipe.")));

    /// <summary>
    /// <c>S158-101-101_1278</c> (Warning; S-101 DCEG §14.4.1): a
    /// PipelineSubmarineOnLand with a known <c>buriedDepth</c> doesn't run
    /// onto a LandArea surface.
    /// </summary>
    public static IValidationRule<S101DatasetView> BuriedPipelineOffLand { get; } = Check(
        "101_1278", "A buried pipeline doesn't run onto land",
        (view, rule) => OntoLand(view, rule,
            view.OfType("PipelineSubmarineOnLand").Where(p => S101ValidationIndex.Number(p, "buriedDepth") is not null),
            (pipeline, land) => $"{Describe(pipeline)} has a buriedDepth but runs onto {Describe(land)}."));

    /// <summary>
    /// The Warning checks on hazards, cables and pipelines, of S-101 DCEG
    /// §13–§14, in check-id order.
    /// </summary>
    private static IValidationRule<S101DatasetView>[] S158Part101HazardWarningRules =>
    [
        RockAttributesLogical,
        ShoalRockShoalerThanArea,
        WreckAttributesLogical,
        DangerAreaFromShoalest,
        WreckHeightAboveWater,
        MangroveApproximate,
        ObstructionAttributesLogical,
        ObstructionProductCategory,
        DryObstructionHasHeight,
        FloatingObstructionHeightUnknown,
        ObstructionCurveNotOnSurface,
        MarineFarmAttributesLogical,
        SubmarineCableOffLand,
        DisusedCableHasNoCategory,
        CableAreaOffLand,
        DisusedPipelineHasNoCategory,
        BuriedPipelineOffLand,
    ];

    // ── helpers ─────────────────────────────────────────────────────────

    /// <summary>One finding for each <paramref name="type"/> whose attributes match no row of <paramref name="rows"/>.</summary>
    private static IEnumerable<ValidationFinding> CombinationFindings(
        S101DatasetView view, S158CheckRule rule, string type, IReadOnlyList<S158AttributeCombination> rows)
        => view.OfType(type)
            .Where(f => !rows.Any(row => MatchesRow(f, row)))
            .Select(f => rule.Finding(view, f, $"{Describe(f)} has a combination of sounding attributes that the check's table doesn't list."));

    private static bool MatchesRow(S101FeatureView f, S158AttributeCombination row)
    {
        var sounding = S101ValidationIndex.Attribute(f, "valueOfSounding");
        return row.ValueOfSounding.Matches(sounding.Present, string.IsNullOrEmpty(sounding.Value) ? null : ParseNumber(sounding.Value))
            && MatchesCondition(row.WaterLevelEffect, f, "waterLevelEffect")
            && MatchesCondition(row.QualityOfVerticalMeasurement, f, "qualityOfVerticalMeasurement")
            && MatchesCondition(row.TechniqueOfVerticalMeasurement, f, "techniqueOfVerticalMeasurement")
            && MatchesCondition(row.CategoryOfWreck, f, "categoryOfWreck")
            && MatchesCondition(row.Height, f, "height");
    }

    /// <summary>
    /// Whether a top-level attribute (all its instances) meets a table cell:
    /// absent, unknown (present with no known value) or any known value the
    /// cell allows.
    /// </summary>
    private static bool MatchesCondition(S158ValueCondition condition, S101FeatureView f, string acronym)
    {
        var rows = f.Attributes.Where(a => a.ParentIndex == 0 && string.Equals(a.Acronym, acronym, StringComparison.OrdinalIgnoreCase)).ToList();
        if (rows.Count == 0) return condition.Matches(false, null);
        var known = rows.Select(r => ParseNumber(r.Value ?? "")).OfType<double>().ToList();
        if (known.Count == 0) return condition.Matches(true, null);
        return known.Any(v => condition.Matches(true, (int)Math.Round(v)));
    }

    /// <summary>
    /// The known values of a danger's <paramref name="attribute"/>, top-level
    /// or (for <c>uncertaintyFixed</c>) under <c>verticalUncertainty</c> on the
    /// feature or its SpatialQuality records, normalised as numbers.
    /// </summary>
    private static HashSet<double> DangerValues(S101DatasetView view, S101FeatureView f, string attribute)
    {
        var values = attribute == "uncertaintyFixed"
            ? SpatialQualityRows(view.Raw, f).Prepend([.. f.Attributes]).SelectMany(r => Nested(r, "verticalUncertainty", "uncertaintyFixed"))
            : Values(f, attribute);
        return [.. values.Select(ParseNumber).OfType<double>()];
    }

    /// <summary>One finding for each of <paramref name="features"/> that reaches into a LandArea surface.</summary>
    private static List<ValidationFinding> OntoLand(S101DatasetView view, S158CheckRule rule, IEnumerable<S101FeatureView> features,
        Func<S101FeatureView, S101FeatureView, ValidationMessage> message)
    {
        var index = S101ValidationIndex.For(view);
        var located = Located(index, features).ToList();
        if (located.Count == 0) return [];
        var land = Located(index, view.OfType("LandArea").Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface)).ToList();
        var interiors = new IPreparedGeometry?[land.Count];
        var findings = new List<ValidationFinding>();
        foreach (var (f, g) in located)
        {
            var hit = Enumerable.Range(0, land.Count).FirstOrDefault(i => land[i].Geometry.EnvelopeInternal.Intersects(g.EnvelopeInternal)
                && (interiors[i] ??= S101ValidationIndex.Interior(land[i].Geometry)).Intersects(g), -1);
            if (hit >= 0) findings.Add(rule.Finding(view, f, message(f, land[hit].Feature)));
        }
        return findings;
    }
}
