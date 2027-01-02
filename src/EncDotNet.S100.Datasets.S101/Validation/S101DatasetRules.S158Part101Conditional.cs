using EncDotNet.S100.Validation;
using NetTopologySuite.Geometries.Prepared;

namespace EncDotNet.S100.Datasets.S101.Validation;

// S-158:101 Ed 1.1.0 Critical check 101_1005: the conditional mandatory
// attributes of S-101 DCEG Ed 2.0.0 §2.4.3 Table 2-3 (NOTE 1 and NOTE 2),
// issue #1826.
public static partial class S101DatasetRules
{
    /// <summary>
    /// A Table 2-3 row whose condition is always met: the type has at least
    /// one of <see cref="Attributes"/>. With <see cref="Known"/> the
    /// attribute must have a value (Table 2-3's <c>*</c>); otherwise
    /// encoding it, even as unknown, is enough.
    /// </summary>
    private sealed record AtLeastOne(string Type, string[] Attributes, bool Known = false);

    // DCEG Table 2-3 "at least one of" and "one of" rows that 101_1004 doesn't
    // already cover (its linked table has Caution Area, Information Area,
    // Nautical Information and Non-Standard Working Day).
    private static readonly AtLeastOne[] AtLeastOneRows =
    [
        new("LandRegion", ["categoryOfLandRegion", "featureName"]),
        new("MarineFarmCulture", ["height", "valueOfSounding"]),
        new("Obstruction", ["height", "valueOfSounding"]),
        new("SeaAreaNamedWaterArea", ["categoryOfSeaArea", "featureName"]),
        new("Wreck", ["categoryOfWreck", "valueOfSounding"]),
        new("SpatialQuality", ["qualityOfHorizontalMeasurement", "spatialAccuracy"]),
        new("Chart1Feature", ["drawingInstruction", "featureName"], Known: true),
    ];

    // DCEG Table 2-3 rows that apply over navigable water, which in an ENC is
    // a DepthArea, DredgedArea or UnsurveyedArea (NOTE 1, WaterAreas): the feature has at
    // least one of the attributes. Gate's "if navigable at optimum display
    // scale" is the same condition, since water navigable at that scale is
    // encoded as DepthArea, DredgedArea or UnsurveyedArea (DCEG §5.8, §8.9).
    private static readonly (string Type, string[] Attributes)[] OverNavigableWaterRows =
    [
        ("Bridge", ["openingBridge"]),
        ("CableOverhead", ["verticalClearanceFixed", "verticalClearanceSafe"]),
        ("Conveyor", ["verticalClearanceFixed"]),
        ("PipelineOverhead", ["verticalClearanceFixed"]),
        ("Gate", ["horizontalClearanceOpen"]),
    ];

