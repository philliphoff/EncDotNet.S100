using System.Collections.Frozen;
using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Validation;
using EncDotNet.S57;

namespace EncDotNet.S100.Datasets.S57.Validation;

/// <summary>
/// IHO S-58 Ed 8.0.0 <i>ENC Validation Checks</i> for an S-57 cell, run on
/// the cell itself (<see cref="S57Document"/>, after any updates are applied),
/// not on its S-101 translation.
/// </summary>
/// <remarks>
/// <para>
/// Each rule implements one S-58 check. Its id is <c>S58-</c> plus the check
/// number (<c>S58-1504a</c>), its severity is the check's class (S-58 §1.2:
/// C → <see cref="ValidationSeverity.Critical"/>, E → Error, W → Warning) and
/// its <see cref="IValidationRule{TModel}.SourceCheck"/> cites the check and
/// the clause it conforms to. The messages are our own; S-58's text isn't
/// reproduced.
/// </para>
/// <para>
/// The pack covers check 2000 (§3.5), most §3.1, §3.2 and §3.4 Critical
/// checks, most §3.1 and §3.2 Error checks and the §3.4 Error checks on
/// S-57 UOC §2 to §15. The checks on update instructions and on the ISO
/// 8211 encoding are in <see cref="UpdateStepRules"/>,
/// <see cref="UpdateFileRules"/> and <see cref="EncodingRules"/>, and the
/// §3.3 checks in <see cref="ExchangeSetRules"/>; <see cref="ValidateExchangeSet(S58ExchangeSet, ValidationContext?)"/>
/// runs them all. The rest of S-58 comes in later slices; see
/// <c>docs/design/enc-validation-checks.md</c>.
/// </para>
/// </remarks>
public static partial class S58Rules
{
    /// <summary>The standard the rules cite.</summary>
    public const string Standard = "S-58";

    /// <summary>The S-58 edition the rules implement.</summary>
    public const string Edition = "8.0.0";

    /// <summary>
    /// <c>S58-540a</c> (C, §3.2): the cell has its DSID and DSPM records
    /// (S-57 Appendix B.1 §6.3, §6.4). The other checks on those fields are
    /// skipped when the record is missing.
    /// </summary>
    public static IValidationRule<S57Document> MandatoryRecords { get; } = Rule("540a", (doc, rule) =>
    {
        var findings = new List<ValidationFinding>();
        if (doc.DataSetIdentification is null)
            findings.Add(rule.Finding(doc, $"The cell has no DSID (data set identification) field."));
        if (doc.DataSetParameters is null)
            findings.Add(rule.Finding(doc, $"The cell has no DSPM (data set parameter) field."));
        return findings;
    });

    /// <summary>
    /// <c>S58-505</c> (C, §3.2): the cell has at least one <c>M_COVR</c>,
    /// <c>M_NSYS</c> and <c>M_QUAL</c> meta object (S-57 Appendix B.1 §3.4).
    /// </summary>
    public static IValidationRule<S57Document> MandatoryMetaObjects { get; } = Rule("505", (doc, rule) =>
    {
        var present = doc.FeatureRecords.Select(f => f.ObjectCode).ToHashSet();
        return new[] { S57ObjectCode.M_COVR, S57ObjectCode.M_NSYS, S57ObjectCode.M_QUAL }
            .Where(code => !present.Contains(code))
            .Select(code => rule.Finding(doc, $"The cell has no {code} meta object."));
    });

    /// <summary><c>S58-523</c> (C, §3.2): DSPM <c>HDAT</c> is 2 (WGS 84) (S-57 Appendix B.1 §4.1).</summary>
    public static IValidationRule<S57Document> HorizontalDatum { get; } =
        DspmEquals("523", p => p.HorizontalDatum, 2, value => $"DSPM HDAT is {value}; it must be 2 (WGS 84).");

    /// <summary><c>S58-524</c> (C, §3.2): DSPM <c>DUNI</c> is 1 (metres) (S-57 Appendix B.1 §4.4).</summary>
    public static IValidationRule<S57Document> DepthUnits { get; } =
        DspmEquals("524", p => p.DepthUnits, 1, value => $"DSPM DUNI is {value}; it must be 1 (metres).");

