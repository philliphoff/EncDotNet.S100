using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.S412.DataModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.S412.Validation;

/// <summary>
/// The default <see cref="ValidationRuleSet{TModel}"/> for an S-412
/// <see cref="S412MarineWeatherWarnings"/> dataset.
/// </summary>
/// <remarks>
/// <para>
/// S-412 is a draft, and its validation annex (Annex B of the Product
/// Specification 1.3.0 draft) has no S-412 checks yet. These rules check what
/// the draft does make normative: the Feature Catalogue 1.1.0 (v009) bindings
/// and listed values, which the GML schema repeats; the encoding guide's time
/// rules (DCEG §2); and the S-100 Part 10b geometry rules.
/// </para>
/// <para>
/// Rule identifiers have the form <c>S412-R-{theme}.{n}</c>, numbered by the
/// data quality themes the draft's validation annex (archived Annex D §F.1.0)
/// lists: 1 completeness, 2 logical consistency, 3 spatial consistency, 5
/// temporal accuracy and 6 thematic accuracy. That annex asks for every check
/// to be a warning while S-412 is in development, so every <c>S412-R-*</c>
/// rule is a <see cref="ValidationSeverity.Warning"/>. The generic S-158:100
/// rules keep the class S-158:100 gives each check: they are about the S-100
/// GML encoding, which isn't in development.
/// </para>
/// <para>
/// <see cref="Default"/> also runs the generic GML checks of IHO S-158:100
/// Part 10b (<see cref="S158Part100GmlRules"/>), whose ids start with
/// <c>S158-100-</c>. They cover the coordinate ranges, the coordinate counts
/// and the references between objects.
/// </para>
/// </remarks>
public static class S412MarineWeatherWarningRules
{
    private const ValidationSeverity Severity = ValidationSeverity.Warning;

    // The listed values S412-R-6.1 checks (Feature Catalogue 1.1.0 v009).
    private static readonly (string FeatureType, string Code, Func<string, bool> IsListed)[] ListedValues =
    [
        ("WindWarning", "windWarningThreshold", v => InRange(v, 1, 4)),
        ("WindWarning", "beaufortForce", v => InRange(v, 1, 12) || v.Trim() == "99"),
        ("SignificantWaveHeightWarning", "significantWaveHeightWarningThreshold", v => InRange(v, 1, 5)),
        ("IceAccretionWarning", "iceAccretionRate", v => InRange(v, 1, 2)),
        ("IceAccretionWarning", "sourceOfIcing", v => InRange(v, 1, 4)),
    ];

    // ── 1 Completeness ──────────────────────────────────────────────

    /// <summary>
    /// <c>S412-R-1.1</c>: every warning has the attributes the Feature
    /// Catalogue binds <c>1..1</c> to <c>WeatherWarning</c>
    /// (<c>fixedDateRange</c>, <c>issueDate</c>, <c>weatherWarningNumber</c>,
    /// <c>cancellationDate</c>) and to its own type
    /// (<c>windWarningThreshold</c> and <c>maximumWindSpeed</c>,
    /// <c>significantWaveHeightWarningThreshold</c>, <c>iceAccretionRate</c>).
    /// </summary>
    public static IValidationRule<S412MarineWeatherWarnings> WarningHasMandatoryAttributes { get; } =
        Rule("S412-R-1.1", "Warnings have the attributes the feature catalogue makes mandatory.", model =>
            model.Warnings.SelectMany(w => MandatoryOf(w)
                .Where(code => !Has(w.Source, code))
                .Select(code => Finding("S412-R-1.1", w, $"{Name(w)} has no {code}; the feature catalogue requires one."))));

