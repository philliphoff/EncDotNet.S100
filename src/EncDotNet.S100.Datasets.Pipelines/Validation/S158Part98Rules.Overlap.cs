using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Features;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Validation;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Utilities;
using NtsGeometry = NetTopologySuite.Geometries.Geometry;

namespace EncDotNet.S100.Datasets.Pipelines.Validation;

public static partial class S158Part98Rules
{
    /// <summary>
    /// S-158:98 <c>98_1001</c>: datasets that overlap have horizontal CRSs on
    /// one datum. WGS 84, its UTM and UPS zones and its Mercator projections
    /// are compatible with each other.
    /// </summary>
    public static IValidationRule<InteroperabilityDatasetSet> CompatibleHorizontalCrs { get; } = Rule(
        "98_1001", "Overlapping datasets have horizontal reference systems on the same datum",
        run =>
        {
            // S-57 cells aren't ENCs here (design note §9, decision 6), and
            // weather and other products aren't S-100 data.
            var all = run.Index.Datasets.Where(d => d.Product.StartsWith("S-", StringComparison.Ordinal) && d.Product != "S-57").ToList();
            if (all.Count < 2)
            {
                return;
            }

            var unknown = all.Where(d => d.HorizontalCrs is null && all.Any(o => o != d && o.Extent.Meets(d.Extent))).ToArray();
            if (unknown.Length > 0)
            {
                run.NotChecked("The horizontal CRS isn't known, because the reader for the product doesn't keep it.", unknown);
            }

            for (var i = 0; i < all.Count; i++)
            {
                for (var j = i + 1; j < all.Count; j++)
                {
                    if (all[i].HorizontalCrs is { } a && all[j].HorizontalCrs is { } b
                        && HorizontalDatumOf(a) != HorizontalDatumOf(b) && all[i].Overlaps(all[j]))
                    {
                        // A grid is the one to look at against an ENC, which is always on WGS 84.
                        var (subject, other) = all[i].Enc is not null ? (all[j], all[i])
                            : all[j].Enc is not null ? (all[i], all[j])
                            : Order(all[i], all[j]);
                        run.Report(subject, other,
                            $"{subject.Id} is in EPSG:{subject.HorizontalCrs}, which isn't on the same datum as EPSG:{other.HorizontalCrs} of {other.Id}, which it overlaps.");
                    }
                }
            }
        });

    /// <summary>
    /// S-158:98 <c>98_2001</c>: an S-104 dataset's <c>dataDynamicity</c> is one
    /// that suits water level adjustment.
    /// </summary>
    public static IValidationRule<InteroperabilityDatasetSet> WaterLevelDynamicity { get; } = Rule(
        "98_2001", "Water levels are predictions that suit water level adjustment",
        run =>
        {
            foreach (var dataset in run.Index.OfProducts("S-104"))
            {
                foreach (var code in dataset.DataDynamicities)
                {
                    if (code is not { } dynamicity)
                    {
                        run.NotChecked("The dataset doesn't give its dataDynamicity.", dataset);
                    }
                    else if (!S158Part98LinkedTables.WaterLevelAdjustmentDynamicities.ContainsKey(dynamicity))
                    {
                        var suited = string.Join(", ", S158Part98LinkedTables.WaterLevelAdjustmentDynamicities.OrderBy(d => d.Key).Select(d => $"{d.Key} ({d.Value})"));
                        run.Report(dataset, null,
                            $"The water levels of {dataset.Id} have dataDynamicity {dynamicity}, which doesn't suit water level adjustment. Suitable values are {suited}.");
                    }
                }
            }
        });

    /// <summary>
    /// S-158:98 <c>98_3001</c>: two gridded datasets of one product don't
    /// overlap by more than a cell of the coarser grid.
    /// </summary>
    /// <remarks>
    /// Applies to datasets for the same scales only: S-102 with the same
    /// maximum display scale (S-102 Ed 3.0.0 §4.6), S-104 and S-111 with
    /// overlapping scale ranges, or with none. S-104 and S-111 datasets are
    /// compared only when their first and last times are both the same, because
    /// successive forecasts may overlap.
    /// </remarks>
    public static IValidationRule<InteroperabilityDatasetSet> GridOverlap { get; } = Rule(
        "98_3001", "Gridded datasets of one product overlap by no more than a cell",
        run =>
        {
            foreach (var product in new[] { "S-102", "S-104", "S-111" })
            {
                var datasets = run.Placed(d => run.Index.OfProducts(product).Any(o => o != d), product);
                for (var i = 0; i < datasets.Count; i++)
                {
                    for (var j = i + 1; j < datasets.Count; j++)
                    {
                        var (subject, other) = Order(datasets[i], datasets[j]);
                        var sameScales = product == "S-102" ? HaveSameMaximumScale(subject, other) : HaveOverlappingScales(subject, other);
                        if (sameScales == false || subject.Period != other.Period)
                        {
                            continue;
                        }

                        var overlaps = (from a in subject.Grids from b in other.Grids select GridSamples.OverlapOf(a, b)).OfType<CellTally>().ToList();
                        if (overlaps.Count == 0)
                        {
                            continue;
                        }

                        if (sameScales is null)
                        {
                            run.NotChecked("The datasets overlap, but a maximum display scale isn't known. It comes from the dataset's exchange catalogue entry.", subject, other);
                            continue;
                        }

                        run.Report(subject, other,
                            $"{subject.Id} and {other.Id} both have data in {overlaps.Sum(o => o.Count)} cells of the coarser grid. {product} datasets for the same scales may overlap by one cell at most.",
                            Union(overlaps.Select(o => o.Extent)));
                    }
                }
            }
        });

