using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.S101.Validation;

/// <summary>
/// The default <see cref="ValidationRuleSet{TModel}"/> for an S-101 dataset,
/// evaluated through the spec-vocabulary <see cref="S101DatasetView"/> façade:
/// the IHO S-158:100 Ed 1.0.0 generic checks of <see cref="S158Part100Rules"/>
/// and the IHO S-158:101 Ed 1.1.0 ENC validation checks this pack implements.
/// </summary>
/// <remarks>
/// <para>
/// A rule that implements an S-158:101 check has the id <c>S158-101-</c> plus
/// the check id (<c>S158-101-101_1226</c>), the severity of the check's class
/// (Critical Error → <see cref="ValidationSeverity.Critical"/>, Error,
/// Warning) and a <see cref="IValidationRule{TModel}.SourceCheck"/> citing the
/// check and the S-101 clause it conforms to. The class comes from the
/// generated catalogue (<c>S158Part101Checks</c>), so it can't drift. The
/// finding messages are our own; the IHO check text isn't reproduced. See
/// <c>docs/design/enc-validation-checks.md</c> §4.4.
/// </para>
/// <para>
/// The generic S-100 checks of S-158:100 that S-158:101 §5 applies to S-101
/// (Parts 5, 5a, 7 and 10a) come first, from <see cref="S158Part100Rules"/>.
/// <c>S101-PROJ-PARSE</c> is a placeholder for reader diagnostics.
/// </para>
/// <para>
/// Finding payloads: a feature finding has <c>RelatedFeatureId</c>
/// <c>"{agency}:{FIDN}.{FIDS}"</c>; a spatial record finding has
/// <c>"surf:{RCID}"</c>, <c>"curve:{RCID}"</c> or <c>"point:{RCID}"</c>.
/// </para>
/// </remarks>
public static partial class S101DatasetRules
{
    /// <summary>
    /// <c>S158-101-101_0005</c> (Warning; S-101 PS §4.4): Feature Object
    /// Identifier triples (<c>producingAgency</c>, <c>FIDN</c>, <c>FIDS</c>)
    /// are unique across <see cref="S101DatasetView.Features"/>. Each
    /// duplicate emits one finding; the first occurrence is the anchor and
    /// isn't flagged. Was <c>S101-R-2.1</c> (Error).
    /// </summary>
    public static IValidationRule<S101DatasetView> FoidUniqueness { get; } = Check(
        "101_0005", "Feature object identifiers are unique within the dataset",
        (view, rule) =>
        {
            var anchors = new Dictionary<string, S101FeatureView>(StringComparer.Ordinal);
            var findings = new List<ValidationFinding>();
            foreach (var f in view.Features)
            {
                var key = f.FoidKey;
                if (anchors.TryGetValue(key, out var anchor))
                {
                    findings.Add(rule.Finding(view, f,
                        $"Duplicate FOID '{key}': feature RCID {f.Raw.RecordId} repeats the identifier first used by feature RCID {anchor.Raw.RecordId}."));
                }
                else
                {
                    anchors[key] = f;
                }
            }
            return findings;
        });

    /// <summary>
    /// <c>S101-PROJ-PARSE</c> — Placeholder for parser warnings
    /// emitted by <see cref="S101DocumentReader"/>. The rule body is
    /// intentionally empty in v1; this entry commits the rule-id
    /// namespace so a future change that surfaces non-fatal reader
    /// diagnostics can populate findings without breaking
    /// downstream consumers.
    /// </summary>
    /// <remarks>
    /// Spec reference: design note §5.2 (Stance A) — the reader does
    /// not yet surface non-fatal warnings; promoting Stance B is a
    /// separate PR. Until then the rule reads
    /// <see cref="S101DatasetView.Diagnostics"/> (always empty) and
    /// emits one warning per diagnostic.
    /// </remarks>
    public static IValidationRule<S101DatasetView> ParserDiagnosticPlaceholder { get; } =
        ValidationRuleBuilder.RuleFor<S101DatasetView>("S101-PROJ-PARSE")
            .WithDescription("S-101 parser warnings (placeholder for future reader diagnostics surface).")
            .WithSeverity(ValidationSeverity.Warning)
            .Yield((view, _) =>
            {
                if (view.Diagnostics.Count == 0) return Array.Empty<ValidationFinding>();
                var datasetId = view.Raw.Identification.DatasetName;
                var findings = new List<ValidationFinding>(view.Diagnostics.Count);
                foreach (var d in view.Diagnostics)
                {
                    findings.Add(new ValidationFinding
                    {
                        RuleId = "S101-PROJ-PARSE",
                        Severity = ValidationSeverity.Warning,
                        Message = $"[{d.Code}] {d.Message}",
                        DatasetId = datasetId,
                    });
                }
                return findings;
            })
            .Build();

