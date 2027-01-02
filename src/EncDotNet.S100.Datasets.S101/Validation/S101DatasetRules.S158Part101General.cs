using EncDotNet.S100.Validation;
using NetTopologySuite.Algorithm.Distance;
using NetTopologySuite.Geometries;

namespace EncDotNet.S100.Datasets.S101.Validation;

// S-158:101 Ed 1.1.0 Error checks on the general encoding rules (S-101
// DCEG §2), issue #1826. Checks 101_1010 and 101_1011 (SpatialQuality on
// curves and surfaces) need the information associations of spatial
// records, which S101DocumentReader doesn't keep yet.
public static partial class S101DatasetRules
{
    // The feature associations of checks 101_1033 and 101_1036–101_1039
    // (S-101 DCEG §2.5.9), with their check ids.
    private static readonly (string CheckId, string Association)[] ScaleAggregations =
    [
        ("101_1033", "RangeSystemAggregation"),
        ("101_1034", "AslAggregation"),
        ("101_1035", "BridgeAggregation"),
        ("101_1036", "DeepWaterRouteAggregation"),
        ("101_1037", "FairwayAggregation"),
        ("101_1038", "TwoWayRouteAggregation"),
        ("101_1039", "TrafficSeparationSchemeAggregation"),
    ];

    // ── S-101 DCEG §2.1–§2.4: features and attributes ───────────────────

    /// <summary>
    /// <c>S158-101-101_1001</c> (Error; S-101 DCEG §2.1.1): a
    /// <c>multiplicityOfFeatures</c> with a known <c>numberOfFeatures</c> has
    /// <c>multiplicityKnown</c> true.
    /// </summary>
    public static IValidationRule<S101DatasetView> MultiplicityKnownWithNumber { get; } = Check(
        "101_1001", "A known number of features has multiplicityKnown true",
        (view, rule) => view.Features
            .Where(f => Children(f, 0, "multiplicityOfFeatures").Any(m =>
                ValuesUnder(f, m, "numberOfFeatures").Count > 0 && !ValuesUnder(f, m, "multiplicityKnown").Any(IsTrue)))
            .Select(f => rule.Finding(view, f, $"{Describe(f)} has multiplicityOfFeatures.numberOfFeatures but multiplicityKnown isn't true.")));

