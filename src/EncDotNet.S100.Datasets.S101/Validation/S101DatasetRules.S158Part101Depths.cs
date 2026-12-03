using System.Globalization;
using EncDotNet.S100.Validation;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using NetTopologySuite.Index.Strtree;

namespace EncDotNet.S100.Datasets.S101.Validation;

// S-158:101 Ed 1.1.0 Error checks on depths (S-101 DCEG §11) and on
// obstructions and hazards (S-101 DCEG §13), issue #1826.
public static partial class S101DatasetRules
{
    // S-101 DCEG §13.4.1, §13.5.1, §13.6.1: expositionOfSounding values.
    private const int WithinRange = 1;
    private const int ShoalerThanRange = 2;
    private const int DeeperThanRange = 3;

    // ── S-101 DCEG §11: depths ──────────────────────────────────────────

    /// <summary>
    /// <c>S158-101-101_1197</c> (Error; S-101 DCEG §11.3.1): a sounding
    /// inside a DepthArea isn't equal to the area's
    /// <c>depthRangeMinimumValue</c>, unless the area is an isolated shallow
    /// area.
    /// </summary>
    /// <remarks>
    /// A DepthArea is an isolated shallow area when every skin of the earth
    /// feature that shares a curve with it is a DepthArea or DredgedArea whose
    /// <c>depthRangeMinimumValue</c> is at least its own
    /// <c>depthRangeMaximumValue</c>: a shoal surrounded by deeper water, whose
    /// least depth is the sounding.
    /// </remarks>
    public static IValidationRule<S101DatasetView> SoundingNotOnDepthAreaMinimum { get; } = Check(
        "101_1197", "A sounding in a depth area isn't equal to the area's minimum depth",
        (view, rule) =>
        {
            var isolated = IsolatedShallowAreas(view);
            return SoundingsAgainst(view, rule, ["DepthArea"],
                (depth, area, minimum) => depth == minimum && !isolated.Contains(area.Raw.RecordId),
                "equal to the depthRangeMinimumValue");
        });

