using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.ExchangeSets.Validation;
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
    // The attribute a 98_4001 finding names when grid points, not only the
    // edges of their cells, are out of range; WithoutRepeats reads it.
    private const string GridPoints = "gridOriginLongitude";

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

    /// <summary>
    /// The S-158:98 checks with no rule here or in
    /// <see cref="S158Part98ExchangeSetRules"/>, by check id, with the reason.
    /// </summary>
    public static IReadOnlyDictionary<string, string> NotImplemented { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["98_7006"] = "The check doesn't say when a current's depth is consistent with the charted depth.",
    };

    /// <summary>
    /// How many of the live S-158:98 checks this pack and
    /// <see cref="S158Part98ExchangeSetRules"/> implement together.
    /// </summary>
    public static ValidationCatalogueCoverage CheckCoverage => LazyCheckCoverage.Value;

    private static readonly Lazy<ValidationCatalogueCoverage> LazyCheckCoverage = new(() => new(
        S158Part98Checks.Standard,
        S158Part98Checks.Edition,
        nameof(S158Part98Rules),
        S158Part98Checks.All.Select(c => (c.CheckId, c.Severity)),
        Default.Rules.Select(r => r.SourceCheck)
            .Concat(S158Part98ExchangeSetRules.Default.Rules.Select(r => r.SourceCheck))
            .OfType<ValidationCheckReference>().Select(c => c.CheckId)));

    /// <summary>
    /// Returns <paramref name="report"/> without the findings that
    /// <paramref name="datasetReport"/>, the reports of the same datasets' own
    /// rule packs, already has: an S-104 or S-111 grid outside ±180° or ±90°
    /// (<c>98_4001</c>) that <see cref="S158Part100Hdf5Rules"/> reports for the
    /// same feature instance as a bounding box (<c>100_0224</c>) or grid points
    /// (<c>100_0227</c>, <c>100_0231</c>) out of range.
    /// </summary>
    /// <param name="report">The report of the rules here.</param>
    /// <param name="datasetReport">The reports on the datasets, whose findings name their dataset by the id it has in the set.</param>
    public static ValidationReport WithoutRepeats(ValidationReport report, ValidationReport datasetReport)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(datasetReport);

        var reported = datasetReport.Findings.Select(f => (f.RuleId, f.DatasetId, f.RelatedFeatureId)).ToHashSet();
        var kept = report.Findings.Where(f => !IsRepeat(f)).ToList();
        if (kept.Count == report.Findings.Count)
        {
            return report;
        }

        var emitting = kept.Select(f => f.RuleId).ToHashSet(StringComparer.Ordinal);
        return report with
        {
            Findings = kept,
            RulesWithFindings = emitting.Count,
            Rules = [.. report.Rules.Where(r => emitting.Contains(r.RuleId))],
        };

        // 100_0227 and 100_0231 also report grids that don't fit their
        // bounding box, which isn't a repeat when only the cells' edges are outside.
        bool IsRepeat(ValidationFinding f) =>
            f.RuleId == GridWithinWorld.RuleId
            && (Has(f, "100_0224") || (f.Attribute == GridPoints && (Has(f, "100_0227") || Has(f, "100_0231"))));

        bool Has(ValidationFinding f, string checkId) =>
            reported.Contains((S158Part100Checks.Get(checkId).RuleId, f.DatasetId, f.RelatedFeatureId));
    }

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
                foreach (var unread in set.Unread.Where(u => WouldRead(check, u, set)))
                {
                    context.ReportNotChecked(new ValidationNotChecked
                    {
                        RuleId = check.RuleId,
                        Reason = $"The dataset couldn't be checked, because {unread.Reason}.",
                        DatasetIds = [unread.Id],
                    });
                }

                body(run);
                return run.Findings;
            })
            .Build();
    }

    /// <summary>Whether a check would have read a dataset, had it been readable: the check covers its product, and there's something to compare it with.</summary>
    private static bool WouldRead(S158Part98Check check, UnreadInteroperabilityDataset unread, InteroperabilityDatasetSet set)
    {
        // The overlap of S-124 and S-129 datasets is allowed, so 98_3003 reads S-101 only.
        if (check.CheckId == "98_3003" && unread.Product != "S-101")
        {
            return false;
        }

        var others = set.Datasets.Select(d => d.Dataset.Spec.Name).Concat(set.Unread.Where(u => u != unread).Select(u => u.Product)).ToList();
        if (check.AppliesToAllProducts)
        {
            return others.Count > 0;
        }

        return check.Products.Contains(unread.Product, StringComparer.Ordinal) && check.Input switch
        {
            S158Part98Input.DatasetsOfOneProduct => others.Contains(unread.Product, StringComparer.Ordinal),
            // Against ENCs: 98_7007 too, whatever its input says.
            _ when check.Products.Contains("S-101", StringComparer.Ordinal) => unread.Product == "S-101"
                ? others.Any(o => o != "S-101" && check.Products.Contains(o, StringComparer.Ordinal))
                : others.Contains("S-101", StringComparer.Ordinal),
            _ => true,
        };
    }

    /// <summary>One rule's pass over the set: what it reads, and what it reports.</summary>
    private sealed class Run(S158Part98Check check, InteroperabilityIndex index, ValidationContext context)
    {
        public InteroperabilityIndex Index { get; } = index;

        public List<ValidationFinding> Findings { get; } = [];

        public void Report(
            IndexedDataset subject, IndexedDataset? other, ValidationMessage message, GeoExtent? where = null,
            string? feature = null, string? otherFeature = null, string? featureType = null, string? attribute = null) =>
            Findings.Add(ValidationFinding.Create(check.RuleId, check.Severity, message) with
            {
                DatasetId = subject.Id,
                RelatedFeatureId = feature,
                RelatedDatasets = other is null ? [] : [new ValidationDatasetReference(other.Id, otherFeature)],
                BoundingBox = where?.ToBoundingBox(),
                FeatureType = featureType,
                Attribute = attribute,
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

    // The datum of a dataset with values to compare is a defined code; any other keeps the library's English label.
    private static ValidationMessage Datum(int? code) => code is { } known && VerticalDatums.GetText(known) is { } name
        ? (ValidationMessage)$"{name} ({known})"
        : ValidationMessage.Literal(string.Create(CultureInfo.InvariantCulture, $"{VerticalDatums.GetLabel(code)} ({code})"));

    private static ValidationMessage Number(CellTally tally) => Number(tally.Samples, tally.Count);

    private static ValidationMessage Number(CoverageSamples samples, int count) => (samples, count) switch
    {
        (GridSamples, 1) => (ValidationMessage)$"1 cell",
        (GridSamples, _) => $"{count} cells",
        (_, 1) => $"1 station",
        _ => $"{count} stations",
    };

    private static GeoExtent? Union(IEnumerable<GeoExtent?> boxes) =>
        boxes.OfType<GeoExtent>().ToList() is { Count: > 0 } known ? known.Aggregate((a, b) => a.Union(b)) : null;
}
