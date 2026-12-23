using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Datasets.S102;
using EncDotNet.S100.Datasets.S104;
using EncDotNet.S100.Datasets.S111;
using EncDotNet.S100.Features;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Coverage;

namespace EncDotNet.S100.Datasets.Pipelines.Validation;

/// <summary>
/// The values of one feature instance of an S-102, S-104 or S-111 dataset,
/// by index. A value for several times is the largest.
/// </summary>
internal abstract class CoverageSamples
{
    private readonly Lazy<float[]> _values;

    protected CoverageSamples(IndexedDataset owner, string? path, int? verticalDatum, GeoExtent extent, Func<float[]> values)
    {
        Owner = owner;
        Path = path;
        VerticalDatum = verticalDatum;
        Extent = extent;
        _values = new Lazy<float[]>(values);
    }

    public IndexedDataset Owner { get; }

    /// <summary>The instance's HDF5 path, or <see langword="null"/>.</summary>
    public string? Path { get; }

    public int? VerticalDatum { get; }

    public GeoExtent Extent { get; }

    /// <summary>What one sample is called in a message: <c>cell</c> or <c>station</c>.</summary>
    public abstract string Noun { get; }

    public abstract int Count { get; }

    /// <summary>A sample's value, or NaN when it has none.</summary>
    public float this[int index] => _values.Value[index];

    public bool HasValue(int index) => !float.IsNaN(_values.Value[index]);

    /// <summary>The samples inside a surface, as ranges of indexes.</summary>
    public abstract IEnumerable<(int From, int To)> Within(SurfacePart surface);

    /// <summary>The sample whose cell a position is in, or <see langword="null"/>.</summary>
    public abstract int? At(GeoPosition position);

    public abstract GeoPosition PositionOf(int index);

    /// <summary>The box around one sample: its cell, or the point itself.</summary>
    public abstract GeoExtent ExtentOf(int index);

    /// <summary>One flag per sample: whether an ENC's data coverage includes it.</summary>
    public bool[] CoveredBy(EncCell enc) => Mask(enc.CoverageSurfaces);

    /// <summary>One flag per sample: whether it's inside any of the surfaces.</summary>
    public bool[] Mask(IEnumerable<SurfacePart> surfaces)
    {
        var mask = new bool[Count];
        foreach (var surface in surfaces)
        {
            foreach (var (from, to) in Within(surface))
            {
                Array.Fill(mask, true, from, to - from + 1);
            }
        }

        return mask;
    }

    public bool HasValueIn(EncCell enc) =>
        Extent.Meets(enc.Extent) && enc.CoverageSurfaces.SelectMany(Within).Any(r =>
        {
            for (var i = r.From; i <= r.To; i++)
            {
                if (HasValue(i))
                {
                    return true;
                }
            }

            return false;
        });

