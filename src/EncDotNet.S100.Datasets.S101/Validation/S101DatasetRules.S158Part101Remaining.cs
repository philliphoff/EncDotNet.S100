using System.Text.RegularExpressions;
using EncDotNet.S100.Validation;
using NetTopologySuite.Geometries;

namespace EncDotNet.S100.Datasets.S101.Validation;

// The last S-158:101 Ed 1.1.0 Error checks (S-101 DCEG §2.4.7, §3.3, §3.8.1,
// §4.8, §10, §13, §20, §22), issue #1826.
public static partial class S101DatasetRules
{
    // The feature types check 101_0010 leaves out (S-101 DCEG §4.8.1).
    private static readonly string[] PointsOverSurfacesAllowed = ["LandArea", "Obstruction", "Wreck"];

    // The S-101 meta feature types (featureUseType meta in the S-101 FC),
    // whose attributes check 101_1046 compares.
    private static readonly string[] MetaFeatureTypes =
    [
        "DataCoverage", "LocalDirectionOfBuoyage", "NavigationalSystemOfMarks", "QualityOfBathymetricData",
        "QualityOfNonBathymetricData", "QualityOfSurvey", "SoundingDatum", "UpdateInformation", "VerticalDatumOfData",
    ];

    // Attributes 101_1046 doesn't compare: identifiers and display or
    // reference data any feature may share with its meta feature.
    private static readonly string[] SharedAttributes = ["interoperabilityIdentifier", "scaleMinimum", "information", "featureName"];

    // A leading zero before a digit, as in 05 or -05.2 (101_0018, 101_0019).
    private static readonly Regex LeadingZero = new(@"^[-+]?0\d", RegexOptions.CultureInvariant);

    // A trailing zero in the fractional part, as in 5.20 or 5.0 (101_0018).
    private static readonly Regex TrailingZero = new(@"\.\d*0$", RegexOptions.CultureInvariant);

    // ── S-101 DCEG §2.4.7: spatial quality ──────────────────────────────