    /// <summary><c>S58-525</c> (C, §3.2): DSPM <c>PUNI</c> is 1 (metres) (S-57 Appendix B.1 §4.4).</summary>
    public static IValidationRule<S57Document> PositionalUnits { get; } =
        DspmEquals("525", p => p.PositionalUnits, 1, value => $"DSPM PUNI is {value}; it must be 1 (metres).");

    /// <summary><c>S58-526</c> (C, §3.2): DSPM <c>COUN</c> is 1 (latitude/longitude) (S-57 Appendix B.1 §4.4).</summary>
    public static IValidationRule<S57Document> CoordinateUnits { get; } =
        DspmEquals("526", p => p.CoordinateUnits, 1, value => $"DSPM COUN is {value}; it must be 1 (latitude/longitude).");

    /// <summary><c>S58-1513</c> (C, §3.4): DSPM <c>HUNI</c> is 1 (metres) (S-57 UOC §2.1.4).</summary>
    public static IValidationRule<S57Document> HeightUnits { get; } =
        DspmEquals("1513", p => p.HeightUnits, 1, value => $"DSPM HUNI is {value}; it must be 1 (metres).");

    /// <summary>
    /// <c>S58-539</c> (C, §3.2): DSID <c>PROF</c> is 1 (EN, new cell) or 2
    /// (ER, update) (S-57 Appendix B.1 §6.3, §6.4).
    /// </summary>
    public static IValidationRule<S57Document> ApplicationProfile { get; } = Rule("539", (doc, rule) =>
    {
        if (doc.DataSetIdentification is not { } dsid) return [];
        var prof = (int)dsid.ApplicationProfile;
        return prof is 1 or 2
            ? []
            : [rule.Finding(doc, $"DSID PROF is {prof}; an ENC cell must be 1 (EN) or 2 (ER).")];
    });

    /// <summary><c>S58-1504a</c> (C, §3.4): DSPM <c>VDAT</c> is populated (S-57 UOC §2.1.2).</summary>
    public static IValidationRule<S57Document> VerticalDatumPresent { get; } =
        DspmPresent("1504a", p => p.VerticalDatum, $"DSPM VDAT is empty; it must give the vertical datum of the cell.");

    /// <summary>
    /// <c>S58-1504b</c> (E, §3.4): DSPM <c>VDAT</c> is a high water or local
    /// datum: 3, 16–21, 24–26, 28–30 (S-57 UOC §2.1.2).
    /// </summary>
    public static IValidationRule<S57Document> VerticalDatumAllowed { get; } =
        DspmOneOf("1504b", p => p.VerticalDatum, [3, 16, 17, 18, 19, 20, 21, 24, 25, 26, 28, 29, 30], value => $"DSPM VDAT is {value}, which isn't a high water or local datum.");

    /// <summary><c>S58-1510a</c> (C, §3.4): DSPM <c>SDAT</c> is populated (S-57 UOC §2.1.3).</summary>
    public static IValidationRule<S57Document> SoundingDatumPresent { get; } =
        DspmPresent("1510a", p => p.SoundingDatum, $"DSPM SDAT is empty; it must give the sounding datum of the cell.");

