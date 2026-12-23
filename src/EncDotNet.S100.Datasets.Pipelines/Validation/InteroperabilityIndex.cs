using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Datasets.Pipelines.Validation;

/// <summary>
/// What the S-158:98 rules know about an <see cref="InteroperabilityDatasetSet"/>:
/// its ENC cells, its gridded and station data, and which cell is the finest
/// at a place.
/// </summary>
internal sealed class InteroperabilityIndex
{
    private readonly Dictionary<GridSamples, int[]> _finest = [];

    public InteroperabilityIndex(IReadOnlyList<InteroperabilityDataset> datasets, ICrsTransformFactory? transforms)
    {
        // Ids order the datasets, so the findings don't depend on load order.
        Datasets = [.. datasets.Select(d => new IndexedDataset(d, transforms)).OrderBy(d => d.Id, StringComparer.Ordinal)];
        Encs = [.. Datasets.Select(d => d.Enc).OfType<EncCell>()];
    }

    /// <summary>Every dataset, by id.</summary>
    public IReadOnlyList<IndexedDataset> Datasets { get; }

    /// <summary>The S-101 cells. S-57 cells aren't included (design note §9, decision 6).</summary>
    public IReadOnlyList<EncCell> Encs { get; }

    /// <summary>The datasets of some products that have values.</summary>
    /// <param name="products">The products, e.g. <c>S-102</c>.</param>
    public IEnumerable<IndexedDataset> OfProducts(params string[] products) =>
        Datasets.Where(d => products.Contains(d.Product, StringComparer.Ordinal));

    /// <summary>
    /// The index in <see cref="Encs"/> of the largest-scale cell at each
    /// point of a grid, or −1 where no cell covers it.
    /// </summary>
    public int[] FinestEncs(GridSamples grid)
    {
        if (_finest.TryGetValue(grid, out var known))
        {
            return known;
        }

        var finest = new int[grid.Count];
        Array.Fill(finest, -1);
        foreach (var (cell, ordinal) in Encs.Select((cell, ordinal) => (cell, ordinal))
            .Where(c => c.cell.Extent.Meets(grid.Extent))
            .OrderBy(c => c.cell.Rank, Comparer<CellRank?>.Create(CellScaleRanking.Compare)))
        {
            foreach (var surface in cell.CoverageSurfaces)
            {
                foreach (var (from, to) in grid.Within(surface))
                {
                    for (var i = from; i <= to; i++)
                    {
                        if (finest[i] < 0)
                        {
                            finest[i] = ordinal;
                        }
                    }
                }
            }
        }

        return _finest[grid] = finest;
    }
}

/// <summary>One dataset of the set, with the parts of it that the rules compare.</summary>
internal sealed class IndexedDataset
{
    public IndexedDataset(InteroperabilityDataset source, ICrsTransformFactory? transforms)
    {
        Source = source;
        Id = source.Dataset.Id.Value;
        Product = source.Dataset.Spec.Name;
        switch (source.Dataset.Data)
        {
            case S101DatasetData data when Product == "S-101":
                Enc = new EncCell(this, data);
                IssueDate = data.Dataset.Document.Identification.DatasetReferenceDate;
                HorizontalCrs = 4326; // S-101 Ed 2.0.0 §5.2
                break;
            case S102CoverageData { Source.Dataset: var s102 }:
                IssueDate = s102.IssueDate;
                HorizontalCrs = s102.HorizontalCRS;
                VerticalDatums = Distinct(s102.Coverages.Select(s102.GetVerticalDatum));
                AddGrids(transforms, t => s102.Coverages.Select(c => GridSamples.Create(this, s102, c, t)));
                break;
            case S104CoverageData { Source.Dataset: var s104 }:
                IssueDate = s104.IssueDate;
                HorizontalCrs = s104.HorizontalCRS;
                VerticalDatums = Distinct(s104.Coverages.Select(s104.GetVerticalDatum));
                DataDynamicities = Distinct(s104.Coverages.Select(c => c.DataDynamicity ?? s104.DataDynamicity));
                Period = PeriodOf(s104.Coverages.Select(c => c.TimePoint));
                AddGrids(transforms, t => s104.Coverages.GroupBy(c => c.GroupPath).Select(g => GridSamples.Create(this, s104, [.. g], t)));
                break;
            case S104StationSeriesData { Dataset: var s104 }:
                IssueDate = s104.IssueDate;
                HorizontalCrs = s104.HorizontalCRS;
                VerticalDatums = [s104.VerticalDatum];
                DataDynamicities = [s104.DataDynamicity];
                Samples = [StationSamples.Create(this, s104)];
                break;
            case S111CoverageData { Source.Dataset: var s111 }:
                IssueDate = s111.IssueDate;
                HorizontalCrs = s111.HorizontalCRS;
                Period = PeriodOf(s111.Coverages.Select(c => c.TimePoint));
                AddGrids(transforms, t => s111.Coverages.GroupBy(c => c.GroupPath).Select(g => GridSamples.Create(this, s111, [.. g], t)));
                break;
            case S111StationSeriesData { Dataset: var s111 }:
                IssueDate = s111.IssueDate;
                HorizontalCrs = s111.HorizontalCRS;
                Samples = [StationSamples.Create(this, s111)];
                break;
        }

        IssueDate = source.Metadata?.IssueDate ?? IssueDate;
    }

