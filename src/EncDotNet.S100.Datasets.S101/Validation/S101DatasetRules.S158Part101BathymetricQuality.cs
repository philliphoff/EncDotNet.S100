using EncDotNet.S100.Validation;
using NetTopologySuite.Geometries;

namespace EncDotNet.S100.Datasets.S101.Validation;

// S-158:101 Ed 1.1.0 Error checks on local direction of buoyage and quality
// of bathymetric data (S-101 DCEG §3.7–§3.8), issue #1826. The quality
// attributes may sit on the QualityOfBathymetricData itself, in its
// zoneOfConfidence, or on a SpatialQuality information type associated with
// it; the checks read all three.
public static partial class S101DatasetRules
{
    // The bathymetric features of checks 101_1062 and 101_1069 (S-101 DCEG §3.8.1).
    private static readonly string[] BathymetricFeatures =
        ["DepthContour", "DepthNoBottomFound", "FoulGround", "MarineFarmCulture", "Obstruction", "Sounding", "UnderwaterAwashRock", "Wreck"];

    // The attribute values a QualityOfBathymetricData over an UnsurveyedArea
    // with bathymetric features has (101_1069), and one whose dataAssessment
    // is 3 (unassessed) has (101_1076); null: no known value (S-101 DCEG §3.8.1).
    private static readonly (string? Parent, string Attribute, string? Value)[] SurveyedNothing =
    [
        (null, "dataAssessment", "1"),
        (null, "categoryOfTemporalVariation", "6"),
        ("featuresDetected", "leastDepthOfDetectedFeaturesMeasured", "false"),
        ("featuresDetected", "significantFeaturesDetected", "false"),
        (null, "fullSeafloorCoverageAchieved", "false"),
        ("zoneOfConfidence", "categoryOfZoneOfConfidenceInData", "5"),
        ("verticalUncertainty", "uncertaintyFixed", null),
        ("horizontalPositionUncertainty", "uncertaintyFixed", null),
    ];

    private static readonly (string? Parent, string Attribute, string? Value)[] Unassessed =
    [
        (null, "categoryOfTemporalVariation", "6"),
        ("featuresDetected", "leastDepthOfDetectedFeaturesMeasured", "false"),
        ("featuresDetected", "significantFeaturesDetected", "false"),
        (null, "fullSeafloorCoverageAchieved", "false"),
        ("zoneOfConfidence", "categoryOfZoneOfConfidenceInData", "6"),
        ("horizontalPositionUncertainty", "uncertaintyFixed", null),
        ("verticalUncertainty", "uncertaintyFixed", null),
    ];

    // ── S-101 DCEG §3.7: local direction of buoyage ─────────────────────

    /// <summary>
    /// <c>S158-101-101_1057</c> (Error; S-101 DCEG §3.7.1):
    /// LocalDirectionOfBuoyage meta features don't overlap.
    /// </summary>
    public static IValidationRule<S101DatasetView> BuoyageDirectionsApart { get; } = Check(
        "101_1057", "Local directions of buoyage don't overlap",
        (view, rule) => MetaOverlaps(view, rule, "LocalDirectionOfBuoyage"));

    /// <summary>
    /// <c>S158-101-101_1058</c> (Error; S-101 DCEG §3.7.1): a
    /// LocalDirectionOfBuoyage lies in NavigationalSystemOfMarks areas.
    /// </summary>
    public static IValidationRule<S101DatasetView> BuoyageDirectionInSystem { get; } = Check(
        "101_1058", "A local direction of buoyage lies in a system of marks",
        (view, rule) => NotInWater(view, rule, ["LocalDirectionOfBuoyage"], ["NavigationalSystemOfMarks"], _ => true));

