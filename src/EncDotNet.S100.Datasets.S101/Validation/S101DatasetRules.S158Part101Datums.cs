using EncDotNet.S100.Validation;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;

namespace EncDotNet.S100.Datasets.S101.Validation;

// S-158:101 Ed 1.1.0 Error checks on sounding and vertical datums and
// quality of survey (S-101 DCEG §3.9–§3.11, and 101_1043 of §3.0/§3.10),
// issue #1826.
public static partial class S101DatasetRules
{
    // The depth attributes of check 101_1090 (S-101 DCEG §3.9.1).
    private static readonly string[] DepthValues = ["valueOfSounding", "valueOfDepthContour", "depthRangeMinimumValue", "depthRangeMaximumValue"];

    // The height attributes of checks 101_1095 and 101_1096 (S-101 DCEG
    // §3.10.1); verticalClearanceValue sits in the clearance complexes.
    private static readonly string[] HeightValues = ["elevation", "height", "verticalClearanceValue"];

    /// <summary>
    /// <c>S158-101-101_1043</c> (Error; S-101 DCEG §3.0, §3.10): an
    /// intertidal DepthArea (<c>depthRangeMaximumValue</c> 0 m or less)
    /// doesn't lie in a VerticalDatumOfData and a SoundingDatum with the same
    /// <c>verticalDatum</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> IntertidalDatumsDiffer { get; } = Check(
        "101_1043", "The vertical and sounding datums of an intertidal area differ",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var areas = Located(index, view.OfType("DepthArea").Where(IsIntertidal)).ToList();
            if (areas.Count == 0) return [];
            var soundings = DatumAreas(index, view, "SoundingDatum");
            var heights = DatumAreas(index, view, "VerticalDatumOfData");
            if (soundings.Count == 0 || heights.Count == 0) return [];
            var findings = new List<ValidationFinding>();
            foreach (var (area, g) in areas)
            {
                var datums = soundings.Where(s => s.Interior.Intersects(g)).Select(s => s.Datum).ToHashSet();
                var same = heights.FirstOrDefault(h => h.Interior.Intersects(g) && datums.Contains(h.Datum));
                if (same.Datum is not { } datum) continue;
                findings.Add(rule.Finding(view, area,
                    $"{Describe(area)} is intertidal but lies in a VerticalDatumOfData and a SoundingDatum with the same verticalDatum {datum}."));
            }
            return findings;
        });

    // ── S-101 DCEG §3.9: sounding datum ─────────────────────────────────

    /// <summary>
    /// <c>S158-101-101_1088</c> (Error; S-101 DCEG §3.9.1): SoundingDatum
    /// meta features don't overlap.
    /// </summary>
    public static IValidationRule<S101DatasetView> SoundingDatumsApart { get; } = Check(
        "101_1088", "Sounding datum areas don't overlap",
        (view, rule) => MetaOverlaps(view, rule, "SoundingDatum"));

    /// <summary>
    /// <c>S158-101-101_1089</c> (Error; S-101 DCEG §3.9.1): a Sounding or
    /// DepthNoBottomFound lies within one SoundingDatum, or outside all of
    /// them; it doesn't cross the boundary of one.
    /// </summary>
    public static IValidationRule<S101DatasetView> SoundingsInOneDatum { get; } = Check(
        "101_1089", "Soundings don't cross a sounding datum boundary",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var datums = DatumAreas(index, view, "SoundingDatum");
            if (datums.Count == 0) return [];
            return Located(index, SoundingFeatures(view))
                .Where(s => !datums.Any(d => d.Area.Covers(s.Geometry)) && datums.Any(d => d.Interior.Intersects(s.Geometry)))
                .Select(s => rule.Finding(view, s.Feature, $"{Describe(s.Feature)} crosses the boundary of a SoundingDatum."));
        });

    /// <summary>
    /// <c>S158-101-101_1090</c> (Error; S-101 DCEG §3.9.1): a curve or
    /// surface with a known <c>valueOfSounding</c>,
    /// <c>valueOfDepthContour</c>, <c>depthRangeMinimumValue</c> or
    /// <c>depthRangeMaximumValue</c> doesn't overlap, cover or cross a
    /// SoundingDatum: it lies within one.
    /// </summary>
    public static IValidationRule<S101DatasetView> DepthsInOneDatum { get; } = Check(
        "101_1090", "Depth features lie within one sounding datum",
        (view, rule) => Spanning(view, rule, "SoundingDatum",
            view.Features.Where(f => S101ValidationIndex.PrimitiveOf(f) is S101Primitive.Curve or S101Primitive.Surface
                && DepthValues.Any(a => S101ValidationIndex.Attribute(f, a).Value is not null))));

    /// <summary>
    /// <c>S158-101-101_1091</c> (Error; S-101 DCEG §3.9.1): no point of a
    /// Sounding or DepthNoBottomFound lies on the boundary of a SoundingDatum,
    /// where it would belong to two. The limit of the data coverage isn't
    /// such a boundary.
    /// </summary>
    public static IValidationRule<S101DatasetView> SoundingsOffDatumBoundary { get; } = Check(
        "101_1091", "Soundings don't lie on a sounding datum boundary",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var datums = DatumAreas(index, view, "SoundingDatum");
            if (datums.Count == 0) return [];
            var limit = index.SurfaceUnion("DataCoverage").Boundary.Buffer(S101ValidationIndex.Tolerance);
            var boundaries = datums.Select(d => d.Geometry.Boundary.Difference(limit)).Where(b => !b.IsEmpty).ToList();
            return Located(index, SoundingFeatures(view))
                .Where(s => boundaries.Any(b => b.IsWithinDistance(s.Geometry, S101ValidationIndex.Tolerance)))
                .Select(s => rule.Finding(view, s.Feature, $"{Describe(s.Feature)} has a point on the boundary of a SoundingDatum."));
        });

    /// <summary>
    /// <c>S158-101-101_1092</c> (Error; S-101 Product Specification §5.3,
    /// DCEG §3.9.1): the <c>verticalDatum</c> of the SoundingDatum that covers
    /// a Sounding or DepthNoBottomFound is the datum (<c>VDAT</c>
    /// <c>DTID</c>) of the cell's vertical CRS. The reader doesn't keep the
    /// <c>VCID</c> of each sounding, so this is checked for a cell with one
    /// vertical CRS, which every sounding then names.
    /// </summary>
    public static IValidationRule<S101DatasetView> SoundingDatumMatchesCrs { get; } = Check(
        "101_1092", "The sounding datum is the datum of the soundings' vertical CRS",
        (view, rule) =>
        {
            var vertical = view.Raw.CoordinateReferenceSystems.Where(c => c.IsVertical).ToList();
            if (vertical.Count != 1 || vertical[0].VerticalDatum is not { Source: S101VerticalDatum.FeatureCatalogueSource, Identifier: { Length: > 0 } crsDatum }) return [];
            var index = S101ValidationIndex.For(view);
            var datums = DatumAreas(index, view, "SoundingDatum");
            var findings = new List<ValidationFinding>();
            foreach (var (sounding, g) in Located(index, SoundingFeatures(view)))
            {
                var datum = datums.FirstOrDefault(d => d.Area.Covers(g));
                if (datum.Datum is not { } value || value == crsDatum) continue;
                findings.Add(rule.Finding(view, sounding,
                    $"{Describe(sounding)} lies in a SoundingDatum with verticalDatum {value}, but its vertical CRS has datum {crsDatum}."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1094</c> (Error; S-101 DCEG §3.9.1, §11.3.1,
    /// §11.8.1): a group of soundings (a Sounding or DepthNoBottomFound
    /// multi-point) lies within one SoundingDatum.
    /// </summary>
    public static IValidationRule<S101DatasetView> SoundingGroupInOneDatum { get; } = Check(
        "101_1094", "A sounding group lies within one sounding datum",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var datums = DatumAreas(index, view, "SoundingDatum");
            if (datums.Count == 0) return [];
            return Located(index, SoundingFeatures(view))
                .Where(s => s.Geometry.NumGeometries > 1 && !datums.Any(d => d.Area.Covers(s.Geometry)))
                .Select(s => rule.Finding(view, s.Feature, $"{Describe(s.Feature)} is a group of soundings that no one SoundingDatum covers."));
        });

    // ── S-101 DCEG §3.10: vertical datum ────────────────────────────────

    /// <summary>
    /// <c>S158-101-101_1095</c> (Error; S-101 DCEG §3.10.1): a feature other
    /// than a VerticalDatumOfData or SoundingDatum with a known
    /// <c>verticalDatum</c> has a known <c>elevation</c>, <c>height</c> or
    /// <c>verticalClearanceValue</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> VerticalDatumHasHeight { get; } = Check(
        "101_1095", "A vertical datum is given with a height",
        (view, rule) => view.Features
            .Where(f => f.FeatureTypeAcronym is not ("VerticalDatumOfData" or "SoundingDatum")
                && S101ValidationIndex.Attribute(f, "verticalDatum").Value is not null
                && !HasHeight(f))
            .Select(f => rule.Finding(view, f, $"{Describe(f)} has verticalDatum but no known elevation, height or verticalClearanceValue.")));

    /// <summary>
    /// <c>S158-101-101_1096</c> (Error; S-101 DCEG §3.10.1): a feature other
    /// than a LandElevation with a known <c>elevation</c>, <c>height</c> or
    /// <c>verticalClearanceValue</c> doesn't overlap or cross a
    /// VerticalDatumOfData: it lies within one.
    /// </summary>
    public static IValidationRule<S101DatasetView> HeightsInOneDatum { get; } = Check(
        "101_1096", "Features with heights lie within one vertical datum",
        (view, rule) => Spanning(view, rule, "VerticalDatumOfData",
            view.Features.Where(f => f.FeatureTypeAcronym != "LandElevation" && HasHeight(f))));

    /// <summary>
    /// <c>S158-101-101_1097</c> (Error; S-101 DCEG §3.10.1):
    /// VerticalDatumOfData meta features don't overlap.
    /// </summary>
    public static IValidationRule<S101DatasetView> VerticalDatumsApart { get; } = Check(
        "101_1097", "Vertical datum areas don't overlap",
        (view, rule) => MetaOverlaps(view, rule, "VerticalDatumOfData"));

    /// <summary>
    /// <c>S158-101-101_1098</c> (Error; S-101 DCEG §3.10.1): a LandElevation
    /// curve doesn't cross a VerticalDatumOfData boundary.
    /// </summary>
    public static IValidationRule<S101DatasetView> ContoursInOneDatum { get; } = Check(
        "101_1098", "A land elevation curve lies within one vertical datum",
        (view, rule) => Spanning(view, rule, "VerticalDatumOfData",
            view.OfType("LandElevation").Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Curve)));

    // ── S-101 DCEG §3.11: quality of survey ─────────────────────────────

    /// <summary>
    /// <c>S158-101-101_1099</c> (Error; S-101 DCEG §3.11.1): a
    /// QualityOfSurvey whose <c>featuresDetected</c> has a known
    /// <c>sizeOfFeaturesDetected</c> or <c>leastDepthOfDetectedFeaturesMeasured</c>
    /// true has <c>significantFeaturesDetected</c> true.
    /// </summary>
    public static IValidationRule<S101DatasetView> SurveyFeaturesDetected { get; } = Check(
        "101_1099", "Detected feature details mean significant features were detected",
        (view, rule) => FeaturesDetectedFindings(view, rule, "QualityOfSurvey"));

    /// <summary>
    /// <c>S158-101-101_1101</c> (Error; S-101 DCEG §3.11.1): a QualityOfSurvey
    /// <c>measurementDistanceMinimum</c> isn't greater than its known
    /// <c>measurementDistanceMaximum</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> SurveyDistancesOrdered { get; } = Check(
        "101_1101", "The minimum measurement distance isn't above the maximum",
        (view, rule) => view.OfType("QualityOfSurvey")
            .Where(f => S101ValidationIndex.Number(f, "measurementDistanceMinimum") is { } min
                && S101ValidationIndex.Number(f, "measurementDistanceMaximum") is { } max && min > max)
            .Select(f => rule.Finding(view, f, $"{Describe(f)} has a measurementDistanceMinimum greater than its measurementDistanceMaximum.")));

    /// <summary>
    /// <c>S158-101-101_1105</c> (Error; S-101 DCEG §3.11): a QualityOfSurvey
    /// <c>scaleValueMinimum</c> is a smaller scale (numerically greater) than
    /// its known <c>scaleValueMaximum</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> SurveyScalesOrdered { get; } = Check(
        "101_1105", "The minimum survey scale is a smaller scale than the maximum",
        (view, rule) => view.OfType("QualityOfSurvey")
            .Where(f => S101ValidationIndex.Number(f, "scaleValueMinimum") is { } min
                && S101ValidationIndex.Number(f, "scaleValueMaximum") is { } max && min <= max)
            .Select(f => rule.Finding(view, f,
                $"{Describe(f)} has scaleValueMinimum {Number(S101ValidationIndex.Number(f, "scaleValueMinimum") ?? 0)}, not a smaller scale than scaleValueMaximum {Number(S101ValidationIndex.Number(f, "scaleValueMaximum") ?? 0)}.")));

    /// <summary>
    /// The S-158:101 Error checks on sounding and vertical datums and quality
    /// of survey (S-101 DCEG §3.9–§3.11, with 101_1043) in check-id order.
    /// </summary>
    private static IValidationRule<S101DatasetView>[] S158Part101DatumErrorRules =>
    [
        IntertidalDatumsDiffer,
        SoundingDatumsApart,
        SoundingsInOneDatum,
        DepthsInOneDatum,
        SoundingsOffDatumBoundary,
        SoundingDatumMatchesCrs,
        SoundingGroupInOneDatum,
        VerticalDatumHasHeight,
        HeightsInOneDatum,
        VerticalDatumsApart,
        ContoursInOneDatum,
        SurveyFeaturesDetected,
        SurveyDistancesOrdered,
        SurveyScalesOrdered,
    ];

    // ── helpers ─────────────────────────────────────────────────────────

    /// <summary>The Sounding and DepthNoBottomFound features.</summary>
    private static IEnumerable<S101FeatureView> SoundingFeatures(S101DatasetView view)
        => view.OfType("Sounding").Concat(view.OfType("DepthNoBottomFound"));

    /// <summary>The surfaces of a datum meta feature type, with their <c>verticalDatum</c> and prepared tolerant cover and interior.</summary>
    private static List<(S101FeatureView Feature, Geometry Geometry, string? Datum, IPreparedGeometry Area, IPreparedGeometry Interior)> DatumAreas(
        S101ValidationIndex index, S101DatasetView view, string type)
        => [.. Located(index, view.OfType(type).Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface))
            .Select(d => (d.Feature, d.Geometry, S101ValidationIndex.Attribute(d.Feature, "verticalDatum").Value,
                S101ValidationIndex.Tolerant(d.Geometry), S101ValidationIndex.Interior(d.Geometry)))];

    /// <summary>One finding for each <paramref name="type"/> surface that overlaps an earlier one.</summary>
    private static IEnumerable<ValidationFinding> MetaOverlaps(S101DatasetView view, S158CheckRule rule, string type)
    {
        var index = S101ValidationIndex.For(view);
        var areas = Located(index, view.OfType(type).Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface)).ToList();
        var findings = new List<ValidationFinding>();
        for (int i = 1; i < areas.Count; i++)
        {
            var other = areas.Take(i).FirstOrDefault(a => S101ValidationIndex.OverlapBeyondTolerance(a.Geometry, areas[i].Geometry));
            if (other.Feature is not null)
                findings.Add(rule.Finding(view, areas[i].Feature, $"{Describe(areas[i].Feature)} overlaps {Describe(other.Feature)}."));
        }
        return findings;
    }

    /// <summary>
    /// One finding for each of <paramref name="features"/> that reaches into a
    /// <paramref name="type"/> surface without lying within it.
    /// </summary>
    private static IEnumerable<ValidationFinding> Spanning(S101DatasetView view, S158CheckRule rule, string type, IEnumerable<S101FeatureView> features)
    {
        var index = S101ValidationIndex.For(view);
        var datums = DatumAreas(index, view, type);
        if (datums.Count == 0) return [];
        var findings = new List<ValidationFinding>();
        foreach (var (f, g) in Located(index, features))
        {
            var spanned = datums.FirstOrDefault(d => d.Geometry.EnvelopeInternal.Intersects(g.EnvelopeInternal) && d.Interior.Intersects(g) && !d.Area.Covers(g));
            if (spanned.Feature is not null)
                findings.Add(rule.Finding(view, f, $"{Describe(f)} reaches into {Describe(spanned.Feature)} but doesn't lie within it."));
        }
        return findings;
    }

    /// <summary>
    /// One finding for each <paramref name="type"/> whose
    /// <c>featuresDetected</c> has a known <c>sizeOfFeaturesDetected</c> or
    /// <c>leastDepthOfDetectedFeaturesMeasured</c> true but
    /// <c>significantFeaturesDetected</c> not true.
    /// </summary>
    private static IEnumerable<ValidationFinding> FeaturesDetectedFindings(S101DatasetView view, S158CheckRule rule, string type)
        => view.OfType(type)
            .Where(f => Children(f, 0, "featuresDetected").Any(d =>
                (ValuesUnder(f, d, "sizeOfFeaturesDetected").Count > 0 || ValuesUnder(f, d, "leastDepthOfDetectedFeaturesMeasured").Any(IsTrue))
                && !ValuesUnder(f, d, "significantFeaturesDetected").Any(IsTrue)))
            .Select(f => rule.Finding(view, f,
                $"{Describe(f)} gives sizeOfFeaturesDetected or leastDepthOfDetectedFeaturesMeasured but significantFeaturesDetected isn't true."));

    /// <summary>Whether a feature has a known <c>elevation</c>, <c>height</c> or <c>verticalClearanceValue</c> (at any level).</summary>
    private static bool HasHeight(S101FeatureView f)
        => f.Attributes.Any(a => !string.IsNullOrEmpty(a.Value) && HeightValues.Contains(a.Acronym, StringComparer.OrdinalIgnoreCase));
}
