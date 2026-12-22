using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.Pipelines.Validation;

/// <summary>
/// The rules for the IHO S-158:98 Ed 1.0.0 data product interoperability
/// checks: problems between datasets that are used together, such as an S-102
/// surface on another vertical datum than the ENC under it.
/// </summary>
/// <remarks>
/// <para>
/// A finding's <see cref="ValidationFinding.DatasetId"/> is the dataset to look
/// at first and <see cref="ValidationFinding.RelatedDatasets"/> names the
/// others. Two datasets get one finding for each check, with the box around
/// the area concerned. <see cref="ValidationReport.NotChecked"/> lists
/// comparisons that the data don't allow.
/// </para>
/// <para>
/// Set <see cref="ValidationContext.CrsTransformFactory"/>. Without it, grids
/// in a projected CRS, such as most S-102 tiles, can't be compared.
/// </para>
/// <para>
/// <c>docs/design/s158-98-interoperability-checks.md</c> says how overlap is
/// decided, and where the rules depart from the published text.
/// </para>
/// </remarks>
public static partial class S158Part98Rules
{
    /// <summary>Every rule in the pack.</summary>
    public static ValidationRuleSet<InteroperabilityDatasetSet> Default => LazyDefault.Value;

    // Lazy, because the rules are in other files of this partial class, whose
    // static initializers may run later.
    private static readonly Lazy<ValidationRuleSet<InteroperabilityDatasetSet>> LazyDefault = new(CreateDefault);

    private static ValidationRuleSet<InteroperabilityDatasetSet> CreateDefault() => new(
        CompatibleHorizontalCrs,
        WaterLevelDynamicity,
        GridOverlap,
        EncOverlap,
        InstanceOverlap,
        GridWithinWorld,
        SingleVerticalDatum,
        InstanceVerticalDatums,
        DepthsOutsideDepthAreas,
        DepthsShoalerThanEnc,
        SpeedsAboveEnc,
        GapsInBathymetry);

    /// <summary>The S-158:98 checks with no rule in this pack, by check id, with the reason.</summary>
    public static IReadOnlyDictionary<string, string> NotImplemented { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["98_3002"] = "Reads the exchange catalogue; belongs with the exchange-set rules (#2193).",
        ["98_5001"] = "Reads the exchange set's support files; belongs with the exchange-set rules (#2193).",
        ["98_5002"] = "Reads the exchange set's support files; belongs with the exchange-set rules (#2193).",
        ["98_6001"] = "Reads the exchange set's certificates; belongs with the exchange-set rules (#2193).",
        ["98_6002"] = "Reads the exchange set's certificates; belongs with the exchange-set rules (#2193).",
        ["98_7006"] = "The check doesn't say when a current's depth is consistent with the charted depth.",
    };

    /// <summary>
    /// How many of the live S-158:98 checks the pack implements.
    /// <c>98_4001</c> counts, although its S-104 half is the S-104 pack's
    /// <c>S104-R-4.2</c>.
    /// </summary>
    public static ValidationCatalogueCoverage CheckCoverage => LazyCheckCoverage.Value;

    private static readonly Lazy<ValidationCatalogueCoverage> LazyCheckCoverage = new(() => new(
        S158Part98Checks.Standard,
        S158Part98Checks.Edition,
        nameof(S158Part98Rules),
        S158Part98Checks.All.Select(c => (c.CheckId, c.Severity)),
        Default.Rules.Select(r => r.SourceCheck).OfType<ValidationCheckReference>().Select(c => c.CheckId)));

    private static IValidationRule<InteroperabilityDatasetSet> Rule(string checkId, string description, Action<Run> body)
    {
        var check = S158Part98Checks.Get(checkId);
        return ValidationRuleBuilder.RuleFor<InteroperabilityDatasetSet>(check.RuleId)
            .WithDescription(description)
            .WithSeverity(check.Severity)
            .WithSourceCheck(check.ToReference())
            .Yield((set, context) =>
            {
                var run = new Run(check, set.GetIndex(context.CrsTransformFactory), context);
                body(run);
                return run.Findings;
            })
            .Build();
    }

    /// <summary>One rule's pass over the set: what it reads, and what it reports.</summary>
    private sealed class Run(S158Part98Check check, InteroperabilityIndex index, ValidationContext context)
    {
        public InteroperabilityIndex Index { get; } = index;

        public List<ValidationFinding> Findings { get; } = [];

        public void Report(
            IndexedDataset subject, IndexedDataset? other, string message, GeoExtent? where = null,
            string? feature = null, string? otherFeature = null, string? featureType = null) =>
            Findings.Add(new ValidationFinding
            {
                RuleId = check.RuleId,
                Severity = check.Severity,
                Message = message,
                DatasetId = subject.Id,
                RelatedFeatureId = feature,
                RelatedDatasets = other is null ? [] : [new ValidationDatasetReference(other.Id, otherFeature)],
                BoundingBox = where?.ToBoundingBox(),
                FeatureType = featureType,
            });

        public void NotChecked(string reason, params IndexedDataset[] datasets) =>
            context.ReportNotChecked(new ValidationNotChecked
            {
                RuleId = check.RuleId,
                Reason = reason,
                DatasetIds = [.. datasets.Select(d => d.Id)],
            });

        /// <summary>
        /// The datasets of some products whose grids can be placed on the map.
        /// Reports the others, unless they have nothing to be compared with.
        /// </summary>
        public List<IndexedDataset> Placed(Func<IndexedDataset, bool> hasCounterpart, params string[] products)
        {
            var placed = new List<IndexedDataset>();
            foreach (var dataset in Index.OfProducts(products))
            {
                if (dataset.GridProblem is not { } problem)
                {
                    placed.Add(dataset);
                }
                else if (hasCounterpart(dataset))
                {
                    NotChecked($"Not compared, because {problem}", dataset);
                }
            }

            return placed;
        }

        /// <summary>Each dataset of some products, with each S-101 cell its bounds meet.</summary>
        public IEnumerable<(IndexedDataset Dataset, EncCell Enc)> OverEncs(params string[] products) =>
            from dataset in Placed(_ => Index.Encs.Count > 0, products)
            from enc in Index.Encs
            where dataset.Samples.Any(s => s.Extent.Meets(enc.Extent))
            select (dataset, enc);
    }

    /// <summary>
    /// The dataset a finding about two datasets of one product names first:
    /// the later issued, then the later id.
    /// </summary>
    private static (IndexedDataset Subject, IndexedDataset Other) Order(IndexedDataset a, IndexedDataset b)
    {
        var order = string.CompareOrdinal(DateKey(a), DateKey(b));
        return (order != 0 ? order : string.CompareOrdinal(a.Id, b.Id)) > 0 ? (a, b) : (b, a);

        static string DateKey(IndexedDataset d) => d.IssueDate?.Replace("-", string.Empty, StringComparison.Ordinal) ?? string.Empty;
    }

    private static string Datum(int? code) =>
        string.Create(CultureInfo.InvariantCulture, $"{VerticalDatums.GetLabel(code)} ({code})");

    private static string Metres(double value) => value.ToString("0.##", CultureInfo.InvariantCulture) + " m";

    private static string Number(CellTally tally) =>
        string.Create(CultureInfo.InvariantCulture, $"{tally.Count} {tally.Samples.Noun}{(tally.Count == 1 ? string.Empty : "s")}");

    private static GeoExtent? Union(IEnumerable<GeoExtent?> boxes) =>
        boxes.OfType<GeoExtent>().ToList() is { Count: > 0 } known ? known.Aggregate((a, b) => a.Union(b)) : null;
}