    /// <summary>
    /// <c>S158-101-101_1002</c> (Error; S-101 DCEG §2.1.1): a
    /// <c>multiplicityOfFeatures</c> with <c>multiplicityKnown</c> true has a
    /// <c>numberOfFeatures</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> MultiplicityNumberWhenKnown { get; } = Check(
        "101_1002", "A known multiplicity has a number of features",
        (view, rule) => view.Features
            .Where(f => Children(f, 0, "multiplicityOfFeatures").Any(m =>
                ValuesUnder(f, m, "multiplicityKnown").Any(IsTrue) && !Children(f, m, "numberOfFeatures").Any()))
            .Select(f => rule.Finding(view, f, $"{Describe(f)} has multiplicityOfFeatures.multiplicityKnown true but no numberOfFeatures.")));

    /// <summary>
    /// <c>S158-101-101_1004</c> (Error; S-101 DCEG §2.4.3): a feature or
    /// information type of S-158:101 linked table <c>101_1004</c>
    /// (<see cref="S158Part101LinkedTables.MandatoryAttributes"/>) has a value
    /// for every attribute of one of its row's alternatives. An attribute that
    /// is missing has no value either.
    /// </summary>
    public static IValidationRule<S101DatasetView> MandatoryAttributesKnown { get; } = Check(
        "101_1004", "Mandatory attributes have a value",
        (view, rule) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var owner in AttributeOwners(view, rule))
            {
                if (owner.Type is not { } type || !S158Part101LinkedTables.MandatoryAttributesByTypeCode.TryGetValue(type, out var row)) continue;
                if (row.Alternatives.Any(a => a.All(path => HasValue(owner.Rows, 0, path.Split('.'))))) continue;
                findings.Add(owner.Finding(row.Alternatives is [[var one]]
                    ? (ValidationMessage)$"{owner.Name} has no value for {one}."
                    : $"{owner.Name} needs a value for one of these: {string.Join("; ", row.Alternatives.Select(a => string.Join(" + ", a)))}.") with
                {
                    FeatureType = type,
                    Attribute = row.Alternatives is [[var only]] ? only : null,
                });
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1008</c> (Error; S-101 DCEG §2.4.6): a feature or
    /// information type whose <c>information</c> instances all have a known
    /// <c>language</c> has one in English (<c>eng</c>). An instance without a
    /// language is in English.
    /// </summary>
    public static IValidationRule<S101DatasetView> InformationInEnglish { get; } = Check(
        "101_1008", "Information has an English instance",
        (view, rule) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var owner in AttributeOwners(view, rule))
            {
                var languages = Rows(owner.Rows, 0, "information").Select(i => KnownValues(owner.Rows, i, "language").FirstOrDefault()).ToList();
                if (languages.Count == 0 || languages.Any(l => l is null || string.Equals(l, "eng", StringComparison.OrdinalIgnoreCase))) continue;
                findings.Add(owner.Finding($"{owner.Name} has information in {string.Join(", ", languages.Distinct())} but none in English (eng)."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1018</c> (Error; S-101 DCEG §2.4.8): a feature's
    /// <c>fixedDateRange</c> has a known <c>dateStart</c> or <c>dateEnd</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> FixedDateRangeKnown { get; } = Check(
        "101_1018", "A fixed date range has a start or an end",
        (view, rule) => view.Features
            .Where(f => Children(f, 0, "fixedDateRange").Any(r =>
                ValuesUnder(f, r, "dateStart").Count == 0 && ValuesUnder(f, r, "dateEnd").Count == 0))
            .Select(f => rule.Finding(view, f, $"{Describe(f)} has fixedDateRange with no known dateStart or dateEnd.")));

    /// <summary>
    /// <c>S158-101-101_1019</c> (Error; S-101 DCEG §2.4.10): a feature other
    /// than a light with more than one <c>colour</c> has a known
    /// <c>colourPattern</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> ColoursHavePattern { get; } = Check(
        "101_1019", "Several colours have a colour pattern",
        (view, rule) => view.Features
            .Where(f => !LightTypes.Contains(f.FeatureTypeAcronym) // light colours aren't a pattern
                && f.Attributes.Count(a => a.ParentIndex == 0 && string.Equals(a.Acronym, "colour", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(a.Value)) > 1
                && S101ValidationIndex.Attribute(f, "colourPattern").Value is null)
            .Select(f => rule.Finding(view, f, $"{Describe(f)} has several colours but no known colourPattern.")));

    // ── S-101 DCEG §2.5: features, names and scale ──────────────────────

    /// <summary>
    /// <c>S158-101-101_1022</c> (Error; S-101 DCEG §2.5.1): the updates of a
    /// cell don't move the boundary of its DataCoverage by more than 0.25 mm
    /// at the smallest <c>optimumDisplayScale</c> of the base cell's
    /// DataCoverage. Compares the base cell from
    /// <see cref="S101DatasetFiles"/> with the dataset with its updates
    /// applied; finds nothing without the files or without updates.
    /// </summary>
    public static IValidationRule<S101DatasetView> UpdateKeepsCoverage { get; } = CheckFiles(
        "101_1022", "Updates don't change the extent of the cell",
        (view, files, rule) =>
        {
            if (files.Updates.Count == 0 || files.Base.Document is not { } baseDocument) return [];
            var baseView = S101DatasetView.From(baseDocument, decoder: null);
            var before = S101ValidationIndex.For(baseView).SurfaceUnion("DataCoverage");
            var after = S101ValidationIndex.For(view).SurfaceUnion("DataCoverage");
            if (before.IsEmpty || after.IsEmpty) return [];
            var scale = baseView.OfType("DataCoverage").Select(c => S101ValidationIndex.Number(c, "optimumDisplayScale")).OfType<double>().DefaultIfEmpty().Min();
            if (scale <= 0) return [];
            var allowed = 0.00025 * scale;
            var structure = baseDocument.StructureInfo;
            var shift = BoundaryShiftMetres(before, after, structure.CoordinateMultiplicationFactorX, structure.CoordinateMultiplicationFactorY);
            return shift <= allowed
                ? []
                : [rule.DatasetFinding(view, $"The updates move the DataCoverage boundary by up to {shift:0.###} m, more than 0.25 mm at 1:{scale:0.###} ({allowed:0.###} m).")];
        });

    /// <summary>
    /// <c>S158-101-101_1027</c> (Error; S-101 DCEG §2.5.7): a feature with
    /// known <c>elevation</c>, <c>height</c> and <c>verticalLength</c> has a
    /// <c>height</c> equal to <c>elevation</c> plus <c>verticalLength</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> HeightIsElevationPlusLength { get; } = Check(
        "101_1027", "Height is elevation plus vertical length",
        (view, rule) => view.Features
            .Where(f => S101ValidationIndex.Number(f, "elevation") is { } elevation
                && S101ValidationIndex.Number(f, "height") is { } height
                && S101ValidationIndex.Number(f, "verticalLength") is { } length
                && Math.Abs(height - (elevation + length)) > 1e-6)
            .Select(f => rule.Finding(view, f,
                $"{Describe(f)} has height {(S101ValidationIndex.Number(f, "height") ?? 0):0.###} m, not elevation {(S101ValidationIndex.Number(f, "elevation") ?? 0):0.###} m plus verticalLength {(S101ValidationIndex.Number(f, "verticalLength") ?? 0):0.###} m.")));

    /// <summary>
    /// <c>S158-101-101_1028</c> (Error; S-101 DCEG §2.5.8): no two
    /// <c>featureName</c> instances of a feature have the same <c>name</c> and
    /// <c>language</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> FeatureNamesDistinct { get; } = Check(
        "101_1028", "Feature names aren't repeated",
        (view, rule) => view.Features
            .Where(f => Children(f, 0, "featureName")
                .Select(n => (Name: ValuesUnder(f, n, "name").FirstOrDefault(), Language: ValuesUnder(f, n, "language").FirstOrDefault() ?? ""))
                .Where(n => n.Name is not null)
                .GroupBy(n => n)
                .Any(g => g.Count() > 1))
            .Select(f => rule.Finding(view, f, $"{Describe(f)} has two featureName instances with the same name and language.")));

    /// <summary>
    /// <c>S158-101-101_1029</c> (Error; S-101 DCEG §2.5.8): at most one
    /// <c>featureName</c> of a feature has <c>nameUsage</c> 1 (default name
    /// display).
    /// </summary>
    public static IValidationRule<S101DatasetView> OneDefaultName { get; } = Check(
        "101_1029", "A feature has at most one default name",
        (view, rule) => view.Features
            .Where(f => NameUsages(f).Count(u => u.Usage == "1") > 1)
            .Select(f => rule.Finding(view, f, $"{Describe(f)} has more than one featureName with nameUsage 1 (default name display).")));

    /// <summary>
    /// <c>S158-101-101_1030</c> (Error; S-101 DCEG §2.5.8): a feature with a
    /// <c>featureName</c> of <c>nameUsage</c> 2 (alternate name display) has
    /// one of <c>nameUsage</c> 1 (default name display).
    /// </summary>
    public static IValidationRule<S101DatasetView> AlternateNameHasDefault { get; } = Check(
        "101_1030", "An alternate name has a default name",
        (view, rule) => view.Features
            .Where(f => NameUsages(f) is var usages && usages.Any(u => u.Usage == "2") && !usages.Any(u => u.Usage == "1"))
            .Select(f => rule.Finding(view, f, $"{Describe(f)} has a featureName with nameUsage 2 (alternate name display) but none with nameUsage 1.")));

    /// <summary>
    /// <c>S158-101-101_1031</c> (Error; S-101 DCEG §2.5.8): no two
    /// <c>featureName</c> instances of a feature in the same known
    /// <c>language</c> both have a <c>nameUsage</c> (both displayed).
    /// </summary>
    public static IValidationRule<S101DatasetView> OneDisplayedNamePerLanguage { get; } = Check(
        "101_1031", "A feature displays one name per language",
        (view, rule) => view.Features
            .Where(f => NameUsages(f).Where(u => u.Usage is not null && u.Language is not null).GroupBy(u => u.Language).Any(g => g.Count() > 1))
            .Select(f => rule.Finding(view, f, $"{Describe(f)} has two displayed featureName instances (with nameUsage) in the same language.")));

    /// <summary>
    /// <c>S158-101-101_1033</c> (Error; S-101 DCEG §2.5.9, §15.6.1): the
    /// components of a RangeSystemAggregation have the same known
    /// <c>scaleMinimum</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> RangeSystemScaleMinimum { get; } = AggregationScale("101_1033", "range system");

    /// <summary>
    /// <c>S158-101-101_1036</c> (Error; S-101 DCEG §2.5.9, §15.3): the
    /// components of a DeepWaterRouteAggregation have the same known
    /// <c>scaleMinimum</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> DeepWaterRouteScaleMinimum { get; } = AggregationScale("101_1036", "deep water route");

    /// <summary>
    /// <c>S158-101-101_1037</c> (Error; S-101 DCEG §2.5.9, §15.17.1): the
    /// components of a FairwayAggregation have the same known
    /// <c>scaleMinimum</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> FairwayScaleMinimum { get; } = AggregationScale("101_1037", "fairway system");

    /// <summary>
    /// <c>S158-101-101_1038</c> (Error; S-101 DCEG §2.5.9, §15.10.1): the
    /// components of a TwoWayRouteAggregation have the same known
    /// <c>scaleMinimum</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> TwoWayRouteScaleMinimum { get; } = AggregationScale("101_1038", "two-way route");

    /// <summary>
    /// <c>S158-101-101_1039</c> (Error; S-101 DCEG §2.5.9, §15.3): the
    /// components of a TrafficSeparationSchemeAggregation have the same known
    /// <c>scaleMinimum</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> TrafficSeparationSchemeScaleMinimum { get; } = AggregationScale("101_1039", "traffic separation scheme");

    /// <summary>
    /// <c>S158-101-101_1042</c> (Error; S-101 DCEG §2.5.9): a feature's known
    /// <c>scaleMinimum</c> is greater than the <c>optimumDisplayScale</c> of
    /// the DataCoverage that covers it.
    /// </summary>
    public static IValidationRule<S101DatasetView> ScaleMinimumBeyondOptimum { get; } = Check(
        "101_1042", "Scale minimum is a smaller scale than the optimum display scale",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var coverages = Located(index, view.OfType("DataCoverage"))
                .Select(c => (Area: S101ValidationIndex.Tolerant(c.Geometry), Scale: S101ValidationIndex.Number(c.Feature, "optimumDisplayScale")))
                .Where(c => c.Scale is not null)
                .ToList();
            if (coverages.Count == 0) return [];
            var findings = new List<ValidationFinding>();
            foreach (var f in view.Features)
            {
                if (S101ValidationIndex.Number(f, "scaleMinimum") is not { } minimum || index.Geometry(f) is not { IsEmpty: false } g) continue;
                var coverage = coverages.FirstOrDefault(c => c.Area.Covers(g));
                if (coverage.Scale is not { } optimum || minimum > optimum) continue;
                findings.Add(rule.Finding(view, f,
                    $"{Describe(f)} has scaleMinimum {minimum:0.###}, not a smaller scale than the optimumDisplayScale {optimum:0.###} of its DataCoverage."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1368</c> (Error; S-101 DCEG §2.4.9, §24.2): no time
    /// interval of a ServiceHours (the n-th <c>timeOfDayStart</c> and
    /// <c>timeOfDayEnd</c> of a <c>timeIntervalsByDayOfWeek</c>) starts and
    /// ends at the same known time.
    /// </summary>
    public static IValidationRule<S101DatasetView> ServiceIntervalNotEmpty { get; } = Check(
        "101_1368", "A service hours interval doesn't start when it ends",
        (view, rule) => IntervalFindings(view, rule, (start, end) => start is { } s && end is { } e && s == e,
            record => $"{record} has a time interval that starts and ends at the same time."));

    /// <summary>
    /// <c>S158-101-101_1369</c> (Error; S-101 DCEG §2.4.9, §24.2): a time
    /// interval of a ServiceHours with a known end has a known start.
    /// </summary>
    public static IValidationRule<S101DatasetView> ServiceIntervalHasStart { get; } = Check(
        "101_1369", "A service hours interval with an end has a start",
        (view, rule) => IntervalFindings(view, rule, (start, end) => end is not null && start is null,
            record => $"{record} has a time interval with a known timeOfDayEnd but no known timeOfDayStart."));

    /// <summary>
    /// <c>S158-101-101_1370</c> (Error; S-101 DCEG §2.4.9, §24.2): a time
    /// interval of a ServiceHours with a known start has a known end.
    /// </summary>
    public static IValidationRule<S101DatasetView> ServiceIntervalHasEnd { get; } = Check(
        "101_1370", "A service hours interval with a start has an end",
        (view, rule) => IntervalFindings(view, rule, (start, end) => start is not null && end is null,
            record => $"{record} has a time interval with a known timeOfDayStart but no known timeOfDayEnd."));

    /// <summary>
    /// The S-158:101 Error checks on the general encoding rules (S-101 DCEG
    /// §2) in check-id order.
    /// </summary>
    private static IValidationRule<S101DatasetView>[] S158Part101GeneralErrorRules =>
    [
        MultiplicityKnownWithNumber,
        MultiplicityNumberWhenKnown,
        MandatoryAttributesKnown,
        InformationInEnglish,
        FixedDateRangeKnown,
        ColoursHavePattern,
        UpdateKeepsCoverage,
        HeightIsElevationPlusLength,
        FeatureNamesDistinct,
        OneDefaultName,
        AlternateNameHasDefault,
        OneDisplayedNamePerLanguage,
        RangeSystemScaleMinimum,
        DeepWaterRouteScaleMinimum,
        FairwayScaleMinimum,
        TwoWayRouteScaleMinimum,
        TrafficSeparationSchemeScaleMinimum,
        ScaleMinimumBeyondOptimum,
        ServiceIntervalNotEmpty,
        ServiceIntervalHasStart,
        ServiceIntervalHasEnd,
    ];

    // ── helpers ─────────────────────────────────────────────────────────

    /// <summary>
    /// Whether a value is known at the end of <paramref name="path"/> under
    /// <paramref name="parent"/>: a simple attribute has a value, or a
    /// complex attribute has a sub-attribute with one.
    /// </summary>
    private static bool HasValue(IReadOnlyList<S101AttributeView> rows, int parent, ReadOnlySpan<string> path)
    {
        foreach (var position in Rows(rows, parent, path[0]))
        {
            if (path.Length == 1 ? Populated(rows, position) : HasValue(rows, position, path[1..])) return true;
        }
        return false;
    }

    /// <summary>
    /// Whether the attribute at <paramref name="position"/>, or one of its
    /// sub-attributes, has a value. The depth limit stops at parent indexes
    /// that loop (S-158:100 reports those).
    /// </summary>
    private static bool Populated(IReadOnlyList<S101AttributeView> rows, int position, int depth = 0)
    {
        if (!string.IsNullOrEmpty(rows[position - 1].Value)) return true;
        if (depth >= 8) return false;
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i].ParentIndex == position && i + 1 != position && Populated(rows, i + 1, depth + 1)) return true;
        }
        return false;
    }

    /// <summary>The known <c>nameUsage</c> and <c>language</c> of each <c>featureName</c> of a feature.</summary>
    private static List<(string? Usage, string? Language)> NameUsages(S101FeatureView f)
        => [.. Children(f, 0, "featureName").Select(n => (ValuesUnder(f, n, "nameUsage").FirstOrDefault(), ValuesUnder(f, n, "language").FirstOrDefault()))];

    /// <summary>The rule for an aggregation check of <see cref="ScaleAggregations"/>.</summary>
    private static IValidationRule<S101DatasetView> AggregationScale(string checkId, string name)
    {
        var association = ScaleAggregations.First(a => a.CheckId == checkId).Association;
        return Check(checkId, $"The components of a {name} have the same scale minimum", (view, rule) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var group in S101ValidationIndex.For(view).Associated(association, "theCollection").GroupBy(p => p.First.Raw.RecordId))
            {
                var collection = group.First().First;
                var scales = group.Select(p => S101ValidationIndex.Number(p.Second, "scaleMinimum")).OfType<double>().Distinct().Order().ToList();
                if (scales.Count < 2) continue;
                findings.Add(rule.Finding(view, collection,
                    $"{Describe(collection)} has components in {association} with different scaleMinimum values ({string.Join(", ", scales.Select(Number))})."));
            }
            return findings;
        });
    }

    /// <summary>One finding for each ServiceHours with a time interval that <paramref name="fault"/> rejects.</summary>
    private static IEnumerable<ValidationFinding> IntervalFindings(
        S101DatasetView view, S158CheckRule rule, Func<int?, int?, bool> fault, Func<string, ValidationMessage> message)
    {
        foreach (var (record, rows, finding) in ServiceHours(view, rule))
        {
            var bad = Intervals(rows).Any(i =>
            {
                var starts = Rows(rows, i, "timeOfDayStart").Select(p => TimeOfDay(rows[p - 1].Value)).ToList();
                var ends = Rows(rows, i, "timeOfDayEnd").Select(p => TimeOfDay(rows[p - 1].Value)).ToList();
                return Enumerable.Range(0, Math.Max(starts.Count, ends.Count))
                    .Any(n => fault(n < starts.Count ? starts[n] : null, n < ends.Count ? ends[n] : null));
            });
            if (bad) yield return finding(message(record));
        }
    }

    /// <summary>How far, in metres, the boundary of <paramref name="to"/> is from that of <paramref name="from"/> at most.</summary>
    private static double BoundaryShiftMetres(Geometry from, Geometry to, uint cmfX, uint cmfY)
    {
        var latitude = from.Centroid.Y / cmfY * Math.PI / 180;
        var xScale = 111_320.0 * Math.Cos(latitude) / cmfX;
        var yScale = 110_574.0 / cmfY;
        return DiscreteHausdorffDistance.Distance(Scale(from.Boundary), Scale(to.Boundary));

        Geometry Scale(Geometry geometry)
        {
            var copy = geometry.Copy();
            copy.Apply(new CoordinateScaler(xScale, yScale));
            copy.GeometryChanged();
            return copy;
        }
    }

    private sealed class CoordinateScaler(double xScale, double yScale) : ICoordinateSequenceFilter
    {
        public bool Done => false;

        public bool GeometryChanged => true;

        public void Filter(CoordinateSequence seq, int i)
        {
            seq.SetX(i, seq.GetX(i) * xScale);
            seq.SetY(i, seq.GetY(i) * yScale);
        }
    }
}
