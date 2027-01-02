using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.Pipelines.Validation;

public static partial class S158Part98Rules
{
    /// <summary>
    /// How much shoaler than the ENC an S-102 depth can be, in metres: half
    /// the resolution of S-102 depths, which are 32-bit floats of 0.01 m
    /// (S-102 Ed 3.0.0 §4.4.2.1).
    /// </summary>
    private const double DepthTolerance = 0.005;

    /// <summary>The skin-of-the-earth areas that have no depth range (S-101 Ed 2.0.0 §4.3.2.1.1).</summary>
    private static readonly string[] AreasWithoutDepths = ["LandArea", "UnsurveyedArea"];

    /// <summary>
    /// S-158:98 <c>98_7003</c>: S-102 depths aren't inside a land area or an
    /// unsurveyed area of the largest-scale S-101 cell.
    /// </summary>
    /// <remarks>
    /// Those are the skin-of-the-earth areas besides depth and dredged areas.
    /// Cells that the area's boundary passes through aren't inside it.
    /// </remarks>
    public static IValidationRule<InteroperabilityDatasetSet> DepthsOutsideDepthAreas { get; } = Rule(
        "98_7003", "S-102 depths are in depth areas or dredged areas of the largest-scale ENC",
        run =>
        {
            foreach (var (dataset, enc) in run.OverEncs("S-102"))
            {
                var tallies = new List<(string Type, CellTally Tally, string Feature)>();
                foreach (var grid in dataset.Grids)
                {
                    var finest = run.Index.FinestEncs(grid);
                    var ordinal = OrdinalOf(run, enc);
                    foreach (var type in AreasWithoutDepths)
                    {
                        var tally = new CellTally(grid);
                        string? feature = null;
                        foreach (var area in enc.Features(type))
                        {
                            foreach (var surface in EncCell.SurfacesOf(area))
                            {
                                var boundary = grid.BoundaryOf(surface);
                                foreach (var (from, to) in grid.Within(surface))
                                {
                                    for (var i = from; i <= to; i++)
                                    {
                                        if (finest[i] == ordinal && !boundary.Contains(i) && grid.HasValue(i))
                                        {
                                            tally.Add(i);
                                            feature ??= IdOf(area);
                                        }
                                    }
                                }
                            }
                        }

                        if (feature is not null)
                        {
                            tallies.Add((type, tally, feature));
                        }
                    }
                }

                if (tallies.Count > 0)
                {
                    var areas = tallies.GroupBy(t => t.Type).Select(g => (ValidationMessage)$"{g.Sum(t => t.Tally.Count)} in {g.Key}");
                    run.Report(dataset, enc.Owner,
                        $"{dataset.Id} has depths where {enc.Id}, the largest-scale ENC there, has no depth area or dredged area. Cells: {ValidationMessage.Join(", ", areas)}.",
                        Union(tallies.Select(t => t.Tally.Extent)),
                        otherFeature: tallies[0].Feature,
                        featureType: tallies[0].Type);
                }
            }
        });

    /// <summary>
    /// S-158:98 <c>98_7004</c>: S-102 depths aren't shoaler than the ENC's
    /// minimum depth of the area they're in, or than its soundings.
    /// </summary>
    /// <remarks>
    /// Compared only where the S-102 vertical datum is the ENC's sounding
    /// datum. <see cref="SingleVerticalDatum"/> and
    /// <see cref="InstanceVerticalDatums"/> report the rest.
    /// </remarks>
    public static IValidationRule<InteroperabilityDatasetSet> DepthsShoalerThanEnc { get; } = Rule(
        "98_7004", "S-102 depths aren't shoaler than the ENC's depths",
        run =>
        {
            foreach (var (dataset, enc) in run.OverEncs("S-102"))
            {
                var tallies = new List<CellTally>();
                foreach (var grid in dataset.Grids.Where(g => g.HasValueIn(enc)))
                {
                    if (WhyNotComparable(grid.VerticalDatum, enc) is { } reason)
                    {
                        run.NotChecked(reason, dataset, enc.Owner);
                        continue;
                    }

                    if (CompareDepths(grid, enc) is { Count: > 0 } tally)
                    {
                        tallies.Add(tally);
                    }
                }

                if (tallies.MaxBy(t => t.Worst) is { } worst)
                {
                    run.Report(dataset, enc.Owner,
                        $"{tallies.Sum(t => t.Count)} cells of {dataset.Id} are shoaler than {enc.Id} shows, by up to {worst.Worst:0.##} m.",
                        Union(tallies.Select(t => t.Extent)),
                        otherFeature: worst.WorstFeature);
                }
            }
        });

    /// <summary>
    /// S-158:98 <c>98_7005</c>: S-111 speeds aren't above the
    /// <c>speedMaximum</c> of the ENC's tidal stream (flood/ebb) features.
    /// </summary>
    /// <remarks>Compares the largest speed at any time. Both are in knots.</remarks>
    public static IValidationRule<InteroperabilityDatasetSet> SpeedsAboveEnc { get; } = Rule(
        "98_7005", "Surface current speeds aren't above the ENC's tidal stream maximum",
        run =>
        {
            foreach (var (dataset, enc) in run.OverEncs("S-111"))
            {
                var tallies = new List<CellTally>();
                foreach (var samples in dataset.Samples)
                {
                    var tally = new CellTally(samples);
                    foreach (var stream in enc.Features("TidalStreamFloodEbb"))
                    {
                        if (EncCell.Number(stream, "speedMaximum") is not { } maximum)
                        {
                            continue;
                        }

                        foreach (var i in IndexesOf(samples, stream))
                        {
                            // Speeds are written to 0.01 kn (S-111 Ed 2.0.0 Table 10-3).
                            if (samples[i] > maximum + 0.005)
                            {
                                tally.Add(i, samples[i] - maximum, IdOf(stream));
                            }
                        }
                    }

                    if (tally.Count > 0)
                    {
                        tallies.Add(tally);
                    }
                }

                if (tallies.MaxBy(t => t.Worst) is { } worst)
                {
                    run.Report(dataset, enc.Owner,
                        worst.Samples is GridSamples
                            ? (ValidationMessage)$"{tallies.Sum(t => t.Count)} cells of {dataset.Id} have a speed above the speedMaximum of a tidal stream in {enc.Id}, by up to {worst.Worst:0.##} kn."
                            : $"{tallies.Sum(t => t.Count)} stations of {dataset.Id} have a speed above the speedMaximum of a tidal stream in {enc.Id}, by up to {worst.Worst:0.##} kn.",
                        Union(tallies.Select(t => t.Extent)),
                        otherFeature: worst.WorstFeature,
                        featureType: "TidalStreamFloodEbb");
                }
            }
        });