    public InteroperabilityDataset Source { get; }

    public string Id { get; }

    /// <summary>The product, e.g. <c>S-102</c>.</summary>
    public string Product { get; }

    /// <summary>The ENC, when the dataset is an S-101 cell.</summary>
    public EncCell? Enc { get; }

    /// <summary>The gridded instances or the stations. Empty for a vector product.</summary>
    public IReadOnlyList<CoverageSamples> Samples { get; private set; } = [];

    /// <summary>The gridded instances.</summary>
    public IEnumerable<GridSamples> Grids => Samples.OfType<GridSamples>();

    /// <summary>Why the grid can't be placed on the map, or <see langword="null"/>.</summary>
    public string? GridProblem { get; private set; }

    /// <summary>The EPSG code of the horizontal CRS, or <see langword="null"/> when it isn't known.</summary>
    public int? HorizontalCrs { get; }

    /// <summary>The vertical datum codes of the instances, each once; <see langword="null"/> for one that declares none.</summary>
    public IReadOnlyList<int?> VerticalDatums { get; } = [];

    /// <summary>The <c>dataDynamicity</c> codes of the instances, each once.</summary>
    public IReadOnlyList<int?> DataDynamicities { get; } = [];

    /// <summary>The first and last times of a gridded S-104 or S-111 dataset.</summary>
    public (DateTime First, DateTime Last)? Period { get; }

    /// <summary>The issue date as the catalogue or else the file gives it.</summary>
    public string? IssueDate { get; }

    /// <summary>The bounds of the data, or of the dataset when it has none of its own here.</summary>
    public GeoExtent Extent => Enc?.Extent ?? _extent ?? GeoExtent.Of(Source.Dataset.Bounds);

    private GeoExtent? _extent;

    /// <summary>Whether the data of two datasets overlap. For products without a data area here, whether the bounds do.</summary>
    public bool Overlaps(IndexedDataset other)
    {
        if (!Extent.Meets(other.Extent))
        {
            return false;
        }

        return (this, other) switch
        {
            ({ Samples.Count: > 0 }, { Enc: { } enc }) => Samples.Any(s => s.HasValueIn(enc)),
            ({ Enc: { } enc }, { Samples.Count: > 0 }) => other.Samples.Any(s => s.HasValueIn(enc)),
            ({ Samples.Count: > 0 }, { Samples.Count: > 0 }) => Samples.Any(a => other.Samples.Any(b => a.HasValueWhere(b))),
            _ => true,
        };
    }

    private void AddGrids(ICrsTransformFactory? transforms, Func<ICrsTransformFactory?, IEnumerable<GridSamples>> create)
    {
        try
        {
            Samples = [.. create(transforms)];
            _extent = Samples.Select(s => s.Extent).Aggregate((a, b) => a.Union(b));
        }
        catch (Exception ex) when (ex is NotSupportedException or FormatException or OverflowException or ArgumentException or InvalidOperationException)
        {
            GridProblem = $"the grid of {Id} can't be placed on the map: {ex.Message}";
        }
    }

    private static List<int?> Distinct(IEnumerable<int?> codes) => [.. codes.Distinct()];

    private static (DateTime, DateTime)? PeriodOf(IEnumerable<DateTime> times)
    {
        var all = times.ToList();
        return all.Count == 0 ? null : (all.Min(), all.Max());
    }
}

/// <summary>
/// A box in WGS 84 whose east edge can be past 180°, so that it can cross
/// the antimeridian.
/// </summary>
internal readonly record struct GeoExtent(double South, double West, double North, double East)
{
    public static GeoExtent Of(BoundingBox box) => new(
        box.SouthLatitude, box.WestLongitude, box.NorthLatitude,
        box.EastLongitude < box.WestLongitude ? box.EastLongitude + 360 : box.EastLongitude);

    /// <summary>Whether two boxes share an area. Edges that touch don't count.</summary>
    public bool Meets(GeoExtent other)
    {
        if (South >= other.North || North <= other.South)
        {
            return false;
        }

        for (var shift = -360; shift <= 360; shift += 360)
        {
            if (West < other.East + shift && East > other.West + shift)
            {
                return true;
            }
        }

        return false;
    }

    public GeoExtent Union(GeoExtent other)
    {
        var shift = Navigation.PassageGrid.WrapNear(other.West, West) - other.West;
        return new(
            Math.Min(South, other.South), Math.Min(West, other.West + shift),
            Math.Max(North, other.North), Math.Max(East, other.East + shift));
    }

    public BoundingBox ToBoundingBox()
    {
        var shift = West >= 180 ? -360 : West < -180 ? 360 : 0;
        var (west, east) = (West + shift, East + shift);
        return new BoundingBox(South, west, North, east > 180 ? east - 360 : east);
    }
}