    /// <summary>
    /// S-158:98 <c>98_3003</c>: S-101 cells with overlapping scale ranges
    /// don't overlap by more than 5 m.
    /// </summary>
    /// <remarks>
    /// The check also names S-124 and S-129, but both specifications allow any
    /// overlap (S-124 Ed 2.0.0 §8.10, S-129 Ed 2.0.0 §17.9). The scale range
    /// runs from the optimum display scale to the minimum (S-101 Ed 2.0.0 §4.5.3, §4.6).
    /// </remarks>
    public static IValidationRule<InteroperabilityDatasetSet> EncOverlap { get; } = Rule(
        "98_3003", "S-101 cells for the same scales overlap by no more than 5 m",
        run =>
        {
            var encs = run.Index.Encs;
            for (var i = 0; i < encs.Count; i++)
            {
                for (var j = i + 1; j < encs.Count; j++)
                {
                    if (!encs[i].Extent.Meets(encs[j].Extent) || WideOverlap(encs[i], encs[j]) is not var (box, squareMetres))
                    {
                        continue;
                    }

                    var (subject, other) = Order(encs[i].Owner, encs[j].Owner);
                    run.Report(subject, other,
                        $"The data coverages of {subject.Id} and {other.Id} share {squareMetres / 1e6:0.######} km² where their display scale ranges overlap. An overlap can be {S158Part98LinkedTables.DefaultVectorOverlapMetres} m wide at most.",
                        box,
                        featureType: "DataCoverage");
                }
            }
        });

    /// <summary>
    /// S-158:98 <c>98_4001</c>: an S-104 or S-111 grid's cells don't cross
    /// the 180° meridian or go past a pole.
    /// </summary>
    /// <remarks>
    /// The checks of a file (<see cref="S158Part100Hdf5Rules"/>) report a grid
    /// whose points are out of range too, but not one where only the edges of
    /// its cells are, and they don't run on the grids of an exchange set.
    /// <see cref="WithoutRepeats"/> drops what both report. Grids in a projected CRS aren't checked, because
    /// their coordinates aren't degrees.
    /// </remarks>
    public static IValidationRule<InteroperabilityDatasetSet> GridWithinWorld { get; } = Rule(
        "98_4001", "A water level or surface current grid stays within ±180° longitude and ±90° latitude",
        run =>
        {
            const double tolerance = 1e-6;
            foreach (var dataset in run.Index.OfProducts("S-104", "S-111"))
            {
                foreach (var grid in dataset.Grids.Where(g => g.Grid.IsGeographic))
                {
                    var e = grid.Grid.CellExtent;
                    double halfRow = grid.Grid.SpacingY / 2, halfColumn = grid.Grid.SpacingX / 2;
                    var pointsOutside = e.WestLongitude + halfColumn < -180 || e.EastLongitude - halfColumn > 180
                        || e.SouthLatitude + halfRow < -90 || e.NorthLatitude - halfRow > 90;
                    var problems = new List<ValidationMessage>();
                    if (e.WestLongitude < -180 - tolerance || e.EastLongitude > 180 + tolerance)
                    {
                        problems.Add($"longitudes {e.WestLongitude:0.######}° to {e.EastLongitude:0.######}°");
                    }

                    if (e.SouthLatitude < -90 - tolerance || e.NorthLatitude > 90 + tolerance)
                    {
                        problems.Add($"latitudes {e.SouthLatitude:0.######}° to {e.NorthLatitude:0.######}°");
                    }

                    if (problems.Count > 0)
                    {
                        run.Report(dataset, null,
                            problems is [var longitudes, var latitudes]
                                ? (ValidationMessage)$"The grid cells of {dataset.Id} cover {longitudes} and {latitudes}. A grid can't cross the 180° meridian or go past a pole."
                                : $"The grid cells of {dataset.Id} cover {problems[0]}. A grid can't cross the 180° meridian or go past a pole.",
                            feature: grid.Path,
                            attribute: pointsOutside ? GridPoints : null);
                    }
                }
            }
        });