    /// <summary>Whether some sample has a value where another instance has one.</summary>
    public bool HasValueWhere(CoverageSamples other)
    {
        // Stations have no cells, so look their positions up in the grid.
        var (points, cells) = other is StationSamples ? (other, this) : (this, other);
        if (!Extent.Meets(other.Extent))
        {
            return false;
        }

        for (var i = 0; i < points.Count; i++)
        {
            if (points.HasValue(i) && cells.At(points.PositionOf(i)) is { } index && cells.HasValue(index))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>A regular grid, with a sample per cell, row by row from the south-west.</summary>
internal sealed class GridSamples : CoverageSamples
{
    /// <summary>The longest edge converted to a projected CRS as a straight line. Longer edges are split.</summary>
    private const double MaxEdgeDegrees = 0.01;

    private readonly CoverageDomainExtent? _domain;

    private GridSamples(
        IndexedDataset owner, string? path, int? verticalDatum, PassageGrid grid, int? epsg, CoverageDomainExtent? domain, Func<int, float> value)
        : base(owner, path, verticalDatum, ExtentOf(grid, -0.5, -0.5, grid.Rows - 0.5, grid.Columns - 0.5), () => ReadValues(grid, domain, value))
    {
        Grid = grid;
        Epsg = epsg;
        _domain = domain;
        var (row, column) = (grid.Rows / 2, grid.Columns / 2);
        var origin = grid.NodeToWgs84(row, column);
        CellArea = Wgs84Geodesy.GeodesicDistanceMetres(origin, grid.NodeToWgs84(row + 1, column))
            * Wgs84Geodesy.GeodesicDistanceMetres(origin, grid.NodeToWgs84(row, column + 1));
    }

    public PassageGrid Grid { get; }

    /// <summary>The CRS's EPSG code, or <see langword="null"/> when the file gives none.</summary>
    public int? Epsg { get; }

    /// <summary>The area of a cell in the middle of the grid, in square metres.</summary>
    public double CellArea { get; }

    public override string Noun => "cell";

    public override int Count => Grid.Rows * Grid.Columns;

    public static GridSamples Create(IndexedDataset owner, S102Dataset dataset, BathymetryCoverage coverage, ICrsTransformFactory? transforms) =>
        new(owner, coverage.GroupPath, dataset.GetVerticalDatum(coverage),
            CreateGrid(
                coverage.OriginLatitude, coverage.OriginLongitude, coverage.SpacingLatitudinal, coverage.SpacingLongitudinal,
                coverage.NumPointsLatitudinal, coverage.NumPointsLongitudinal, dataset.HorizontalCRS, dataset.AxisOrder, transforms),
            dataset.HorizontalCRS, coverage.DomainExtent,
            i => coverage.Values[i].Depth is var depth && depth != S102CoverageSource.FillValue ? depth : float.NaN);

    public static GridSamples Create(IndexedDataset owner, S104Dataset dataset, IReadOnlyList<WaterLevelCoverage> steps, ICrsTransformFactory? transforms)
    {
        var first = steps[0];
        return new(owner, first.GroupPath, dataset.GetVerticalDatum(first),
            CreateGrid(
                first.OriginLatitude, first.OriginLongitude, first.SpacingLatitudinal, first.SpacingLongitudinal,
                first.NumPointsLatitudinal, first.NumPointsLongitudinal, dataset.HorizontalCRS, dataset.AxisOrder, transforms),
            dataset.HorizontalCRS, first.DomainExtent,
            i => Largest(steps.Select(s => s.Values[i].Height), S104CoverageSource.FillValue));
    }

    public static GridSamples Create(IndexedDataset owner, S111Dataset dataset, IReadOnlyList<SurfaceCurrentCoverage> steps, ICrsTransformFactory? transforms)
    {
        var first = steps[0];
        return new(owner, first.GroupPath, verticalDatum: null,
            CreateGrid(
                first.OriginLatitude, first.OriginLongitude, first.SpacingLatitudinal, first.SpacingLongitudinal,
                first.NumPointsLatitudinal, first.NumPointsLongitudinal, dataset.HorizontalCRS, dataset.AxisOrder, transforms),
            dataset.HorizontalCRS, domain: null,
            i => Largest(steps.Select(s => s.Values[i].Speed), S111CoverageSource.FillValue));
    }

    /// <summary>The largest value that isn't the fill value, or NaN.</summary>
    public static float Largest(IEnumerable<float> values, float fill)
    {
        var largest = float.NaN;
        foreach (var value in values)
        {
            if (value != fill && float.IsFinite(value) && !(value <= largest))
            {
                largest = value;
            }
        }

        return largest;
    }

    public override IEnumerable<(int From, int To)> Within(SurfacePart surface) =>
        ToGridRings(surface).SelectMany(rings => GridScanline.Runs(rings, Grid.Rows, Grid.Columns))
            .Select(run => ((run.Row * Grid.Columns) + run.From, (run.Row * Grid.Columns) + run.To));

    /// <summary>The cells that a surface's boundary passes through.</summary>
    public HashSet<int> BoundaryOf(SurfacePart surface)
    {
        var cells = new HashSet<int>();
        foreach (var ring in ToGridRings(surface).SelectMany(rings => rings))
        {
            for (int k = 0, j = ring.Count - 1; k < ring.Count; j = k++)
            {
                AddLine(ring[j], ring[k], cells);
            }
        }

        return cells;
    }

    public override int? At(GeoPosition position) =>
        Grid.FindCell(position.Latitude, position.Longitude) is var (row, column) ? (row * Grid.Columns) + column : null;

    public override GeoPosition PositionOf(int index) => Grid.NodeToWgs84(index / Grid.Columns, index % Grid.Columns);

    public override GeoExtent ExtentOf(int index)
    {
        var (row, column) = (index / Grid.Columns, index % Grid.Columns);
        return ExtentOf(Grid, row - 0.5, column - 0.5, row + 0.5, column + 0.5);
    }

    /// <summary>The box around some rows and columns.</summary>
    public GeoExtent ExtentOf(int firstRow, int firstColumn, int lastRow, int lastColumn) =>
        ExtentOf(Grid, firstRow - 0.5, firstColumn - 0.5, lastRow + 0.5, lastColumn + 0.5);

    /// <summary>Whether a cell is in the instance's domain extent. Every cell is, when it has none.</summary>
    public bool IsInDomain(int index) => _domain is null || IsInDomain(index, 0, 0);

    /// <summary>Whether a cell and the eight around it are in the domain extent, so it's more than a cell from its boundary.</summary>
    public bool IsInsideDomainMargin(int index)
    {
        for (var dy = -1; dy <= 1; dy++)
        {
            for (var dx = -1; dx <= 1; dx++)
            {
                if (_domain is not null && !IsInDomain(index, dy, dx))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>
    /// The cells of the coarser of two grids that lie where both have data,
    /// when they fill at least a 2 × 2 block: an overlap of more than one cell
    /// (S-158:98 98_3001, 98_3004).
    /// </summary>
    /// <returns>The coarser grid's cells, or <see langword="null"/> when there's no such overlap.</returns>
    public static CellTally? OverlapOf(GridSamples a, GridSamples b)
    {
        if (!a.Extent.Meets(b.Extent))
        {
            return null;
        }

        var (coarse, fine) = b.CellArea > a.CellArea ? (b, a) : (a, b);
        var (row0, column0, row1, column1) = coarse.WindowOf(fine.Extent);
        var (rows, columns) = (row1 - row0 + 1, column1 - column0 + 1);
        if (rows < 2 || columns < 2)
        {
            return null;
        }

        var sameFrame = (coarse.Grid.IsGeographic && fine.Grid.IsGeographic) || (coarse.Epsg == fine.Epsg && !coarse.Grid.IsGeographic);
        var both = new bool[rows * columns];
        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < columns; c++)
            {
                var index = ((row0 + r) * coarse.Grid.Columns) + column0 + c;
                both[(r * columns) + c] = coarse.HasValue(index)
                    && (sameFrame ? fine.AtNative(coarse.Grid, row0 + r, column0 + c) : fine.At(coarse.PositionOf(index))) is { } other
                    && fine.HasValue(other);
            }
        }

        var tally = new CellTally(coarse);
        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < columns; c++)
            {
                if (IsInBlock(both, rows, columns, r, c))
                {
                    tally.Add(((row0 + r) * coarse.Grid.Columns) + column0 + c);
                }
            }
        }

        return tally.Count == 0 ? null : tally;
    }

    private static bool IsInBlock(bool[] flags, int rows, int columns, int row, int column)
    {
        for (var r = Math.Max(0, row - 1); r <= Math.Min(row, rows - 2); r++)
        {
            for (var c = Math.Max(0, column - 1); c <= Math.Min(column, columns - 2); c++)
            {
                var i = (r * columns) + c;
                if (flags[i] && flags[i + 1] && flags[i + columns] && flags[i + columns + 1])
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static PassageGrid CreateGrid(
        double originLatitude, double originLongitude, double spacingLatitudinal, double spacingLongitudinal,
        int rows, int columns, int? epsg, AxisOrderAssessment? axisOrder, ICrsTransformFactory? transforms)
    {
        if (!(spacingLatitudinal > 0) || !(spacingLongitudinal > 0) || rows <= 0 || columns <= 0)
        {
            throw new ArgumentException("its spacing or size isn't positive.");
        }

        return PassageGrid.Create(
            originLatitude, originLongitude, spacingLatitudinal, spacingLongitudinal, rows, columns, epsg, axisOrder, transforms ?? NoTransforms.Instance);
    }

    private static float[] ReadValues(PassageGrid grid, CoverageDomainExtent? domain, Func<int, float> value)
    {
        var values = new float[grid.Rows * grid.Columns];
        for (var i = 0; i < values.Length; i++)
        {
            var v = value(i);
            values[i] = !float.IsFinite(v) || (domain is not null && !IsInDomain(grid, domain, i, 0, 0)) ? float.NaN : v;
        }

        return values;
    }

    private static bool IsInDomain(PassageGrid grid, CoverageDomainExtent domain, int index, int rowOffset, int columnOffset) =>
        domain.Contains(
            grid.OriginX + (((index % grid.Columns) + columnOffset) * grid.SpacingX),
            grid.OriginY + (((index / grid.Columns) + rowOffset) * grid.SpacingY));

    private bool IsInDomain(int index, int rowOffset, int columnOffset) =>
        _domain is null || IsInDomain(Grid, _domain, index, rowOffset, columnOffset);

    /// <summary>The box around part of a grid. Edges are sampled, because they're curved in WGS 84 when the grid is projected.</summary>
    private static GeoExtent ExtentOf(PassageGrid grid, double south, double west, double north, double east)
    {
        const int steps = 8;
        double minLat = double.MaxValue, minLon = double.MaxValue, maxLat = double.MinValue, maxLon = double.MinValue;
        double? center = null;
        for (var k = 0; k <= steps; k++)
        {
            var (x, y) = (west + ((east - west) * k / steps), south + ((north - south) * k / steps));
            foreach (var (column, row) in new[] { (x, south), (x, north), (west, y), (east, y) })
            {
                var position = grid.ToWgs84(grid.OriginX + (column * grid.SpacingX), grid.OriginY + (row * grid.SpacingY));
                var longitude = grid.IsGeographic ? position.Longitude : PassageGrid.WrapNear(position.Longitude, center ??= position.Longitude);
                (minLat, maxLat) = (Math.Min(minLat, position.Latitude), Math.Max(maxLat, position.Latitude));
                (minLon, maxLon) = (Math.Min(minLon, longitude), Math.Max(maxLon, longitude));
            }
        }

        return new GeoExtent(minLat, minLon, maxLat, maxLon);
    }

    /// <summary>The rows and columns that a box reaches, one more on each side.</summary>
    private (int Row0, int Column0, int Row1, int Column1) WindowOf(GeoExtent box)
    {
        const int steps = 8;
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        for (var i = 0; i <= steps; i++)
        {
            for (var j = 0; j <= steps; j++)
            {
                var (x, y) = Grid.ToGrid(box.South + ((box.North - box.South) * i / steps), box.West + ((box.East - box.West) * j / steps));
                (x0, x1) = (Math.Min(x0, x), Math.Max(x1, x));
                (y0, y1) = (Math.Min(y0, y), Math.Max(y1, y));
            }
        }

        return (
            Clamp((y0 - Grid.OriginY) / Grid.SpacingY, -1, Grid.Rows), Clamp((x0 - Grid.OriginX) / Grid.SpacingX, -1, Grid.Columns),
            Clamp((y1 - Grid.OriginY) / Grid.SpacingY, 1, Grid.Rows), Clamp((x1 - Grid.OriginX) / Grid.SpacingX, 1, Grid.Columns));

        static int Clamp(double value, int margin, int count) =>
            (int)Math.Clamp((margin < 0 ? Math.Floor(value) : Math.Ceiling(value)) + margin, 0, count - 1);
    }

    private int? AtNative(PassageGrid other, int row, int column)
    {
        var x = other.OriginX + (column * other.SpacingX);
        var y = other.OriginY + (row * other.SpacingY);
        if (Grid.IsGeographic)
        {
            return At(new GeoPosition(y, x));
        }

        var c = Math.Floor(((x - Grid.OriginX) / Grid.SpacingX) + 0.5);
        var r = Math.Floor(((y - Grid.OriginY) / Grid.SpacingY) + 0.5);
        return r >= 0 && r < Grid.Rows && c >= 0 && c < Grid.Columns ? ((int)r * Grid.Columns) + (int)c : null;
    }

    /// <summary>
    /// A surface's rings in grid indexes. There's more than one set when the
    /// surface reaches the grid on both sides of the antimeridian.
    /// </summary>
    private IEnumerable<IReadOnlyList<IReadOnlyList<(double X, double Y)>>> ToGridRings(SurfacePart surface)
    {
        if (surface.ExteriorRing.Count < 3 || !GeoExtent.Of(GeoGeometry.Bounds(surface)).Meets(Extent))
        {
            yield break;
        }

        IReadOnlyList<GeoPosition>[] source = [surface.ExteriorRing, .. surface.InteriorRings];
        if (!Grid.IsGeographic)
        {
            yield return [.. source.Select(ring => (IReadOnlyList<(double, double)>)[.. Split(ring).Select(p => ToIndex(Grid.ToGrid(p.Latitude, p.Longitude)))])];
            yield break;
        }

        var start = Grid.ToGrid(0, surface.ExteriorRing[0].Longitude).X;
        for (var shift = -360; shift <= 360; shift += 360)
        {
            var rings = new List<IReadOnlyList<(double X, double Y)>>();
            foreach (var ring in source)
            {
                var previous = start;
                var points = new List<(double, double)>(ring.Count);
                foreach (var p in ring)
                {
                    previous = PassageGrid.WrapNear(p.Longitude, previous);
                    points.Add(ToIndex((previous + shift, p.Latitude)));
                }

                rings.Add(points);
            }

            if (rings[0].Any(p => p.X >= -1) && rings[0].Any(p => p.X <= Grid.Columns))
            {
                yield return rings;
            }
        }
    }

    private (double X, double Y) ToIndex((double X, double Y) native) =>
        ((native.X - Grid.OriginX) / Grid.SpacingX, (native.Y - Grid.OriginY) / Grid.SpacingY);

    private static IEnumerable<GeoPosition> Split(IReadOnlyList<GeoPosition> ring)
    {
        for (var k = 0; k < ring.Count; k++)
        {
            var (a, b) = (ring[k], ring[(k + 1) % ring.Count]);
            var (dLat, dLon) = (b.Latitude - a.Latitude, PassageGrid.WrapNear(b.Longitude, a.Longitude) - a.Longitude);
            var steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(dLat), Math.Abs(dLon)) / MaxEdgeDegrees));
            for (var s = 0; s < steps; s++)
            {
                yield return new GeoPosition(a.Latitude + (dLat * s / steps), a.Longitude + (dLon * s / steps));
            }
        }
    }

    private void AddLine((double X, double Y) a, (double X, double Y) b, HashSet<int> cells)
    {
        // Clip to the grid (Liang–Barsky), then step half a cell at a time.
        double t0 = 0, t1 = 1;
        var (dx, dy) = (b.X - a.X, b.Y - a.Y);
        foreach (var (p, q) in new[] { (-dx, a.X + 0.5), (dx, Grid.Columns - 0.5 - a.X), (-dy, a.Y + 0.5), (dy, Grid.Rows - 0.5 - a.Y) })
        {
            if (p == 0)
            {
                if (q < 0)
                {
                    return;
                }
            }
            else if (p < 0)
            {
                t0 = Math.Max(t0, q / p);
            }
            else
            {
                t1 = Math.Min(t1, q / p);
            }
        }

        if (t0 > t1)
        {
            return;
        }

        var steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(dx), Math.Abs(dy)) * (t1 - t0) * 4));
        for (var s = 0; s <= steps; s++)
        {
            var t = t0 + ((t1 - t0) * s / steps);
            var column = (int)Math.Clamp(Math.Floor(a.X + (dx * t) + 0.5), 0, Grid.Columns - 1);
            var row = (int)Math.Clamp(Math.Floor(a.Y + (dy * t) + 0.5), 0, Grid.Rows - 1);
            cells.Add((row * Grid.Columns) + column);
        }
    }

    private sealed class NoTransforms : ICrsTransformFactory
    {
        public static readonly NoTransforms Instance = new();

        public ICrsTransform Create(string sourceCrs, string targetCrs) =>
            throw new NotSupportedException("its CRS is projected, and the validation context has no CRS transforms.");
    }
}