    /// <summary>
    /// <c>S58-1510b</c> (E, §3.4): DSPM <c>SDAT</c> is a low water or local
    /// datum: 1–15, 19, 22–27 (S-57 UOC §2.1.3).
    /// </summary>
    public static IValidationRule<S57Document> SoundingDatumAllowed { get; } =
        DspmOneOf("1510b", p => p.SoundingDatum, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 19, 22, 23, 24, 25, 26, 27], value => $"DSPM SDAT is {value}, which isn't a low water or local datum.");

    /// <summary><c>S58-1549</c> (C, §3.4): DSPM <c>CSCL</c> is populated (S-57 UOC §2.2.6).</summary>
    public static IValidationRule<S57Document> CompilationScalePresent { get; } =
        DspmPresent("1549", p => p.CompilationScale, $"DSPM CSCL is empty; it must give the compilation scale of the cell.");

    /// <summary>
    /// <c>S58-1522b</c> (C, §3.4): an update cell (file extension other than
    /// <c>.000</c>) leaves DSID <c>UADT</c> empty (S-57 UOC §2.2.2; Appendix B.1
    /// §5.7). The extension is taken from DSID <c>DSNM</c>.
    /// </summary>
    public static IValidationRule<S57Document> UpdateApplicationDateOnUpdate { get; } = Rule("1522b", (doc, rule) =>
    {
        if (doc.DataSetIdentification is not { } dsid) return [];
        if (Extension(dsid.DataSetName) is not { } extension || extension == ".000") return [];
        return string.IsNullOrWhiteSpace(dsid.UpdateApplicationDate)
            ? []
            : [rule.Finding(doc, $"Update cell {dsid.DataSetName} has DSID UADT {dsid.UpdateApplicationDate}; an update leaves UADT empty.")];
    });

    /// <summary>
    /// <c>S58-1523b</c> (C, §3.4): a base cell (<c>.000</c>) isn't issued
    /// (DSID <c>ISDT</c>) before its update application date (<c>UADT</c>)
    /// (S-57 UOC §2.2.2; Appendix B.1 §5.7).
    /// </summary>
    public static IValidationRule<S57Document> IssueDateNotBeforeUpdateApplicationDate { get; } = Rule("1523b", (doc, rule) =>
    {
        if (doc.DataSetIdentification is not { } dsid) return [];
        if (Extension(dsid.DataSetName) != ".000") return [];
        if (Date(dsid.IssueDate) is not { } issued || Date(dsid.UpdateApplicationDate) is not { } applied) return [];
        return issued < applied
            ? [rule.Finding(doc, $"Base cell issue date (ISDT {dsid.IssueDate}) is before its update application date (UADT {dsid.UpdateApplicationDate}).")]
            : [];
    });

    /// <summary>
    /// <c>S58-2000</c> (E, §3.5) with no expected findings: every value of a
    /// list or enumerated attribute is one S-58 allows for the object class.
    /// See <see cref="Check2000(S58ExpectedFindings)"/>.
    /// </summary>
    public static IValidationRule<S57Document> AllowedAttributeValues { get; } = Check2000(S58ExpectedFindings.None);

    /// <summary>
    /// <c>S58-2000</c> (E, §3.5): every value of a list or enumerated
    /// attribute is one the S-58 table allows for the object class. An empty
    /// (unknown) value isn't checked. One finding is written per feature and
    /// attribute.
    /// </summary>
    /// <remarks>
    /// Only rows with a list of values are checked. A row marked <c>*</c>
    /// allows every value S-57 Appendix A defines, including the values
    /// Supplement No. 3 added, and the object catalogue in EncDotNet.S57
    /// doesn't have all of those (it stops <c>RESTRN</c> at 15), so a
    /// <c>*</c> row passes any value. An attribute the object class doesn't
    /// allow at all is check 547, and the mandatory markers <c>#</c> and
    /// <c>(#)</c> are checks 507 and 509.
    /// </remarks>
    /// <param name="expected">
    /// The findings to mark <see cref="ValidationFinding.ExpectedBy"/>, such as
    /// the ones S-65 Annex C sanctions on a converted cell.
    /// </param>
    public static IValidationRule<S57Document> Check2000(S58ExpectedFindings expected)
    {
        ArgumentNullException.ThrowIfNull(expected);
        return Rule("2000", (doc, rule) => EvaluateCheck2000(doc, rule, expected));
    }

    /// <summary>Every rule in this pack, with no expected findings.</summary>
    /// <remarks>
    /// Built on first use: the rules are spread over the partial class's
    /// files, whose static initializers run in no set order.
    /// </remarks>
    public static ValidationRuleSet<S57Document> Default
        => LazyInitializer.EnsureInitialized(ref _default, () => For(S58ExpectedFindings.None));

    private static ValidationRuleSet<S57Document>? _default;

    /// <summary>
    /// Every rule in this pack, with check 2000 marking the findings in
    /// <paramref name="expected"/> as expected.
    /// </summary>
    public static ValidationRuleSet<S57Document> For(S58ExpectedFindings expected)
    {
        ArgumentNullException.ThrowIfNull(expected);
        List<IValidationRule<S57Document>> rules =
        [
            MandatoryRecords,
            MandatoryMetaObjects,
            HorizontalDatum,
            DepthUnits,
            PositionalUnits,
            CoordinateUnits,
            ApplicationProfile,
            VerticalDatumPresent,
            VerticalDatumAllowed,
            SoundingDatumPresent,
            SoundingDatumAllowed,
            HeightUnits,
            UpdateApplicationDateOnUpdate,
            IssueDateNotBeforeUpdateApplicationDate,
            CompilationScalePresent,
            .. StructureRules,
            .. CellStructureRules,
            .. ContentRules,
            .. ProductSpecificationErrorRules,
            .. LogicalConsistencyErrorRules,
            .. ObjectCatalogueErrorRules,
            .. FeatureErrorRules,
            .. DepthErrorRules,
            .. RouteingErrorRules,
            .. AidErrorRules,
            .. LogicalConsistencyCatalogueRules,
            .. StructureWarningRules,
            .. CatalogueWarningRules,
            .. FeatureWarningRules,
            .. AppendixARules,
            .. AidSystemRules,
            ReferenceEquals(expected, S58ExpectedFindings.None) ? AllowedAttributeValues : Check2000(expected),
        ];
        return new ValidationRuleSet<S57Document>(rules);
    }

    /// <summary>Runs <see cref="Default"/> on <paramref name="document"/>.</summary>
    public static ValidationReport Validate(S57Document document, ValidationContext? context = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        return Default.Run(document, context);
    }

    // ── Check 2000 ──────────────────────────────────────────────────────

    private static readonly FrozenDictionary<(int AttributeCode, int ObjectClassCode), S58AllowedValues> RowsByCode =
        S58Check2000.All.ToFrozenDictionary(r => (r.AttributeCode, r.ObjectClassCode));

    private static IEnumerable<ValidationFinding> EvaluateCheck2000(S57Document doc, CheckRule rule, S58ExpectedFindings expected)
    {
        foreach (var feature in doc.FeatureRecords)
        {
            var objectClass = (int)feature.ObjectCode;
            foreach (var attribute in feature.Attributes)
            {
                if (!RowsByCode.TryGetValue((attribute.AttributeCode, objectClass), out var row)) continue;
                if (string.IsNullOrWhiteSpace(attribute.Value)) continue;

                var disallowed = DisallowedValues(row, attribute.Value);
                if (disallowed.Count == 0) continue;

                var longName = feature.LongName;
                var expectedBy = longName is { } name ? expected.Find("2000", name, row.Attribute) : null;
                var values = string.Join(", ", disallowed);
                yield return rule.AttributeFinding(
                    doc,
                    feature,
                    row.Attribute,
                    longName is { } n
                        ? (ValidationMessage)$"{row.Attribute} = {values} isn't allowed on {row.ObjectClass} (feature {n})."
                        : $"{row.Attribute} = {values} isn't allowed on {row.ObjectClass}.") with
                { ExpectedBy = expectedBy };
            }
        }
    }

    /// <summary>The values of <paramref name="value"/> (a comma list) that <paramref name="row"/> doesn't allow.</summary>
    internal static List<string> DisallowedValues(S58AllowedValues row, string value)
    {
        var disallowed = new List<string>();
        if (row.AllValues) return disallowed;
        foreach (var token in value.Split(','))
        {
            var text = token.Trim();
            if (text.Length == 0) continue;
            if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var code))
            {
                disallowed.Add(text);
                continue;
            }
            if (!row.Allows(code)) disallowed.Add(text);
        }
        return disallowed;
    }

    // ── Helpers ─────────────────────────────────────────────────────────

    private static IValidationRule<S57Document> DspmEquals(
        string checkId, Func<S57DataSetParameters, int> value, int required, Func<int, ValidationMessage> message)
        => Rule(checkId, (doc, rule) =>
        {
            if (doc.DataSetParameters is not { } dspm) return [];
            var actual = value(dspm);
            return actual == required
                ? []
                : [rule.Finding(doc, message(actual))];
        });

    private static IValidationRule<S57Document> DspmPresent(
        string checkId, Func<S57DataSetParameters, int> value, ValidationMessage message)
        => Rule(checkId, (doc, rule) =>
        {
            if (doc.DataSetParameters is not { } dspm) return [];
            return value(dspm) > 0
                ? []
                : [rule.Finding(doc, message)];
        });

    private static IValidationRule<S57Document> DspmOneOf(
        string checkId, Func<S57DataSetParameters, int> value, int[] allowed, Func<int, ValidationMessage> message)
        => Rule(checkId, (doc, rule) =>
        {
            if (doc.DataSetParameters is not { } dspm) return [];
            var actual = value(dspm);
            if (actual <= 0 || allowed.Contains(actual)) return [];
            return [rule.Finding(doc, message(actual))];
        });

    private static string? Extension(string? dataSetName)
    {
        if (string.IsNullOrWhiteSpace(dataSetName)) return null;
        var extension = Path.GetExtension(dataSetName.Trim());
        return extension.Length == 0 ? null : extension;
    }

    // DSID dates are YYYYMMDD (S-57 Part 3 §7.3.1.1).
    private static DateOnly? Date(string? text)
        => DateOnly.TryParseExact(text?.Trim(), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;

    private static IValidationRule<S57Document> Rule(
        string checkId, Func<S57Document, CheckRule, IEnumerable<ValidationFinding>> evaluate)
    {
        var check = S58Checks.ById[checkId];
        var rule = new CheckRule($"S58-{checkId}", Severity(check.Class));
        return ValidationRuleBuilder.RuleFor<S57Document>(rule.RuleId)
            .WithDescription(S58RuleDescriptions.For(checkId))
            .WithSeverity(rule.Severity)
            .WithSourceCheck(new ValidationCheckReference(Standard, Edition, checkId, check.Clause))
            .Yield((doc, _) => evaluate(doc, rule))
            .Build();
    }

    private static ValidationSeverity Severity(S58CheckClass checkClass) => checkClass switch
    {
        S58CheckClass.Critical => ValidationSeverity.Critical,
        S58CheckClass.Error => ValidationSeverity.Error,
        _ => ValidationSeverity.Warning,
    };

    private sealed record CheckRule(string RuleId, ValidationSeverity Severity)
    {
        public ValidationFinding Finding(S57Document doc, ValidationMessage message, string? featureId = null, GeoPosition? point = null) => new()
        {
            RuleId = RuleId,
            Severity = Severity,
            Message = message.ToString(),
            LocalizableMessage = message,
            DatasetId = doc.DataSetIdentification?.DataSetName,
            RelatedFeatureId = featureId,
            Point = point,
        };

        /// <summary>
        /// A finding about an attribute of <paramref name="feature"/>, located
        /// at the feature. It carries the object class and the attribute, so
        /// findings that need the same fix can be grouped.
        /// <paramref name="attribute"/> is <see langword="null"/> when any one
        /// of several attributes would do.
        /// </summary>
        public ValidationFinding AttributeFinding(S57Document doc, S57FeatureRecord feature, string? attribute, ValidationMessage message)
            => Finding(doc, message, FeatureId(feature), At(doc, S58Cell.For(doc), feature)) with
            {
                FeatureType = ClassName(feature),
                Attribute = attribute,
            };

        public ValidationFinding Finding(string? datasetId, ValidationMessage message, string? featureId = null) => new()
        {
            RuleId = RuleId,
            Severity = Severity,
            Message = message.ToString(),
            LocalizableMessage = message,
            DatasetId = datasetId,
            RelatedFeatureId = featureId,
        };
    }
}