    /// <summary>
    /// <c>S412-R-1.2</c>: every <c>fixedDateRange</c> has a <c>dateStart</c>,
    /// <c>dateEnd</c>, <c>timeOfDayStart</c> and <c>timeOfDayEnd</c>, each
    /// bound <c>1..1</c>.
    /// </summary>
    public static IValidationRule<S412MarineWeatherWarnings> FixedDateRangeIsComplete { get; } =
        Rule("S412-R-1.2", "Each fixedDateRange has its start and end dates and times of day.", model =>
            model.Warnings
                .Where(w => w.FixedDateRange is not null)
                .SelectMany(w => new (string Code, string? Value)[]
                    {
                        ("dateStart", w.FixedDateRange!.DateStart),
                        ("dateEnd", w.FixedDateRange.DateEnd),
                        ("timeOfDayStart", w.FixedDateRange.TimeOfDayStart),
                        ("timeOfDayEnd", w.FixedDateRange.TimeOfDayEnd),
                    }
                    .Where(s => string.IsNullOrWhiteSpace(s.Value))
                    .Select(s => Finding("S412-R-1.2", w, $"{Name(w)}: fixedDateRange has no {s.Code}."))));

    /// <summary>
    /// <c>S412-R-1.3</c>: every <c>DataProvider</c> has its mandatory parts:
    /// <c>issuingService</c> (with <c>metareaName</c> and
    /// <c>issuingServiceName</c>), <c>contactInformation</c> (with
    /// <c>agencyName</c>) and <c>preparationService</c> (with
    /// <c>issuingServiceName</c>).
    /// </summary>
    public static IValidationRule<S412MarineWeatherWarnings> DataProviderIsComplete { get; } =
        Rule("S412-R-1.3", "Each DataProvider has its issuing service, contact information and preparation service.", model =>
            model.DataProviders.SelectMany(p => MissingProviderParts(p)
                .Select(part => ValidationFinding.Create(
                    "S412-R-1.3",
                    Severity,
                    $"DataProvider '{p.Id}' has no {part}; the feature catalogue requires one.") with
                {
                    RelatedFeatureId = p.Id,
                })));

    /// <summary>
    /// <c>S412-R-1.4</c>: every <c>information</c> in a warning message or
    /// maximum wind speed has a <c>text</c> or a <c>fileReference</c>.
    /// </summary>
    public static IValidationRule<S412MarineWeatherWarnings> InformationHasContent { get; } =
        Rule("S412-R-1.4", "Each information has a text or a file reference.", model =>
            model.Warnings.SelectMany(w => w.Messages
                .Concat(w is S412WindWarning wind ? wind.MaximumWindSpeed : [])
                .Where(t => string.IsNullOrWhiteSpace(t.Text) && string.IsNullOrWhiteSpace(t.FileReference))
                .Take(1)
                .Select(_ => Finding("S412-R-1.4", w, $"{Name(w)} has an information with neither text nor fileReference."))));

    // ── 2 Logical consistency ───────────────────────────────────────

    /// <summary>
    /// <c>S412-R-2.1</c>: the object a warning's <c>dataProviderInformation</c>
    /// refers to is a <c>DataProvider</c>. A reference to an object the dataset
    /// doesn't have is S-158:100 check <c>100_0178</c>.
    /// </summary>
    public static IValidationRule<S412MarineWeatherWarnings> DataProviderReferenceResolves { get; } =
        Rule("S412-R-2.1", "dataProviderInformation refers to a DataProvider.", model =>
            model.Warnings
                .Where(w => w.DataProvider is null)
                .SelectMany(w => w.Source.References
                    .Where(r => string.Equals(r.Role, "dataProviderInformation", StringComparison.OrdinalIgnoreCase)
                        && IsInDataset(model.Source, r.Href))
                    .Take(1)
                    .Select(r => Finding("S412-R-2.1", w, $"{Name(w)}: dataProviderInformation '{r.Href}' isn't a DataProvider."))));

    /// <summary><c>S412-R-2.2</c>: every <c>gml:id</c> is unique in the dataset (S-100 Part 10b).</summary>
    public static IValidationRule<S412MarineWeatherWarnings> IdentifiersAreUnique { get; } =
        Rule("S412-R-2.2", "Feature and information type identifiers are unique.", model =>
            model.Source.Features.Select(f => f.Id)
                .Concat(model.Source.InformationTypes.Select(i => i.Id))
                .Where(id => !string.IsNullOrEmpty(id))
                .GroupBy(id => id, StringComparer.Ordinal)
                .Where(g => g.Count() > 1)
                .Select(g => ValidationFinding.Create(
                    "S412-R-2.2",
                    Severity,
                    $"The identifier '{g.Key}' is used {g.Count()} times.") with
                {
                    RelatedFeatureId = g.Key,
                }));