/// <summary>Stations, or the points of an ungeorectified grid: samples without a cell.</summary>
internal sealed class StationSamples : CoverageSamples
{
    private readonly GeoPosition[] _positions;

    private StationSamples(IndexedDataset owner, int? verticalDatum, GeoPosition[] positions, Func<float[]> values)
        : base(owner, path: null, verticalDatum, Around(positions, owner), values) =>
        _positions = positions;

    public override string Noun => "station";

    public override int Count => _positions.Length;

    public static StationSamples Create(IndexedDataset owner, S104StationSeriesDataset dataset) => new(
        owner, dataset.VerticalDatum, [.. dataset.Stations.Select(s => new GeoPosition(s.Latitude, s.Longitude))],
        () => [.. dataset.Stations.Select(s => GridSamples.Largest(s.Heights, S104CoverageSource.FillValue))]);

    public static StationSamples Create(IndexedDataset owner, S111StationSeriesDataset dataset) => new(
        owner, verticalDatum: null, [.. dataset.Stations.Select(s => new GeoPosition(s.Latitude, s.Longitude))],
        () => [.. dataset.Stations.Select(s => GridSamples.Largest(s.SpeedsKnots, S111CoverageSource.FillValue))]);

    public override IEnumerable<(int From, int To)> Within(SurfacePart surface)
    {
        for (var i = 0; i < _positions.Length; i++)
        {
            if (GeoGeometry.Contains(surface, _positions[i]))
            {
                yield return (i, i);
            }
        }
    }

