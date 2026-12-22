using EncDotNet.S100.Validation;

namespace EncDotNet.S100.ExchangeSets.Validation;

/// <summary>
/// The IHO S-158:100 Ed 1.0.0 data checks on an exchange set: S-100 Part 17
/// (discovery metadata and exchange sets) and Part 15 (data protection). They
/// run on any S-100 <c>CATALOG.XML</c> exchange set, whatever products it
/// holds.
/// </summary>
/// <remarks>
/// <para>
/// Each rule implements one check. Its id is <c>S158-100-</c> plus the check
/// id (<c>S158-100-100_0268</c>), its severity is the check's class and its
/// <see cref="IValidationRule{TModel}.SourceCheck"/> cites the check and the
/// S-100 clause. The finding messages are our own; the IHO text isn't
/// reproduced.
/// </para>
/// <para>
/// Nothing here verifies a signature: the Part 15 rules read the results of
/// <see cref="ExchangeSetVerifier"/> and
/// <see cref="CatalogueSignatureVerifier"/> from
/// <see cref="ExchangeSetValidationOptions.Verification"/>. The rules that
/// compare the catalogue with a dataset read
/// <see cref="ExchangeSetValidationOptions.DatasetFacts"/>.
/// </para>
/// <para>
/// A fault that more than one check describes is reported once:
/// <see cref="CoveredBy"/> lists the checks another rule here reports, and
/// <see cref="WithoutRepeats"/> drops what the S-158:101 checks on an S-101
/// dataset already say. <see cref="NotImplemented"/> lists the rest, with why.
/// </para>
/// </remarks>
public static partial class S158Part100ExchangeSetRules
{
    // S-158:101 checks on an S-101 dataset that report the same fault as a
    // check here: the update number against the file extension, and an update
    // dated before its base.
    private static readonly (string CheckId, string S101RuleId)[] S101Repeats =
    [
        ("100_0287", "S158-101-101_0021"),
        ("100_0289", "S158-101-101_2005"),
        ("100_0293", "S158-101-101_0021"),
    ];

    /// <summary>Every rule, in check-id order.</summary>
    public static ValidationRuleSet<ExchangeSetValidationView> Default { get; } = new(
        ProtectionRules()
            .Concat(StructureRules())
            .Concat(ResourceRules())
            .Concat(VersionRules())
            .Concat(MetadataRules())
            .Concat(DatasetRules())
            .OrderBy(r => r.RuleId, StringComparer.Ordinal));

    /// <summary>Checks that another rule here already reports, mapped to that rule's check.</summary>
    public static IReadOnlyDictionary<string, string> CoveredBy { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        // A record without a signature is a file without a signature.
        ["100_0276"] = "100_0275",
        // A support file that isn't there, at the class of the Critical check.
        ["100_0281"] = "100_0301",
    };

    /// <summary>The Part 15 and Part 17 checks this class doesn't implement, with why.</summary>
    public static IReadOnlyDictionary<string, string> NotImplemented { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["100_0256"] = "Checks the root certificate installed in the receiving system, which isn't in the exchange set. The caller chooses the trusted roots.",
        ["100_0257"] = "Checks the validity of the root certificate installed in the receiving system, which isn't in the exchange set.",
        ["100_0264"] = "Needs the data client's decryption keys: an authenticated permit and the hardware id of the system it was issued to. Validation has neither. DecryptingAssetSource reports a decryption that fails.",
        ["100_0265"] = "Checks a user permit, which a data client sends to a data server and an exchange set doesn't hold, against the IHO's list of manufacturers.",
        ["100_0282"] = "Needs each product's feature catalogue, to tell which attributes of a dataset have the URI value type.",
        ["100_0285"] = "Needs every name the producer has used before. A name repeated within the exchange set is 100_0283.",
        ["100_0290"] = "Contradicts S-100 Ed 5.2.1 §17-4.4.1, which gives a cancellation the edition number of the cancelled dataset, not 0.",
        ["100_0291"] = "Needs the cancelled dataset's metadata, which is in an earlier exchange set.",
        ["100_0296"] = "Contradicts S-100 Ed 5.2.1 Table 17-3, which accepts a partyIdentifier in place of the name and position. An organisation with none of the three is 100_0297.",
        ["100_0299"] = "Needs the IHO Producer Code Register, which is online and changes; the libraries don't carry a copy.",
    };

