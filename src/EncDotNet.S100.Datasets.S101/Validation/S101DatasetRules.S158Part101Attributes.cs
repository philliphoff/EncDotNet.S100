using EncDotNet.S100.Validation;
using NetTopologySuite.Geometries;

namespace EncDotNet.S100.Datasets.S101.Validation;

// S-158:101 Ed 1.1.0 Error checks on attributes and their values (S-101
// DCEG §27–§29), issue #1826.
public static partial class S101DatasetRules
{
    // S-101 FC waterLevelEffect 3: always under water/submerged.
    private const int AlwaysUnderWater = 3;

    // S-101 FC waterLevelEffect 4 (covers and uncovers) and 5 (awash).
    private static readonly int[] CoversAndUncovers = [4, 5];

    // S-101 FC status 1: permanent.
    private const string PermanentStatus = "1";

    // The vertical clearances S-158:101 checks 101_1399 to 101_1402 name, in check-id order.
    private static readonly string[] VerticalClearances = ["verticalClearanceFixed", "verticalClearanceClosed", "verticalClearanceOpen", "verticalClearanceSafe"];

    // ── S-101 DCEG §27: attribute values ────────────────────────────────

    /// <summary>
    /// <c>S158-101-101_1381</c> (Error; S-101 DCEG §27.75, §27.76): a feature
    /// with a known <c>colourPattern</c> has at least two known
    /// <c>colour</c> values.
    /// </summary>
    public static IValidationRule<S101DatasetView> ColourPatternHasColours { get; } = Check(
        "101_1381", "A colour pattern has more than one colour",
        (view, rule) => view.Features
            .Where(f => Values(f, "colourPattern").Count > 0 && Children(f, 0, "colour").Count(p => !string.IsNullOrEmpty(f.Attributes[p - 1].Value)) < 2)
            .Select(f => rule.Finding(view, f, $"{Describe(f)} has a colourPattern but fewer than two known colour values.")));