    // ── 3 Spatial consistency ───────────────────────────────────────

    /// <summary>
    /// <c>S412-R-3.1</c>: every warning is a surface with a closed exterior
    /// ring of at least four positions (the Feature Catalogue permits only
    /// <c>surface</c>; S-100 Part 10b <c>gml:LinearRing</c>).
    /// </summary>
    public static IValidationRule<S412MarineWeatherWarnings> WarningIsClosedSurface { get; } =
        Rule("S412-R-3.1", "Each warning is a surface with a closed exterior ring.", model =>
            model.Warnings.Select(w => SurfaceProblem(w) is { } problem
                ? Finding("S412-R-3.1", w, problem)
                : null).OfType<ValidationFinding>());

    // ── 5 Temporal accuracy ─────────────────────────────────────────

    /// <summary>
    /// <c>S412-R-5.1</c>: dates and times can be read as the schema types
    /// say (<c>xs:date</c>, <c>xs:time</c>, <c>xs:dateTime</c>), and a time
    /// of day is a complete time with seconds (DCEG §2: complete
    /// representation, <c>hhmmss</c>).
    /// </summary>
    public static IValidationRule<S412MarineWeatherWarnings> TimesAreReadable { get; } =
        Rule("S412-R-5.1", "Dates and times are complete and readable.", model =>
            model.Warnings.SelectMany(w => UnreadableTimes(w)
                .Select(t => Finding("S412-R-5.1", w, t))));

    /// <summary><c>S412-R-5.2</c>: a <c>fixedDateRange</c> doesn't end before it starts.</summary>
    public static IValidationRule<S412MarineWeatherWarnings> RangeEndsAfterStart { get; } =
        Rule("S412-R-5.2", "fixedDateRange doesn't end before it starts.", model =>
            model.Warnings
                .Where(w => w.FixedDateRange is { Start: { } start, End: { } end } && end < start)
                .Select(w => Finding("S412-R-5.2", w,
                    $"{Name(w)}: fixedDateRange ends ({w.FixedDateRange!.End:u}) before it starts ({w.FixedDateRange.Start:u}).")));

    /// <summary>
    /// <c>S412-R-5.3</c>: a warning is in force at some time: its
    /// <c>cancellationDate</c> isn't at or before the start of its
    /// <c>fixedDateRange</c>, so it is never shown.
    /// </summary>
    public static IValidationRule<S412MarineWeatherWarnings> NotCancelledBeforeItStarts { get; } =
        Rule("S412-R-5.3", "A warning isn't cancelled before its date range starts.", model =>
            model.Warnings
                .Where(w => w.CancellationDate is { } cancelled && w.FixedDateRange?.Start is { } start && cancelled <= start)
                .Select(w => Finding("S412-R-5.3", w,
                    $"{Name(w)} is cancelled ({w.CancellationDate:u}) at or before its date range starts ({w.FixedDateRange!.Start:u}), so it is never in force.")));

    /// <summary>
    /// <c>S412-R-5.4</c>: the next update (<c>nextUpdateDateTime</c>) isn't
    /// before the warning was issued (<c>issueDate</c>, <c>issueTime</c>).
    /// </summary>
    public static IValidationRule<S412MarineWeatherWarnings> NextUpdateAfterIssue { get; } =
        Rule("S412-R-5.4", "nextUpdateDateTime isn't before the issue time.", model =>
            model.Warnings
                .Where(w => w.NextUpdateDateTime is { } next && w.IssuedAt is { } issued && next < issued)
                .Select(w => Finding("S412-R-5.4", w,
                    $"{Name(w)}: nextUpdateDateTime ({w.NextUpdateDateTime:u}) is before it was issued ({w.IssuedAt:u}).")));

    // ── 6 Thematic accuracy ─────────────────────────────────────────