    /// <summary>
    /// How many of the S-158:100 Ed 1.0.0 data checks that cite S-100 Part 15
    /// or Part 17 <see cref="Default"/> implements, by class. A check in
    /// <see cref="CoveredBy"/> counts as implemented.
    /// </summary>
    public static ValidationCatalogueCoverage CheckCoverage => LazyCheckCoverage.Value;

    private static readonly Lazy<ValidationCatalogueCoverage> LazyCheckCoverage = new(() => S158Part100Checks.Coverage(
        nameof(S158Part100ExchangeSetRules),
        S158Part100Checks.ForParts("15", "17"),
        Default.Rules.Select(r => r.SourceCheck),
        CoveredBy.Keys));

    /// <summary>
    /// Returns <paramref name="report"/> without the findings that
    /// <paramref name="datasetReport"/>, the S-158:101 checks on the S-101
    /// datasets of the same exchange set, already reports for the same file:
    /// a gap in the update numbers that is an update number at odds with its
    /// file extension (<c>101_0021</c>), and an issue date before the base
    /// dataset's (<c>101_2005</c>).
    /// </summary>
    /// <param name="report">The report of the rules here.</param>
    /// <param name="datasetReport">The report on the S-101 datasets, whose findings name their file.</param>
    public static ValidationReport WithoutRepeats(ValidationReport report, ValidationReport datasetReport)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(datasetReport);

        var reported = datasetReport.Findings
            .Select(f => (f.RuleId, File: f.DatasetId?.ToUpperInvariant()))
            .ToHashSet();
        var kept = report.Findings
            .Where(f => !S101Repeats.Any(r =>
                f.RuleId == S158Part100Checks.Get(r.CheckId).RuleId
                && reported.Contains((r.S101RuleId, f.DatasetId?.ToUpperInvariant()))))
            .ToList();
        if (kept.Count == report.Findings.Count) return report;

        var emitting = kept.Select(f => f.RuleId).ToHashSet(StringComparer.Ordinal);
        return new ValidationReport(kept, report.RulesEvaluated, emitting.Count)
        {
            Rules = [.. report.Rules.Where(r => emitting.Contains(r.RuleId))],
            NotChecked = report.NotChecked,
        };
    }

    // ── Helpers ─────────────────────────────────────────────────────────

    /// <summary>The id and severity of a rule, and the findings it writes.</summary>
    private sealed record Rule(S158Part100Check Check)
    {
        /// <summary>A finding on the file of one record.</summary>
        public ValidationFinding On(ExchangeSetRecord record, string message)
            => On(record.FileName.Length == 0 ? null : record.FileName, message);

        /// <summary>A finding on the exchange catalogue.</summary>
        public ValidationFinding On(ExchangeSetValidationView view, string message) => On(view.CatalogueFileName, message);

        /// <summary>A finding on the named file.</summary>
        public ValidationFinding On(string? fileName, string message) => new()
        {
            RuleId = Check.RuleId,
            Severity = Check.Severity,
            Message = message,
            DatasetId = fileName,
        };
    }

    private static IValidationRule<ExchangeSetValidationView> Check(
        string checkId, string description, Func<ExchangeSetValidationView, Rule, IEnumerable<ValidationFinding>> evaluate)
    {
        var check = S158Part100Checks.Get(checkId);
        var rule = new Rule(check);
        return ValidationRuleBuilder.RuleFor<ExchangeSetValidationView>(check.RuleId)
            .WithDescription(description)
            .WithSeverity(check.Severity)
            .WithSourceCheck(check.ToReference())
            .Yield((view, _) => evaluate(view, rule))
            .Build();
    }

    /// <summary>A rule that tests each record, and reports those <paramref name="problem"/> returns a message for.</summary>
    private static IValidationRule<ExchangeSetValidationView> CheckRecords(
        string checkId, string description, Func<ExchangeSetValidationView, ExchangeSetRecord, string?> problem)
        => Check(checkId, description, (view, rule) => view.Records
            .Select(r => (Record: r, Message: problem(view, r)))
            .Where(r => r.Message is not null)
            .Select(r => rule.On(r.Record, r.Message ?? string.Empty)));

    private static string Files(int count) => count == 1 ? "1 file" : $"{count} files";
}