    /// <summary>
    /// <c>S158-101-101_1059</c> (Error; S-101 DCEG §3.7.1): a
    /// LocalDirectionOfBuoyage has the <c>marksNavigationalSystemOf</c> of the
    /// NavigationalSystemOfMarks that covers it.
    /// </summary>
    public static IValidationRule<S101DatasetView> BuoyageDirectionSystemMatches { get; } = Check(
        "101_1059", "A local direction of buoyage follows its system of marks",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var systems = Located(index, view.OfType("NavigationalSystemOfMarks"))
                .Select(s => (s.Feature, Area: S101ValidationIndex.Tolerant(s.Geometry), System: S101ValidationIndex.Attribute(s.Feature, "marksNavigationalSystemOf").Value))
                .ToList();
            var findings = new List<ValidationFinding>();
            foreach (var (direction, g) in Located(index, view.OfType("LocalDirectionOfBuoyage")))
            {
                if (S101ValidationIndex.Attribute(direction, "marksNavigationalSystemOf").Value is not { } own) continue;
                var system = systems.FirstOrDefault(s => s.Area.Covers(g));
                if (system.System is not { } covering || covering == own) continue;
                findings.Add(rule.Finding(view, direction,
                    $"{Describe(direction)} has marksNavigationalSystemOf {own}, but {Describe(system.Feature)} that covers it has {covering}."));
            }
            return findings;
        });

    // ── S-101 DCEG §3.8: quality of bathymetric data ────────────────────

    /// <summary>
    /// <c>S158-101-101_1061</c> (Error; S-101 DCEG §3.8.1): a DepthArea or
    /// DredgedArea within a DataCoverage of <c>optimumDisplayScale</c> larger
    /// than 1:700 000 (a smaller number) lies in QualityOfBathymetricData
    /// areas.
    /// </summary>
    public static IValidationRule<S101DatasetView> DepthsHaveQuality { get; } = Check(
        "101_1061", "Depth areas at larger scales have quality of bathymetric data",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var coverages = Located(index, view.OfType("DataCoverage"))
                .Where(c => S101ValidationIndex.Number(c.Feature, "optimumDisplayScale") is < 700_000)
                .Select(c => S101ValidationIndex.Tolerant(c.Geometry))
                .ToList();
            if (coverages.Count == 0) return [];
            var quality = S101ValidationIndex.Tolerant(index.SurfaceUnion("QualityOfBathymetricData"));
            return Located(index, view.OfType("DepthArea").Concat(view.OfType("DredgedArea")))
                .Where(a => coverages.Any(c => c.Covers(a.Geometry)) && !quality.Covers(a.Geometry))
                .Select(a => rule.Finding(view, a.Feature, $"{Describe(a.Feature)} isn't covered by QualityOfBathymetricData."));
        });

    /// <summary>
    /// <c>S158-101-101_1062</c> (Error; S-101 DCEG §3.8.1): an UnsurveyedArea
    /// that reaches over a DepthContour, DepthNoBottomFound, FoulGround,
    /// MarineFarmCulture, Obstruction, Sounding, UnderwaterAwashRock or Wreck
    /// lies in QualityOfBathymetricData areas.
    /// </summary>
    public static IValidationRule<S101DatasetView> SurveyedUnsurveyedAreaHasQuality { get; } = Check(
        "101_1062", "An unsurveyed area with bathymetric features has quality of bathymetric data",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var areas = UnsurveyedWithBathymetry(index, view);
            if (areas.Count == 0) return [];
            var quality = S101ValidationIndex.Tolerant(index.SurfaceUnion("QualityOfBathymetricData"));
            return areas
                .Where(a => !quality.Covers(a.Geometry))
                .Select(a => rule.Finding(view, a.Feature, $"{Describe(a.Feature)} has bathymetric features but isn't covered by QualityOfBathymetricData."));
        });

    /// <summary>
    /// <c>S158-101-101_1063</c> (Error; S-101 DCEG §3.8.1):
    /// QualityOfBathymetricData areas overlap only as depth layers: the
    /// <c>depthRangeMaximumValue</c> of one is 0.1 m less than the
    /// <c>depthRangeMinimumValue</c> of the other.
    /// </summary>
    public static IValidationRule<S101DatasetView> QualityLayersApart { get; } = Check(
        "101_1063", "Quality of bathymetric data areas overlap only as depth layers",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var areas = Located(index, view.OfType("QualityOfBathymetricData").Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface)).ToList();
            var findings = new List<ValidationFinding>();
            for (int i = 1; i < areas.Count; i++)
            {
                var other = areas.Take(i).FirstOrDefault(a => S101ValidationIndex.OverlapBeyondTolerance(a.Geometry, areas[i].Geometry)
                    && !Layered(a.Feature, areas[i].Feature));
                if (other.Feature is not null)
                    findings.Add(rule.Finding(view, areas[i].Feature, $"{Describe(areas[i].Feature)} overlaps {Describe(other.Feature)} but their depth ranges aren't 0.1 m apart."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1065</c> (Error; S-101 DCEG §3.8.1): the known
    /// <c>verticalUncertainty.uncertaintyFixed</c> of an UnderwaterAwashRock
    /// is less than (improves on) that of the QualityOfBathymetricData that
    /// covers it.
    /// </summary>
    public static IValidationRule<S101DatasetView> RockUncertaintyImproves { get; } = Check(
        "101_1065", "A rock's vertical uncertainty improves on its quality of bathymetric data",
        (view, rule) => UncertaintyNotImproving(view, rule, "UnderwaterAwashRock", within: true));

    /// <summary>
    /// <c>S158-101-101_1066</c> (Error; S-101 DCEG §3.8.1): the known
    /// <c>verticalUncertainty.uncertaintyFixed</c> of a Wreck is less than
    /// that of the QualityOfBathymetricData it lies in or overlaps.
    /// </summary>
    public static IValidationRule<S101DatasetView> WreckUncertaintyImproves { get; } = Check(
        "101_1066", "A wreck's vertical uncertainty improves on its quality of bathymetric data",
        (view, rule) => UncertaintyNotImproving(view, rule, "Wreck", within: false));

    /// <summary>
    /// <c>S158-101-101_1067</c> (Error; S-101 DCEG §3.8.1): the known
    /// <c>verticalUncertainty.uncertaintyFixed</c> of an Obstruction is less
    /// than that of the QualityOfBathymetricData it lies in, overlaps or
    /// crosses.
    /// </summary>
    public static IValidationRule<S101DatasetView> ObstructionUncertaintyImproves { get; } = Check(
        "101_1067", "An obstruction's vertical uncertainty improves on its quality of bathymetric data",
        (view, rule) => UncertaintyNotImproving(view, rule, "Obstruction", within: false));

    /// <summary>
    /// <c>S158-101-101_1069</c> (Error; S-101 DCEG §3.8.1): a
    /// QualityOfBathymetricData that reaches over an UnsurveyedArea with
    /// bathymetric features (see <see cref="SurveyedUnsurveyedAreaHasQuality"/>)
    /// says so: <c>dataAssessment</c> 1, <c>categoryOfTemporalVariation</c> 6,
    /// no least depths or significant features detected, no full seafloor
    /// coverage, zone of confidence D (5), and no known horizontal or vertical
    /// uncertainty.
    /// </summary>
    public static IValidationRule<S101DatasetView> UnsurveyedQualityValues { get; } = Check(
        "101_1069", "Quality of bathymetric data over unsurveyed areas has the unsurveyed values",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var areas = UnsurveyedWithBathymetry(index, view);
            if (areas.Count == 0) return [];
            var findings = new List<ValidationFinding>();
            foreach (var (quality, g) in Located(index, view.OfType("QualityOfBathymetricData")))
            {
                if (!areas.Any(a => S101ValidationIndex.OverlapBeyondTolerance(a.Geometry, g))) continue;
                if (FirstMismatch(QualityRows(view, quality), SurveyedNothing) is not { } wrong) continue;
                findings.Add(rule.Finding(view, quality, wrong.Required is null
                    ? (ValidationMessage)$"{Describe(quality)} lies over an UnsurveyedArea with bathymetric features but {wrong.Attribute} has a known value."
                    : $"{Describe(quality)} lies over an UnsurveyedArea with bathymetric features but {wrong.Attribute} isn't {wrong.Required}."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1075</c> (Error; S-101 DCEG §3.8.1, §3.11): the
    /// <c>surveyDateRange.dateEnd</c> of a QualityOfBathymetricData is the
    /// latest <c>surveyDateRange.dateEnd</c> of the QualityOfSurvey features
    /// it covers.
    /// </summary>
    public static IValidationRule<S101DatasetView> QualityEndsWithLatestSurvey { get; } = Check(
        "101_1075", "Quality of bathymetric data ends with its latest survey",
        (view, rule) => SurveyDates(view, rule, "dateEnd", latest: true));

    /// <summary>
    /// <c>S158-101-101_1076</c> (Error; S-101 DCEG §3.8.1): a
    /// QualityOfBathymetricData with <c>dataAssessment</c> 3 (unassessed) has
    /// <c>categoryOfTemporalVariation</c> 6, no least depths or significant
    /// features detected, no full seafloor coverage, zone of confidence U (6),
    /// and no known horizontal or vertical uncertainty.
    /// </summary>
    public static IValidationRule<S101DatasetView> UnassessedQualityValues { get; } = Check(
        "101_1076", "Unassessed quality of bathymetric data has the unassessed values",
        (view, rule) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var quality in view.OfType("QualityOfBathymetricData"))
            {
                var rows = QualityRows(view, quality);
                if (!rows.Any(r => Nested(r, null, "dataAssessment").Contains("3"))) continue;
                if (FirstMismatch(rows, Unassessed) is not { } wrong) continue;
                findings.Add(rule.Finding(view, quality, wrong.Required is null
                    ? (ValidationMessage)$"{Describe(quality)} has dataAssessment 3 (unassessed) but {wrong.Attribute} has a known value."
                    : $"{Describe(quality)} has dataAssessment 3 (unassessed) but {wrong.Attribute} isn't {wrong.Required}."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1077</c> (Error; S-101 DCEG §3.8.1): a
    /// QualityOfBathymetricData whose <c>featuresDetected</c> has a known
    /// <c>sizeOfFeaturesDetected</c> or <c>leastDepthOfDetectedFeaturesMeasured</c>
    /// true has <c>significantFeaturesDetected</c> true.
    /// </summary>
    public static IValidationRule<S101DatasetView> QualityFeaturesDetected { get; } = Check(
        "101_1077", "Detected feature details mean significant features were detected",
        (view, rule) => FeaturesDetectedFindings(view, rule, "QualityOfBathymetricData"));

    /// <summary>
    /// <c>S158-101-101_1079</c> (Error; S-101 DCEG §3.8.1): each
    /// <c>zoneOfConfidence</c> of a QualityOfBathymetricData after the first
    /// starts (<c>fixedDateRange.dateStart</c>) when the one before it ends
    /// (<c>fixedDateRange.dateEnd</c>).
    /// </summary>
    public static IValidationRule<S101DatasetView> ZonesOfConfidenceConsecutive { get; } = Check(
        "101_1079", "Zones of confidence follow each other in time",
        (view, rule) => view.OfType("QualityOfBathymetricData")
            .Where(f =>
            {
                var zones = Children(f, 0, "zoneOfConfidence")
                    .Select(z => Children(f, z, "fixedDateRange").FirstOrDefault())
                    .Select(r => r == 0 ? (Start: (string?)null, End: (string?)null) : (Start: ValuesUnder(f, r, "dateStart").FirstOrDefault(), End: ValuesUnder(f, r, "dateEnd").FirstOrDefault()))
                    .ToList();
                return zones.Count > 1 && zones.Skip(1).Select((z, i) => z.Start != zones[i].End).Any(b => b);
            })
            .Select(f => rule.Finding(view, f, $"{Describe(f)} has a zoneOfConfidence that doesn't start when the one before it ends.")));

    /// <summary>
    /// <c>S158-101-101_1083</c> (Error; S-101 DCEG §3.8): the
    /// <c>surveyDateRange.dateStart</c> of a QualityOfBathymetricData is the
    /// oldest <c>surveyDateRange.dateStart</c> of the QualityOfSurvey features
    /// it covers.
    /// </summary>
    public static IValidationRule<S101DatasetView> QualityStartsWithOldestSurvey { get; } = Check(
        "101_1083", "Quality of bathymetric data starts with its oldest survey",
        (view, rule) => SurveyDates(view, rule, "dateStart", latest: false));

    /// <summary>
    /// <c>S158-101-101_1084</c> (Error; S-101 DCEG §3.8, §11.4): the known
    /// <c>verticalUncertainty.uncertaintyFixed</c> of a DredgedArea isn't
    /// greater than that of a QualityOfBathymetricData it overlaps, contains
    /// or lies in.
    /// </summary>
    public static IValidationRule<S101DatasetView> DredgedUncertaintyWithinQuality { get; } = Check(
        "101_1084", "A dredged area's vertical uncertainty doesn't degrade its quality of bathymetric data",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var qualities = QualityUncertainties(view, index);
            var findings = new List<ValidationFinding>();
            foreach (var (area, g) in Located(index, view.OfType("DredgedArea")))
            {
                if (FeatureUncertainty(area) is not { } own) continue;
                var quality = qualities.FirstOrDefault(q => q.Vertical is { } v && own > v && S101ValidationIndex.OverlapBeyondTolerance(q.Geometry, g));
                if (quality.Feature is not null)
                    findings.Add(rule.Finding(view, area,
                        $"{Describe(area)} has verticalUncertainty {own:0.###} m, more than the {(quality.Vertical ?? 0):0.###} m of {Describe(quality.Feature)}."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1085</c> (Error; S-101 DCEG §3.8, §11.5.1): a
    /// QualityOfBathymetricData with the extent of a SweptArea has a known
    /// <c>horizontalPositionUncertainty.uncertaintyFixed</c> of 0 or none.
    /// </summary>
    public static IValidationRule<S101DatasetView> SweptQualityExact { get; } = Check(
        "101_1085", "Quality of bathymetric data of a swept area has no horizontal uncertainty",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var swept = Located(index, view.OfType("SweptArea")).Select(s => s.Geometry).ToList();
            if (swept.Count == 0) return [];
            var findings = new List<ValidationFinding>();
            foreach (var (quality, g) in Located(index, view.OfType("QualityOfBathymetricData")))
            {
                var horizontal = QualityRows(view, quality).SelectMany(r => Nested(r, "horizontalPositionUncertainty", "uncertaintyFixed")).Select(ParseNumber).OfType<double>().ToList();
                if (!horizontal.Any(h => h != 0)) continue;
                if (swept.Any(s => s.EnvelopeInternal.Intersects(g.EnvelopeInternal) && !S101ValidationIndex.DifferBeyondTolerance(g, s)))
                    findings.Add(rule.Finding(view, quality, $"{Describe(quality)} has the extent of a SweptArea but a horizontalPositionUncertainty.uncertaintyFixed other than 0."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1086</c> (Error; S-101 DCEG §3.8, §3.8.1, §24.5): a
    /// QualityOfBathymetricData has <c>horizontalPositionUncertainty</c> and
    /// <c>verticalUncertainty</c>, on itself (or its <c>zoneOfConfidence</c>)
    /// or on an associated SpatialQuality.
    /// </summary>
    public static IValidationRule<S101DatasetView> QualityHasUncertainties { get; } = Check(
        "101_1086", "Quality of bathymetric data has horizontal and vertical uncertainty",
        (view, rule) => view.OfType("QualityOfBathymetricData")
            .Select(f => (Feature: f, Rows: QualityRows(view, f)))
            .Select(q => (q.Feature, Missing: new[] { "horizontalPositionUncertainty", "verticalUncertainty" }
                .Where(a => !q.Rows.Any(r => r.Any(x => string.Equals(x.Acronym, a, StringComparison.OrdinalIgnoreCase)))).ToList()))
            .Where(q => q.Missing.Count > 0)
            .Select(q => rule.Finding(view, q.Feature, $"{Describe(q.Feature)} has no {string.Join(", ", q.Missing)}, nor does a SpatialQuality associated with it.")));

    /// <summary>
    /// <c>S158-101-101_1087A</c> (Error; S-101 DCEG §3.8, §3.8.1, §24.5): a
    /// QualityOfBathymetricData doesn't give
    /// <c>zoneOfConfidence.horizontalPositionUncertainty</c> when a
    /// SpatialQuality associated with it gives
    /// <c>spatialAccuracy.horizontalPositionUncertainty</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> HorizontalUncertaintyOnce { get; } = Check(
        "101_1087A", "Horizontal uncertainty isn't given twice",
        (view, rule) => UncertaintyTwice(view, rule, "horizontalPositionUncertainty"));

    /// <summary>
    /// <c>S158-101-101_1087B</c> (Error; S-101 DCEG §3.8, §3.8.1, §24.5): a
    /// QualityOfBathymetricData doesn't give
    /// <c>zoneOfConfidence.verticalUncertainty</c> when a SpatialQuality
    /// associated with it gives <c>spatialAccuracy.verticalUncertainty</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> VerticalUncertaintyOnce { get; } = Check(
        "101_1087B", "Vertical uncertainty isn't given twice",
        (view, rule) => UncertaintyTwice(view, rule, "verticalUncertainty"));

    /// <summary>
    /// <c>S158-101-101_1376</c> (Critical Error; S-101 DCEG §24.5.1): a
    /// SpatialQuality with several <c>spatialAccuracy</c> instances,
    /// associated with a QualityOfBathymetricData, has as many of them as the
    /// feature has <c>zoneOfConfidence</c> instances, with the same fixed date
    /// ranges (<c>dateStart</c>, <c>dateEnd</c>). The uncertainties may
    /// differ: they degrade over time.
    /// </summary>
    public static IValidationRule<S101DatasetView> SpatialAccuracyMatchesZones { get; } = Check(
        "101_1376", "A quality feature's spatial accuracy instances match its zones of confidence",
        (view, rule) => view.OfType("QualityOfBathymetricData").SelectMany(f =>
        {
            var rows = QualityRows(view, f);
            var zones = DateRanges(rows[0], "zoneOfConfidence");
            return rows.Skip(1)
                .Select(r => DateRanges(r, "spatialAccuracy"))
                .Where(accuracy => accuracy.Count > 1 && !SameRanges(accuracy, zones))
                .Select(accuracy => rule.Finding(view, f, accuracy.Count == zones.Count
                    ? (ValidationMessage)$"{Describe(f)} has an associated SpatialQuality whose spatialAccuracy date ranges ({Ranges(accuracy)}) aren't those of its zones of confidence ({Ranges(zones)})."
                    : $"{Describe(f)} has an associated SpatialQuality whose number of spatialAccuracy instances ({accuracy.Count}) isn't that of its zones of confidence ({zones.Count})."));
        }));

    /// <summary>
    /// The S-158:101 Error checks on local direction of buoyage and quality of
    /// bathymetric data (S-101 DCEG §3.7–§3.8) in check-id order.
    /// </summary>
    private static IValidationRule<S101DatasetView>[] S158Part101BathymetricQualityErrorRules =>
    [
        BuoyageDirectionsApart,
        BuoyageDirectionInSystem,
        BuoyageDirectionSystemMatches,
        DepthsHaveQuality,
        SurveyedUnsurveyedAreaHasQuality,
        QualityLayersApart,
        RockUncertaintyImproves,
        WreckUncertaintyImproves,
        ObstructionUncertaintyImproves,
        UnsurveyedQualityValues,
        QualityEndsWithLatestSurvey,
        UnassessedQualityValues,
        QualityFeaturesDetected,
        ZonesOfConfidenceConsecutive,
        QualityStartsWithOldestSurvey,
        DredgedUncertaintyWithinQuality,
        SweptQualityExact,
        QualityHasUncertainties,
        HorizontalUncertaintyOnce,
        VerticalUncertaintyOnce,
    ];

    // ── helpers ─────────────────────────────────────────────────────────

    /// <summary>
    /// One finding for each QualityOfBathymetricData with <paramref name="uncertainty"/>
    /// in its <c>zoneOfConfidence</c> and in the <c>spatialAccuracy</c> of an
    /// associated SpatialQuality.
    /// </summary>
    private static IEnumerable<ValidationFinding> UncertaintyTwice(S101DatasetView view, S158CheckRule rule, string uncertainty)
        => view.OfType("QualityOfBathymetricData")
            .Where(f => QualityRows(view, f) is var rows
                && HasUnder(rows[0], "zoneOfConfidence", uncertainty)
                && rows.Skip(1).Any(r => HasUnder(r, "spatialAccuracy", uncertainty)))
            .Select(f => rule.Finding(view, f, $"{Describe(f)} gives {uncertainty} in its zoneOfConfidence and on an associated SpatialQuality."));

    /// <summary>
    /// The fixed date range (<c>dateStart</c>, <c>dateEnd</c>, empty when
    /// not given) of each top-level <paramref name="complex"/> instance.
    /// </summary>
    private static List<(string Start, string End)> DateRanges(IReadOnlyList<S101AttributeView> rows, string complex)
    {
        var ranges = new List<(string, string)>();
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i].ParentIndex != 0 || !string.Equals(rows[i].Acronym, complex, StringComparison.OrdinalIgnoreCase)) continue;
            var instance = i + 1;
            var range = Enumerable.Range(0, rows.Count)
                .FirstOrDefault(j => rows[j].ParentIndex == instance && string.Equals(rows[j].Acronym, "fixedDateRange", StringComparison.OrdinalIgnoreCase), -1) + 1;
            ranges.Add((Under(range, "dateStart"), Under(range, "dateEnd")));
        }
        return ranges;

        string Under(int parent, string acronym)
            => parent == 0 ? string.Empty : rows.FirstOrDefault(r => r.ParentIndex == parent && string.Equals(r.Acronym, acronym, StringComparison.OrdinalIgnoreCase))?.Value ?? string.Empty;
    }

    private static bool SameRanges(List<(string Start, string End)> a, List<(string Start, string End)> b)
        => a.Count == b.Count && a.Order().SequenceEqual(b.Order());

    private static string Ranges(List<(string Start, string End)> ranges)
        => string.Join("; ", ranges.Select(r => $"{(r.Start.Length == 0 ? "…" : r.Start)}–{(r.End.Length == 0 ? "…" : r.End)}"));

    /// <summary>Whether a <paramref name="child"/> row sits directly under a <paramref name="parent"/> row.</summary>
    private static bool HasUnder(IReadOnlyList<S101AttributeView> rows, string parent, string child)
        => rows.Any(r => string.Equals(r.Acronym, child, StringComparison.OrdinalIgnoreCase)
            && r.ParentIndex > 0 && r.ParentIndex <= rows.Count
            && string.Equals(rows[r.ParentIndex - 1].Acronym, parent, StringComparison.OrdinalIgnoreCase));

    /// <summary>The UnsurveyedArea surfaces that reach over a bathymetric feature.</summary>
    private static List<(S101FeatureView Feature, Geometry Geometry)> UnsurveyedWithBathymetry(S101ValidationIndex index, S101DatasetView view)
    {
        var areas = Located(index, view.OfType("UnsurveyedArea").Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface)).ToList();
        if (areas.Count == 0) return [];
        var bathymetry = Located(index, BathymetricFeatures.SelectMany(view.OfType)).Select(b => b.Geometry).ToList();
        return [.. areas.Where(a =>
        {
            var interior = S101ValidationIndex.Interior(a.Geometry);
            return bathymetry.Any(b => b.EnvelopeInternal.Intersects(a.Geometry.EnvelopeInternal) && interior.Intersects(b));
        })];
    }

    /// <summary>
    /// The attribute rows of a feature, then of every SpatialQuality
    /// information type associated with it.
    /// </summary>
    private static List<IReadOnlyList<S101AttributeView>> QualityRows(S101DatasetView view, S101FeatureView feature)
    {
        var doc = view.Raw;
        var rows = new List<IReadOnlyList<S101AttributeView>> { feature.Attributes };
        foreach (var a in feature.InformationAssociations)
        {
            if (doc.InformationTypes.TryGetValue(a.RecordId, out var info)
                && doc.InformationTypeCatalogue.TryGetValue(info.InformationTypeCode, out var type)
                && string.Equals(type, "SpatialQuality", StringComparison.OrdinalIgnoreCase))
                rows.Add(InformationRows(doc, info));
        }
        return rows;
    }

    /// <summary>
    /// The known values of <paramref name="attribute"/> rows: top-level when
    /// <paramref name="parent"/> is null, else under any
    /// <paramref name="parent"/> row at any depth.
    /// </summary>
    private static List<string> Nested(IReadOnlyList<S101AttributeView> rows, string? parent, string attribute)
    {
        var result = new List<string>();
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (!string.Equals(row.Acronym, attribute, StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(row.Value)) continue;
            var matches = parent is null
                ? row.ParentIndex == 0
                : row.ParentIndex > 0 && row.ParentIndex <= rows.Count && string.Equals(rows[row.ParentIndex - 1].Acronym, parent, StringComparison.OrdinalIgnoreCase);
            if (matches) result.Add(row.Value);
        }
        return result;
    }

    /// <summary>
    /// The first of <paramref name="required"/> the rows don't meet,
    /// or <see langword="null"/>. A required value is met by an equal known
    /// value (booleans as true or false); a null requirement by no known value.
    /// </summary>
    private static (string Attribute, string? Required)? FirstMismatch(List<IReadOnlyList<S101AttributeView>> rows, (string? Parent, string Attribute, string? Value)[] required)
    {
        foreach (var (parent, attribute, value) in required)
        {
            var values = rows.SelectMany(r => Nested(r, parent, attribute)).ToList();
            var name = parent is null ? attribute : $"{parent}.{attribute}";
            if (value is null)
            {
                if (values.Count > 0) return (name, null);
                continue;
            }
            var met = value is "false" or "true"
                ? values.Any(v => IsTrue(v) == (value == "true"))
                : values.Contains(value);
            if (!met) return (name, value);
        }
        return null;
    }

    /// <summary>Whether two QualityOfBathymetricData are depth layers 0.1 m apart.</summary>
    private static bool Layered(S101FeatureView a, S101FeatureView b)
    {
        static bool Apart(double? upper, double? lower) => upper is { } u && lower is { } l && Math.Abs(l - u - 0.1) < 1e-6;
        return Apart(S101ValidationIndex.Number(a, "depthRangeMaximumValue"), S101ValidationIndex.Number(b, "depthRangeMinimumValue"))
            || Apart(S101ValidationIndex.Number(b, "depthRangeMaximumValue"), S101ValidationIndex.Number(a, "depthRangeMinimumValue"));
    }

    /// <summary>A feature's own known <c>verticalUncertainty.uncertaintyFixed</c>.</summary>
    private static double? FeatureUncertainty(S101FeatureView f)
        => Nested(f.Attributes, "verticalUncertainty", "uncertaintyFixed").Select(ParseNumber).OfType<double>().Cast<double?>().FirstOrDefault();

    /// <summary>
    /// Each QualityOfBathymetricData with the largest (worst) known vertical
    /// uncertainty it gives, on itself, a zone of confidence or a SpatialQuality.
    /// </summary>
    private static List<(S101FeatureView Feature, Geometry Geometry, double? Vertical)> QualityUncertainties(S101DatasetView view, S101ValidationIndex index)
        => [.. Located(index, view.OfType("QualityOfBathymetricData"))
            .Select(q => (q.Feature, q.Geometry, QualityRows(view, q.Feature)
                .SelectMany(r => Nested(r, "verticalUncertainty", "uncertaintyFixed")).Select(ParseNumber).OfType<double>().Cast<double?>().Max()))];

    /// <summary>
    /// One finding for each <paramref name="type"/> with a known vertical
    /// uncertainty no better than the worst one of a QualityOfBathymetricData
    /// it lies in (<paramref name="within"/>) or reaches into.
    /// </summary>
    private static IEnumerable<ValidationFinding> UncertaintyNotImproving(S101DatasetView view, S158CheckRule rule, string type, bool within)
    {
        var index = S101ValidationIndex.For(view);
        var features = view.OfType(type).Where(f => FeatureUncertainty(f) is not null).ToList();
        if (features.Count == 0) return [];
        var qualities = QualityUncertainties(view, index)
            .Where(q => q.Vertical is not null)
            .Select(q => (q.Feature, q.Vertical, Area: S101ValidationIndex.Tolerant(q.Geometry), Interior: S101ValidationIndex.Interior(q.Geometry)))
            .ToList();
        var findings = new List<ValidationFinding>();
        foreach (var (f, g) in Located(index, features))
        {
            var own = FeatureUncertainty(f) ?? 0;
            var quality = qualities.FirstOrDefault(q => own >= q.Vertical && (within ? q.Area.Covers(g) : q.Interior.Intersects(g) || q.Area.Covers(g)));
            if (quality.Feature is not null)
                findings.Add(rule.Finding(view, f,
                    $"{Describe(f)} has verticalUncertainty {own:0.###} m, no better than the {(quality.Vertical ?? 0):0.###} m of {Describe(quality.Feature)}."));
        }
        return findings;
    }

    /// <summary>
    /// One finding for each QualityOfBathymetricData whose
    /// <c>surveyDateRange.<paramref name="field"/></c> isn't the latest (or
    /// oldest) of the QualityOfSurvey features it covers.
    /// </summary>
    private static IEnumerable<ValidationFinding> SurveyDates(S101DatasetView view, S158CheckRule rule, string field, bool latest)
    {
        var index = S101ValidationIndex.For(view);
        var surveys = Located(index, view.OfType("QualityOfSurvey"))
            .Select(s => (s.Geometry, Date: SurveyDate(s.Feature, field)))
            .Where(s => s.Date is not null)
            .ToList();
        if (surveys.Count == 0) return [];
        var findings = new List<ValidationFinding>();
        foreach (var (quality, g) in Located(index, view.OfType("QualityOfBathymetricData")))
        {
            if (SurveyDate(quality, field) is not { } own) continue;
            var area = S101ValidationIndex.Tolerant(g);
            var dates = surveys.Where(s => area.Covers(s.Geometry)).Select(s => s.Date).OfType<string>().ToList();
            if (dates.Count == 0) continue;
            var expected = dates.Aggregate((a, b) => CompareDates(a, b) is { } c && (latest ? c >= 0 : c <= 0) ? a : b);
            if (CompareDates(own, expected) is 0 or null) continue;
            findings.Add(rule.Finding(view, quality, latest
                ? (ValidationMessage)$"{Describe(quality)} has surveyDateRange.{field} {own}, not the latest {expected} of the QualityOfSurvey features it covers."
                : $"{Describe(quality)} has surveyDateRange.{field} {own}, not the oldest {expected} of the QualityOfSurvey features it covers."));
        }
        return findings;
    }

    private static string? SurveyDate(S101FeatureView f, string field)
        => Children(f, 0, "surveyDateRange").SelectMany(r => ValuesUnder(f, r, field)).FirstOrDefault();

    private static double? ParseNumber(string value)
        => double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : null;
}