    // A station stands for no area, so nothing else is at it.
    public override int? At(GeoPosition position) => null;

    public override GeoPosition PositionOf(int index) => _positions[index];

    public override GeoExtent ExtentOf(int index) =>
        new(_positions[index].Latitude, _positions[index].Longitude, _positions[index].Latitude, _positions[index].Longitude);

    // Padded, because one station on its own has no area to meet another box with.
    private static GeoExtent Around(GeoPosition[] positions, IndexedDataset owner)
    {
        if (positions.Length == 0)
        {
            return GeoExtent.Of(owner.Source.Dataset.Bounds);
        }

        var box = GeoExtent.Of(GeoGeometry.Bounds(positions));
        return new GeoExtent(box.South - 1e-6, box.West - 1e-6, box.North + 1e-6, box.East + 1e-6);
    }
}

/// <summary>Counts the samples a finding is about, each once, and the box around them.</summary>
internal sealed class CellTally(CoverageSamples samples)
{
    private readonly HashSet<int>? _seen = samples is StationSamples ? [] : null;
    private readonly System.Collections.BitArray? _cells = samples is GridSamples ? new(samples.Count) : null;
    private int _row0 = int.MaxValue, _row1 = -1, _column0 = int.MaxValue, _column1 = -1;
    private GeoExtent? _box;