    /// <summary>
    /// The datum of a horizontal CRS, as the EPSG code of its geographic CRS.
    /// A code it doesn't know is its own datum.
    /// </summary>
    private static int HorizontalDatumOf(int epsg) => epsg switch
    {
        4326 or 4979 or 3857 or 3395 or 5041 or 5042 or 3995 or 3031 => 4326,
        (>= 32601 and <= 32660) or (>= 32701 and <= 32760) => 4326,
        4269 or (>= 26901 and <= 26923) => 4269,
        4258 or (>= 25828 and <= 25838) => 4258,
        _ => epsg,
    };

    /// <summary>Whether two S-102 datasets have a maximum display scale in common, or <see langword="null"/> when one has none.</summary>
    private static bool? HaveSameMaximumScale(IndexedDataset a, IndexedDataset b)
    {
        var (x, y) = (Scales(a), Scales(b));
        return x.Count == 0 || y.Count == 0 ? null : x.Overlaps(y);

        static HashSet<int> Scales(IndexedDataset d) => [.. d.Source.Metadata?.DataCoverages.Select(c => c.MaximumDisplayScale).OfType<int>() ?? []];
    }

    /// <summary>Whether two datasets' scale ranges overlap. They count as overlapping when either has none.</summary>
    private static bool? HaveOverlappingScales(IndexedDataset a, IndexedDataset b)
    {
        var (x, y) = (Ranges(a), Ranges(b));
        return x.Count == 0 || y.Count == 0 || x.Any(r => y.Any(r.Overlaps));

        static List<ScaleRange> Ranges(IndexedDataset d) =>
        [
            .. d.Source.Metadata?.DataCoverages
                .Where(c => c.MinimumDisplayScale is not null || c.OptimumDisplayScale is not null || c.MaximumDisplayScale is not null)
                .Select(c => ScaleRange.Of(c.MinimumDisplayScale, c.OptimumDisplayScale, c.MaximumDisplayScale)) ?? [],
        ];
    }

    /// <summary>
    /// The area where two cells' coverages for the same scales overlap by more
    /// than 5 m: what is left after taking 2.5 m off each side.
    /// </summary>
    private static (GeoExtent Box, double SquareMetres)? WideOverlap(EncCell a, EncCell b)
    {
        // A plane in metres around the middle of the first cell is exact enough
        // for a width of metres: both areas are distorted alike.
        var latitude = (Math.Max(a.Extent.South, b.Extent.South) + Math.Min(a.Extent.North, b.Extent.North)) / 2;
        var longitude = (a.Extent.West + a.Extent.East) / 2;
        var (north, east) = Wgs84Geodesy.MetresPerDegree(latitude);

        NtsGeometry? shared = null;
        foreach (var (x, y) in from x in a.Coverages from y in b.Coverages where x.Scales.Overlaps(y.Scales) select (x, y))
        {
            var overlap = ToPlane(x.Surfaces).Intersection(ToPlane(y.Surfaces));
            shared = shared is null ? overlap : shared.Union(overlap);
        }

        if (shared is null || shared.IsEmpty)
        {
            return null;
        }

        var wide = shared.Buffer(-S158Part98LinkedTables.DefaultVectorOverlapMetres / 2);
        if (wide.IsEmpty)
        {
            return null;
        }

        var box = wide.EnvelopeInternal;
        return (
            new GeoExtent(latitude + (box.MinY / north), longitude + (box.MinX / east), latitude + (box.MaxY / north), longitude + (box.MaxX / east)),
            shared.Area);

        NtsGeometry ToPlane(IReadOnlyList<SurfacePart> surfaces)
        {
            var polygons = surfaces.Where(s => s.ExteriorRing.Count >= 3)
                .Select(s => (NtsGeometry)new Polygon(ToRing(s.ExteriorRing), [.. s.InteriorRings.Where(r => r.Count >= 3).Select(ToRing)]))
                .Select(g => g.IsValid ? g : GeometryFixer.Fix(g))
                .ToArray();
            return NetTopologySuite.Operation.Union.UnaryUnionOp.Union(polygons) ?? Polygon.Empty;
        }

        LinearRing ToRing(IReadOnlyList<GeoPosition> ring)
        {
            var points = ring.Select(p => new Coordinate((PassageGrid.WrapNear(p.Longitude, longitude) - longitude) * east, (p.Latitude - latitude) * north)).ToList();
            if (!points[0].Equals2D(points[^1]))
            {
                points.Add(points[0].Copy());
            }

            return new LinearRing([.. points]);
        }
    }
}
