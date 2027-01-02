using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.S101.Validation;

// S-158:101 Ed 1.1.0 Error checks on text placement and information types
// (S-101 DCEG §23–§24), issue #1826.
public static partial class S101DatasetRules
{
    // ── S-101 DCEG §23: text placement ──────────────────────────────────

    /// <summary>
    /// <c>S158-101-101_1361</c> (Error; S-101 DCEG §23.1.1): a TextPlacement
    /// with a known <c>scaleMinimum</c> doesn't have a smaller scale
    /// (numerically larger) than the known <c>scaleMinimum</c> of the feature
    /// it places text for (TextAssociation).
    /// </summary>
    public static IValidationRule<S101DatasetView> TextPlacementScaleMinimum { get; } = Check(
        "101_1361", "Text doesn't show at smaller scales than its feature",
        (view, rule) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var (text, feature) in TextPlacements(view))
            {
                if (S101ValidationIndex.Number(text, "scaleMinimum") is not { } own
                    || S101ValidationIndex.Number(feature, "scaleMinimum") is not { } other
                    || own <= other)
                    continue;
                findings.Add(rule.Finding(view, text,
                    $"{Describe(text)} has scaleMinimum {own:0.###}, a smaller scale than the scaleMinimum {other:0.###} of {Describe(feature)}."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1362</c> (Error; S-101 DCEG §23.1): the TextPlacements
    /// of a feature (TextAssociation) don't share a <c>textType</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> TextTypesDistinct { get; } = Check(
        "101_1362", "The text placements of a feature have different text types",
        (view, rule) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var group in TextPlacements(view).GroupBy(p => p.Feature.Raw.RecordId))
            {
                var feature = group.First().Feature;
                var repeated = group
                    .SelectMany(p => Values(p.Text, "textType").Select(t => (p.Text, Type: t)))
                    .GroupBy(t => t.Type)
                    .FirstOrDefault(g => g.Select(t => t.Text.Raw.RecordId).Distinct().Count() > 1);
                if (repeated is null) continue;
                findings.Add(rule.Finding(view, feature,
                    $"{Describe(feature)} has {repeated.Select(t => t.Text.Raw.RecordId).Distinct().Count()} TextPlacements with textType {repeated.Key}."));
            }
            return findings;
        });

    // ── S-101 DCEG §24: information types ───────────────────────────────

