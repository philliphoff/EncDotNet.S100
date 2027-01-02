using System.Globalization;
using EncDotNet.S100.Validation;
using NetTopologySuite.Geometries;
using NetTopologySuite.Index.Strtree;
using NetTopologySuite.Operation.Distance;

namespace EncDotNet.S100.Datasets.S101.Validation;

// S-158:101 Ed 1.1.0 Warning checks on the general encoding rules (S-101 PS
// §4.8 and DCEG §2–§4), issue #1826.
public static partial class S101DatasetRules
{
    // The curve feature types check 101_0011 leaves out and check 101_0012
    // covers: they may share line work with another of their type when their
    // attributes differ (S-101 PS §4.8.1).
    private static readonly HashSet<string> CurvesThatMayCoincide = new(StringComparer.OrdinalIgnoreCase)
    {
        "Berth", "CableOverhead", "CableSubmarine", "Conveyor", "DeepWaterRouteCentreline", "FerryRoute",
        "MarineFarmCulture", "NavigationLine", "Pile", "PipelineSubmarineOnLand", "RecommendedRouteCentreline", "RecommendedTrack",
    };

    // The attributes check 101_0013 doesn't compare (S-101 PS §4.8.1).
    private static readonly string[] CurveSurfaceIgnored = ["reportedDate", "scaleMinimum"];

    // The scaleMinimum values of S-101 DCEG Ed 2.0.0 §2.5.9 Table 2-6, each
    // one less than a display scale (101_1041).
    private static readonly HashSet<int> ScaleMinimumValues =
    [
        19_999_999, 9_999_999, 4_999_999, 3_499_999, 1_499_999, 999_999, 699_999, 499_999, 349_999, 259_999, 179_999, 119_999,
        89_999, 59_999, 44_999, 29_999, 21_999, 17_999, 11_999, 7_999, 3_999, 2_999, 1_999, 999,
    ];

    // Mean sea level datums of the S-100 verticalDatum list: 3 mean sea
    // level, 19 approximate mean sea level, 26 mean water level (101_1044).
    private static readonly string[] MeanSeaLevelDatums = ["3", "19", "26"];

    // The bathymetric features whose presence in an UnsurveyedArea makes a
    // QualityOfBathymetricData over it reasonable (S-101 DCEG §3.8.1, 101_1070).
    private static readonly string[] BathymetricFeatureTypes =
        ["DepthContour", "DepthNoBottomFound", "FoulGround", "MarineFarmCulture", "Obstruction", "Sounding", "UnderwaterAwashRock", "Wreck"];

    // Optional attributes S-101 asks to encode as unknown, which check
    // 101_1006 leaves alone: the depth of a danger whose depth isn't known
    // (the 101_1236, 101_1247, 101_1261 and 101_1272 tables) and the height
    // of a floating Obstruction (DCEG §13.6.1, 101_1264).
    private static readonly (string Type, string Attribute)[] UnknownAllowed =
    [
        ("UnderwaterAwashRock", "valueOfSounding"), ("Wreck", "valueOfSounding"), ("Obstruction", "valueOfSounding"),
        ("MarineFarmCulture", "valueOfSounding"), ("Obstruction", "height"),
    ];

    // Control points closer than this, in millimetres at the optimum display
    // scale, are too dense (S-101 DCEG §2.3.1, 101_1003).
    private const double ControlPointSpacingMm = 0.3;

    // Metres in a degree of latitude, near enough for 101_1003.
    private const double MetresPerDegree = 111_320;

    // ── S-101 PS §4.8: geometry shared between features ─────────────────

    /// <summary>
    /// <c>S158-101-101_0011</c> (Warning; S-101 PS §4.8.1): a curve feature
    /// doesn't share line work with another curve feature of its type. The
    /// types that may (see <c>101_0012</c>) are left out.
    /// </summary>
    public static IValidationRule<S101DatasetView> CurveNotOnSameType { get; } = Check(
        "101_0011", "A curve feature doesn't coincide with another of its type",
        (view, rule) => CoincidentCurves(view, rule, type => !CurvesThatMayCoincide.Contains(type), sameAttributes: false));