    /// <summary>
    /// <c>S412-R-6.1</c>: enumeration values are codes the Feature Catalogue
    /// lists (<c>windWarningThreshold</c> 1–4, <c>beaufortForce</c> 1–12 or
    /// 99, <c>significantWaveHeightWarningThreshold</c> 1–5,
    /// <c>iceAccretionRate</c> 1–2, <c>sourceOfIcing</c> 1–4, and the
    /// <c>DataProvider</c>'s <c>metareaName</c> 1–14).
    /// </summary>
    public static IValidationRule<S412MarineWeatherWarnings> ValuesAreListed { get; } =
        Rule("S412-R-6.1", "Enumeration values are listed in the feature catalogue.", model =>
            model.Warnings.SelectMany(w => ListedValues
                    .Where(l => l.FeatureType == w.Source.FeatureType && S412MarineWeatherWarnings.Value(w.Source.Attributes, l.Code) is { } v && !l.IsListed(v))
                    .Select(l => Finding("S412-R-6.1", w, $"{Name(w)}: {l.Code} '{S412MarineWeatherWarnings.Value(w.Source.Attributes, l.Code)}' isn't a listed value.")))
                .Concat(model.DataProviders
                    .Select(p => (Provider: p, Value: p.Source.Attributes.FirstComplex("issuingService") is { } issuing
                        ? S412MarineWeatherWarnings.Value(issuing.SubAttributes, "metareaName")
                        : null))
                    .Where(x => x.Value is not null && !InRange(x.Value, 1, 14))
                    .Select(x => ValidationFinding.Create(
                        "S412-R-6.1",
                        Severity,
                        $"DataProvider '{x.Provider.Id}': metareaName '{x.Value}' isn't a listed value.") with
                    {
                        RelatedFeatureId = x.Provider.Id,
                    })));

    /// <summary>
    /// <c>S412-R-6.2</c>: a wind warning's <c>beaufortForce</c> matches its
    /// <c>windWarningThreshold</c>, as the schema defines the thresholds:
    /// near gale force is force 7, gale force 8 or 9, storm force 10 or 11,
    /// and hurricane force 12.
    /// </summary>
    public static IValidationRule<S412MarineWeatherWarnings> BeaufortForceMatchesThreshold { get; } =
        Rule("S412-R-6.2", "A wind warning's Beaufort force matches its threshold.", model =>
            model.Warnings.OfType<S412WindWarning>()
                .Where(w => w.Threshold is { } t && w.BeaufortForce is { } force && !ForcesOf(t).Contains(force))
                .Select(w => Finding("S412-R-6.2", w,
                    $"{Name(w)}: Beaufort force {w.BeaufortForce} doesn't match windWarningThreshold {(int)w.Threshold!.Value} ({NameOf(w.Threshold.Value)}, force {ValidationMessage.AnyOf(ForcesOf(w.Threshold.Value))}).")));

    /// <summary>
    /// <c>S412-GML-GEOM-REF</c> — every geometry property given by reference
    /// (<c>xlink:href</c>) names a geometry instance in the dataset.
    /// </summary>
    /// <remarks>
    /// Spec reference: S-100 Part 10b §10b-10.1.4 (inline and by-reference
    /// encoding). The reader resolves references while parsing
    /// (<see cref="Features.GmlGeometryStore"/>); this rule reports the ones
    /// it could not, whose features are left without geometry. A warning, like
    /// every S-412 rule while the specification is in development.
    /// </remarks>
    public static IValidationRule<S412MarineWeatherWarnings> GeometryReferencesResolved { get; } =
        GmlGeometryReferenceRules.UnresolvedReferences<S412MarineWeatherWarnings>(
            "S-412",
            model => model.Source.UnresolvedGeometryReferences,
            model => model.DatasetIdentifier,
            ValidationSeverity.Warning);

    /// <summary>The canonical default rule set for S-412 datasets.</summary>
    public static ValidationRuleSet<S412MarineWeatherWarnings> Default { get; } = new(
    [
        WarningHasMandatoryAttributes,
        FixedDateRangeIsComplete,
        DataProviderIsComplete,
        InformationHasContent,
        DataProviderReferenceResolves,
        IdentifiersAreUnique,
        WarningIsClosedSurface,
        TimesAreReadable,
        RangeEndsAfterStart,
        NotCancelledBeforeItStarts,
        NextUpdateAfterIssue,
        ValuesAreListed,
        BeaufortForceMatchesThreshold,
        GeometryReferencesResolved,
        .. S158Part100GmlRules.For<S412MarineWeatherWarnings>(model => model.Source.Encoding, model => model.DatasetIdentifier),
    ]);

