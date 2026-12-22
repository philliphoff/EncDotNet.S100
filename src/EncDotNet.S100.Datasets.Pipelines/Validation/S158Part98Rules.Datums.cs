using EncDotNet.S100.DataModel;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.Pipelines.Validation;

public static partial class S158Part98Rules
{
    /// <summary>
    /// S-158:98 <c>98_7001</c>: an S-102 or S-104 dataset with one vertical
    /// datum has the sounding datum of every S-101 cell under its values.
    /// </summary>
    public static IValidationRule<InteroperabilityDatasetSet> SingleVerticalDatum { get; } = Rule(
        "98_7001", "The vertical datum of an S-102 or S-104 dataset is the ENC's sounding datum",
        run =>
        {
            foreach (var (dataset, enc) in run.OverEncs("S-102", "S-104").Where(p => p.Dataset.VerticalDatums.Count == 1))
            {
                CompareDatums(run, dataset, dataset.Samples, dataset.VerticalDatums[0], enc, feature: null);
            }
        });

    /// <summary>Reports where a cell's sounding datum differs from the datum of the values above it.</summary>
    private static void CompareDatums(
        Run run, IndexedDataset dataset, IReadOnlyList<CoverageSamples> samples, int? datum, EncCell enc, string? feature)
    {
        var over = samples.Where(s => s.HasValueIn(enc)).ToList();
        if (over.Count == 0)
        {
            return;
        }

        var name = feature is null ? dataset.Id : $"{feature} of {dataset.Id}";
        if (WhyNotComparable(datum, enc) is { } reason)
        {
            run.NotChecked(reason, dataset, enc.Owner);
            return;
        }

        // By the ENC's datum: an area of each, usually one.
        var mismatches = new List<(int Code, CellTally Tally, string Area)>();
        foreach (var part in over)
        {
            var covered = part.CoveredBy(enc);
            foreach (var group in enc.SoundingDatums.Where(d => d.Code != datum).GroupBy(d => d.Code))
            {
                var tally = new CellTally(part);
                foreach (var (from, to) in group.SelectMany(g => EncCell.SurfacesOf(g.Area)).SelectMany(part.Within))
                {
                    for (var i = from; i <= to; i++)
                    {
                        if (covered[i] && part.HasValue(i) && (feature is null || part is not GridSamples grid || grid.IsInsideDomainMargin(i)))
                        {
                            tally.Add(i);
                        }
                    }
                }

                if (tally.Count > 0)
                {
                    mismatches.Add((group.Key, tally, group.First().Area.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                }
            }
        }

        if (mismatches.Count > 0)
        {
            var differences = mismatches.GroupBy(m => m.Code).Select(g =>
                $"{Datum(g.Key)} under {g.Sum(m => m.Tally.Count)} of its {g.First().Tally.Samples.Noun}s");
            run.Report(dataset, enc.Owner,
                $"The vertical datum of {name} is {Datum(datum)}, but the sounding datum of {enc.Id} is {string.Join(" and ", differences)}.",
                Union(mismatches.Select(m => m.Tally.Extent)),
                feature,
                mismatches[0].Area,
                SoundingDatumResolver.FeatureType);
        }
    }

    /// <summary>Why a dataset's depths can't be compared with an ENC's, or <see langword="null"/> when both datums are known.</summary>
    private static string? WhyNotComparable(int? datum, EncCell enc) =>
        datum is not { } code ? "The dataset doesn't declare a vertical datum."
        : !VerticalDatums.TryGetLabel(code, out _) ? $"The dataset's vertical datum, {code}, isn't an S-100 vertical datum code."
        : enc.SoundingDatums.Count == 0 ? "The ENC has no SoundingDatum feature that gives a datum."
        : null;
}