    /// <summary>
    /// <c>S158-101-101_0012</c> (Warning; S-101 PS §4.8.1): a curve Berth,
    /// cable, Conveyor, route centreline, FerryRoute, MarineFarmCulture,
    /// NavigationLine, Pile, PipelineSubmarineOnLand or RecommendedTrack
    /// doesn't share line work with another of its type with the same
    /// attribute values.
    /// </summary>
    public static IValidationRule<S101DatasetView> CurveNotOnSameAttributes { get; } = Check(
        "101_0012", "A curve feature doesn't coincide with an identical one of its type",
        (view, rule) => CoincidentCurves(view, rule, CurvesThatMayCoincide.Contains, sameAttributes: true));

    /// <summary>
    /// <c>S158-101-101_0013</c> (Warning; S-101 PS §4.8.1): a curve feature
    /// doesn't lie along the boundary of a surface feature of its type with
    /// the same attribute values (<c>reportedDate</c> and
    /// <c>scaleMinimum</c> aside).
    /// </summary>
    public static IValidationRule<S101DatasetView> CurveNotOnSameSurface { get; } = Check(
        "101_0013", "A curve feature doesn't repeat the boundary of a surface of its type",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var surfaces = Located(index, view.Features.Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface))
                .GroupBy(s => s.Feature.FeatureTypeAcronym ?? "", StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
            var findings = new List<ValidationFinding>();
            foreach (var (curve, g) in Curves(index, view.Features))
            {
                if (!surfaces.TryGetValue(curve.FeatureTypeAcronym ?? "", out var candidates)) continue;
                var signature = AttributeSignature(curve, CurveSurfaceIgnored);
                var surface = candidates.FirstOrDefault(s => AttributeSignature(s.Feature, CurveSurfaceIgnored) == signature
                    && Coincident(index, curve, g, s.Feature, s.Geometry));
                if (surface.Feature is not null)
                    findings.Add(rule.Finding(view, curve, $"{Describe(curve)} lies along the boundary of {Describe(surface.Feature)}, which has the same attribute values."));
            }
            return findings;
        });

    // ── S-101 DCEG §2.3 and §2.4: geometry and attributes ───────────────

    /// <summary>
    /// <c>S158-101-101_1003</c> (Warning; S-101 DCEG §2.3.1): no two
    /// consecutive distinct control points of a curve segment are closer than 0.3 mm
    /// at the <c>optimumDisplayScale</c> of the DataCoverage it lies in (the
    /// largest such scale where there are several).
    /// </summary>
    public static IValidationRule<S101DatasetView> ControlPointsNotTooDense { get; } = Check(
        "101_1003", "Curve control points aren't denser than 0.3 mm at the optimum display scale",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var coverages = Located(index, view.OfType("DataCoverage"))
                .Select(c => (c.Geometry, Scale: S101ValidationIndex.Number(c.Feature, "optimumDisplayScale")))
                .Where(c => c.Scale is > 0)
                .ToList();
            if (coverages.Count == 0) return [];
            var (cmfX, cmfY) = S101SpatialGeometry.EffectiveCmf(view.Raw.StructureInfo);
            var findings = new List<ValidationFinding>();
            foreach (var id in view.Raw.CurveSegments.Keys.Order())
            {
                if (index.CurveLine(id) is not { } line) continue;
                var scale = coverages.Where(c => c.Geometry.EnvelopeInternal.Intersects(line.EnvelopeInternal) && c.Geometry.Intersects(line))
                    .Select(c => c.Scale).Min();
                if (scale is not { } denominator) continue;
                var limit = ControlPointSpacingMm / 1000 * denominator;
                var closest = ClosestSpacing(line.Coordinates, cmfX, cmfY);
                if (closest < limit)
                    findings.Add(rule.SpatialFinding(view, 120, id,
                        $"Curve {id} has control points {closest:0.###} m apart, closer than 0.3 mm ({limit:0.###} m) at 1:{denominator:0}."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1006</c> (Warning; S-101 DCEG §2.4.4): a feature
    /// doesn't encode an optional attribute as unknown (an empty value), nor
    /// an optional complex attribute whose sub-attributes are all unknown.
    /// Mandatory attributes may be unknown, and so may a danger's
    /// <c>valueOfSounding</c> and a floating Obstruction's <c>height</c>,
    /// which other checks ask to be encoded as unknown. Needs the feature
    /// catalogue.
    /// </summary>
    public static IValidationRule<S101DatasetView> OptionalAttributesNotUnknown { get; } = Check(
        "101_1006", "Optional attributes aren't encoded as unknown",
        (view, rule) =>
        {
            if (view.Decoder is not { } decoder) return [];
            var catalogue = S158Part100Rules.Catalogue.For(decoder);
            var subBindings = decoder.Catalogue.ComplexAttributes
                .Where(c => !string.IsNullOrEmpty(c.Code))
                .DistinctBy(c => c.Code, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(c => c.Code, c => c.SubAttributeBindings.Where(b => !string.IsNullOrEmpty(b.AttributeRef))
                    .DistinctBy(b => b.AttributeRef, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(b => b.AttributeRef, b => b.Multiplicity.Lower, StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);
            var findings = new List<ValidationFinding>();
            foreach (var f in view.Features)
            {
                if (f.FeatureTypeAcronym is not { } type || catalogue.Bindings(type) is not { } bindings) continue;
                var rows = f.Attributes;
                for (int i = 0; i < rows.Count; i++)
                {
                    var row = rows[i];
                    if (row.Acronym is not { } acronym) continue;
                    int? lower = row.ParentIndex == 0
                        ? bindings.TryGetValue(acronym, out var m) ? m.Lower : null
                        : row.ParentIndex <= rows.Count && rows[row.ParentIndex - 1].Acronym is { } parent
                            && subBindings.TryGetValue(parent, out var subs) && subs.TryGetValue(acronym, out var l) ? l : null;
                    if (lower is not 0 || Populated(rows, i + 1)) continue;
                    if (row.ParentIndex == 0 && UnknownAllowed.Contains((type, acronym))) continue;
                    findings.Add(rule.Finding(view, f, catalogue.SubAttributes.ContainsKey(acronym)
                        ? (ValidationMessage)$"{Describe(f)} has the optional complex attribute {acronym} with no known value."
                        : $"{Describe(f)} has the optional attribute {acronym} with no known value."));
                    break;
                }
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1007</c> (Warning; S-101 DCEG §2.4.6): no two
    /// <c>information</c> instances of a feature have the same <c>text</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> InformationTextsDiffer { get; } = Check(
        "101_1007", "A feature's information instances have different texts",
        (view, rule) => view.Features
            .Where(f => Children(f, 0, "information").Select(i => ValuesUnder(f, i, "text").FirstOrDefault()).OfType<string>()
                .GroupBy(t => t, StringComparer.Ordinal).Any(g => g.Count() > 1))
            .Select(f => rule.Finding(view, f, $"{Describe(f)} has two information instances with the same text.")));

    /// <summary>
    /// <c>S158-101-101_1009</c> (Warning; S-101 DCEG §2.4.6, §2.4.12,
    /// §24.4.1): a NauticalInformation that only one feature uses has an
    /// attribute the feature type can't carry; otherwise the feature could
    /// carry its attributes itself. Needs the feature catalogue.
    /// </summary>
    public static IValidationRule<S101DatasetView> NauticalInformationNeeded { get; } = Check(
        "101_1009", "A NauticalInformation used by one feature is needed",
        (view, rule) =>
        {
            if (view.Decoder is not { } decoder) return [];
            var catalogue = S158Part100Rules.Catalogue.For(decoder);
            var doc = view.Raw;
            var users = new Dictionary<uint, HashSet<S101FeatureView>>();
            foreach (var f in view.Features)
            {
                foreach (var a in f.InformationAssociations)
                {
                    if (!users.TryGetValue(a.RecordId, out var set)) users[a.RecordId] = set = [];
                    set.Add(f);
                }
            }
            var findings = new List<ValidationFinding>();
            foreach (var info in doc.InformationTypes.Values.OrderBy(i => i.RecordId))
            {
                if (!doc.InformationTypeCatalogue.TryGetValue(info.InformationTypeCode, out var type)
                    || !string.Equals(type, "NauticalInformation", StringComparison.OrdinalIgnoreCase)
                    || !users.TryGetValue(info.RecordId, out var set) || set.Count != 1)
                    continue;
                var feature = set.First();
                if (feature.FeatureTypeAcronym is not { } featureType || catalogue.Bindings(featureType) is not { } bindings) continue;
                var rows = InformationRows(doc, info);
                var populated = Enumerable.Range(1, rows.Count)
                    .Where(p => rows[p - 1].ParentIndex == 0 && rows[p - 1].Acronym is not null && Populated(rows, p))
                    .Select(p => rows[p - 1].Acronym ?? "")
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (populated.Count == 0 || !populated.All(bindings.ContainsKey)) continue;
                findings.Add(rule.RecordFinding(view, $"info:{info.RecordId}",
                    $"NauticalInformation record {info.RecordId} is used only by {Describe(feature)}, which can carry its {string.Join(", ", populated)} itself."));
            }
            return findings;
        });

    // ── S-101 DCEG §2.5.9: scale minimum ────────────────────────────────

    /// <summary>
    /// <c>S158-101-101_1032</c> (Warning; S-101 DCEG §2.5.9): equipment of a
    /// StructureEquipment association has the <c>scaleMinimum</c> of its
    /// structure (both unknown, or the same value).
    /// </summary>
    public static IValidationRule<S101DatasetView> EquipmentScaleOfStructure { get; } = Check(
        "101_1032", "Equipment has the scale minimum of its structure",
        (view, rule) => S101ValidationIndex.For(view).Associated("StructureEquipment", "theStructure")
            .Where(p => S101ValidationIndex.Number(p.First, "scaleMinimum") != S101ValidationIndex.Number(p.Second, "scaleMinimum"))
            .Select(p => rule.Finding(view, p.Second, (ScaleText(p.Second), ScaleText(p.First)) switch
            {
                (null, var structure) => $"{Describe(p.Second)} has no scaleMinimum, but its structure {Describe(p.First)} has {structure}.",
                (var own, null) => $"{Describe(p.Second)} has scaleMinimum {own}, but its structure {Describe(p.First)} has none.",
                var (own, structure) => (ValidationMessage)$"{Describe(p.Second)} has scaleMinimum {own}, but its structure {Describe(p.First)} has {structure}.",
            })));

    /// <summary>
    /// <c>S158-101-101_1034</c> (Warning; S-101 DCEG §2.5.9, §15.26.1): the
    /// components of an AslAggregation have the same known
    /// <c>scaleMinimum</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> ArchipelagicSeaLaneScaleMinimum { get; } = AggregationScale("101_1034", "archipelagic sea lane");

    /// <summary>
    /// <c>S158-101-101_1035</c> (Warning; S-101 DCEG §2.5.9, §6.6.1): the
    /// components of a BridgeAggregation have the same known
    /// <c>scaleMinimum</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> BridgeScaleMinimum { get; } = AggregationScale("101_1035", "bridge");

    /// <summary>
    /// <c>S158-101-101_1041</c> (Warning; S-101 DCEG §2.5.9): a known
    /// <c>scaleMinimum</c> is one of the values of DCEG Table 2-6, from
    /// 1:19,999,999 to 1:999.
    /// </summary>
    public static IValidationRule<S101DatasetView> ScaleMinimumFromList { get; } = Check(
        "101_1041", "Scale minimum is one of the listed scales",
        (view, rule) => view.Features
            .Where(f => S101ValidationIndex.Number(f, "scaleMinimum") is { } scale && (scale != Math.Floor(scale) || !ScaleMinimumValues.Contains((int)scale)))
            .Select(f => rule.Finding(view, f, $"{Describe(f)} has scaleMinimum {ScaleText(f)}, which isn't one of the S-101 scale minimum values.")));

    // ── S-101 DCEG §3: meta features ────────────────────────────────────

    /// <summary>
    /// <c>S158-101-101_1044</c> (Warning; S-101 DCEG §3.0, §3.10): an
    /// intertidal DepthArea (<c>depthRangeMaximumValue</c> 0 m or less)
    /// doesn't lie in both a VerticalDatumOfData and a SoundingDatum whose
    /// <c>verticalDatum</c> is a mean sea level (3, 19 or 26).
    /// </summary>
    public static IValidationRule<S101DatasetView> IntertidalNotOnMeanSeaLevel { get; } = Check(
        "101_1044", "An intertidal area's datums aren't both mean sea level",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var areas = Located(index, view.OfType("DepthArea").Where(IsIntertidal)).ToList();
            if (areas.Count == 0) return [];
            var soundings = DatumAreas(index, view, "SoundingDatum").Where(d => MeanSeaLevelDatums.Contains(d.Datum)).ToList();
            var heights = DatumAreas(index, view, "VerticalDatumOfData").Where(d => MeanSeaLevelDatums.Contains(d.Datum)).ToList();
            if (soundings.Count == 0 || heights.Count == 0) return [];
            return areas
                .Where(a => soundings.Any(s => s.Interior.Intersects(a.Geometry)) && heights.Any(h => h.Interior.Intersects(a.Geometry)))
                .Select(a => rule.Finding(view, a.Feature,
                    $"{Describe(a.Feature)} is intertidal but its sounding and vertical datums are both mean sea level."));
        });

    /// <summary>
    /// <c>S158-101-101_1045</c> (Warning; S-101 DCEG §3.3.1): the
    /// <c>horizontalPositionUncertainty.uncertaintyFixed</c> of a feature's
    /// SpatialQuality (on the feature or its geometry) differs from that of
    /// the QualityOfNonBathymetricData that covers it; a SpatialQuality that
    /// repeats it isn't needed.
    /// </summary>
    public static IValidationRule<S101DatasetView> SpatialQualityAddsToMeta { get; } = Check(
        "101_1045", "Spatial quality doesn't repeat the horizontal uncertainty of its meta feature",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var metas = Located(index, view.OfType("QualityOfNonBathymetricData"))
                .Select(m => (m.Feature, m.Geometry, Area: S101ValidationIndex.Tolerant(m.Geometry),
                    Values: Nested(m.Feature.Attributes, "horizontalPositionUncertainty", "uncertaintyFixed").Select(ParseNumber).OfType<double>().ToList()))
                .Where(m => m.Values.Count > 0)
                .ToList();
            if (metas.Count == 0) return [];
            var doc = view.Raw;
            var findings = new List<ValidationFinding>();
            foreach (var f in view.Features)
            {
                var own = SpatialQualityRows(doc, f)
                    .SelectMany(r => Nested(r, "horizontalPositionUncertainty", "uncertaintyFixed").Select(ParseNumber).OfType<double>())
                    .ToList();
                if (own.Count == 0 || index.Geometry(f) is not { IsEmpty: false } g) continue;
                var meta = metas.FirstOrDefault(m => m.Geometry.EnvelopeInternal.Covers(g.EnvelopeInternal) && m.Area.Covers(g) && own.Any(m.Values.Contains));
                if (meta.Feature is not null)
                    findings.Add(rule.Finding(view, f,
                        $"{Describe(f)} has a SpatialQuality with the horizontal uncertainty {own.First(meta.Values.Contains):0.###} m of {Describe(meta.Feature)} that covers it."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1053</c> (Warning; S-101 DCEG §3.5.1): two
    /// DataCoverage features with the same attribute values don't share a
    /// boundary; they could be one.
    /// </summary>
    public static IValidationRule<S101DatasetView> DataCoverageNotSplit { get; } = Check(
        "101_1053", "A data coverage isn't split into two with the same attributes",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var coverages = Located(index, view.OfType("DataCoverage")).ToList();
            var findings = new List<ValidationFinding>();
            for (int i = 1; i < coverages.Count; i++)
            {
                var (f, g) = coverages[i];
                var signature = AttributeSignature(f);
                var other = coverages.Take(i).FirstOrDefault(c => AttributeSignature(c.Feature) == signature && Coincident(index, f, g, c.Feature, c.Geometry));
                if (other.Feature is not null)
                    findings.Add(rule.Finding(view, f, $"{Describe(f)} shares a boundary with {Describe(other.Feature)}, which has the same attribute values."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1068</c> (Warning; S-101 DCEG §3.8.1): a LandArea
    /// surface doesn't lie in or overlap a QualityOfBathymetricData.
    /// </summary>
    public static IValidationRule<S101DatasetView> LandOutsideBathymetricQuality { get; } = Check(
        "101_1068", "Land areas aren't in a quality of bathymetric data area",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var lands = Located(index, view.OfType("LandArea").Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface)).ToList();
            if (lands.Count == 0) return [];
            var qualities = Located(index, view.OfType("QualityOfBathymetricData"))
                .Select(q => (q.Feature, q.Geometry, Interior: S101ValidationIndex.Interior(q.Geometry)))
                .ToList();
            if (qualities.Count == 0) return [];
            var findings = new List<ValidationFinding>();
            foreach (var (land, g) in lands)
            {
                var quality = qualities.FirstOrDefault(q => q.Geometry.EnvelopeInternal.Intersects(g.EnvelopeInternal)
                    && q.Interior.Intersects(g) && S101ValidationIndex.OverlapBeyondTolerance(g, q.Geometry));
                if (quality.Feature is not null)
                    findings.Add(rule.Finding(view, land, $"{Describe(land)} lies in or overlaps {Describe(quality.Feature)}."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1070</c> (Warning; S-101 DCEG §3.8.1): an
    /// UnsurveyedArea that a QualityOfBathymetricData covers has a
    /// bathymetric feature in it (a DepthContour, DepthNoBottomFound,
    /// FoulGround, MarineFarmCulture, Obstruction, Sounding,
    /// UnderwaterAwashRock or Wreck).
    /// </summary>
    public static IValidationRule<S101DatasetView> UnsurveyedQualityHasData { get; } = Check(
        "101_1070", "An unsurveyed area under quality of bathymetric data has bathymetric features",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var unsurveyed = Located(index, view.OfType("UnsurveyedArea").Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface)).ToList();
            if (unsurveyed.Count == 0) return [];
            var qualities = Located(index, view.OfType("QualityOfBathymetricData")).Select(q => (q.Feature, q.Geometry, Area: S101ValidationIndex.Tolerant(q.Geometry))).ToList();
            if (qualities.Count == 0) return [];
            var bathymetry = Located(index, BathymetricFeatureTypes.SelectMany(view.OfType)).ToList();
            var findings = new List<ValidationFinding>();
            foreach (var (area, g) in unsurveyed)
            {
                var quality = qualities.FirstOrDefault(q => q.Geometry.EnvelopeInternal.Covers(g.EnvelopeInternal) && q.Area.Covers(g));
                if (quality.Feature is null) continue;
                var interior = S101ValidationIndex.Interior(g);
                if (bathymetry.Any(b => g.EnvelopeInternal.Intersects(b.Geometry.EnvelopeInternal) && interior.Intersects(b.Geometry))) continue;
                findings.Add(rule.Finding(view, area, $"{Describe(area)} has no bathymetric features but lies in {Describe(quality.Feature)}."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1074</c> (Warning; S-101 DCEG §3.8.1, §11.5.1): a
    /// QualityOfBathymetricData with a known <c>depthRangeMinimumValue</c>
    /// lies in a SweptArea, or in or over another QualityOfBathymetricData.
    /// </summary>
    public static IValidationRule<S101DatasetView> BathymetricQualityMinimumDepthPlaced { get; } = Check(
        "101_1074", "A quality of bathymetric data area with a minimum depth lies in a swept area or another one",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var qualities = Located(index, view.OfType("QualityOfBathymetricData")).ToList();
            var swept = Located(index, view.OfType("SweptArea")).Select(s => (s.Geometry, Area: S101ValidationIndex.Tolerant(s.Geometry))).ToList();
            var findings = new List<ValidationFinding>();
            foreach (var (quality, g) in qualities)
            {
                if (S101ValidationIndex.Attribute(quality, "depthRangeMinimumValue").Value is not { Length: > 0 }) continue;
                if (swept.Any(s => s.Geometry.EnvelopeInternal.Covers(g.EnvelopeInternal) && s.Area.Covers(g))) continue;
                if (qualities.Any(o => !ReferenceEquals(o.Feature, quality) && o.Geometry.EnvelopeInternal.Intersects(g.EnvelopeInternal)
                    && (S101ValidationIndex.Tolerant(o.Geometry).Covers(g) || S101ValidationIndex.OverlapBeyondTolerance(g, o.Geometry))))
                    continue;
                findings.Add(rule.Finding(view, quality,
                    $"{Describe(quality)} has depthRangeMinimumValue but doesn't lie in a SweptArea or over another QualityOfBathymetricData."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1078</c> (Warning; S-101 DCEG §3.8.1): a
    /// QualityOfBathymetricData whose <c>categoryOfTemporalVariation</c> is 2
    /// or 3 (likely to change) has more than one <c>zoneOfConfidence</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> ChangingQualityHasZoneSequence { get; } = Check(
        "101_1078", "A quality of bathymetric data likely to change has a sequence of zones of confidence",
        (view, rule) => view.OfType("QualityOfBathymetricData")
            .Where(q => S101ValidationIndex.Attribute(q, "categoryOfTemporalVariation").Value is "2" or "3"
                && Children(q, 0, "zoneOfConfidence").Count() == 1)
            .Select(q => rule.Finding(view, q,
                $"{Describe(q)} has categoryOfTemporalVariation {S101ValidationIndex.Attribute(q, "categoryOfTemporalVariation").Value} but one zoneOfConfidence.")));

    /// <summary>
    /// <c>S158-101-101_1080</c> (Warning; S-101 DCEG §3.8.1): in a sequence
    /// of zones of confidence of a QualityOfBathymetricData, the first has no
    /// known <c>fixedDateRange.dateStart</c> and the last no known
    /// <c>fixedDateRange.dateEnd</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> ZoneSequenceOpenEnded { get; } = Check(
        "101_1080", "A sequence of zones of confidence is open at both ends",
        (view, rule) => view.OfType("QualityOfBathymetricData")
            .Where(q => Zones(q) is { Count: > 1 } zones && (zones[0].Start is not null || zones[^1].End is not null))
            .Select(q => rule.Finding(view, q,
                $"{Describe(q)} has a sequence of zones of confidence with a dateStart on the first or a dateEnd on the last.")));

    /// <summary>
    /// <c>S158-101-101_1100</c> (Warning; S-101 DCEG §3.11.1): a
    /// QualityOfSurvey whose <c>measurementDistanceMaximum</c> is 0 has
    /// <c>fullSeafloorCoverageAchieved</c> true.
    /// </summary>
    public static IValidationRule<S101DatasetView> ZeroSpacingMeansFullCoverage { get; } = Check(
        "101_1100", "A survey with no gaps between measurements achieved full seafloor coverage",
        (view, rule) => view.OfType("QualityOfSurvey")
            .Where(q => S101ValidationIndex.Number(q, "measurementDistanceMaximum") == 0
                && !IsTrue(S101ValidationIndex.Attribute(q, "fullSeafloorCoverageAchieved").Value))
            .Select(q => rule.Finding(view, q, $"{Describe(q)} has measurementDistanceMaximum 0 but fullSeafloorCoverageAchieved isn't true.")));

    // ── S-101 DCEG §4: magnetic anomalies ───────────────────────────────

    /// <summary>
    /// <c>S158-101-101_1107</c> (Warning; S-101 DCEG §4.2.1): a
    /// LocalMagneticAnomaly's known
    /// <c>valueOfLocalMagneticAnomaly.magneticAnomalyValue</c> is 3° or more
    /// either way; smaller anomalies aren't charted.
    /// </summary>
    public static IValidationRule<S101DatasetView> MagneticAnomalyLarge { get; } = Check(
        "101_1107", "A local magnetic anomaly is at least 3°",
        (view, rule) => view.OfType("LocalMagneticAnomaly")
            .Select(f => (Feature: f, Values: Nested(f.Attributes, "valueOfLocalMagneticAnomaly", "magneticAnomalyValue").Select(ParseNumber).OfType<double>().ToList()))
            .Where(a => a.Values.Any(v => Math.Abs(v) < 3))
            .Select(a => rule.Finding(view, a.Feature,
                $"{Describe(a.Feature)} has magneticAnomalyValue {a.Values.First(v => Math.Abs(v) < 3):0.#}°, less than 3°.")));

    /// <summary>
    /// The Warning checks on the general encoding rules, of S-101 PS §4.8 and
    /// DCEG §2–§4, in check-id order.
    /// </summary>
    private static IValidationRule<S101DatasetView>[] S158Part101GeneralWarningRules =>
    [
        CurveNotOnSameType,
        CurveNotOnSameAttributes,
        CurveNotOnSameSurface,
        ControlPointsNotTooDense,
        OptionalAttributesNotUnknown,
        InformationTextsDiffer,
        NauticalInformationNeeded,
        EquipmentScaleOfStructure,
        ArchipelagicSeaLaneScaleMinimum,
        BridgeScaleMinimum,
        ScaleMinimumFromList,
        IntertidalNotOnMeanSeaLevel,
        SpatialQualityAddsToMeta,
        DataCoverageNotSplit,
        LandOutsideBathymetricQuality,
        UnsurveyedQualityHasData,
        BathymetricQualityMinimumDepthPlaced,
        ChangingQualityHasZoneSequence,
        ZoneSequenceOpenEnded,
        ZeroSpacingMeansFullCoverage,
        MagneticAnomalyLarge,
    ];

    // ── helpers ─────────────────────────────────────────────────────────

    /// <summary>
    /// One finding for each curve feature of a type <paramref name="types"/>
    /// accepts that shares line work with an earlier curve feature of its
    /// type (with the same attribute values when
    /// <paramref name="sameAttributes"/>).
    /// </summary>
    private static List<ValidationFinding> CoincidentCurves(S101DatasetView view, S158CheckRule rule, Func<string, bool> types, bool sameAttributes)
    {
        var index = S101ValidationIndex.For(view);
        var findings = new List<ValidationFinding>();
        var curves = Curves(index, view.Features.Where(f => f.FeatureTypeAcronym is { } t && types(t)));
        foreach (var group in curves.GroupBy(c => c.Feature.FeatureTypeAcronym ?? "", StringComparer.OrdinalIgnoreCase))
        {
            var list = group.ToList();
            if (list.Count < 2) continue;
            var signatures = sameAttributes ? list.Select(c => AttributeSignature(c.Feature)).ToList() : null;
            var distances = new IndexedFacetDistance?[list.Count];
            var tree = new STRtree<int>();
            for (int i = 0; i < list.Count; i++) tree.Insert(Grow(list[i].Geometry.EnvelopeInternal), i);
            for (int i = 1; i < list.Count; i++)
            {
                var (f, g) = list[i];
                var match = tree.Query(g.EnvelopeInternal).Where(j => j < i).Order()
                    .FirstOrDefault(j => (signatures is null || signatures[i] == signatures[j])
                        && (distances[j] ??= new IndexedFacetDistance(list[j].Geometry)).IsWithinDistance(g, S101ValidationIndex.Tolerance)
                        && Coincident(index, f, g, list[j].Feature, list[j].Geometry), -1);
                if (match >= 0)
                    findings.Add(rule.Finding(view, f, sameAttributes
                        ? (ValidationMessage)$"{Describe(f)} shares line work with {Describe(list[match].Feature)}, which has the same attribute values."
                        : $"{Describe(f)} shares line work with {Describe(list[match].Feature)}."));
            }
        }
        return findings;
    }

    /// <summary>
    /// A feature's attribute values as one comparable string: each value with
    /// the path of attribute codes to it, sorted, leaving out the top-level
    /// attributes in <paramref name="ignored"/> and everything under them.
    /// </summary>
    private static string AttributeSignature(S101FeatureView f, params string[] ignored)
    {
        var rows = f.Attributes;
        var parts = new List<string>();
        for (int i = 0; i < rows.Count; i++)
        {
            var path = new List<string>();
            var position = i + 1;
            for (int depth = 0; position > 0 && position <= rows.Count && depth < 8; depth++)
            {
                path.Add(rows[position - 1].Acronym ?? rows[position - 1].NumericCode.ToString(CultureInfo.InvariantCulture));
                position = rows[position - 1].ParentIndex;
            }
            if (ignored.Contains(path[^1], StringComparer.OrdinalIgnoreCase)) continue;
            path.Reverse();
            parts.Add($"{string.Join('/', path)}={rows[i].Value}");
        }
        parts.Sort(StringComparer.Ordinal);
        return string.Join('|', parts);
    }

    /// <summary>
    /// The smallest distance, in metres, between consecutive control points
    /// of a line in dataset units. A repeated point isn't a spacing.
    /// </summary>
    private static double ClosestSpacing(Coordinate[] coordinates, uint cmfX, uint cmfY)
    {
        var closest = double.PositiveInfinity;
        for (int i = 1; i < coordinates.Length; i++)
        {
            var latitude = coordinates[i].Y / cmfY * Math.PI / 180;
            var dy = (coordinates[i].Y - coordinates[i - 1].Y) / cmfY;
            var dx = (coordinates[i].X - coordinates[i - 1].X) / cmfX * Math.Cos(latitude);
            var spacing = Math.Sqrt((dx * dx) + (dy * dy)) * MetresPerDegree;
            if (spacing > 0) closest = Math.Min(closest, spacing);
        }
        return closest;
    }

    /// <summary>A feature's <c>scaleMinimum</c> for a message: <c>1:n</c>, or "none".</summary>
    private static string? ScaleText(S101FeatureView f)
        => S101ValidationIndex.Number(f, "scaleMinimum") is { } scale ? $"1:{scale.ToString("0.###", CultureInfo.InvariantCulture)}" : null;
}