    /// <summary>
    /// <c>S158-101-101_1364</c> (Error; S-101 DCEG §24.2.1): the time
    /// intervals of a <c>scheduleByDayOfWeek</c> of a ServiceHours don't
    /// overlap on any day. An interval is a <c>timeOfDayStart</c> and the
    /// <c>timeOfDayEnd</c> in the same position; one with no
    /// <c>dayOfWeek</c> applies to every day, and one that ends at or before
    /// its start (past midnight) isn't compared.
    /// </summary>
    public static IValidationRule<S101DatasetView> ServiceHoursDontOverlap { get; } = Check(
        "101_1364", "Service hours don't overlap",
        (view, rule) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var (record, rows, finding) in ServiceHours(view, rule))
            {
                foreach (var schedule in Rows(rows, 0, "scheduleByDayOfWeek"))
                {
                    var byDay = new Dictionary<int, List<(int Start, int End)>>();
                    foreach (var interval in Rows(rows, schedule, "timeIntervalsByDayOfWeek"))
                    {
                        var times = Intervals(rows, interval);
                        foreach (var day in Days(rows, interval))
                        {
                            if (!byDay.TryGetValue(day, out var list)) byDay[day] = list = [];
                            list.AddRange(times);
                        }
                    }
                    var overlap = byDay.OrderBy(d => d.Key).FirstOrDefault(d => Overlaps(d.Value));
                    if (overlap.Value is null) continue;
                    findings.Add(finding($"{record} has time intervals that overlap on day {overlap.Key} of the week."));
                    break;
                }
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1365</c> (Error; S-101 DCEG §24.2.1): the
    /// <c>timeIntervalsByDayOfWeek</c> instances of a
    /// <c>scheduleByDayOfWeek</c> of a ServiceHours are in order of their
    /// first known <c>dayOfWeek</c>, smallest first.
    /// </summary>
    public static IValidationRule<S101DatasetView> ServiceDaysOrdered { get; } = Check(
        "101_1365", "Service hours are ordered by day of the week",
        (view, rule) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var (record, rows, finding) in ServiceHours(view, rule))
            {
                var unordered = Rows(rows, 0, "scheduleByDayOfWeek").Any(schedule =>
                    !Ascending(Rows(rows, schedule, "timeIntervalsByDayOfWeek")
                        .Select(i => KnownValues(rows, i, "dayOfWeek").Select(Integer).OfType<int>().FirstOrDefault(-1))
                        .Where(d => d >= 0)));
                if (unordered) findings.Add(finding($"{record} has timeIntervalsByDayOfWeek instances out of dayOfWeek order."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1366</c> (Error; S-101 DCEG §24.2.1): in a
    /// <c>timeIntervalsByDayOfWeek</c> of a ServiceHours, the
    /// <c>timeOfDayStart</c> values are in order, earliest first, and so are
    /// the <c>timeOfDayEnd</c> values.
    /// </summary>
    public static IValidationRule<S101DatasetView> ServiceTimesOrdered { get; } = Check(
        "101_1366", "Service hours are ordered by time of day",
        (view, rule) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var (record, rows, finding) in ServiceHours(view, rule))
            {
                var unordered = Rows(rows, 0, "scheduleByDayOfWeek")
                    .SelectMany(s => Rows(rows, s, "timeIntervalsByDayOfWeek"))
                    .Any(i => !Ascending(KnownValues(rows, i, "timeOfDayStart").Select(TimeOfDay).OfType<int>())
                        || !Ascending(KnownValues(rows, i, "timeOfDayEnd").Select(TimeOfDay).OfType<int>()));
                if (unordered) findings.Add(finding($"{record} has timeOfDayStart or timeOfDayEnd values out of time order."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1367</c> (Error; S-101 DCEG §24.2.1): a
    /// <c>timeIntervalsByDayOfWeek</c> of a ServiceHours with
    /// <c>dayOfWeekIsRange</c> true has exactly two <c>dayOfWeek</c> values.
    /// </summary>
    public static IValidationRule<S101DatasetView> ServiceDayRangeHasTwoDays { get; } = Check(
        "101_1367", "A range of days of the week has two days",
        (view, rule) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var (record, rows, finding) in ServiceHours(view, rule))
            {
                var wrong = Intervals(rows)
                    .Where(i => KnownValues(rows, i, "dayOfWeekIsRange").Any(IsTrue))
                    .Select(i => Rows(rows, i, "dayOfWeek").Count())
                    .FirstOrDefault(n => n != 2, -1);
                if (wrong >= 0) findings.Add(finding($"{record} has dayOfWeekIsRange true with {wrong} dayOfWeek values instead of 2."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1371</c> (Error; S-101 DCEG §24.2): a
    /// <c>timeIntervalsByDayOfWeek</c> of a ServiceHours has as many
    /// <c>timeOfDayStart</c> as <c>timeOfDayEnd</c> values.
    /// </summary>
    public static IValidationRule<S101DatasetView> ServiceTimesPaired { get; } = Check(
        "101_1371", "Service hours have as many start times as end times",
        (view, rule) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var (record, rows, finding) in ServiceHours(view, rule))
            {
                var unpaired = Intervals(rows).FirstOrDefault(i => Rows(rows, i, "timeOfDayStart").Count() != Rows(rows, i, "timeOfDayEnd").Count());
                if (unpaired == 0) continue;
                findings.Add(finding(
                    $"{record} has {Rows(rows, unpaired, "timeOfDayStart").Count()} timeOfDayStart and {Rows(rows, unpaired, "timeOfDayEnd").Count()} timeOfDayEnd values in one timeIntervalsByDayOfWeek."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1372</c> (Error; S-101 DCEG §24.2): a
    /// <c>timeIntervalsByDayOfWeek</c> of a ServiceHours has a known
    /// <c>dayOfWeek</c>, <c>timeOfDayStart</c> or <c>timeOfDayEnd</c>.
    /// </summary>
    public static IValidationRule<S101DatasetView> ServiceIntervalKnown { get; } = Check(
        "101_1372", "A service hours interval has a known day or time",
        (view, rule) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var (record, rows, finding) in ServiceHours(view, rule))
            {
                var empty = Intervals(rows).Any(i =>
                    KnownValues(rows, i, "dayOfWeek").Count == 0
                    && KnownValues(rows, i, "timeOfDayStart").Count == 0
                    && KnownValues(rows, i, "timeOfDayEnd").Count == 0);
                if (empty) findings.Add(finding($"{record} has a timeIntervalsByDayOfWeek with no known dayOfWeek, timeOfDayStart or timeOfDayEnd."));
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_1373</c> (Error; S-101 DCEG §24.4.1): a
    /// NauticalInformation with <c>pictorialRepresentation</c> is associated
    /// only with features whose type binds <c>pictorialRepresentation</c> in
    /// the feature catalogue. Needs the catalogue decoder.
    /// </summary>
    public static IValidationRule<S101DatasetView> PictureOnPictorialFeature { get; } = Check(
        "101_1373", "A picture is given only for a feature that allows one",
        (view, rule) =>
        {
            if (view.Decoder is not { } decoder) return [];
            var doc = view.Raw;
            var pictures = doc.InformationTypes.Values
                .Where(i => doc.InformationTypeCatalogue.TryGetValue(i.InformationTypeCode, out var type)
                    && string.Equals(type, "NauticalInformation", StringComparison.OrdinalIgnoreCase)
                    && i.Attributes.Any(a => a.ParentIndex == 0 && doc.AttributeTypeCatalogue.TryGetValue(a.NumericCode, out var code)
                        && string.Equals(code, "pictorialRepresentation", StringComparison.OrdinalIgnoreCase)))
                .Select(i => i.RecordId)
                .ToHashSet();
            if (pictures.Count == 0) return [];
            var fc = S158Part100Rules.Catalogue.For(decoder);
            var findings = new List<ValidationFinding>();
            foreach (var f in view.Features)
            {
                if (f.FeatureTypeAcronym is not { } type || fc.Bindings(type) is not { } bindings || bindings.ContainsKey("pictorialRepresentation")) continue;
                var picture = f.InformationAssociations.Select(a => a.RecordId).FirstOrDefault(pictures.Contains);
                if (picture == 0) continue;
                findings.Add(rule.Finding(view, f,
                    $"{Describe(f)} is associated with NauticalInformation record {picture}, which has pictorialRepresentation, but {type} doesn't allow pictorialRepresentation."));
            }
            return findings;
        });

    /// <summary>
    /// The S-158:101 Error checks on text placement and information types
    /// (S-101 DCEG §23–§24) in check-id order.
    /// </summary>
    private static IValidationRule<S101DatasetView>[] S158Part101TextAndInformationErrorRules =>
    [
        TextPlacementScaleMinimum,
        TextTypesDistinct,
        ServiceHoursDontOverlap,
        ServiceDaysOrdered,
        ServiceTimesOrdered,
        ServiceDayRangeHasTwoDays,
        ServiceTimesPaired,
        ServiceIntervalKnown,
        PictureOnPictorialFeature,
    ];

    // ── helpers ─────────────────────────────────────────────────────────

    private const int SecondsPerDay = 24 * 3600;

    /// <summary>Each TextPlacement with the feature it places text for (TextAssociation).</summary>
    private static IEnumerable<(S101FeatureView Text, S101FeatureView Feature)> TextPlacements(S101DatasetView view)
        => S101ValidationIndex.For(view).Associated("TextAssociation", "theCartographicText")
            .Where(p => string.Equals(p.First.FeatureTypeAcronym, "TextPlacement", StringComparison.OrdinalIgnoreCase))
            .Select(p => (p.First, p.Second));

    /// <summary>Each ServiceHours record with its attribute rows and a finding factory.</summary>
    private static IEnumerable<(string Record, IReadOnlyList<S101AttributeView> Rows, Func<ValidationMessage, ValidationFinding> Finding)> ServiceHours(
        S101DatasetView view, S158CheckRule rule)
        => AttributeOwners(view, rule)
            .Where(o => string.Equals(o.Type, "ServiceHours", StringComparison.Ordinal))
            .Select(o => (o.Name, o.Rows, o.Finding));

    /// <summary>The positions of every <c>timeIntervalsByDayOfWeek</c> of every <c>scheduleByDayOfWeek</c>.</summary>
    private static IEnumerable<int> Intervals(IReadOnlyList<S101AttributeView> rows)
        => Rows(rows, 0, "scheduleByDayOfWeek").SelectMany(s => Rows(rows, s, "timeIntervalsByDayOfWeek"));

    /// <summary>
    /// The days (1–7) a <c>timeIntervalsByDayOfWeek</c> applies to: its
    /// <c>dayOfWeek</c> values, the days between two of them when
    /// <c>dayOfWeekIsRange</c> is true (wrapping past the last day), or every
    /// day when it has none.
    /// </summary>
    private static IEnumerable<int> Days(IReadOnlyList<S101AttributeView> rows, int interval)
    {
        var days = KnownValues(rows, interval, "dayOfWeek").Select(Integer).OfType<int>().Where(d => d is >= 1 and <= 7).ToList();
        if (days.Count == 0) return Enumerable.Range(1, 7);
        if (days.Count == 2 && KnownValues(rows, interval, "dayOfWeekIsRange").Any(IsTrue))
        {
            var (from, to) = (days[0], days[1]);
            return from <= to ? Enumerable.Range(from, to - from + 1) : Enumerable.Range(from, 8 - from).Concat(Enumerable.Range(1, to));
        }
        return days.Distinct();
    }

    /// <summary>
    /// The intervals of a <c>timeIntervalsByDayOfWeek</c>, in seconds of the
    /// day: each known <c>timeOfDayStart</c> with the <c>timeOfDayEnd</c> in
    /// the same position. An end of midnight is the end of the day; an
    /// interval that still ends at or before its start is left out.
    /// </summary>
    private static List<(int Start, int End)> Intervals(IReadOnlyList<S101AttributeView> rows, int interval)
    {
        var starts = Rows(rows, interval, "timeOfDayStart").Select(p => TimeOfDay(rows[p - 1].Value)).ToList();
        var ends = Rows(rows, interval, "timeOfDayEnd").Select(p => TimeOfDay(rows[p - 1].Value)).ToList();
        var result = new List<(int, int)>();
        for (int i = 0; i < Math.Min(starts.Count, ends.Count); i++)
        {
            if (starts[i] is not { } start || ends[i] is not { } end) continue;
            if (end == 0) end = SecondsPerDay;
            if (end > start) result.Add((start, end));
        }
        return result;
    }

    private static bool Overlaps(List<(int Start, int End)> intervals)
    {
        var sorted = intervals.OrderBy(i => i.Start).ToList();
        for (int i = 1; i < sorted.Count; i++)
        {
            if (sorted[i].Start < sorted[i - 1].End) return true;
        }
        return false;
    }

    private static bool Ascending(IEnumerable<int> values)
    {
        int? previous = null;
        foreach (var v in values)
        {
            if (previous is { } p && v < p) return false;
            previous = v;
        }
        return true;
    }

    private static int? Integer(string? value) => int.TryParse(value, out var n) ? n : null;

    /// <summary>
    /// A time of day (S-100 Part 1 time, <c>hhmmss</c> or <c>hh:mm:ss</c>,
    /// with an optional zone that is ignored) in seconds after midnight.
    /// </summary>
    private static int? TimeOfDay(string? value)
    {
        if (string.IsNullOrEmpty(value)) return null;
        var digits = new string([.. value.Replace(":", "", StringComparison.Ordinal).TakeWhile(char.IsAsciiDigit)]);
        if (digits.Length is not (4 or 6)) return null;
        var h = int.Parse(digits[..2], System.Globalization.CultureInfo.InvariantCulture);
        var m = int.Parse(digits[2..4], System.Globalization.CultureInfo.InvariantCulture);
        var s = digits.Length == 6 ? int.Parse(digits[4..6], System.Globalization.CultureInfo.InvariantCulture) : 0;
        return h <= 24 && m < 60 && s < 60 ? (h * 3600) + (m * 60) + s : null;
    }
}