    /// <summary>
    /// <c>S158-101-101_1005</c> (Critical; S-101 DCEG §2.4.3 Table 2-3): a
    /// feature or information type whose condition in Table 2-3 is met has
    /// its conditional mandatory attributes:
    /// <list type="bullet">
    /// <item>LandRegion, MarineFarmCulture, Obstruction, SeaAreaNamedWaterArea,
    /// Wreck, SpatialQuality and Chart1Feature have at least one of their
    /// attributes (Chart1Feature's with a value).</item>
    /// <item>A Bridge, CableOverhead, Conveyor, PipelineOverhead or Gate over
    /// navigable water (inside a DepthArea, DredgedArea or UnsurveyedArea) has
    /// <c>openingBridge</c>, a vertical clearance or <c>horizontalClearanceOpen</c>.</item>
    /// <item>A Bridge with <c>openingBridge</c> true has <c>categoryOfOpeningBridge</c>.</item>
    /// <item>An ArchipelagicSeaLaneArea or ArchipelagicSeaLaneAxis outside an
    /// ASLAggregation has a known <c>nationality</c>.</item>
    /// <item>A point RadioCallingInPoint has <c>orientationValue</c>.</item>
    /// <item>Each <c>surfaceCharacteristics</c> of a SeabedArea has
    /// <c>natureOfSurface</c> or <c>natureOfSurfaceQualifyingTerms</c> (NOTE 2).</item>
    /// </list>
    /// A TrafficSeparationSchemeLanePart's <c>orientationValue</c> isn't
    /// checked: a junction lane part is marked only by leaving it out.
    /// </summary>
    public static IValidationRule<S101DatasetView> ConditionalMandatoryAttributes { get; } = Check(
        "101_1005", "Conditional mandatory attributes are present",
        (view, rule) =>
        {
            var findings = new List<ValidationFinding>();

            // At least one of, always.
            var rows = AtLeastOneRows.ToDictionary(r => r.Type, StringComparer.OrdinalIgnoreCase);
            foreach (var owner in AttributeOwners(view, rule))
            {
                if (owner.Type is not { } type || !rows.TryGetValue(type, out var row)) continue;
                var met = row.Known
                    ? row.Attributes.Any(a => HasValue(owner.Rows, 0, [a]))
                    : row.Attributes.Any(a => Rows(owner.Rows, 0, a).Any());
                if (!met)
                    findings.Add(owner.Finding((row.Attributes, row.Known) switch
                    {
                        ([var one], true) => $"{owner.Name} has no {one} with a value.",
                        ([var one], false) => $"{owner.Name} has no {one}.",
                        (_, true) => $"{owner.Name} has none of these with a value: {string.Join(", ", row.Attributes)}.",
                        _ => (ValidationMessage)$"{owner.Name} has none of these: {string.Join(", ", row.Attributes)}.",
                    }) with
                    {
                        FeatureType = type,
                        Attribute = row.Attributes is [var only] ? only : null,
                    });
            }

            // Over navigable water.
            IPreparedGeometry? water = null;
            var index = S101ValidationIndex.For(view);
            foreach (var (type, attributes) in OverNavigableWaterRows)
            {
                foreach (var f in view.OfType(type))
                {
                    if (attributes.Any(a => Children(f, 0, a).Any())) continue;
                    if (index.Geometry(f) is not { IsEmpty: false } g) continue;
                    water ??= WaterInterior(index);
                    if (!water.Intersects(g)) continue;
                    findings.Add(rule.Finding(view, f, attributes is [var one]
                        ? (ValidationMessage)$"{Describe(f)} is over navigable water but has no {one}."
                        : $"{Describe(f)} is over navigable water but has none of these: {string.Join(", ", attributes)}.") with
                    {
                        FeatureType = type,
                        Attribute = attributes is [var only] ? only : null,
                    });
                }
            }

            // An opening bridge says what kind.
            foreach (var f in view.OfType("Bridge"))
            {
                if (S101ValidationIndex.Attribute(f, "openingBridge").Value is "1" or "true" or "True" && !Children(f, 0, "categoryOfOpeningBridge").Any())
                    findings.Add(rule.Finding(view, f, $"{Describe(f)} has openingBridge true but no categoryOfOpeningBridge."));
            }

            // Archipelagic sea lanes outside an aggregation.
            var aggregated = index.Associated("ASLAggregation", "theCollection").Select(p => p.Second.Raw.RecordId).ToHashSet();
            foreach (var f in view.OfType("ArchipelagicSeaLaneArea").Concat(view.OfType("ArchipelagicSeaLaneAxis")))
            {
                if (aggregated.Contains(f.Raw.RecordId) || ValuesUnder(f, 0, "nationality").Count > 0) continue;
                findings.Add(rule.Finding(view, f, $"{Describe(f)} isn't part of an ASLAggregation but has no known nationality."));
            }

            // Point radio calling-in points.
            foreach (var f in view.OfType("RadioCallingInPoint"))
            {
                if (S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Point && !Children(f, 0, "orientationValue").Any())
                    findings.Add(rule.Finding(view, f, $"{Describe(f)} is a point but has no orientationValue."));
            }

            // NOTE 2: a seabed's surface characteristics.
            foreach (var f in view.OfType("SeabedArea"))
            {
                var bare = Children(f, 0, "surfaceCharacteristics")
                    .Count(s => !Children(f, s, "natureOfSurface").Any() && !Children(f, s, "natureOfSurfaceQualifyingTerms").Any());
                if (bare > 0)
                {
                    findings.Add(rule.Finding(view, f,
                        $"{Describe(f)} has surfaceCharacteristics with neither natureOfSurface nor natureOfSurfaceQualifyingTerms (instances: {bare})."));
                }
            }

            return findings;
        });

    /// <summary>
    /// The interior of the navigable water (<see cref="WaterAreas"/>), shrunk
    /// by the tolerance and prepared once per dataset for the rules that ask
    /// whether a feature is over or in the water.
    /// </summary>
    private static IPreparedGeometry WaterInterior(S101ValidationIndex index)
        => index.Memo("interior:water", () => S101ValidationIndex.Interior(index.SurfaceUnion(WaterAreas)));
}
