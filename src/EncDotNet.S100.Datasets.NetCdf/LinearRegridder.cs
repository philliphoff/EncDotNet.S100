using System.Globalization;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Coverage;

namespace EncDotNet.S100.Datasets.NetCdf;

/// <summary>
/// Interpolates values at scattered model points (the points of a
/// curvilinear grid, or the nodes of a triangular mesh) linearly onto the
/// nodes of a regular latitude/longitude grid. The weights are worked out
/// once, when the regridder is built, and <see cref="Apply"/> reuses them
/// for every time step.
/// </summary>
/// <remarks>
/// <para>
/// <b>Interpolation.</b> Inside a curvilinear grid cell (the quadrilateral
/// of four neighbouring points) the value is bilinear: the regridder finds
/// the cell coordinates (u, v) in [0, 1]² whose bilinear map of the four
/// corners lands on the node (inverse bilinear interpolation) and weighs the
/// corners (1 − u)(1 − v), u(1 − v), uv and (1 − u)v. Inside a mesh triangle
/// it is barycentric. Both reproduce a field that is linear in latitude and
/// longitude exactly, and both are continuous across shared edges. Positions
/// are treated as plane coordinates in degrees (longitude, latitude), which
/// is what the regular grid's cells are.
/// </para>
/// <para>
/// <b>No extrapolation.</b> A node outside every cell or triangle gets
/// <see cref="float.NaN"/>. So does a node whose cell or triangle has a
/// corner that is missing: a corner without a position, a corner the
/// <c>valid</c> mask leaves out (land, such as a ROMS <c>mask_rho</c> of
/// 0), or, at each step, a corner whose value is <see cref="float.NaN"/>
/// (a fill value, or a dry node). A missing corner makes the node missing
/// even when its weight is 0. A node on an edge shared by two cells takes
/// the first cell (in the source's order) with no corner left out by the
/// mask.
/// </para>
/// <para>
/// <b>Point location.</b> The target grid is its own spatial index: each
/// cell or triangle visits only the target nodes inside its bounding box,
/// found by arithmetic on the grid's origin and spacing, so building costs
/// time in proportion to the number of cells plus the number of nodes they
/// cover, and memory in proportion to the nodes covered.
/// </para>
/// <para>
/// The antimeridian isn't handled: a cell or triangle whose corners span
/// more than 180° of longitude throws <see cref="UnsupportedGridException"/>.
/// </para>
/// </remarks>
public sealed class LinearRegridder
{
    /// <summary>
    /// The most nodes a target grid may have (4096 × 4096), so a cell size
    /// too small for the model's extent fails at once instead of exhausting
    /// memory.
    /// </summary>
    public const int MaxNodes = 4096 * 4096;

    // Relative tolerance for a node on a cell edge or a grid line.
    private const double Tolerance = 1e-9;

    private readonly int[] _nodes;
    private readonly int[] _corners;
    private readonly float[] _weights;

    private LinearRegridder(GridMetadata grid, int sourceCount, int[] nodes, int[] corners, float[] weights)
    {
        Grid = grid;
        SourceCount = sourceCount;
        _nodes = nodes;
        _corners = corners;
        _weights = weights;
    }

    /// <summary>The regular target grid, in degrees (WGS 84): origin at the south-west node, rows running north.</summary>
    public GridMetadata Grid { get; }

    /// <summary>The number of source points; <see cref="Apply"/> takes this many values.</summary>
    public int SourceCount { get; }

    /// <summary>
    /// The number of target nodes inside a cell or triangle whose corners the
    /// mask keeps; every other node is always <see cref="float.NaN"/>.
    /// </summary>
    public int CoveredNodeCount => _nodes.Length;