    /// <summary>
    /// S-158:98 <c>98_7007</c>: S-102 and S-104 cells without a value are over
    /// a land area or an unsurveyed area of the largest-scale S-101 cell.
    /// </summary>
    /// <remarks>
    /// A cell that only touches such an area passes. In a dataset with several
    /// vertical datums, a cell is empty when no feature instance has a value there.
    /// </remarks>
    public static IValidationRule<InteroperabilityDatasetSet> GapsInBathymetry { get; } = Rule(
        "98_7007", "S-102 and S-104 cells without a value are over land or unsurveyed areas of the largest-scale ENC",
        run =>
        {
            foreach (var (dataset, enc) in run.OverEncs("S-102", "S-104"))
            {
                var ordinal = OrdinalOf(run, enc);
                var tallies = new List<CellTally>();
                foreach (var grid in dataset.Grids)
                {
                    var finest = run.Index.FinestEncs(grid);
                    var others = dataset.Grids.Where(g => g != grid).ToList();
                    bool[]? allowed = null;
                    var tally = new CellTally(grid);
                    for (var i = 0; i < grid.Count; i++)
                    {
                        if (finest[i] != ordinal || grid.HasValue(i) || !grid.IsInDomain(i))
                        {
                            continue;
                        }

                        allowed ??= AreasWithoutDepth(grid, enc);
                        if (!allowed[i] && !others.Exists(o => o.At(grid.PositionOf(i)) is { } index && o.HasValue(index)))
                        {
                            tally.Add(i);
                        }
                    }

                    if (tally.Count > 0)
                    {
                        tallies.Add(tally);
                    }
                }

                if (tallies.Count > 0)
                {
                    run.Report(dataset, enc.Owner,
                        $"{tallies.Sum(t => t.Count)} cells of {dataset.Id} have no value although {enc.Id}, the largest-scale ENC there, has no land area or unsurveyed area under them.",
                        Union(tallies.Select(t => t.Extent)));
                }
            }

            static bool[] AreasWithoutDepth(GridSamples grid, EncCell enc)
            {
                var surfaces = enc.Features(AreasWithoutDepths).SelectMany(EncCell.SurfacesOf).ToList();
                var mask = grid.Mask(surfaces);
                foreach (var surface in surfaces)
                {
                    foreach (var i in grid.BoundaryOf(surface))
                    {
                        mask[i] = true;
                    }
                }

                return mask;
            }
        });

    private static CellTally CompareDepths(GridSamples grid, EncCell enc)
    {
        var sameDatum = grid.Mask(enc.SoundingDatums.Where(d => d.Code == grid.VerticalDatum).SelectMany(d => EncCell.SurfacesOf(d.Area)));
        var covered = grid.CoveredBy(enc);
        var tally = new CellTally(grid);
        foreach (var area in enc.Features("DepthArea", "DredgedArea", "SweptArea"))
        {
            if (EncCell.Number(area, "depthRangeMinimumValue") is { } minimum)
            {
                foreach (var i in IndexesOf(grid, area))
                {
                    Compare(i, minimum, IdOf(area));
                }
            }
        }

        foreach (var sounding in enc.Soundings)
        {
            if (grid.At(new GeoPosition(sounding.Lat, sounding.Lon)) is { } i)
            {
                Compare(i, sounding.Depth, sounding.FeatureId);
            }
        }

        foreach (var danger in enc.AllFeatures)
        {
            if (EncCell.Number(danger, "valueOfSounding") is { } depth)
            {
                foreach (var i in IndexesOf(grid, danger))
                {
                    Compare(i, depth, IdOf(danger));
                }
            }
        }

        return tally;

        void Compare(int index, double charted, string feature)
        {
            if (sameDatum[index] && covered[index] && grid.HasValue(index) && charted - grid[index] is var excess && excess > DepthTolerance)
            {
                tally.Add(index, excess, feature);
            }
        }
    }

    /// <summary>The samples a feature is at: those inside a surface, or those whose cell a point or a line's vertex is in.</summary>
    private static IEnumerable<int> IndexesOf(CoverageSamples samples, Feature feature) =>
        feature.GeometryType == GeometryType.Surface
            ? EncCell.SurfacesOf(feature).SelectMany(samples.Within).SelectMany(r => Enumerable.Range(r.From, r.To - r.From + 1))
            : feature.Coordinates.Select(samples.At).OfType<int>().Distinct();

    private static int OrdinalOf(Run run, EncCell enc)
    {
        for (var i = 0; i < run.Index.Encs.Count; i++)
        {
            if (run.Index.Encs[i] == enc)
            {
                return i;
            }
        }

        return -1;
    }

    private static string IdOf(Feature feature) => feature.Id.ToString(CultureInfo.InvariantCulture);
}