    /// <summary>
    /// <c>S158-101-101_1383</c> (Error; S-101 DCEG §27.81, §27.83): the
    /// <c>dateEnd</c> of a <c>fixedDateRange</c> is after its
    /// <c>dateStart</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> FixedDateRangeEndsAfterStart { get; } = Check(
        "101_1383", "A fixed date range ends after it starts",
        (view, rule) => DateRanges(view, rule, "fixedDateRange", order => order <= 0,
            (f, start, end) => $"{Describe(f)} has a fixedDateRange whose dateEnd {end} is on or before its dateStart {start}."));

    /// <summary>
    /// <c>S158-101-101_1384</c> (Error; S-101 DCEG §27.81, §27.83): the
    /// <c>dateEnd</c> of a <c>surveyDateRange</c> isn't before its
    /// <c>dateStart</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> SurveyDateRangeEndsAfterStart { get; } = Check(
        "101_1384", "A survey date range doesn't end before it starts",
        (view, rule) => DateRanges(view, rule, "surveyDateRange", order => order < 0,
            (f, start, end) => $"{Describe(f)} has a surveyDateRange whose dateEnd {end} is before its dateStart {start}."));

    /// <summary>
    /// <c>S158-101-101_1386</c> (Error; S-101 DCEG §27.81, §27.83): a
    /// <c>periodicDateRange</c> of a feature or information type with a known
    /// <c>dateStart</c> has a known <c>dateEnd</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> PeriodicDateRangeHasEnd { get; } = Check(
        "101_1386", "A periodic date range with a start has an end",
        (view, rule) => PeriodicDateRangeHalves(view, rule, "dateStart", "dateEnd"));

    /// <summary>
    /// <c>S158-101-101_1387</c> (Error; S-101 DCEG §27.81, §27.83): a
    /// <c>periodicDateRange</c> of a feature or information type with a known
    /// <c>dateEnd</c> has a known <c>dateStart</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> PeriodicDateRangeHasStart { get; } = Check(
        "101_1387", "A periodic date range with an end has a start",
        (view, rule) => PeriodicDateRangeHalves(view, rule, "dateEnd", "dateStart"));

    /// <summary>
    /// <c>S158-101-101_1389</c> (Error; S-101 DCEG §27.87, §27.88): a known
    /// <c>depthRangeMaximumValue</c> isn't less than a known
    /// <c>depthRangeMinimumValue</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> DepthRangeOrdered { get; } = Check(
        "101_1389", "A depth range's maximum isn't less than its minimum",
        (view, rule) => view.Features
            .Where(f => S101ValidationIndex.Number(f, "depthRangeMinimumValue") is { } minimum
                && S101ValidationIndex.Number(f, "depthRangeMaximumValue") is { } maximum && maximum < minimum)
            .Select(f => rule.Finding(view, f,
                $"{Describe(f)} has depthRangeMaximumValue {(S101ValidationIndex.Number(f, "depthRangeMaximumValue") ?? 0):0.###} m, less than its depthRangeMinimumValue {(S101ValidationIndex.Number(f, "depthRangeMinimumValue") ?? 0):0.###} m.")));

    /// <summary>
    /// <c>S158-101-101_1390</c> (Error; S-101 DCEG §27.107, §28.5): a
    /// <c>horizontalClearanceFixed</c> with a known
    /// <c>horizontalDistanceUncertainty</c> has a known
    /// <c>horizontalClearanceValue</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> HorizontalClearanceHasValue { get; } = Check(
        "101_1390", "A horizontal clearance with an uncertainty has a value",
        (view, rule) => view.Features
            .Where(f => Children(f, 0, "horizontalClearanceFixed")
                .Any(c => ValuesUnder(f, c, "horizontalDistanceUncertainty").Count > 0 && ValuesUnder(f, c, "horizontalClearanceValue").Count == 0))
            .Select(f => rule.Finding(view, f, $"{Describe(f)} has a horizontalClearanceFixed with a horizontalDistanceUncertainty but no known horizontalClearanceValue.")));

    /// <summary>
    /// <c>S158-101-101_1392</c> (Error; S-101 DCEG §27.171): a feature with
    /// <c>status</c> 1 (permanent) has no <c>periodicDateRange</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> PermanentHasNoPeriodicDates { get; } = Check(
        "101_1392", "A permanent feature has no periodic date range",
        (view, rule) => view.Features
            .Where(f => Values(f, "status").Contains(PermanentStatus) && Children(f, 0, "periodicDateRange").Any())
            .Select(f => rule.Finding(view, f, $"{Describe(f)} is permanent (status 1) but has a periodicDateRange.")));

    /// <summary>
    /// <c>S158-101-101_1393</c> (Error; S-101 DCEG §27.202): a curve feature
    /// that is always under water (<c>waterLevelEffect</c> 3) doesn't lie in
    /// or cross a LandArea surface or an intertidal DepthArea
    /// (<c>depthRangeMaximumValue</c> ≤ 0).
    /// </summary>
    public static IValidationRule<S101DatasetView> SubmergedCurveOffLand { get; } = Check(
        "101_1393", "An always-submerged curve doesn't lie on land or in intertidal areas",
        (view, rule) => SubmergedOnLand(view, rule, S101Primitive.Curve));

    /// <summary>
    /// <c>S158-101-101_1394</c> (Error; S-101 DCEG §27.202): a point feature
    /// that is always under water (<c>waterLevelEffect</c> 3) lies in a
    /// DepthArea deeper than 0 m, a DredgedArea or an UnsurveyedArea, and not
    /// on a LandArea point or curve.
    /// </summary>
    /// <remarks>
    /// A DepthArea with no <c>depthRangeMaximumValue</c> counts as deeper than
    /// 0 m when its <c>depthRangeMinimumValue</c> is at least 0: it is open
    /// below its minimum.
    /// </remarks>
    public static IValidationRule<S101DatasetView> SubmergedPointInWater { get; } = Check(
        "101_1394", "An always-submerged point lies in water",
        (view, rule) =>
        {
            var points = WithWaterLevel(view, S101Primitive.Point, AlwaysUnderWater).ToList();
            if (points.Count == 0) return [];
            var index = S101ValidationIndex.For(view);
            var water = S101ValidationIndex.Tolerant(index.SurfaceUnion(["DepthArea"], IsWet).Union(index.SurfaceUnion("DredgedArea", "UnsurveyedArea")));
            var landLines = view.OfType("LandArea")
                .Where(l => S101ValidationIndex.PrimitiveOf(l) is S101Primitive.Point or S101Primitive.Curve)
                .Select(l => index.Geometry(l))
                .OfType<Geometry>()
                .ToList();
            var findings = new List<ValidationFinding>();
            foreach (var (f, g) in points)
            {
                if (!water.Covers(g))
                    findings.Add(rule.Finding(view, f, $"{Describe(f)} is always under water (waterLevelEffect 3) but isn't covered by a DepthArea deeper than 0 m, a DredgedArea or an UnsurveyedArea."));
                else if (landLines.Any(l => l.IsWithinDistance(g, S101ValidationIndex.Tolerance)))
                    findings.Add(rule.Finding(view, f, $"{Describe(f)} is always under water (waterLevelEffect 3) but lies on a LandArea point or curve."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1395</c> (Error; S-101 DCEG §27.202): a surface
    /// feature that is always under water (<c>waterLevelEffect</c> 3) doesn't
    /// lie in or overlap a LandArea surface or an intertidal DepthArea
    /// (<c>depthRangeMaximumValue</c> ≤ 0).
    /// </summary>
    public static IValidationRule<S101DatasetView> SubmergedSurfaceOffLand { get; } = Check(
        "101_1395", "An always-submerged surface doesn't lie on land or in intertidal areas",
        (view, rule) => SubmergedOnLand(view, rule, S101Primitive.Surface));

    /// <summary>
    /// <c>S158-101-101_1396</c> (Error; S-101 DCEG §27.202): a surface
    /// feature that covers and uncovers or is awash (<c>waterLevelEffect</c>
    /// 4 or 5) doesn't lie in or overlap a LandArea surface.
    /// </summary>
    public static IValidationRule<S101DatasetView> DryingSurfaceOffLand { get; } = Check(
        "101_1396", "A surface that covers and uncovers doesn't overlap land",
        (view, rule) => DryingOnLand(view, rule, S101Primitive.Surface));

    /// <summary>
    /// <c>S158-101-101_1397</c> (Error; S-101 DCEG §27.202): a point feature
    /// that covers and uncovers or is awash (<c>waterLevelEffect</c> 4 or 5)
    /// doesn't lie inside a LandArea surface. A point on the coastline isn't
    /// inside.
    /// </summary>
    public static IValidationRule<S101DatasetView> DryingPointOffLand { get; } = Check(
        "101_1397", "A point that covers and uncovers doesn't lie on land",
        (view, rule) => DryingOnLand(view, rule, S101Primitive.Point));

    /// <summary>
    /// <c>S158-101-101_1398</c> (Error; S-101 DCEG §27.202): a curve feature
    /// that covers and uncovers or is awash (<c>waterLevelEffect</c> 4 or 5)
    /// doesn't lie in or cross a LandArea surface.
    /// </summary>
    public static IValidationRule<S101DatasetView> DryingCurveOffLand { get; } = Check(
        "101_1398", "A curve that covers and uncovers doesn't cross land",
        (view, rule) => DryingOnLand(view, rule, S101Primitive.Curve));

    // ── S-101 DCEG §28, §29: complex attributes ─────────────────────────

    /// <summary>
    /// <c>S158-101-101_1399</c> (Error; S-101 DCEG §28.26, §29.37, §29.40): a
    /// <c>verticalClearanceFixed</c> with a known
    /// <c>verticalUncertainty.uncertaintyFixed</c> has a known
    /// <c>verticalClearanceValue</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> VerticalClearanceFixedHasValue { get; } = Check(
        "101_1399", "A fixed vertical clearance with an uncertainty has a value",
        (view, rule) => ClearanceWithoutValue(view, rule, VerticalClearances[0]));

    /// <summary>
    /// <c>S158-101-101_1400</c> (Error; S-101 DCEG §28.26, §29.36, §29.40): a
    /// <c>verticalClearanceClosed</c> with a known
    /// <c>verticalUncertainty.uncertaintyFixed</c> has a known
    /// <c>verticalClearanceValue</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> VerticalClearanceClosedHasValue { get; } = Check(
        "101_1400", "A closed vertical clearance with an uncertainty has a value",
        (view, rule) => ClearanceWithoutValue(view, rule, VerticalClearances[1]));

    /// <summary>
    /// <c>S158-101-101_1401</c> (Error; S-101 DCEG §28.26, §29.38, §29.40): a
    /// <c>verticalClearanceOpen</c> with a known
    /// <c>verticalUncertainty.uncertaintyFixed</c> has a known
    /// <c>verticalClearanceValue</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> VerticalClearanceOpenHasValue { get; } = Check(
        "101_1401", "An open vertical clearance with an uncertainty has a value",
        (view, rule) => ClearanceWithoutValue(view, rule, VerticalClearances[2]));

    /// <summary>
    /// <c>S158-101-101_1402</c> (Error; S-101 DCEG §28.26, §29.39, §29.40): a
    /// <c>verticalClearanceSafe</c> with a known
    /// <c>verticalUncertainty.uncertaintyFixed</c> has a known
    /// <c>verticalClearanceValue</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> VerticalClearanceSafeHasValue { get; } = Check(
        "101_1402", "A safe vertical clearance with an uncertainty has a value",
        (view, rule) => ClearanceWithoutValue(view, rule, VerticalClearances[3]));

    /// <summary>
    /// <c>S158-101-101_1403</c> (Error; S-101 DCEG §29.9): no two
    /// <c>information</c> instances of a feature or information type have the
    /// same known <c>fileReference</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> InformationFileReferencesDistinct { get; } = Check(
        "101_1403", "Information instances don't repeat a file reference",
        (view, rule) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var owner in AttributeOwners(view, rule))
            {
                var repeated = Rows(owner.Rows, 0, "information")
                    .SelectMany(i => KnownValues(owner.Rows, i, "fileReference"))
                    .GroupBy(v => v, StringComparer.Ordinal)
                    .FirstOrDefault(g => g.Count() > 1);
                if (repeated is not null)
                    findings.Add(owner.Finding($"{owner.Name} has {repeated.Count()} information instances with fileReference '{repeated.Key}'."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1404</c> (Error; S-101 DCEG §29.9): each
    /// <c>information</c> instance of a feature or information type has a
    /// known <c>fileReference</c> or <c>text</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> InformationHasContent { get; } = Check(
        "101_1404", "Information has a file reference or text",
        (view, rule) => AttributeOwners(view, rule)
            .Where(o => Rows(o.Rows, 0, "information").Any(i => KnownValues(o.Rows, i, "fileReference").Count == 0 && KnownValues(o.Rows, i, "text").Count == 0))
            .Select(o => o.Finding($"{o.Name} has an information instance with neither a known fileReference nor a known text.")));

    /// <summary>
    /// <c>S158-101-101_1405</c> (Error; S-101 DCEG §29.9): an
    /// <c>information</c> instance of a feature or information type that has
    /// a <c>fileLocator</c> has a known <c>fileReference</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> InformationFileLocatorHasReference { get; } = Check(
        "101_1405", "Information with a file locator has a file reference",
        (view, rule) => AttributeOwners(view, rule)
            .Where(o => Rows(o.Rows, 0, "information").Any(i => Rows(o.Rows, i, "fileLocator").Any() && KnownValues(o.Rows, i, "fileReference").Count == 0))
            .Select(o => o.Finding($"{o.Name} has an information instance with a fileLocator but no known fileReference.")));

    /// <summary>
    /// <c>S158-101-101_1406</c> (Error; S-101 DCEG §29.22, §29.23): a
    /// <c>sectorLimit</c> with a known <c>sectorLimitOne</c> bearing has a
    /// known <c>sectorLimitTwo</c> bearing that differs from it.
    /// </summary>
    public static IValidationRule<S101DatasetView> SectorLimitTwoGiven { get; } = Check(
        "101_1406", "A sector's second limit is known and differs from the first",
        (view, rule) => SectorLimits(view, rule, "sectorLimitOne", "sectorLimitTwo"));

    /// <summary>
    /// <c>S158-101-101_1407</c> (Error; S-101 DCEG §29.22, §29.23): a
    /// <c>sectorLimit</c> with a known <c>sectorLimitTwo</c> bearing has a
    /// known <c>sectorLimitOne</c> bearing that differs from it.
    /// </summary>
    public static IValidationRule<S101DatasetView> SectorLimitOneGiven { get; } = Check(
        "101_1407", "A sector's first limit is known and differs from the second",
        (view, rule) => SectorLimits(view, rule, "sectorLimitTwo", "sectorLimitOne"));

    /// <summary>
    /// The S-158:101 Error checks on attributes and their values (S-101 DCEG
    /// §27–§29) in check-id order.
    /// </summary>
    private static IValidationRule<S101DatasetView>[] S158Part101AttributeErrorRules =>
    [
        ColourPatternHasColours,
        FixedDateRangeEndsAfterStart,
        SurveyDateRangeEndsAfterStart,
        PeriodicDateRangeHasEnd,
        PeriodicDateRangeHasStart,
        DepthRangeOrdered,
        HorizontalClearanceHasValue,
        PermanentHasNoPeriodicDates,
        SubmergedCurveOffLand,
        SubmergedPointInWater,
        SubmergedSurfaceOffLand,
        DryingSurfaceOffLand,
        DryingPointOffLand,
        DryingCurveOffLand,
        VerticalClearanceFixedHasValue,
        VerticalClearanceClosedHasValue,
        VerticalClearanceOpenHasValue,
        VerticalClearanceSafeHasValue,
        InformationFileReferencesDistinct,
        InformationHasContent,
        InformationFileLocatorHasReference,
        SectorLimitTwoGiven,
        SectorLimitOneGiven,
    ];

    // ── helpers ─────────────────────────────────────────────────────────

    /// <summary>
    /// The attribute rows of a feature or information record, how to name it
    /// in a message and how to write a finding about it.
    /// </summary>
    private sealed record AttributeOwner(string Name, string? Type, IReadOnlyList<S101AttributeView> Rows, Func<ValidationMessage, ValidationFinding> Finding);

    /// <summary>Every feature, then every information record, as an <see cref="AttributeOwner"/>.</summary>
    private static IEnumerable<AttributeOwner> AttributeOwners(S101DatasetView view, S158CheckRule rule)
    {
        foreach (var f in view.Features)
            yield return new AttributeOwner(Describe(f), f.FeatureTypeAcronym, f.Attributes, message => rule.Finding(view, f, message));
        var doc = view.Raw;
        foreach (var info in doc.InformationTypes.Values)
        {
            var known = doc.InformationTypeCatalogue.TryGetValue(info.InformationTypeCode, out var acronym);
            var type = known ? acronym : "Information";
            var rows = InformationRows(doc, info);
            var related = $"info:{info.RecordId}";
            yield return new AttributeOwner($"{type} {info.RecordId}", known ? acronym : null, rows, message => rule.RecordFinding(view, related, message));
        }
    }

    /// <summary>The attribute rows of an information record, with their acronyms.</summary>
    private static List<S101AttributeView> InformationRows(S101Document doc, S101InformationRecord info)
        => [.. info.Attributes.Select(a => new S101AttributeView
        {
            Acronym = doc.AttributeTypeCatalogue.TryGetValue(a.NumericCode, out var code) ? code : null,
            NumericCode = a.NumericCode,
            Index = a.Index,
            ParentIndex = a.ParentIndex,
            Value = a.Value,
        })];

    /// <summary>The 1-based positions of the <paramref name="acronym"/> rows under <paramref name="parent"/> (0: the record itself).</summary>
    private static IEnumerable<int> Rows(IReadOnlyList<S101AttributeView> rows, int parent, string acronym)
    {
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i].ParentIndex == parent && string.Equals(rows[i].Acronym, acronym, StringComparison.OrdinalIgnoreCase))
                yield return i + 1;
        }
    }

    /// <summary>The known values of the <paramref name="acronym"/> rows under <paramref name="parent"/>.</summary>
    private static List<string> KnownValues(IReadOnlyList<S101AttributeView> rows, int parent, string acronym)
        => [.. Rows(rows, parent, acronym).Select(p => rows[p - 1].Value).Where(v => !string.IsNullOrEmpty(v)).OfType<string>()];

    /// <summary>
    /// One finding for each feature with an instance of
    /// <paramref name="range"/> whose <c>dateEnd</c> and <c>dateStart</c>
    /// compare in a way <paramref name="fault"/> rejects.
    /// </summary>
    private static IEnumerable<ValidationFinding> DateRanges(
        S101DatasetView view, S158CheckRule rule, string range, Func<int, bool> fault,
        Func<S101FeatureView, string?, string?, ValidationMessage> message)
    {
        var findings = new List<ValidationFinding>();
        foreach (var f in view.Features)
        {
            foreach (var r in Children(f, 0, range))
            {
                var start = ValuesUnder(f, r, "dateStart").FirstOrDefault();
                var end = ValuesUnder(f, r, "dateEnd").FirstOrDefault();
                if (CompareDates(end, start) is not { } order || !fault(order)) continue;
                findings.Add(rule.Finding(view, f, message(f, start, end)));
                break;
            }
        }
        return findings;
    }

    /// <summary>
    /// One finding for each feature or information record with a
    /// <c>periodicDateRange</c> whose <paramref name="known"/> is known and
    /// <paramref name="missing"/> isn't.
    /// </summary>
    private static IEnumerable<ValidationFinding> PeriodicDateRangeHalves(S101DatasetView view, S158CheckRule rule, string known, string missing)
        => AttributeOwners(view, rule)
            .Where(o => Rows(o.Rows, 0, "periodicDateRange").Any(r => KnownValues(o.Rows, r, known).Count > 0 && KnownValues(o.Rows, r, missing).Count == 0))
            .Select(o => o.Finding($"{o.Name} has a periodicDateRange with a {known} but no known {missing}."));

    /// <summary>
    /// One finding for each feature with an instance of
    /// <paramref name="clearance"/> that has a known
    /// <c>verticalUncertainty.uncertaintyFixed</c> and no known
    /// <c>verticalClearanceValue</c>.
    /// </summary>
    private static IEnumerable<ValidationFinding> ClearanceWithoutValue(S101DatasetView view, S158CheckRule rule, string clearance)
        => view.Features
            .Where(f => Children(f, 0, clearance).Any(c => ValuesUnder(f, c, "verticalClearanceValue").Count == 0
                && Descend(f, c, "verticalUncertainty").Any(u => ValuesUnder(f, u, "uncertaintyFixed").Count > 0)))
            .Select(f => rule.Finding(view, f, $"{Describe(f)} has a {clearance} with a verticalUncertainty.uncertaintyFixed but no known verticalClearanceValue."));

    /// <summary>
    /// One finding for each feature with a <c>sectorLimit</c>, at any depth,
    /// whose <paramref name="known"/> has a known <c>sectorBearing</c> and
    /// whose <paramref name="other"/> has none or the same one.
    /// </summary>
    private static IEnumerable<ValidationFinding> SectorLimits(S101DatasetView view, S158CheckRule rule, string known, string other)
    {
        var findings = new List<ValidationFinding>();
        foreach (var f in view.Features)
        {
            for (int i = 0; i < f.Attributes.Count; i++)
            {
                if (!string.Equals(f.Attributes[i].Acronym, "sectorLimit", StringComparison.OrdinalIgnoreCase)) continue;
                if (Bearing(f, i + 1, known) is not { } bearing) continue;
                var otherBearing = Bearing(f, i + 1, other);
                if (otherBearing is { } b && Math.Abs(b - bearing) > 0.0001) continue;
                findings.Add(rule.Finding(view, f, otherBearing is null
                    ? (ValidationMessage)$"{Describe(f)} has a sectorLimit whose {known} bearing is {bearing:0.###}° but whose {other} has no known bearing."
                    : $"{Describe(f)} has a sectorLimit whose {known} and {other} bearings are both {bearing:0.###}°."));
                break;
            }
        }
        return findings;
    }

    /// <summary>The known <c>sectorBearing</c> of the <paramref name="limit"/> of the <c>sectorLimit</c> at <paramref name="sectorLimit"/>.</summary>
    private static double? Bearing(S101FeatureView f, int sectorLimit, string limit)
        => Children(f, sectorLimit, limit).Select(l => NumberUnder(f, l, "sectorBearing")).FirstOrDefault(v => v is not null);

    /// <summary>The features of <paramref name="primitive"/> with <c>waterLevelEffect</c> <paramref name="effects"/>, with their geometry.</summary>
    private static IEnumerable<(S101FeatureView Feature, Geometry Geometry)> WithWaterLevel(S101DatasetView view, S101Primitive primitive, params int[] effects)
    {
        var index = S101ValidationIndex.For(view);
        foreach (var f in view.Features)
        {
            if (f.FeatureTypeAcronym is "LandArea" || S101ValidationIndex.PrimitiveOf(f) != primitive) continue;
            if (S101ValidationIndex.Number(f, "waterLevelEffect") is not { } effect || !effects.Contains((int)effect)) continue;
            if (index.Geometry(f) is { IsEmpty: false } g) yield return (f, g);
        }
    }

    /// <summary>Whether a DepthArea is deeper than 0 m: its maximum is, or it has no maximum and a minimum of at least 0 m.</summary>
    private static bool IsWet(S101FeatureView area)
        => S101ValidationIndex.Number(area, "depthRangeMaximumValue") is { } maximum
            ? maximum > 0
            : S101ValidationIndex.Number(area, "depthRangeMinimumValue") is >= 0;

    /// <summary>Whether a DepthArea is intertidal: its <c>depthRangeMaximumValue</c> is at most 0 m.</summary>
    private static bool IsIntertidal(S101FeatureView area) => S101ValidationIndex.Number(area, "depthRangeMaximumValue") is <= 0;

    /// <summary>Whether <paramref name="g"/> reaches more than the tolerance into <paramref name="area"/>.</summary>
    private static bool Inside(Geometry g, Geometry area, LazyInterior interior)
        => g.Dimension == Dimension.Surface ? S101ValidationIndex.OverlapBeyondTolerance(g, area) : interior.Value.Intersects(g);

    /// <summary>
    /// One finding for each always-submerged feature of
    /// <paramref name="primitive"/> that lies in or crosses a LandArea
    /// surface or an intertidal DepthArea (S-158:101 checks 101_1393,
    /// 101_1395).
    /// </summary>
    private static IEnumerable<ValidationFinding> SubmergedOnLand(S101DatasetView view, S158CheckRule rule, S101Primitive primitive)
    {
        var features = WithWaterLevel(view, primitive, AlwaysUnderWater).ToList();
        if (features.Count == 0) return [];
        var index = S101ValidationIndex.For(view);
        var land = index.SurfaceUnion("LandArea");
        var intertidal = index.SurfaceUnion(["DepthArea"], IsIntertidal);
        var landInterior = new LazyInterior(land);
        var intertidalInterior = new LazyInterior(intertidal);
        var findings = new List<ValidationFinding>();
        foreach (var (f, g) in features)
        {
            if (Inside(g, land, landInterior))
                findings.Add(rule.Finding(view, f, $"{Describe(f)} is always under water (waterLevelEffect 3) but lies in a LandArea."));
            else if (Inside(g, intertidal, intertidalInterior))
                findings.Add(rule.Finding(view, f, $"{Describe(f)} is always under water (waterLevelEffect 3) but lies in an intertidal DepthArea (depthRangeMaximumValue 0 m or less)."));
        }
        return findings;
    }

    /// <summary>
    /// One finding for each feature of <paramref name="primitive"/> that
    /// covers and uncovers or is awash and lies inside a LandArea surface
    /// (S-158:101 checks 101_1396 to 101_1398).
    /// </summary>
    private static IEnumerable<ValidationFinding> DryingOnLand(S101DatasetView view, S158CheckRule rule, S101Primitive primitive)
    {
        var features = WithWaterLevel(view, primitive, CoversAndUncovers).ToList();
        if (features.Count == 0) return [];
        var land = S101ValidationIndex.For(view).SurfaceUnion("LandArea");
        var interior = new LazyInterior(land);
        return features
            .Where(p => Inside(p.Geometry, land, interior))
            .Select(p => rule.Finding(view, p.Feature,
                $"{Describe(p.Feature)} covers and uncovers or is awash (waterLevelEffect {S101ValidationIndex.Number(p.Feature, "waterLevelEffect")}) but lies in a LandArea."));
    }

    /// <summary>The interior of an area (<see cref="S101ValidationIndex.Interior"/>), prepared on first use.</summary>
    private sealed class LazyInterior(Geometry area)
    {
        private NetTopologySuite.Geometries.Prepared.IPreparedGeometry? _value;

        public NetTopologySuite.Geometries.Prepared.IPreparedGeometry Value => _value ??= S101ValidationIndex.Interior(area);
    }
}