    /// <summary>
    /// The regular grid whose nodes are the whole multiples of
    /// <paramref name="cellSize"/> inside a box: each node is the centre of a
    /// square cell <paramref name="cellSize"/> across, the "sample point" of
    /// the half-cell around it (S-104 Edition 2.0.0 §7.9.1, S-100 Part 8
    /// §8.2.5.8). Snapping to multiples makes grids of the same cell size line
    /// up whatever their extent.
    /// </summary>
    /// <param name="bounds">The box, in degrees; nodes on its edges are kept.</param>
    /// <param name="cellSize">The spacing of the nodes along latitude and longitude, in degrees.</param>
    /// <returns>The grid.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="cellSize"/> isn't a positive number.</exception>
    /// <exception cref="ArgumentException">
    /// No multiple of <paramref name="cellSize"/> falls inside the box along
    /// latitude or longitude, or the grid would have more than <see cref="MaxNodes"/> nodes.
    /// </exception>
    public static GridMetadata CreateGrid(BoundingBox bounds, double cellSize)
    {
        ArgumentNullException.ThrowIfNull(bounds);
        if (!double.IsFinite(cellSize) || cellSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(cellSize), cellSize, "The cell size must be a positive number of degrees.");
        }

        long firstRow = (long)Math.Ceiling((bounds.SouthLatitude / cellSize) - Tolerance);
        long lastRow = (long)Math.Floor((bounds.NorthLatitude / cellSize) + Tolerance);
        long firstColumn = (long)Math.Ceiling((bounds.WestLongitude / cellSize) - Tolerance);
        long lastColumn = (long)Math.Floor((bounds.EastLongitude / cellSize) + Tolerance);
        long rows = lastRow - firstRow + 1, columns = lastColumn - firstColumn + 1;
        if (rows < 1 || columns < 1)
        {
            throw new ArgumentException(
                string.Create(CultureInfo.InvariantCulture,
                    $"A cell size of {cellSize:0.########}° puts no grid node inside {bounds.WestLongitude:0.######},{bounds.SouthLatitude:0.######},{bounds.EastLongitude:0.######},{bounds.NorthLatitude:0.######} (west,south,east,north); use a smaller cell size."),
                nameof(cellSize));
        }

        if (rows * columns > MaxNodes)
        {
            throw new ArgumentException(
                string.Create(CultureInfo.InvariantCulture,
                    $"A cell size of {cellSize:0.########}° gives a {rows} × {columns} grid over {bounds.WestLongitude:0.######},{bounds.SouthLatitude:0.######},{bounds.EastLongitude:0.######},{bounds.NorthLatitude:0.######} (west,south,east,north), more than {MaxNodes} nodes; use a larger cell size or a smaller area."),
                nameof(cellSize));
        }