    /// <summary>
    /// The canonical default rule set for S-101 datasets: the S-158:100
    /// checks of <see cref="S158Part100Rules.Default"/>, <c>S101-PROJ-PARSE</c>,
    /// the <c>S158-101-*</c> Critical checks in check-id order, then the
    /// <c>S158-101-*</c> Error checks on depths and hazards (S-101 DCEG §11,
    /// §13), on tracks and routeing measures (DCEG §15), on regulated and
    /// restricted areas and lights (DCEG §16, §17, §19), on attributes
    /// and their values (DCEG §27–§29), on natural features (DCEG §5), on
    /// cultural features and landmarks (DCEG §6–§7), on ports (DCEG §8), on
    /// text placement and information types (DCEG §23–§24), on the general
    /// encoding rules (DCEG §2), on sounding and vertical datums and quality
    /// of survey (DCEG §3.9–§3.11), on local direction of buoyage and quality
    /// of bathymetric data (DCEG §3.7–§3.8), and the remaining ones (DCEG
    /// §2.4.7, §3.3, §3.8.1, §4.8, §10, §13, §20, §22), then the Warning
    /// checks on the general encoding rules (S-101 PS §4.8, DCEG §2–§4) and
    /// on natural features, cultural features, landmarks and ports (DCEG
    /// §5–§8), on water turbulence, depths and the seabed (DCEG §10–§12) and
    /// on hazards, cables and pipelines (DCEG §13–§14) and on routeing,
    /// areas, aids to navigation, lights and attribute values (DCEG
    /// §15–§27), each batch in check-id order.
    /// </summary>
    /// <remarks>
    /// Built on first use: the rules are declared across the partial files of
    /// this class, whose static initializers run in no guaranteed order.
    /// </remarks>
    public static ValidationRuleSet<S101DatasetView> Default => LazyDefault.Value;

    private static readonly Lazy<ValidationRuleSet<S101DatasetView>> LazyDefault = new(() => new(
    [
        .. S158Part100Rules.Default.Rules,
        ParserDiagnosticPlaceholder,
        .. S158Part101Rules,
        .. S158Part101DepthErrorRules,
        .. S158Part101RouteErrorRules,
        .. S158Part101AreaAndLightErrorRules,
        .. S158Part101AttributeErrorRules,
        .. S158Part101NaturalFeatureErrorRules,
        .. S158Part101CulturalErrorRules,
        .. S158Part101PortErrorRules,
        .. S158Part101TextAndInformationErrorRules,
        .. S158Part101GeneralErrorRules,
        .. S158Part101DatumErrorRules,
        .. S158Part101BathymetricQualityErrorRules,
        .. S158Part101RemainingErrorRules,
        .. S158Part101GeneralWarningRules,
        .. S158Part101FeatureWarningRules,
        .. S158Part101SeabedWarningRules,
        .. S158Part101HazardWarningRules,
        .. S158Part101AidWarningRules,
        .. S158Part101MaskWarningRules,
    ]));

    /// <summary>
    /// Convenience wrapper around <see cref="ValidationRuleSet{T}.Run(T, ValidationContext?)"/>
    /// using the <see cref="Default"/> rule set.
    /// </summary>
    public static ValidationReport Validate(S101DatasetView view, ValidationContext? context = null)
    {
        ArgumentNullException.ThrowIfNull(view);
        return Default.Run(view, context);
    }

    /// <summary>
    /// Builds the rule for S-158:101 check <paramref name="checkId"/>: id
    /// <c>S158-101-{checkId}</c>, the severity of the check's class and a
    /// source-check reference to the catalogue entry.
    /// </summary>
    private static IValidationRule<S101DatasetView> Check(
        string checkId, string description, Func<S101DatasetView, S158CheckRule, IEnumerable<ValidationFinding>> evaluate)
    {
        var check = S158Part101Checks.Get(checkId);
        var clause = $"S-101 {string.Join(", ", check.StandardsDocuments)} {check.ClauseReference}";
        var rule = new S158CheckRule($"S158-101-{checkId}", S158CheckRule.SeverityOf(check.Classification));
        return S158CheckRule.Build(rule,
            $"{description} (S-158:101 Ed {S158Part101Edition} check {checkId}; {clause}).",
            new ValidationCheckReference(S158Part101Standard, S158Part101Edition, checkId, clause),
            evaluate);
    }
}