    /// <summary>Runs the <see cref="Default"/> rule set against <paramref name="model"/>.</summary>
    /// <param name="model">The typed dataset.</param>
    /// <param name="context">The validation context, or <c>null</c>.</param>
    /// <returns>The report.</returns>
    public static ValidationReport Validate(S412MarineWeatherWarnings model, ValidationContext? context = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        return Default.Run(model, context);
    }

    // ── Helpers ─────────────────────────────────────────────────────

    private static IValidationRule<S412MarineWeatherWarnings> Rule(
        string id, string description, Func<S412MarineWeatherWarnings, IEnumerable<ValidationFinding>> findings) =>
        ValidationRuleBuilder.RuleFor<S412MarineWeatherWarnings>(id)
            .WithDescription(description)
            .WithSeverity(Severity)
            .Yield((model, _) => findings(model).ToList())
            .Build();

    private static ValidationFinding Finding(string ruleId, S412WeatherWarning warning, ValidationMessage message) => ValidationFinding.Create(ruleId, Severity, message) with
    {
        Point = warning.ExteriorRing.Count > 0 ? warning.ExteriorRing[0] : null,
        BoundingBox = Bounds(warning.ExteriorRing),
        RelatedFeatureId = warning.Id,
    };

    private static BoundingBox? Bounds(IReadOnlyList<GeoPosition> ring) =>
        ring.Count == 0
            ? null
            : new BoundingBox(ring.Min(p => p.Latitude), ring.Min(p => p.Longitude), ring.Max(p => p.Latitude), ring.Max(p => p.Longitude));

    private static bool IsInDataset(S412Dataset dataset, string href)
    {
        var id = href.TrimStart('#');
        return dataset.Features.Any(f => f.Id == id) || dataset.InformationTypes.Any(i => i.Id == id);
    }

    private static string Name(S412WeatherWarning warning) => $"{warning.Source.FeatureType} '{warning.Id}'";

    private static IEnumerable<string> MandatoryOf(S412WeatherWarning warning)
    {
        string[] common = ["fixedDateRange", "issueDate", "weatherWarningNumber", "cancellationDate"];
        string[] own = warning switch
        {
            S412WindWarning => ["windWarningThreshold", "maximumWindSpeed"],
            S412SignificantWaveHeightWarning => ["significantWaveHeightWarningThreshold"],
            S412IceAccretionWarning => ["iceAccretionRate"],
            _ => [],
        };
        return common.Concat(own);
    }

    private static bool Has(S412Feature feature, string code) =>
        S412MarineWeatherWarnings.Value(feature.Attributes, code) is not null
        || feature.Attributes.FirstComplex(code) is not null;

    private static IEnumerable<string> MissingProviderParts(S412DataProvider provider)
    {
        var attributes = provider.Source.Attributes;
        S100Attribute? Part(string code) => attributes.FirstComplex(code);
        bool HasNames(S100Attribute? holder) =>
            holder?.SubAttributes.GetComplex("issuingServiceName").Any(g => g.SubAttributes.FirstComplex("information") is not null) == true;

        var issuing = Part("issuingService");
        if (issuing is null)
            yield return "issuingService";
        else
        {
            if (!issuing.SubAttributes.Contains("metareaName"))
                yield return "issuingService.metareaName";
            if (!HasNames(issuing))
                yield return "issuingService.issuingServiceName";
        }

        var contact = Part("contactInformation");
        if (contact is null)
            yield return "contactInformation";
        else if (!contact.SubAttributes.Contains("agencyName"))
            yield return "contactInformation.agencyName";

        var preparation = Part("preparationService");
        if (preparation is null)
            yield return "preparationService";
        else if (!HasNames(preparation))
            yield return "preparationService.issuingServiceName";
    }