        return new GridMetadata
        {
            NumRows = (int)rows,
            NumColumns = (int)columns,
            OriginLatitude = firstRow * cellSize,
            OriginLongitude = firstColumn * cellSize,
            SpacingLatitudinal = cellSize,
            SpacingLongitudinal = cellSize,
        };
    }

    /// <summary>
    /// Builds a regridder for a curvilinear grid: bilinear interpolation in
    /// each cell of four neighbouring points.
    /// </summary>
    /// <param name="latitudes">The points' latitudes in degrees, row-major (<c>row × columns + column</c>); NaN for a point without a position.</param>
    /// <param name="longitudes">The points' longitudes in degrees, like <paramref name="latitudes"/>; wrapped to −180° up to 180°.</param>
    /// <param name="rows">The number of rows of points.</param>
    /// <param name="columns">The number of columns of points.</param>
    /// <param name="valid">Which points hold values (false for land), or empty to keep every point with a position.</param>
    /// <param name="grid">The regular target grid, in degrees, with positive spacing.</param>
    /// <returns>The regridder.</returns>
    /// <exception cref="ArgumentException">The arrays don't hold <c>rows × columns</c> points, or the grid's spacing isn't positive.</exception>
    /// <exception cref="UnsupportedGridException">A cell spans more than 180° of longitude (it crosses the antimeridian).</exception>
    public static LinearRegridder ForCurvilinearGrid(
        ReadOnlySpan<double> latitudes,
        ReadOnlySpan<double> longitudes,
        int rows,
        int columns,
        ReadOnlySpan<bool> valid,
        GridMetadata grid)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(rows, 2);
        ArgumentOutOfRangeException.ThrowIfLessThan(columns, 2);
        int count = rows * columns;
        var builder = new Builder(grid, latitudes, longitudes, valid, count);
        Span<int> corners = stackalloc int[4];
        for (int row = 0; row < rows - 1; row++)
        {
            for (int column = 0; column < columns - 1; column++)
            {
                // Counter-clockwise in index space: (u, v) = (0, 0), (1, 0), (1, 1), (0, 1).
                corners[0] = (row * columns) + column;
                corners[1] = corners[0] + 1;
                corners[2] = corners[1] + columns;
                corners[3] = corners[0] + columns;
                builder.AddQuad(corners);
            }
        }

        return builder.Build(count);
    }

    /// <summary>
    /// Builds a regridder for a triangular mesh: barycentric interpolation
    /// in each triangle.
    /// </summary>
    /// <param name="latitudes">The nodes' latitudes in degrees; NaN for a node without a position.</param>
    /// <param name="longitudes">The nodes' longitudes in degrees; wrapped to −180° up to 180°.</param>
    /// <param name="triangles">Three 0-based node indices per triangle.</param>
    /// <param name="valid">Which nodes hold values, or empty to keep every node with a position.</param>
    /// <param name="grid">The regular target grid, in degrees, with positive spacing.</param>
    /// <returns>The regridder.</returns>
    /// <exception cref="ArgumentException">
    /// The arrays differ in length, <paramref name="triangles"/> isn't a
    /// multiple of three long or names a node that isn't there, or the
    /// grid's spacing isn't positive.
    /// </exception>
    /// <exception cref="UnsupportedGridException">A triangle spans more than 180° of longitude (it crosses the antimeridian).</exception>
    public static LinearRegridder ForTriangles(
        ReadOnlySpan<double> latitudes,
        ReadOnlySpan<double> longitudes,
        ReadOnlySpan<int> triangles,
        ReadOnlySpan<bool> valid,
        GridMetadata grid)
    {
        if (triangles.Length % 3 != 0)
        {
            throw new ArgumentException("The triangles must be three node indices each.", nameof(triangles));
        }

        int count = latitudes.Length;
        var builder = new Builder(grid, latitudes, longitudes, valid, count);
        for (int t = 0; t < triangles.Length; t += 3)
        {
            var triangle = triangles.Slice(t, 3);
            foreach (int node in triangle)
            {
                if ((uint)node >= (uint)count)
                {
                    throw new ArgumentException(
                        string.Create(CultureInfo.InvariantCulture, $"Triangle {t / 3} names node {node}, but there are {count} nodes."),
                        nameof(triangles));
                }
            }

            builder.AddTriangle(triangle);
        }

        return builder.Build(count);
    }

    /// <summary>
    /// Interpolates one set of source values (one time step) onto
    /// <see cref="Grid"/>.
    /// </summary>
    /// <param name="values">The value at each source point, in the order the regridder was built with; NaN where missing.</param>
    /// <returns>
    /// A new array of <c>NumRows × NumColumns</c> values, row-major with the
    /// south row first, NaN outside the source and where a corner is missing.
    /// </returns>
    /// <exception cref="ArgumentException"><paramref name="values"/> doesn't hold <see cref="SourceCount"/> values.</exception>
    public float[] Apply(ReadOnlySpan<float> values)
    {
        if (values.Length != SourceCount)
        {
            throw new ArgumentException(
                string.Create(CultureInfo.InvariantCulture, $"Expected {SourceCount} values, one per source point, but got {values.Length}."),
                nameof(values));
        }

        var result = new float[Grid.NumRows * Grid.NumColumns];
        Array.Fill(result, float.NaN);
        for (int k = 0; k < _nodes.Length; k++)
        {
            double sum = 0;
            bool missing = false;
            for (int c = 4 * k; c < (4 * k) + 4; c++)
            {
                int corner = _corners[c];
                if (corner < 0)
                {
                    continue;
                }

                float value = values[corner];
                if (float.IsNaN(value))
                {
                    missing = true;
                    break;
                }

                sum += _weights[c] * (double)value;
            }

            if (!missing)
            {
                result[_nodes[k]] = (float)sum;
            }
        }

        return result;
    }

    // Collects each target node's corners and weights from the first cell
    // or triangle that contains it.
    private sealed class Builder
    {
        private readonly GridMetadata _grid;
        private readonly double[] _latitudes;
        private readonly double[] _longitudes;
        private readonly bool[] _valid;
        private readonly int[] _slot;
        private readonly List<int> _nodes;
        private readonly List<int> _corners;
        private readonly List<float> _weights;

        public Builder(GridMetadata grid, ReadOnlySpan<double> latitudes, ReadOnlySpan<double> longitudes, ReadOnlySpan<bool> valid, int count)
        {
            ArgumentNullException.ThrowIfNull(grid);
            if (!(grid.SpacingLatitudinal > 0) || !(grid.SpacingLongitudinal > 0) || grid.NumRows < 1 || grid.NumColumns < 1)
            {
                throw new ArgumentException("The target grid needs at least one node and positive spacing.", nameof(grid));
            }

            if (latitudes.Length != count || longitudes.Length != count || (!valid.IsEmpty && valid.Length != count))
            {
                throw new ArgumentException(
                    string.Create(CultureInfo.InvariantCulture,
                        $"Expected {count} latitudes, longitudes and validity flags, but got {latitudes.Length}, {longitudes.Length} and {valid.Length}."),
                    nameof(latitudes));
            }

            _grid = grid;
            _latitudes = latitudes.ToArray();
            _longitudes = longitudes.ToArray();
            _valid = valid.ToArray();
            _slot = new int[grid.NumRows * grid.NumColumns];
            Array.Fill(_slot, -1);
            _nodes = [];
            _corners = [];
            _weights = [];
        }

        public void AddTriangle(ReadOnlySpan<int> corners)
        {
            if (!Usable(corners, out double minX, out double minY, out double maxX, out double maxY))
            {
                return;
            }

            double ax = _longitudes[corners[0]], ay = _latitudes[corners[0]];
            double bx = _longitudes[corners[1]], by = _latitudes[corners[1]];
            double cx = _longitudes[corners[2]], cy = _latitudes[corners[2]];
            double determinant = ((by - cy) * (ax - cx)) + ((cx - bx) * (ay - cy));
            double scale = Math.Max(maxX - minX, maxY - minY);
            if (Math.Abs(determinant) <= Tolerance * scale * scale)
            {
                return;
            }

            int[] padded = [corners[0], corners[1], corners[2], -1];
            var paddedWeights = new float[4];
            var (firstRow, lastRow, firstColumn, lastColumn) = Nodes(minX, minY, maxX, maxY);
            for (int row = firstRow; row <= lastRow; row++)
            {
                double y = _grid.OriginLatitude + (row * _grid.SpacingLatitudinal);
                for (int column = firstColumn; column <= lastColumn; column++)
                {
                    int node = (row * _grid.NumColumns) + column;
                    if (_slot[node] >= 0)
                    {
                        continue;
                    }

                    double x = _grid.OriginLongitude + (column * _grid.SpacingLongitudinal);
                    double l1 = (((by - cy) * (x - cx)) + ((cx - bx) * (y - cy))) / determinant;
                    double l2 = (((cy - ay) * (x - cx)) + ((ax - cx) * (y - cy))) / determinant;
                    double l3 = 1 - l1 - l2;
                    if (l1 < -Tolerance || l2 < -Tolerance || l3 < -Tolerance)
                    {
                        continue;
                    }

                    paddedWeights[0] = (float)l1;
                    paddedWeights[1] = (float)l2;
                    paddedWeights[2] = (float)l3;
                    paddedWeights[3] = 0;
                    Add(node, padded, paddedWeights);
                }
            }
        }

        public void AddQuad(ReadOnlySpan<int> corners)
        {
            if (!Usable(corners, out double minX, out double minY, out double maxX, out double maxY))
            {
                return;
            }

            double ax = _longitudes[corners[0]], ay = _latitudes[corners[0]];
            double bx = _longitudes[corners[1]], by = _latitudes[corners[1]];
            double cx = _longitudes[corners[2]], cy = _latitudes[corners[2]];
            double dx = _longitudes[corners[3]], dy = _latitudes[corners[3]];
            double scale = Math.Max(maxX - minX, maxY - minY);
            if (!(scale > 0))
            {
                return;
            }

            var weights = new float[4];
            var (firstRow, lastRow, firstColumn, lastColumn) = Nodes(minX, minY, maxX, maxY);
            for (int row = firstRow; row <= lastRow; row++)
            {
                double y = _grid.OriginLatitude + (row * _grid.SpacingLatitudinal);
                for (int column = firstColumn; column <= lastColumn; column++)
                {
                    int node = (row * _grid.NumColumns) + column;
                    if (_slot[node] >= 0)
                    {
                        continue;
                    }

                    double x = _grid.OriginLongitude + (column * _grid.SpacingLongitudinal);
                    if (!InverseBilinear(x, y, ax, ay, bx, by, cx, cy, dx, dy, scale, out double u, out double v))
                    {
                        continue;
                    }

                    weights[0] = (float)((1 - u) * (1 - v));
                    weights[1] = (float)(u * (1 - v));
                    weights[2] = (float)(u * v);
                    weights[3] = (float)((1 - u) * v);
                    Add(node, corners, weights);
                }
            }
        }

        public LinearRegridder Build(int count) =>
            new(_grid, count, [.. _nodes], [.. _corners], [.. _weights]);

        // A cell or triangle is used when every corner has a position and the
        // mask keeps it; one across the antimeridian is refused.
        private bool Usable(ReadOnlySpan<int> corners, out double minX, out double minY, out double maxX, out double maxY)
        {
            minX = minY = double.PositiveInfinity;
            maxX = maxY = double.NegativeInfinity;
            foreach (int corner in corners)
            {
                double x = _longitudes[corner], y = _latitudes[corner];
                if (!double.IsFinite(x) || !double.IsFinite(y) || (_valid.Length != 0 && !_valid[corner]))
                {
                    return false;
                }

                minX = Math.Min(minX, x);
                maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y);
                maxY = Math.Max(maxY, y);
            }

            if (maxX - minX > 180)
            {
                throw new UnsupportedGridException(
                    string.Create(CultureInfo.InvariantCulture,
                        $"A cell of the model's grid spans longitudes {minX:0.######}° to {maxX:0.######}°: it crosses the antimeridian, which regridding doesn't support."));
            }

            return true;
        }

        // The target nodes inside a box, as row and column ranges (empty when none).
        private (int FirstRow, int LastRow, int FirstColumn, int LastColumn) Nodes(double minX, double minY, double maxX, double maxY)
        {
            double rowTolerance = Tolerance * Math.Max(1, Math.Abs(minY / _grid.SpacingLatitudinal));
            double columnTolerance = Tolerance * Math.Max(1, Math.Abs(minX / _grid.SpacingLongitudinal));
            double firstRow = Math.Ceiling(((minY - _grid.OriginLatitude) / _grid.SpacingLatitudinal) - rowTolerance);
            double lastRow = Math.Floor(((maxY - _grid.OriginLatitude) / _grid.SpacingLatitudinal) + rowTolerance);
            double firstColumn = Math.Ceiling(((minX - _grid.OriginLongitude) / _grid.SpacingLongitudinal) - columnTolerance);
            double lastColumn = Math.Floor(((maxX - _grid.OriginLongitude) / _grid.SpacingLongitudinal) + columnTolerance);
            return (
                (int)Math.Max(0, firstRow),
                (int)Math.Min(_grid.NumRows - 1, lastRow),
                (int)Math.Max(0, firstColumn),
                (int)Math.Min(_grid.NumColumns - 1, lastColumn));
        }

        private void Add(int node, ReadOnlySpan<int> corners, ReadOnlySpan<float> weights)
        {
            _slot[node] = _nodes.Count;
            _nodes.Add(node);
            for (int c = 0; c < 4; c++)
            {
                _corners.Add(corners[c]);
                _weights.Add(weights[c]);
            }
        }
    }

    // Solves p = a + (b − a)u + (d − a)v + (a − b + c − d)uv for (u, v) in
    // [0, 1]² (the inverse of the bilinear map of quad a, b, c, d), taking
    // the root that maps back onto p.
    private static bool InverseBilinear(
        double px, double py,
        double ax, double ay, double bx, double by, double cx, double cy, double dx, double dy,
        double scale, out double u, out double v)
    {
        double ex = bx - ax, ey = by - ay;
        double fx = dx - ax, fy = dy - ay;
        double gx = ax - bx + cx - dx, gy = ay - by + cy - dy;
        double hx = px - ax, hy = py - ay;

        double k2 = Cross(gx, gy, fx, fy);
        double k1 = Cross(ex, ey, fx, fy) + Cross(hx, hy, gx, gy);
        double k0 = Cross(hx, hy, ex, ey);

        // The quadratic k2·v² + k1·v + k0 = 0, solved in the form that stays
        // accurate when k2 is tiny (a cell that is nearly a parallelogram,
        // where the textbook formula cancels catastrophically).
        Span<double> roots = stackalloc double[2];
        int rootCount;
        if (k2 == 0)
        {
            if (k1 == 0)
            {
                u = v = double.NaN;
                return false;
            }

            roots[0] = -k0 / k1;
            rootCount = 1;
        }
        else
        {
            double discriminant = (k1 * k1) - (4 * k0 * k2);
            if (discriminant < 0)
            {
                u = v = double.NaN;
                return false;
            }

            double q = -0.5 * (k1 + Math.CopySign(Math.Sqrt(discriminant), k1));
            rootCount = 0;
            if (q != 0)
            {
                roots[rootCount++] = k0 / q;
            }

            roots[rootCount++] = q / k2;
        }

        for (int i = 0; i < rootCount; i++)
        {
            v = roots[i];
            double denominatorX = ex + (gx * v), denominatorY = ey + (gy * v);
            u = Math.Abs(denominatorX) >= Math.Abs(denominatorY)
                ? (hx - (fx * v)) / denominatorX
                : (hy - (fy * v)) / denominatorY;
            if (!double.IsFinite(u) || u < -Tolerance || u > 1 + Tolerance || v < -Tolerance || v > 1 + Tolerance)
            {
                continue;
            }

            // The root must map back onto the point.
            double mappedX = ax + (ex * u) + (fx * v) + (gx * u * v);
            double mappedY = ay + (ey * u) + (fy * v) + (gy * u * v);
            if (Math.Abs(mappedX - px) <= 1e-6 * scale && Math.Abs(mappedY - py) <= 1e-6 * scale)
            {
                u = Math.Clamp(u, 0, 1);
                v = Math.Clamp(v, 0, 1);
                return true;
            }
        }

        u = v = double.NaN;
        return false;
    }

    private static double Cross(double ax, double ay, double bx, double by) => (ax * by) - (ay * bx);
}