    /// <summary>
    /// <c>S158-101-101_1198</c> (Error; S-101 DCEG §11.3.1): a sounding inside
    /// a DepthArea or DredgedArea isn't shallower than the area's
    /// <c>depthRangeMinimumValue</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> SoundingNotShallowerThanArea { get; } = Check(
        "101_1198", "A sounding isn't shallower than the minimum depth of the area it lies in",
        (view, rule) => SoundingsAgainst(view, rule, ["DepthArea", "DredgedArea"],
            (depth, _, minimum) => depth < minimum,
            "shallower than the depthRangeMinimumValue"));

    /// <summary>
    /// <c>S158-101-101_1199</c> (Error; S-101 DCEG §11.3.1): a Sounding
    /// doesn't repeat the <c>techniqueOfVerticalMeasurement</c> of the
    /// QualityOfSurvey that covers it.
    /// </summary>
    public static IValidationRule<S101DatasetView> SoundingTechniqueNotRepeated { get; } = Check(
        "101_1199", "A Sounding doesn't repeat its survey's technique of vertical measurement",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var surveys = new List<(S101FeatureView Survey, HashSet<string> Techniques, IPreparedGeometry Area)>();
            foreach (var q in view.OfType("QualityOfSurvey"))
            {
                var surveyTechniques = Values(q, "techniqueOfVerticalMeasurement");
                if (S101ValidationIndex.PrimitiveOf(q) == S101Primitive.Surface && surveyTechniques.Count > 0 && index.Geometry(q) is { } area)
                    surveys.Add((q, surveyTechniques, S101ValidationIndex.Tolerant(area)));
            }
            if (surveys.Count == 0) return [];
            var findings = new List<ValidationFinding>();
            foreach (var sounding in view.OfType("Sounding"))
            {
                var techniques = Values(sounding, "techniqueOfVerticalMeasurement");
                if (techniques.Count == 0 || index.Geometry(sounding) is not { } g) continue;
                foreach (var (survey, surveyTechniques, area) in surveys)
                {
                    if (!techniques.SetEquals(surveyTechniques) || !area.Covers(g)) continue;
                    findings.Add(rule.Finding(view, sounding,
                        $"{Describe(sounding)} has the techniqueOfVerticalMeasurement {string.Join(", ", techniques.Order())} of {Describe(survey)} that covers it; leave it to the survey."));
                    break;
                }
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1201</c> (Error; S-101 DCEG §11.3, §11.8): no two spot
    /// soundings (the points of Sounding and DepthNoBottomFound features)
    /// share a horizontal position.
    /// </summary>
    public static IValidationRule<S101DatasetView> SoundingPositionsUnique { get; } = Check(
        "101_1201", "Spot soundings don't share a position",
        (view, rule) =>
        {
            var first = new Dictionary<(double X, double Y), S101FeatureView>();
            var findings = new List<ValidationFinding>();
            foreach (var f in view.OfType("Sounding").Concat(view.OfType("DepthNoBottomFound")))
            {
                var repeated = 0;
                S101FeatureView? other = null;
                foreach (var (at, _) in SoundingPoints(view, f))
                {
                    if (first.TryGetValue((at.X, at.Y), out var earlier))
                    {
                        repeated++;
                        other ??= earlier;
                    }
                    else
                    {
                        first[(at.X, at.Y)] = f;
                    }
                }
                if (other is not null)
                {
                    findings.Add(rule.Finding(view, f, ReferenceEquals(other, f)
                        ? $"{Describe(f)} has {repeated} spot soundings at a position it already has a sounding at."
                        : $"{Describe(f)} has {repeated} spot soundings at the position of a sounding of {Describe(other)}."));
                }
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1206</c> (Error; S-101 DCEG §11.5.1): a SweptArea with
    /// the same extent as a QualityOfBathymetricData has a
    /// <c>depthRangeMinimumValue</c> equal to that feature's
    /// <c>depthRangeMaximumValue</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> SweptAreaDepthMatchesQuality { get; } = Check(
        "101_1206", "A SweptArea's depth matches the QualityOfBathymetricData with its extent",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var qualities = new List<(S101FeatureView Quality, double Maximum, Geometry Area)>();
            foreach (var q in view.OfType("QualityOfBathymetricData"))
            {
                if (S101ValidationIndex.Number(q, "depthRangeMaximumValue") is { } qualityMaximum && index.Geometry(q) is { IsEmpty: false } qualityArea)
                    qualities.Add((q, qualityMaximum, qualityArea));
            }
            var findings = new List<ValidationFinding>();
            foreach (var swept in view.OfType("SweptArea"))
            {
                if (S101ValidationIndex.Number(swept, "depthRangeMinimumValue") is not { } minimum || index.Geometry(swept) is not { IsEmpty: false } g) continue;
                foreach (var (quality, maximum, area) in qualities)
                {
                    if (minimum == maximum || !g.EnvelopeInternal.Intersects(area.EnvelopeInternal) || S101ValidationIndex.DifferBeyondTolerance(g, area)) continue;
                    findings.Add(rule.Finding(view, swept,
                        $"{Describe(swept)} has depthRangeMinimumValue {Metres(minimum)}, not the depthRangeMaximumValue {Metres(maximum)} of {Describe(quality)} with the same extent."));
                    break;
                }
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1207</c> (Error; S-101 DCEG §11.5.1): SweptArea
    /// features don't overlap one another.
    /// </summary>
    public static IValidationRule<S101DatasetView> SweptAreasDoNotOverlap { get; } = Check(
        "101_1207", "SweptArea features don't overlap",
        (view, rule) => Overlaps(view, rule, ["SweptArea"]));

    /// <summary>
    /// <c>S158-101-101_1210</c> (Error; S-101 DCEG §11.6): a DepthContour
    /// doesn't cross or lie in a LandArea surface. A contour along the
    /// coastline touches the land without entering it.
    /// </summary>
    public static IValidationRule<S101DatasetView> ContoursOffLand { get; } = Check(
        "101_1210", "A depth contour doesn't cross or lie on land",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var land = index.SurfaceUnion("LandArea");
            if (land.IsEmpty) return [];
            var interior = S101ValidationIndex.Interior(land);
            return view.OfType("DepthContour")
                .Where(f => index.Geometry(f) is { } g && interior.Intersects(g))
                .Select(f => rule.Finding(view, f, $"{Describe(f)} crosses or lies in a LandArea."));
        });

    /// <summary>
    /// <c>S158-101-101_1220</c> (Error; S-101 DCEG §11.7, §27.202): a surface
    /// that covers and uncovers (<c>waterLevelEffect</c> 4) doesn't overlap a
    /// DepthArea whose <c>depthRangeMinimumValue</c> is 0 or deeper.
    /// </summary>
    public static IValidationRule<S101DatasetView> CoversAndUncoversOnDryingArea { get; } = Check(
        "101_1220", "A surface that covers and uncovers lies in a drying depth area",
        (view, rule) => WaterLevelOverDepthAreas(view, rule, 4, minimum => minimum >= 0, "covers and uncovers", "0 m or deeper"));

    /// <summary>
    /// <c>S158-101-101_1221</c> (Error; S-101 DCEG §11.7, §27.202): an awash
    /// surface (<c>waterLevelEffect</c> 5) doesn't overlap a DepthArea whose
    /// <c>depthRangeMinimumValue</c> is deeper than 0.
    /// </summary>
    public static IValidationRule<S101DatasetView> AwashOnShallowArea { get; } = Check(
        "101_1221", "An awash surface doesn't lie in a depth area deeper than 0 m",
        (view, rule) => WaterLevelOverDepthAreas(view, rule, 5, minimum => minimum > 0, "is awash", "deeper than 0 m"));

    // ── S-101 DCEG §13: obstructions and hazards ────────────────────────

    /// <summary>
    /// <c>S158-101-101_1228</c> (Error; S-101 DCEG §13.1): an Obstruction or
    /// Wreck surface that is always under water (<c>waterLevelEffect</c> 3)
    /// is covered by DepthArea, DredgedArea and UnsurveyedArea features.
    /// </summary>
    public static IValidationRule<S101DatasetView> SubmergedHazardSurfacesInWater { get; } = Check(
        "101_1228", "A submerged Obstruction or Wreck surface lies in water areas",
        (view, rule) => NotInWater(view, rule, ["Obstruction", "Wreck"], WaterAreas,
            f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface && S101ValidationIndex.Number(f, "waterLevelEffect") == 3));

    /// <summary>
    /// <c>S158-101-101_1230</c> (Error; S-101 DCEG §13.4.1): an
    /// UnderwaterAwashRock isn't at the position of a sounding.
    /// </summary>
    public static IValidationRule<S101DatasetView> RockNotOnSounding { get; } = Check(
        "101_1230", "An UnderwaterAwashRock isn't at the position of a sounding",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var soundings = new STRtree<(Point Point, S101FeatureView Feature)>();
            var any = false;
            foreach (var s in view.OfType("Sounding"))
            {
                foreach (var (at, _) in SoundingPoints(view, s))
                {
                    var point = S101ValidationIndex.Factory.CreatePoint(at);
                    soundings.Insert(point.EnvelopeInternal, (point, s));
                    any = true;
                }
            }
            if (!any) return [];
            var findings = new List<ValidationFinding>();
            foreach (var rock in view.OfType("UnderwaterAwashRock"))
            {
                if (index.Geometry(rock) is not { } g) continue;
                var hit = soundings.Query(Grow(g.EnvelopeInternal)).FirstOrDefault(s => s.Point.Distance(g) <= S101ValidationIndex.Tolerance);
                if (hit.Feature is not null)
                    findings.Add(rule.Finding(view, rock, $"{Describe(rock)} is at the position of a sounding of {Describe(hit.Feature)}; give the depth on the rock."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1231</c> (Error; S-101 DCEG §13.4.1): an
    /// UnderwaterAwashRock whose sounding is within the range of depth of the
    /// surrounding area (<c>expositionOfSounding</c> 1 or absent) has a
    /// <c>valueOfSounding</c> deeper than the <c>depthRangeMinimumValue</c> and
    /// no deeper than the <c>depthRangeMaximumValue</c> of the DepthArea that
    /// covers it.
    /// </summary>
    public static IValidationRule<S101DatasetView> RockWithinDepthAreaRange { get; } = Check(
        "101_1231", "A rock's sounding is within the range of its depth area",
        (view, rule) => HazardDepths(view, rule, "UnderwaterAwashRock", ["DepthArea"], OutsideRange, WithinMessage));

    /// <summary>
    /// <c>S158-101-101_1232</c> (Error; S-101 DCEG §13.4.1): as
    /// <c>101_1231</c>, against a DredgedArea with a depth range (a known
    /// <c>depthRangeMaximumValue</c> unlike its minimum).
    /// </summary>
    public static IValidationRule<S101DatasetView> RockWithinDredgedAreaRange { get; } = Check(
        "101_1232", "A rock's sounding is within the range of its dredged area",
        (view, rule) => HazardDepths(view, rule, "UnderwaterAwashRock", ["DredgedArea"], DredgedOutsideRange, WithinMessage));

    /// <summary>
    /// <c>S158-101-101_1233</c> (Error; S-101 DCEG §13.4.1): an
    /// UnderwaterAwashRock deeper than the range of the surrounding area
    /// (<c>expositionOfSounding</c> 3) is deeper than the
    /// <c>depthRangeMaximumValue</c> of the DepthArea that covers it.
    /// </summary>
    public static IValidationRule<S101DatasetView> RockDeeperThanDepthArea { get; } = Check(
        "101_1233", "A rock deeper than its depth area's range is deeper than its maximum",
        (view, rule) => HazardDepths(view, rule, "UnderwaterAwashRock", ["DepthArea"], NotDeeperThanMaximum, DeeperMessage));

    /// <summary>
    /// <c>S158-101-101_1234</c> (Error; S-101 DCEG §13.4.1): as
    /// <c>101_1233</c>, against a DredgedArea with both its depth range
    /// values known.
    /// </summary>
    public static IValidationRule<S101DatasetView> RockDeeperThanDredgedRange { get; } = Check(
        "101_1234", "A rock deeper than its dredged area's range is deeper than its maximum",
        (view, rule) => HazardDepths(view, rule, "UnderwaterAwashRock", ["DredgedArea"], NotDeeperThanDredgedMaximum, DeeperMessage));

    /// <summary>
    /// <c>S158-101-101_1235</c> (Error; S-101 DCEG §13.4.1): an
    /// UnderwaterAwashRock deeper than the surrounding area
    /// (<c>expositionOfSounding</c> 3) is deeper than the dredged depth of a
    /// DredgedArea that has no <c>depthRangeMaximumValue</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> RockDeeperThanDredgedDepth { get; } = Check(
        "101_1235", "A rock deeper than its dredged area is deeper than the dredged depth",
        (view, rule) => HazardDepths(view, rule, "UnderwaterAwashRock", ["DredgedArea"], NotDeeperThanDredgedDepth, DeeperMessage));

    /// <summary><c>S158-101-101_1241</c> (Error; S-101 DCEG §13.5.1): as <c>101_1231</c>, for a Wreck that overlaps or lies in the DepthArea.</summary>
    public static IValidationRule<S101DatasetView> WreckWithinDepthAreaRange { get; } = Check(
        "101_1241", "A wreck's sounding is within the range of its depth area",
        (view, rule) => HazardDepths(view, rule, "Wreck", ["DepthArea"], OutsideRange, WithinMessage));

    /// <summary><c>S158-101-101_1242</c> (Error; S-101 DCEG §13.5.1): as <c>101_1232</c>, for a Wreck.</summary>
    public static IValidationRule<S101DatasetView> WreckWithinDredgedAreaRange { get; } = Check(
        "101_1242", "A wreck's sounding is within the range of its dredged area",
        (view, rule) => HazardDepths(view, rule, "Wreck", ["DredgedArea"], DredgedOutsideRange, WithinMessage));

    /// <summary>
    /// <c>S158-101-101_1243</c> (Error; S-101 DCEG §13.5.1): a Wreck shoaler
    /// than the range of the surrounding area (<c>expositionOfSounding</c> 2)
    /// isn't deeper than the <c>depthRangeMinimumValue</c> of the DepthArea or
    /// DredgedArea it overlaps or lies in.
    /// </summary>
    public static IValidationRule<S101DatasetView> WreckShoalerThanArea { get; } = Check(
        "101_1243", "A wreck shoaler than its area's range is shoaler than its minimum",
        (view, rule) => HazardDepths(view, rule, "Wreck", ["DepthArea", "DredgedArea"], NotShoalerThanMinimum, ShoalerMessage));

    /// <summary><c>S158-101-101_1244</c> (Error; S-101 DCEG §13.5.1): as <c>101_1233</c>, for a Wreck.</summary>
    public static IValidationRule<S101DatasetView> WreckDeeperThanDepthArea { get; } = Check(
        "101_1244", "A wreck deeper than its depth area's range is deeper than its maximum",
        (view, rule) => HazardDepths(view, rule, "Wreck", ["DepthArea"], NotDeeperThanMaximum, DeeperMessage));

    /// <summary><c>S158-101-101_1245</c> (Error; S-101 DCEG §13.5.1): as <c>101_1234</c>, for a Wreck.</summary>
    public static IValidationRule<S101DatasetView> WreckDeeperThanDredgedRange { get; } = Check(
        "101_1245", "A wreck deeper than its dredged area's range is deeper than its maximum",
        (view, rule) => HazardDepths(view, rule, "Wreck", ["DredgedArea"], NotDeeperThanDredgedMaximum, DeeperMessage));

    /// <summary><c>S158-101-101_1246</c> (Error; S-101 DCEG §13.5.1): as <c>101_1235</c>, for a Wreck.</summary>
    public static IValidationRule<S101DatasetView> WreckDeeperThanDredgedDepth { get; } = Check(
        "101_1246", "A wreck deeper than its dredged area is deeper than the dredged depth",
        (view, rule) => HazardDepths(view, rule, "Wreck", ["DredgedArea"], NotDeeperThanDredgedDepth, DeeperMessage));

    /// <summary><c>S158-101-101_1255</c> (Error; S-101 DCEG §13.6.1): as <c>101_1231</c>, for an Obstruction that overlaps, crosses or lies in the DepthArea.</summary>
    public static IValidationRule<S101DatasetView> ObstructionWithinDepthAreaRange { get; } = Check(
        "101_1255", "An obstruction's sounding is within the range of its depth area",
        (view, rule) => HazardDepths(view, rule, "Obstruction", ["DepthArea"], OutsideRange, WithinMessage));

    /// <summary><c>S158-101-101_1256</c> (Error; S-101 DCEG §13.6.1): as <c>101_1232</c>, for an Obstruction.</summary>
    public static IValidationRule<S101DatasetView> ObstructionWithinDredgedAreaRange { get; } = Check(
        "101_1256", "An obstruction's sounding is within the range of its dredged area",
        (view, rule) => HazardDepths(view, rule, "Obstruction", ["DredgedArea"], DredgedOutsideRange, WithinMessage));

    /// <summary><c>S158-101-101_1257</c> (Error; S-101 DCEG §13.6.1): as <c>101_1243</c>, for an Obstruction.</summary>
    public static IValidationRule<S101DatasetView> ObstructionShoalerThanArea { get; } = Check(
        "101_1257", "An obstruction shoaler than its area's range is shoaler than its minimum",
        (view, rule) => HazardDepths(view, rule, "Obstruction", ["DepthArea", "DredgedArea"], NotShoalerThanMinimum, ShoalerMessage));

    /// <summary><c>S158-101-101_1258</c> (Error; S-101 DCEG §13.6.1): as <c>101_1233</c>, for an Obstruction.</summary>
    public static IValidationRule<S101DatasetView> ObstructionDeeperThanDepthArea { get; } = Check(
        "101_1258", "An obstruction deeper than its depth area's range is deeper than its maximum",
        (view, rule) => HazardDepths(view, rule, "Obstruction", ["DepthArea"], NotDeeperThanMaximum, DeeperMessage));

    /// <summary><c>S158-101-101_1259</c> (Error; S-101 DCEG §13.6.1): as <c>101_1234</c>, for an Obstruction.</summary>
    public static IValidationRule<S101DatasetView> ObstructionDeeperThanDredgedRange { get; } = Check(
        "101_1259", "An obstruction deeper than its dredged area's range is deeper than its maximum",
        (view, rule) => HazardDepths(view, rule, "Obstruction", ["DredgedArea"], NotDeeperThanDredgedMaximum, DeeperMessage));

    /// <summary><c>S158-101-101_1260</c> (Error; S-101 DCEG §13.6.1): as <c>101_1235</c>, for an Obstruction.</summary>
    public static IValidationRule<S101DatasetView> ObstructionDeeperThanDredgedDepth { get; } = Check(
        "101_1260", "An obstruction deeper than its dredged area is deeper than the dredged depth",
        (view, rule) => HazardDepths(view, rule, "Obstruction", ["DredgedArea"], NotDeeperThanDredgedDepth, DeeperMessage));

    /// <summary>
    /// <c>S158-101-101_1270</c> (Error; S-101 DCEG §13.7.1): a FoulGround is
    /// covered by DepthArea, DredgedArea and UnsurveyedArea features.
    /// </summary>
    public static IValidationRule<S101DatasetView> FoulGroundInWater { get; } = Check(
        "101_1270", "A FoulGround lies in water areas",
        (view, rule) => NotInWater(view, rule, ["FoulGround"], WaterAreas, _ => true));

    /// <summary>
    /// <c>S158-101-101_1271</c> (Error; S-101 DCEG §13.8.1): a DiscoloredWater
    /// is covered by DepthArea and UnsurveyedArea features.
    /// </summary>
    public static IValidationRule<S101DatasetView> DiscoloredWaterInWater { get; } = Check(
        "101_1271", "A DiscoloredWater lies in depth or unsurveyed areas",
        (view, rule) => NotInWater(view, rule, ["DiscoloredWater"], ["DepthArea", "UnsurveyedArea"], _ => true));

    /// <summary>
    /// <c>S158-101-101_1273</c> (Error; S-101 DCEG §13.10.1): a
    /// MarineFarmCulture that is partly submerged at high water or always dry
    /// (<c>waterLevelEffect</c> 1 or 2) has a <c>height</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> DryMarineFarmHasHeight { get; } = Check(
        "101_1273", "A MarineFarmCulture above water has a height",
        (view, rule) => view.OfType("MarineFarmCulture")
            .Where(f => S101ValidationIndex.Number(f, "waterLevelEffect") is 1 or 2 && !S101ValidationIndex.Attribute(f, "height").Present)
            .Select(f => rule.Finding(view, f, $"{Describe(f)} has waterLevelEffect {S101ValidationIndex.Number(f, "waterLevelEffect"):0} and no height.")));

    /// <summary>
    /// The S-158:101 Ed 1.1.0 Error checks on depths (S-101 DCEG §11) and on
    /// obstructions and hazards (DCEG §13) that this pack doesn't implement,
    /// with why. The other Error checks aren't implemented yet (#1826).
    /// </summary>
    public static IReadOnlyDictionary<string, string> S158Part101DepthErrorsDeferred { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["101_1238"] = "Needs the SpatialQuality associated with the rock's spatial record, which the reader doesn't keep.",
        ["101_1250"] = "Needs the SpatialQuality associated with the wreck's spatial record, which the reader doesn't keep.",
        ["101_1265"] = "Needs the SpatialQuality associated with the obstruction's spatial record, which the reader doesn't keep.",
    };

    /// <summary>The Error rules on depths and hazards, in check-id order.</summary>
    private static IValidationRule<S101DatasetView>[] S158Part101DepthErrorRules =>
    [
        SoundingNotOnDepthAreaMinimum,
        SoundingNotShallowerThanArea,
        SoundingTechniqueNotRepeated,
        SoundingPositionsUnique,
        SweptAreaDepthMatchesQuality,
        SweptAreasDoNotOverlap,
        ContoursOffLand,
        CoversAndUncoversOnDryingArea,
        AwashOnShallowArea,
        SubmergedHazardSurfacesInWater,
        RockNotOnSounding,
        RockWithinDepthAreaRange,
        RockWithinDredgedAreaRange,
        RockDeeperThanDepthArea,
        RockDeeperThanDredgedRange,
        RockDeeperThanDredgedDepth,
        WreckWithinDepthAreaRange,
        WreckWithinDredgedAreaRange,
        WreckShoalerThanArea,
        WreckDeeperThanDepthArea,
        WreckDeeperThanDredgedRange,
        WreckDeeperThanDredgedDepth,
        ObstructionWithinDepthAreaRange,
        ObstructionWithinDredgedAreaRange,
        ObstructionShoalerThanArea,
        ObstructionDeeperThanDepthArea,
        ObstructionDeeperThanDredgedRange,
        ObstructionDeeperThanDredgedDepth,
        FoulGroundInWater,
        DiscoloredWaterInWater,
        DryMarineFarmHasHeight,
    ];

    // ── Helpers ─────────────────────────────────────────────────────────

    /// <summary>The depth values and depth range of a hazard and the area it is checked against.</summary>
    private readonly record struct HazardDepth(double? Sounding, double? Exposition, double? Minimum, double? Maximum, bool MaximumPresent);

    // Exposition 1 or not given: the sounding lies in the area's depth range,
    // deeper than its minimum and no deeper than its maximum.
    private static bool OutsideRange(HazardDepth d)
        => d.Sounding is { } v && d.Exposition is null or WithinRange
            && ((d.Minimum is { } min && v <= min) || (d.Maximum is { } max && v > max));

    private static bool DredgedOutsideRange(HazardDepth d)
        => d.Maximum is { } max && max != d.Minimum && OutsideRange(d);

    private static bool NotDeeperThanMaximum(HazardDepth d)
        => d.Exposition == DeeperThanRange && d.Sounding is { } v && d.Maximum is { } max && v <= max;

    private static bool NotDeeperThanDredgedMaximum(HazardDepth d)
        => d.Minimum is not null && NotDeeperThanMaximum(d);

    private static bool NotDeeperThanDredgedDepth(HazardDepth d)
        => d.Exposition == DeeperThanRange && !d.MaximumPresent && d.Sounding is { } v && d.Minimum is { } min && v <= min;

    private static bool NotShoalerThanMinimum(HazardDepth d)
        => d.Exposition == ShoalerThanRange && d.Sounding is { } v && d.Minimum is { } min && v > min;

    private const string WithinMessage = "within the range of depth of the surrounding area";
    private const string DeeperMessage = "deeper than the range of depth of the surrounding area";
    private const string ShoalerMessage = "shoaler than the range of depth of the surrounding area";

    /// <summary>
    /// One finding for each <paramref name="hazardType"/> whose sounding
    /// <paramref name="fault"/> rejects against an area of
    /// <paramref name="areaTypes"/> it lies in (a rock) or overlaps (a wreck
    /// or obstruction).
    /// </summary>
    private static IEnumerable<ValidationFinding> HazardDepths(
        S101DatasetView view, S158CheckRule rule, string hazardType, string[] areaTypes, Func<HazardDepth, bool> fault, string exposition)
    {
        var index = S101ValidationIndex.For(view);
        var areas = DepthRangeAreas(view, areaTypes);
        if (areas.Count == 0) return [];
        var coveredOnly = hazardType == "UnderwaterAwashRock";
        var findings = new List<ValidationFinding>();
        foreach (var hazard in view.OfType(hazardType))
        {
            if (index.Geometry(hazard) is not { IsEmpty: false } g) continue;
            var sounding = S101ValidationIndex.Number(hazard, "valueOfSounding");
            if (sounding is null) continue;
            var exposure = S101ValidationIndex.Number(hazard, "expositionOfSounding");
            foreach (var area in areas.Query(g.EnvelopeInternal))
            {
                var depth = new HazardDepth(sounding, exposure, area.Minimum, area.Maximum, area.MaximumPresent);
                if (!fault(depth)) continue;
                var related = coveredOnly && g.Dimension != Dimension.Point ? area.Tolerant.Covers(g) : area.Interior.Intersects(g);
                if (!related) continue;
                findings.Add(rule.Finding(view, hazard,
                    $"{Describe(hazard)} has valueOfSounding {Metres(sounding.Value)} given as {exposition}{(exposure is null ? " (expositionOfSounding not given)" : string.Empty)}, " +
                    $"which doesn't fit the depth range {Range(area.Minimum, area.Maximum)} of {Describe(area.Feature)}."));
                break;
            }
        }
        return findings;
    }

    /// <summary>A surface of a depth-range area, indexed for queries.</summary>
    private sealed record DepthRangeArea(S101FeatureView Feature, double? Minimum, double? Maximum, bool MaximumPresent, IPreparedGeometry Interior, IPreparedGeometry Tolerant);

    private static STRtree<DepthRangeArea> DepthRangeAreas(S101DatasetView view, string[] types)
    {
        var index = S101ValidationIndex.For(view);
        return index.Memo("depth-ranges:" + string.Join(',', types), () =>
        {
            var tree = new STRtree<DepthRangeArea>();
            foreach (var f in types.SelectMany(view.OfType))
            {
                if (S101ValidationIndex.PrimitiveOf(f) != S101Primitive.Surface || index.Geometry(f) is not { IsEmpty: false } g) continue;
                tree.Insert(Grow(g.EnvelopeInternal), new DepthRangeArea(f,
                    S101ValidationIndex.Number(f, "depthRangeMinimumValue"),
                    S101ValidationIndex.Number(f, "depthRangeMaximumValue"),
                    S101ValidationIndex.Attribute(f, "depthRangeMaximumValue").Present,
                    S101ValidationIndex.Interior(g),
                    S101ValidationIndex.Tolerant(g)));
            }
            tree.Build();
            return tree;
        });
    }

    /// <summary>
    /// One finding for each sounding feature with a point that lies inside
    /// an area of <paramref name="areaTypes"/> and that <paramref name="fault"/>
    /// rejects against the area's <c>depthRangeMinimumValue</c>.
    /// </summary>
    private static IEnumerable<ValidationFinding> SoundingsAgainst(
        S101DatasetView view, S158CheckRule rule, string[] areaTypes, Func<double, S101FeatureView, double, bool> fault, string what)
    {
        var areas = DepthRangeAreas(view, areaTypes);
        var findings = new List<ValidationFinding>();
        foreach (var f in view.OfType("Sounding"))
        {
            var count = 0;
            (double Depth, double Minimum, S101FeatureView Area)? example = null;
            foreach (var (at, depth) in SoundingPoints(view, f))
            {
                if (depth is not { } d) continue;
                var point = S101ValidationIndex.Factory.CreatePoint(at);
                foreach (var area in areas.Query(point.EnvelopeInternal))
                {
                    if (area.Minimum is not { } minimum || !fault(d, area.Feature, minimum) || !area.Interior.Intersects(point)) continue;
                    count++;
                    example ??= (d, minimum, area.Feature);
                    break;
                }
            }
            if (example is { } e)
            {
                findings.Add(rule.Finding(view, f,
                    $"{Describe(f)} has {count} sounding{(count == 1 ? string.Empty : "s")} {what} of the area it lies in, such as {Metres(e.Depth)} in {Describe(e.Area)} (minimum {Metres(e.Minimum)})."));
            }
        }
        return findings;
    }

    /// <summary>
    /// The DepthArea surfaces that are isolated shallow areas: every skin of
    /// the earth feature they share a curve with is a deeper DepthArea or
    /// DredgedArea.
    /// </summary>
    private static HashSet<uint> IsolatedShallowAreas(S101DatasetView view)
    {
        var index = S101ValidationIndex.For(view);
        var users = index.CurveUsers(SkinOfTheEarth);
        var isolated = new HashSet<uint>();
        foreach (var area in view.OfType("DepthArea"))
        {
            if (S101ValidationIndex.Number(area, "depthRangeMaximumValue") is not { } maximum) continue;
            var neighbours = index.Segments(area)
                .SelectMany(s => users.TryGetValue(s.Curve, out var list) ? list : [])
                .Where(n => !ReferenceEquals(n, area))
                .ToList();
            if (neighbours.Count > 0 && neighbours.All(n => n.FeatureTypeAcronym is "DepthArea" or "DredgedArea"
                && S101ValidationIndex.Number(n, "depthRangeMinimumValue") is { } minimum && minimum >= maximum))
            {
                isolated.Add(area.Raw.RecordId);
            }
        }
        return isolated;
    }

    /// <summary>
    /// Each point of a Sounding or DepthNoBottomFound in dataset units, with
    /// its depth in metres (Z / CMFZ) when the point has one.
    /// </summary>
    private static IEnumerable<(Coordinate At, double? Depth)> SoundingPoints(S101DatasetView view, S101FeatureView feature)
    {
        var cmfZ = view.Raw.StructureInfo.CoordinateMultiplicationFactorZ is 0 ? 1.0 : view.Raw.StructureInfo.CoordinateMultiplicationFactorZ;
        foreach (var sa in feature.SpatialAssociations)
        {
            if (sa.RecordName == 110 && view.Raw.Points.TryGetValue(sa.RecordId, out var p))
            {
                yield return (new Coordinate(p.X, p.Y), p.Z is { } z ? z / cmfZ : null);
            }
            else if (sa.RecordName == 115 && view.Raw.MultiPoints.TryGetValue(sa.RecordId, out var mp))
            {
                foreach (var (y, x, z) in mp.Points) yield return (new Coordinate(x, y), z / cmfZ);
            }
        }
    }

    /// <summary>
    /// One finding for each surface of a feature with <c>waterLevelEffect</c>
    /// <paramref name="waterLevelEffect"/> that overlaps a DepthArea whose
    /// minimum <paramref name="minimumFault"/> rejects.
    /// </summary>
    private static IEnumerable<ValidationFinding> WaterLevelOverDepthAreas(
        S101DatasetView view, S158CheckRule rule, int waterLevelEffect, Func<double, bool> minimumFault, string effect, string depth)
    {
        var index = S101ValidationIndex.For(view);
        var areas = new List<(S101FeatureView Area, double Minimum, Geometry Geometry)>();
        foreach (var a in view.OfType("DepthArea"))
        {
            if (S101ValidationIndex.PrimitiveOf(a) == S101Primitive.Surface && S101ValidationIndex.Number(a, "depthRangeMinimumValue") is { } minimum
                && minimumFault(minimum) && index.Geometry(a) is { IsEmpty: false } geometry)
            {
                areas.Add((a, minimum, geometry));
            }
        }
        if (areas.Count == 0) return [];
        var findings = new List<ValidationFinding>();
        foreach (var f in view.Features)
        {
            if (S101ValidationIndex.PrimitiveOf(f) != S101Primitive.Surface || S101ValidationIndex.Number(f, "waterLevelEffect") != waterLevelEffect) continue;
            if (index.Geometry(f) is not { IsEmpty: false } g) continue;
            foreach (var (area, minimum, geometry) in areas)
            {
                if (!S101ValidationIndex.OverlapBeyondTolerance(g, geometry)) continue;
                findings.Add(rule.Finding(view, f,
                    $"{Describe(f)} {effect} (waterLevelEffect {waterLevelEffect}) but lies in {Describe(area)}, whose depthRangeMinimumValue {Metres(minimum)} is {depth}."));
                break;
            }
        }
        return findings;
    }

    /// <summary>One finding for each feature of <paramref name="types"/> that <paramref name="where"/> selects and the surfaces of <paramref name="water"/> don't cover.</summary>
    private static IEnumerable<ValidationFinding> NotInWater(
        S101DatasetView view, S158CheckRule rule, string[] types, string[] water, Func<S101FeatureView, bool> where)
    {
        var candidates = types.SelectMany(view.OfType).Where(where).ToList();
        if (candidates.Count == 0) return [];
        var index = S101ValidationIndex.For(view);
        var covered = S101ValidationIndex.Tolerant(index.SurfaceUnion(water));
        return candidates
            .Where(f => index.Geometry(f) is { } g && !covered.Covers(g))
            .Select(f => rule.Finding(view, f, $"{Describe(f)} isn't covered by {string.Join(", ", water)} features."));
    }

    /// <summary>The distinct values of top-level simple attribute <paramref name="acronym"/>.</summary>
    private static HashSet<string> Values(S101FeatureView feature, string acronym)
        => [.. feature.Attributes
            .Where(a => a.ParentIndex == 0 && string.Equals(a.Acronym, acronym, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(a.Value))
            .Select(a => a.Value)
            .OfType<string>()];

    private static string Metres(double value) => $"{value.ToString("0.###", CultureInfo.InvariantCulture)} m";

    private static string Range(double? minimum, double? maximum)
        => $"{(minimum is { } min ? Metres(min) : "(no minimum)")}–{(maximum is { } max ? Metres(max) : "(no maximum)")}";
}