    private static ValidationMessage? SurfaceProblem(S412WeatherWarning warning)
    {
        if (warning.GeometryType != S100GeometryType.Surface)
            return warning.GeometryType switch
            {
                S100GeometryType.None => (ValidationMessage)$"{Name(warning)} has no geometry; S-412 warnings are surfaces.",
                S100GeometryType.Point => $"{Name(warning)} is a point; S-412 warnings are surfaces.",
                _ => $"{Name(warning)} is a curve; S-412 warnings are surfaces.",
            };

        var ring = warning.ExteriorRing;
        if (ring.Count < 4)
            return $"{Name(warning)} has an exterior ring of {ring.Count} position(s); a closed ring needs at least four.";

        const double tolerance = 1e-9;
        return Math.Abs(ring[0].Latitude - ring[^1].Latitude) > tolerance || Math.Abs(ring[0].Longitude - ring[^1].Longitude) > tolerance
            ? (ValidationMessage)$"{Name(warning)} has an exterior ring whose first and last positions differ."
            : null;
    }

    private static IEnumerable<ValidationMessage> UnreadableTimes(S412WeatherWarning warning)
    {
        if (warning.FixedDateRange is { } range)
        {
            foreach (var (code, value) in new[] { ("timeOfDayStart", range.TimeOfDayStart), ("timeOfDayEnd", range.TimeOfDayEnd) })
            {
                if (value is null)
                    continue;
                if (S100DateTimes.Combine("2000-01-01", value) is null)
                    yield return IsHoursAndMinutes(value)
                        ? (ValidationMessage)$"{Name(warning)}: {$"fixedDateRange.{code}"} '{value}' has no seconds; a time of day is a complete time (hhmmss)."
                        : $"{Name(warning)}: {$"fixedDateRange.{code}"} '{value}' isn't a time.";
            }

            foreach (var (code, value) in new[] { ("dateStart", range.DateStart), ("dateEnd", range.DateEnd) })
            {
                if (value is not null && S100DateTimes.Combine(value, null) is null)
                    yield return $"{Name(warning)}: {$"fixedDateRange.{code}"} '{value}' isn't a date.";
            }
        }

        var attributes = warning.Source.Attributes.FirstValues;
        if (attributes.TryGetValue("issueDate", out var issueDate) && warning.IssueDate is null)
            yield return $"{Name(warning)}: {"issueDate"} '{issueDate}' isn't a date.";
        if (attributes.TryGetValue("issueTime", out var issueTime) && S100DateTimes.Combine("2000-01-01", issueTime) is null)
            yield return $"{Name(warning)}: {"issueTime"} '{issueTime}' isn't a time.";

        foreach (var code in new[] { "cancellationDate", "nextUpdateDateTime" })
        {
            if (!attributes.TryGetValue(code, out var value))
                continue;
            if (S100DateTimes.Combine(value, null) is null)
                yield return $"{Name(warning)}: {code} '{value}' isn't a date and time.";
            else if (!value.Contains('T', StringComparison.Ordinal))
                yield return $"{Name(warning)}: {code} '{value}' is a date without a time; the schema type is a date and time.";
        }
    }

    private static bool IsHoursAndMinutes(string value)
    {
        var digits = value.Trim().TrimEnd('Z');
        return digits.Length == 4 && digits.All(char.IsAsciiDigit);
    }

    private static bool InRange(string value, int low, int high) =>
        int.TryParse(value.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n)
        && n >= low && n <= high;

    private static ValidationMessage NameOf(S412WindWarningThreshold threshold) => threshold switch
    {
        S412WindWarningThreshold.NearGaleForce => (ValidationMessage)$"near gale force",
        S412WindWarningThreshold.GaleForce => $"gale force",
        S412WindWarningThreshold.StormForce => $"storm force",
        S412WindWarningThreshold.HurricaneForce => $"hurricane force",
        _ => ValidationMessage.Literal(threshold.ToString()),
    };

    private static int[] ForcesOf(S412WindWarningThreshold threshold) => threshold switch
    {
        S412WindWarningThreshold.NearGaleForce => [7],
        S412WindWarningThreshold.GaleForce => [8, 9],
        S412WindWarningThreshold.StormForce => [10, 11],
        S412WindWarningThreshold.HurricaneForce => [12],
        _ => [],
    };
}