    /// <summary>
    /// <c>S158-101-101_1010</c> (Error; S-101 DCEG §2.4.7): a SpatialQuality
    /// isn't associated with a surface feature or surface record. A
    /// QualityOfBathymetricData's QualityOfBathymetricDataComposition isn't
    /// such a use (S-101 DCEG §24.5).
    /// </summary>
    public static IValidationRule<S101DatasetView> SpatialQualityNotOnSurface { get; } = Check(
        "101_1010", "Spatial quality isn't given for a surface",
        (view, rule) =>
        {
            var doc = view.Raw;
            var referencing = view.Features
                .Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface)
                .SelectMany(f => f.InformationAssociations
                    .Where(a => !(doc.InformationAssociationCatalogue.TryGetValue(a.NumericCode, out var name)
                        && string.Equals(name, "QualityOfBathymetricDataComposition", StringComparison.OrdinalIgnoreCase)))
                    .Select(a => a.RecordId))
                .Concat(doc.Surfaces.Values.SelectMany(s => s.InformationAssociations.Select(a => a.RecordId)));
            return SpatialQualityRecords(doc, referencing)
                .Select(id => rule.RecordFinding(view, $"info:{id}", $"SpatialQuality record {id} is associated with a surface."));
        });

    /// <summary>
    /// <c>S158-101-101_1011</c> (Error; S-101 DCEG §2.4.7): a SpatialQuality
    /// associated with a curve or composite curve record has no known
    /// <c>spatialAccuracy.verticalUncertainty.uncertaintyFixed</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> CurveSpatialQualityHorizontal { get; } = Check(
        "101_1011", "Spatial quality of a curve has no vertical uncertainty",
        (view, rule) =>
        {
            var doc = view.Raw;
            var referencing = doc.CurveSegments.Values.SelectMany(c => c.InformationAssociations.Select(a => a.RecordId))
                .Concat(doc.CompositeCurves.Values.SelectMany(c => c.InformationAssociations.Select(a => a.RecordId)));
            return SpatialQualityRecords(doc, referencing)
                .Where(id => Nested(InformationRows(doc, doc.InformationTypes[id]), "verticalUncertainty", "uncertaintyFixed").Count > 0)
                .Select(id => rule.RecordFinding(view, $"info:{id}",
                    $"SpatialQuality record {id} is associated with a curve but has spatialAccuracy.verticalUncertainty.uncertaintyFixed."));
        });

    // ── S-101 DCEG §3.3 and §3.8.1: meta features and zones of confidence ─

    /// <summary>
    /// <c>S158-101-101_1046</c> (Error; S-101 DCEG §3.3): a geographic
    /// feature doesn't repeat the value of an attribute of a meta feature that
    /// covers it. Identifiers, <c>scaleMinimum</c>, <c>featureName</c> and
    /// <c>information</c> aren't compared.
    /// </summary>
    public static IValidationRule<S101DatasetView> NoAttributeFromMeta { get; } = Check(
        "101_1046", "Features don't repeat the attribute values of their meta features",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var metas = Located(index, MetaFeatureTypes.SelectMany(view.OfType))
                .Select(m => (m.Feature, m.Geometry, Area: S101ValidationIndex.Tolerant(m.Geometry), Values: TopLevelValues(m.Feature)))
                .Where(m => m.Values.Count > 0)
                .ToList();
            if (metas.Count == 0) return [];
            var findings = new List<ValidationFinding>();
            foreach (var f in view.Features)
            {
                if (MetaFeatureTypes.Contains(f.FeatureTypeAcronym)) continue;
                var own = TopLevelValues(f);
                if (own.Count == 0 || index.Geometry(f) is not { IsEmpty: false } g) continue;
                foreach (var meta in metas)
                {
                    var shared = own.FirstOrDefault(v => meta.Values.Contains(v));
                    if (shared.Attribute is null || !meta.Geometry.EnvelopeInternal.Covers(g.EnvelopeInternal) || !meta.Area.Covers(g)) continue;
                    findings.Add(rule.Finding(view, f,
                        $"{Describe(f)} has {shared.Attribute} {shared.Value}, the value of {Describe(meta.Feature)} that covers it."));
                    break;
                }
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1047</c> (Error; S-101 DCEG §3.3): the known
    /// <c>verticalUncertainty.uncertaintyFixed</c> of an UnderwaterAwashRock
    /// is better than the vertical accuracy of the zone of confidence of the
    /// QualityOfBathymetricData that covers it.
    /// </summary>
    public static IValidationRule<S101DatasetView> RockBeatsZone { get; } = Check(
        "101_1047", "A rock's vertical uncertainty is better than its zone of confidence",
        (view, rule) => ZoneNotImproved(view, rule, "UnderwaterAwashRock", within: true));

    /// <summary>
    /// <c>S158-101-101_1048</c> (Error; S-101 DCEG §3.3): the known
    /// <c>verticalUncertainty.uncertaintyFixed</c> of a Wreck is better than
    /// the vertical accuracy of the zone of confidence it lies in or overlaps.
    /// </summary>
    public static IValidationRule<S101DatasetView> WreckBeatsZone { get; } = Check(
        "101_1048", "A wreck's vertical uncertainty is better than its zone of confidence",
        (view, rule) => ZoneNotImproved(view, rule, "Wreck", within: false));

    /// <summary>
    /// <c>S158-101-101_1049</c> (Error; S-101 DCEG §3.3): the known
    /// <c>verticalUncertainty.uncertaintyFixed</c> of an Obstruction is better
    /// than the vertical accuracy of the zone of confidence it lies in,
    /// overlaps or crosses.
    /// </summary>
    public static IValidationRule<S101DatasetView> ObstructionBeatsZone { get; } = Check(
        "101_1049", "An obstruction's vertical uncertainty is better than its zone of confidence",
        (view, rule) => ZoneNotImproved(view, rule, "Obstruction", within: false));

    /// <summary>
    /// <c>S158-101-101_1071</c> (Error; S-101 DCEG §3.8.1, §24.5): the known
    /// <c>spatialAccuracy.verticalUncertainty.uncertaintyFixed</c> of a
    /// SpatialQuality of an UnderwaterAwashRock is better than the vertical
    /// accuracy of the zone of confidence, with the same date range, of the
    /// QualityOfBathymetricData that covers it.
    /// </summary>
    public static IValidationRule<S101DatasetView> RockQualityBeatsZone { get; } = Check(
        "101_1071", "A rock's spatial quality is better than its zone of confidence",
        (view, rule) => SpatialQualityNotImproved(view, rule, "UnderwaterAwashRock", within: true));

    /// <summary>
    /// <c>S158-101-101_1072</c> (Error; S-101 DCEG §3.8.1, §24.5): as
    /// <see cref="RockQualityBeatsZone"/>, for a Wreck that lies in or
    /// overlaps the QualityOfBathymetricData.
    /// </summary>
    public static IValidationRule<S101DatasetView> WreckQualityBeatsZone { get; } = Check(
        "101_1072", "A wreck's spatial quality is better than its zone of confidence",
        (view, rule) => SpatialQualityNotImproved(view, rule, "Wreck", within: false));

    /// <summary>
    /// <c>S158-101-101_1073</c> (Error; S-101 DCEG §3.8.1, §24.5): as
    /// <see cref="RockQualityBeatsZone"/>, for an Obstruction that lies in,
    /// overlaps or crosses the QualityOfBathymetricData.
    /// </summary>
    public static IValidationRule<S101DatasetView> ObstructionQualityBeatsZone { get; } = Check(
        "101_1073", "An obstruction's spatial quality is better than its zone of confidence",
        (view, rule) => SpatialQualityNotImproved(view, rule, "Obstruction", within: false));

    // ── S-101 DCEG §4.8, §10: geometry and attribute values ─────────────

    /// <summary>
    /// <c>S158-101-101_0010</c> (Error; S-101 DCEG §4.8.1): a point feature
    /// other than a LandArea, Obstruction or Wreck doesn't lie in a surface
    /// feature of the same type with the same attributes.
    /// </summary>
    public static IValidationRule<S101DatasetView> PointNotInSameSurface { get; } = Check(
        "101_0010", "A point isn't covered by a surface of the same type and attributes",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var surfaces = Located(index, view.Features.Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface))
                .GroupBy(s => s.Feature.FeatureTypeAcronym ?? "")
                .ToDictionary(g => g.Key, g => g.ToList());
            var findings = new List<ValidationFinding>();
            foreach (var (point, g) in Located(index, view.Features.Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Point)))
            {
                if (point.FeatureTypeAcronym is not { } type || PointsOverSurfacesAllowed.Contains(type) || !surfaces.TryGetValue(type, out var candidates)) continue;
                var own = AttributeKey(point);
                var surface = candidates.FirstOrDefault(s => s.Geometry.EnvelopeInternal.Intersects(g.EnvelopeInternal)
                    && AttributeKey(s.Feature) == own && S101ValidationIndex.Tolerant(s.Geometry).Covers(g));
                if (surface.Feature is not null)
                    findings.Add(rule.Finding(view, point, $"{Describe(point)} lies in {Describe(surface.Feature)}, a surface of the same type with the same attributes."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_0018</c> (Error; S-101 DCEG §2.4.2, §10.1.3): a value
    /// of a real attribute has no zero before its first significant digit or
    /// after its last decimal digit. Needs the catalogue decoder for the
    /// attribute types.
    /// </summary>
    public static IValidationRule<S101DatasetView> RealValuesNotPadded { get; } = Check(
        "101_0018", "Real values aren't padded with zeros",
        (view, rule) => PaddedValues(view, rule, "real", v => LeadingZero.IsMatch(v) || TrailingZero.IsMatch(v)));

    /// <summary>
    /// <c>S158-101-101_0019</c> (Error; S-101 DCEG §2.4.2, §10.1.3): a value
    /// of an integer attribute has no zero before its first significant digit.
    /// Needs the catalogue decoder for the attribute types.
    /// </summary>
    public static IValidationRule<S101DatasetView> IntegerValuesNotPadded { get; } = Check(
        "101_0019", "Integer values aren't padded with zeros",
        (view, rule) => PaddedValues(view, rule, "integer", LeadingZero.IsMatch));

    /// <summary>
    /// <c>S158-101-101_1196</c> (Error; S-101 DCEG §10.5.1): a
    /// <c>tidalStreamValue</c> with a <c>speedMaximum</c> of 0 has no known
    /// <c>orientation.orientationValue</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> SlackStreamHasNoDirection { get; } = Check(
        "101_1196", "A tidal stream of no speed has no direction",
        (view, rule) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var owner in AttributeOwners(view, rule))
            {
                var rows = owner.Rows;
                var slack = Enumerable.Range(1, rows.Count)
                    .Where(p => string.Equals(rows[p - 1].Acronym, "tidalStreamValue", StringComparison.OrdinalIgnoreCase))
                    .Any(p => KnownValues(rows, p, "speedMaximum").Select(ParseNumber).Any(s => s == 0)
                        && Rows(rows, p, "orientation").Any(o => KnownValues(rows, o, "orientationValue").Count > 0));
                if (slack) findings.Add(owner.Finding($"{owner.Name} has a tidalStreamValue with speedMaximum 0 and an orientationValue."));
            }
            return findings;
        });

    // ── S-101 DCEG §13: hazards ─────────────────────────────────────────

    /// <summary>
    /// <c>S158-101-101_1238</c> (Error; S-101 DCEG §13.4.1): an
    /// UnderwaterAwashRock without a known <c>valueOfSounding</c> has no
    /// SpatialQuality (on the feature or its geometry) with a known
    /// <c>verticalUncertainty.uncertaintyFixed</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> RockWithoutDepthHasNoUncertainty { get; } = Check(
        "101_1238", "A rock of unknown depth has no vertical uncertainty",
        (view, rule) => UncertaintyWithoutDepth(view, rule, "UnderwaterAwashRock"));

    /// <summary>
    /// <c>S158-101-101_1250</c> (Error; S-101 DCEG §13.5.1): as
    /// <see cref="RockWithoutDepthHasNoUncertainty"/>, for a Wreck.
    /// </summary>
    public static IValidationRule<S101DatasetView> WreckWithoutDepthHasNoUncertainty { get; } = Check(
        "101_1250", "A wreck of unknown depth has no vertical uncertainty",
        (view, rule) => UncertaintyWithoutDepth(view, rule, "Wreck"));

    /// <summary>
    /// <c>S158-101-101_1265</c> (Error; S-101 DCEG §13.6.1): as
    /// <see cref="RockWithoutDepthHasNoUncertainty"/>, for an Obstruction.
    /// </summary>
    public static IValidationRule<S101DatasetView> ObstructionWithoutDepthHasNoUncertainty { get; } = Check(
        "101_1265", "An obstruction of unknown depth has no vertical uncertainty",
        (view, rule) => UncertaintyWithoutDepth(view, rule, "Obstruction"));

    // ── S-101 DCEG §20, §22 ─────────────────────────────────────────────

    /// <summary>
    /// <c>S158-101-101_1358</c> (Error; S-101 DCEG §20.18.1): a
    /// RadarReflector doesn't lie on a point or surface feature whose type
    /// allows <c>radarConspicuous</c>, which says it is radar conspicuous.
    /// Needs the catalogue decoder.
    /// </summary>
    public static IValidationRule<S101DatasetView> RadarReflectorNotOnConspicuous { get; } = Check(
        "101_1358", "A radar reflector isn't on a feature that can be radar conspicuous",
        (view, rule) =>
        {
            if (view.Decoder is not { } decoder) return [];
            var reflectors = view.OfType("RadarReflector").ToList();
            if (reflectors.Count == 0) return [];
            var fc = S158Part100Rules.Catalogue.For(decoder);
            var index = S101ValidationIndex.For(view);
            var hosts = Located(index, view.Features.Where(f => S101ValidationIndex.PrimitiveOf(f) is S101Primitive.Point or S101Primitive.Surface
                    && f.FeatureTypeAcronym is { } type && fc.Bindings(type) is { } bindings && bindings.ContainsKey("radarConspicuous")))
                .ToList();
            var findings = new List<ValidationFinding>();
            foreach (var (reflector, g) in Located(index, reflectors))
            {
                var host = hosts.FirstOrDefault(h => h.Geometry.IsWithinDistance(g, S101ValidationIndex.Tolerance));
                if (host.Feature is not null)
                    findings.Add(rule.Finding(view, reflector, $"{Describe(reflector)} lies on {Describe(host.Feature)}, which can be encoded radarConspicuous instead."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1359</c> (Error; S-101 DCEG §22.3.1): a
    /// CoastGuardStation with "MRCC" in a <c>featureName.name</c> has
    /// <c>isMRCC</c> true.
    /// </summary>
    public static IValidationRule<S101DatasetView> MrccFlagged { get; } = Check(
        "101_1359", "A maritime rescue coordination centre is flagged as one",
        (view, rule) => view.OfType("CoastGuardStation")
            .Where(f => FeatureNames(f).Any(n => n.Contains("MRCC", StringComparison.Ordinal)) && !IsTrue(S101ValidationIndex.Attribute(f, "isMRCC").Value))
            .Select(f => rule.Finding(view, f, $"{Describe(f)} is named as an MRCC but isMRCC isn't true.")));

    /// <summary>
    /// The last S-158:101 Error checks, of S-101 DCEG §2.4.7, §3.3, §3.8.1,
    /// §4.8, §10, §13, §20 and §22, in check-id order.
    /// </summary>
    private static IValidationRule<S101DatasetView>[] S158Part101RemainingErrorRules =>
    [
        PointNotInSameSurface,
        RealValuesNotPadded,
        IntegerValuesNotPadded,
        SpatialQualityNotOnSurface,
        CurveSpatialQualityHorizontal,
        NoAttributeFromMeta,
        RockBeatsZone,
        WreckBeatsZone,
        ObstructionBeatsZone,
        RockQualityBeatsZone,
        WreckQualityBeatsZone,
        ObstructionQualityBeatsZone,
        SlackStreamHasNoDirection,
        RockWithoutDepthHasNoUncertainty,
        WreckWithoutDepthHasNoUncertainty,
        ObstructionWithoutDepthHasNoUncertainty,
        RadarReflectorNotOnConspicuous,
        MrccFlagged,
    ];

    // ── helpers ─────────────────────────────────────────────────────────

    /// <summary>The distinct ids of the SpatialQuality records among <paramref name="ids"/>.</summary>
    private static IEnumerable<uint> SpatialQualityRecords(S101Document doc, IEnumerable<uint> ids)
        => ids.Distinct().Where(id => doc.InformationTypes.TryGetValue(id, out var info)
            && doc.InformationTypeCatalogue.TryGetValue(info.InformationTypeCode, out var type)
            && string.Equals(type, "SpatialQuality", StringComparison.OrdinalIgnoreCase)).Order();

    /// <summary>The known top-level simple attribute values of a feature that 101_1046 compares.</summary>
    private static List<(string Attribute, string Value)> TopLevelValues(S101FeatureView f)
        => [.. f.Attributes
            .Where(a => a.ParentIndex == 0 && a.Acronym is not null && !string.IsNullOrEmpty(a.Value)
                && !SharedAttributes.Contains(a.Acronym, StringComparer.OrdinalIgnoreCase))
            .Select(a => (a.Acronym ?? "", a.Value ?? ""))];

    /// <summary>A feature's attributes as one comparable string, in order.</summary>
    private static string AttributeKey(S101FeatureView f)
        => string.Join("|", f.Attributes.Select(a => $"{a.Acronym}:{a.ParentIndex}:{a.Index}={a.Value}"));

    /// <summary>
    /// The vertical accuracy, in metres, a zone of confidence category gives
    /// at <paramref name="depth"/> (S-101 DCEG §3.8, zone of confidence
    /// table): A1 0.5 m + 1 %, A2 and B 1 m + 2 %, C 2 m + 5 % of the depth;
    /// D and U give none.
    /// </summary>
    private static double? ZoneAccuracy(string? category, double depth) => category switch
    {
        "1" => 0.5 + (0.01 * depth),
        "2" or "3" => 1.0 + (0.02 * depth),
        "4" => 2.0 + (0.05 * depth),
        _ => null,
    };

    /// <summary>The zones of confidence of a QualityOfBathymetricData: category and fixed date range.</summary>
    private static List<(string? Category, string? Start, string? End)> Zones(S101FeatureView quality)
        => [.. Children(quality, 0, "zoneOfConfidence").Select(z =>
        {
            var range = Children(quality, z, "fixedDateRange").FirstOrDefault();
            return (ValuesUnder(quality, z, "categoryOfZoneOfConfidenceInData").FirstOrDefault(),
                range == 0 ? null : ValuesUnder(quality, range, "dateStart").FirstOrDefault(),
                range == 0 ? null : ValuesUnder(quality, range, "dateEnd").FirstOrDefault());
        })];

    /// <summary>The QualityOfBathymetricData that relate to a feature: covering it, or with <paramref name="within"/> false also reaching into it.</summary>
    private static IEnumerable<S101FeatureView> RelatedQuality(S101ValidationIndex index, S101DatasetView view, Geometry g, bool within)
        => Located(index, view.OfType("QualityOfBathymetricData"))
            .Where(q => q.Geometry.EnvelopeInternal.Intersects(g.EnvelopeInternal)
                && (S101ValidationIndex.Tolerant(q.Geometry).Covers(g) || (!within && S101ValidationIndex.Interior(q.Geometry).Intersects(g))))
            .Select(q => q.Feature);

    /// <summary>
    /// One finding for each <paramref name="type"/> whose own known vertical
    /// uncertainty is no better than the accuracy of every zone of confidence
    /// of a related QualityOfBathymetricData, at the feature's depth.
    /// </summary>
    private static IEnumerable<ValidationFinding> ZoneNotImproved(S101DatasetView view, S158CheckRule rule, string type, bool within)
    {
        var index = S101ValidationIndex.For(view);
        var findings = new List<ValidationFinding>();
        foreach (var (f, g) in Located(index, view.OfType(type)))
        {
            if (FeatureUncertainty(f) is not { } own) continue;
            var depth = Math.Abs(S101ValidationIndex.Number(f, "valueOfSounding") ?? 0);
            foreach (var quality in RelatedQuality(index, view, g, within))
            {
                var bounds = Zones(quality).Select(z => ZoneAccuracy(z.Category, depth)).ToList();
                if (bounds.Count == 0 || bounds.Any(b => b is null) || own < bounds.Max()) continue;
                findings.Add(rule.Finding(view, f,
                    $"{Describe(f)} has verticalUncertainty {own:0.###} m, no better than the zone of confidence of {Describe(quality)} ({(bounds.Max() ?? 0):0.###} m at {depth:0.###} m)."));
                break;
            }
        }
        return findings;
    }

    /// <summary>
    /// One finding for each <paramref name="type"/> with a SpatialQuality
    /// whose known vertical uncertainty is no better than the accuracy of the
    /// zone of confidence of a related QualityOfBathymetricData with the same
    /// fixed date range.
    /// </summary>
    private static IEnumerable<ValidationFinding> SpatialQualityNotImproved(S101DatasetView view, S158CheckRule rule, string type, bool within)
    {
        var index = S101ValidationIndex.For(view);
        var doc = view.Raw;
        var findings = new List<ValidationFinding>();
        foreach (var (f, g) in Located(index, view.OfType(type)))
        {
            var depth = Math.Abs(S101ValidationIndex.Number(f, "valueOfSounding") ?? 0);
            var qualities = SpatialQualityRows(doc, f)
                .Select(rows => (Vertical: Nested(rows, "verticalUncertainty", "uncertaintyFixed").Select(ParseNumber).OfType<double>().Cast<double?>().FirstOrDefault(),
                    Start: DateUnder(rows, "dateStart"), End: DateUnder(rows, "dateEnd")))
                .Where(q => q.Vertical is not null)
                .ToList();
            if (qualities.Count == 0) continue;
            var match = RelatedQuality(index, view, g, within)
                .SelectMany(q => Zones(q).Select(z => (Quality: q, Zone: z)))
                .SelectMany(z => qualities.Select(s => (z.Quality, Bound: ZoneAccuracy(z.Zone.Category, depth), s.Vertical, Same: z.Zone.Start == s.Start && z.Zone.End == s.End)))
                .FirstOrDefault(m => m.Same && m.Bound is { } b && m.Vertical >= b);
            if (match.Quality is null) continue;
            findings.Add(rule.Finding(view, f,
                $"{Describe(f)} has a SpatialQuality with verticalUncertainty {(match.Vertical ?? 0):0.###} m, no better than the zone of confidence of {Describe(match.Quality)} for the same dates ({(match.Bound ?? 0):0.###} m)."));
        }
        return findings;
    }

    /// <summary>The known <paramref name="field"/> of the <c>fixedDateRange</c> of a SpatialQuality's <c>spatialAccuracy</c>.</summary>
    private static string? DateUnder(IReadOnlyList<S101AttributeView> rows, string field)
        => Nested(rows, "fixedDateRange", field).FirstOrDefault();

    /// <summary>The attribute rows of the SpatialQuality records of a feature and of the spatial records it uses.</summary>
    private static List<List<S101AttributeView>> SpatialQualityRows(S101Document doc, S101FeatureView f)
    {
        var ids = f.InformationAssociations.Select(a => a.RecordId).ToList();
        foreach (var s in f.SpatialAssociations)
        {
            IReadOnlyList<S101InformationAssociation> spatial = s.RecordName switch
            {
                110 when doc.Points.TryGetValue(s.RecordId, out var p) => p.InformationAssociations,
                115 when doc.MultiPoints.TryGetValue(s.RecordId, out var m) => m.InformationAssociations,
                120 when doc.CurveSegments.TryGetValue(s.RecordId, out var c) => c.InformationAssociations,
                125 when doc.CompositeCurves.TryGetValue(s.RecordId, out var cc) => cc.InformationAssociations,
                130 when doc.Surfaces.TryGetValue(s.RecordId, out var sf) => sf.InformationAssociations,
                _ => [],
            };
            ids.AddRange(spatial.Select(a => a.RecordId));
        }
        return [.. SpatialQualityRecords(doc, ids).Select(id => InformationRows(doc, doc.InformationTypes[id]))];
    }

    /// <summary>
    /// One finding for each <paramref name="type"/> without a known
    /// <c>valueOfSounding</c> that has a SpatialQuality with a known vertical
    /// uncertainty.
    /// </summary>
    private static IEnumerable<ValidationFinding> UncertaintyWithoutDepth(S101DatasetView view, S158CheckRule rule, string type)
    {
        var doc = view.Raw;
        return view.OfType(type)
            .Where(f => S101ValidationIndex.Attribute(f, "valueOfSounding").Value is null
                && SpatialQualityRows(doc, f).Any(r => Nested(r, "verticalUncertainty", "uncertaintyFixed").Count > 0))
            .Select(f => rule.Finding(view, f, $"{Describe(f)} has no known valueOfSounding but a SpatialQuality with verticalUncertainty.uncertaintyFixed."));
    }

    /// <summary>
    /// One finding for each feature or information record with a value of an
    /// attribute of <paramref name="valueType"/> (in the feature catalogue)
    /// that <paramref name="padded"/> matches.
    /// </summary>
    private static IEnumerable<ValidationFinding> PaddedValues(S101DatasetView view, S158CheckRule rule, string valueType, Func<string, bool> padded)
    {
        if (view.Decoder is not { } decoder) return [];
        var typed = decoder.Catalogue.SimpleAttributes
            .Where(a => string.Equals(a.ValueType, valueType, StringComparison.OrdinalIgnoreCase))
            .Select(a => a.Code)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var findings = new List<ValidationFinding>();
        foreach (var owner in AttributeOwners(view, rule))
        {
            var row = owner.Rows.FirstOrDefault(r => r.Acronym is { } a && typed.Contains(a) && !string.IsNullOrEmpty(r.Value) && padded(r.Value));
            if (row is not null) findings.Add(owner.Finding($"{owner.Name} has {row.Acronym} '{row.Value}', padded with zeros."));
        }
        return findings;
    }
}