    public CoverageSamples Samples { get; } = samples;

    public int Count { get; private set; }

    /// <summary>The largest amount passed to <see cref="Add"/>.</summary>
    public double Worst { get; private set; } = double.NegativeInfinity;

    /// <summary>The feature passed with the largest amount.</summary>
    public string? WorstFeature { get; private set; }

    public void Add(int index, double amount = 0, string? featureId = null)
    {
        if (amount > Worst)
        {
            (Worst, WorstFeature) = (amount, featureId);
        }

        if (_seen is not null)
        {
            if (_seen.Add(index))
            {
                Count++;
                var box = Samples.ExtentOf(index);
                _box = _box?.Union(box) ?? box;
            }

            return;
        }

        if (_cells is null || _cells[index] || Samples is not GridSamples { Grid.Columns: var columns })
        {
            return;
        }

        _cells[index] = true;
        Count++;
        var (row, column) = (index / columns, index % columns);
        (_row0, _row1) = (Math.Min(_row0, row), Math.Max(_row1, row));
        (_column0, _column1) = (Math.Min(_column0, column), Math.Max(_column1, column));
    }

    public GeoExtent? Extent =>
        Count == 0 ? null : Samples is GridSamples grid ? grid.ExtentOf(_row0, _column0, _row1, _column1) : _box;
}
