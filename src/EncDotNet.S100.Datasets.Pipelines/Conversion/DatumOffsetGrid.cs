using System.Globalization;
using EncDotNet.S100.Datasets.NetCdf;
using EncDotNet.S100.Pipelines.Coverage;

namespace EncDotNet.S100.Datasets.Pipelines.Conversion;

/// <summary>
/// A datum offset that varies over the area: a regular latitude/longitude
/// grid of offsets, in metres, from the water level file's own vertical datum
/// to <see cref="S104ConversionOptions.VerticalDatum"/>, sampled bilinearly
/// at each node written (<see cref="S104ConversionOptions.DatumOffsetGrid"/>).
/// </summary>
/// <remarks>
/// <para>
/// Each offset follows the sign convention of
/// <see cref="S104ConversionOptions.DatumOffset"/>: the height of the file's
/// datum above the target datum (negative when it lies below), so that
/// <c>written height = file height + offset</c>. A VDatum-style separation
/// surface giving mean sea level above LAT is such a grid.
/// </para>
/// <para>
/// Longitudes are compared modulo 360°, so a grid from 0° to 360° samples
/// water levels from −180° to 180° and the other way round. A grid that goes
/// all the way round (<c>NumColumns × SpacingLongitudinal</c> of 360°)
/// interpolates across its last and first columns. There's no extrapolation:
/// a position outside the grid (by more than a thousandth of a cell, which
/// allows for single-precision coordinates), or one whose interpolation gives
/// a share to a missing offset (<see cref="float.NaN"/>), has no offset.
/// </para>
/// </remarks>
public sealed class DatumOffsetGrid
{
    // A fraction of a cell: a position this close outside the grid is on its
    // edge. Single-precision coordinates in model and separation files are
    // a few millionths of a degree off, against cells of thousandths.
    private const double EdgeTolerance = 1e-3;

    // A fraction of a cell: interpolation weights this small are rounding.
    private const double SnapTolerance = 1e-9;

    private readonly float[] _offsets;
    private readonly bool _wraps;

    /// <summary>Creates an offset grid.</summary>
    /// <param name="grid">
    /// The grid, in degrees (WGS 84): origin at the south-west node, rows
    /// running north and columns east, positive spacings.
    /// </param>
    /// <param name="offsets">
    /// The offsets in metres, row-major (<c>row × NumColumns + column</c>,
    /// the south row first), with missing offsets as <see cref="float.NaN"/>.
    /// The grid keeps a copy.
    /// </param>
    /// <param name="sourceName">
    /// The offsets' source (usually a file name), named in
    /// <c>methodWaterLevelProduct</c>, or <see langword="null"/>.
    /// </param>
    /// <param name="variableName">The variable the offsets were read from, or <see langword="null"/>.</param>
    /// <exception cref="ArgumentException">
    /// The grid has no node, a spacing that isn't a positive number, an
    /// origin that isn't finite, or not one offset per node.
    /// </exception>
    public DatumOffsetGrid(GridMetadata grid, IReadOnlyList<float> offsets, string? sourceName = null, string? variableName = null)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(offsets);
        if (grid.NumRows < 1 || grid.NumColumns < 1)
        {
            throw new ArgumentException("A datum offset grid needs at least one row and one column.", nameof(grid));
        }

        if (!(grid.SpacingLatitudinal > 0) || !(grid.SpacingLongitudinal > 0) ||
            !double.IsFinite(grid.SpacingLatitudinal) || !double.IsFinite(grid.SpacingLongitudinal) ||
            !double.IsFinite(grid.OriginLatitude) || !double.IsFinite(grid.OriginLongitude))
        {
            throw new ArgumentException("A datum offset grid needs a finite origin and positive, finite spacings.", nameof(grid));
        }

        if (offsets.Count != grid.NumRows * grid.NumColumns)
        {
            throw new ArgumentException(
                string.Create(CultureInfo.InvariantCulture,
                    $"A {grid.NumRows} × {grid.NumColumns} datum offset grid needs {grid.NumRows * grid.NumColumns} offsets, not {offsets.Count}."),
                nameof(offsets));
        }

        Grid = new GridMetadata
        {
            NumRows = grid.NumRows,
            NumColumns = grid.NumColumns,
            OriginLatitude = grid.OriginLatitude,
            OriginLongitude = grid.OriginLongitude,
            SpacingLatitudinal = grid.SpacingLatitudinal,
            SpacingLongitudinal = grid.SpacingLongitudinal,
        };
        _offsets = [.. offsets];
        _wraps = Math.Abs((grid.NumColumns * grid.SpacingLongitudinal) - 360) < 1e-6;
        SourceName = string.IsNullOrWhiteSpace(sourceName) ? null : sourceName;
        VariableName = string.IsNullOrWhiteSpace(variableName) ? null : variableName;
    }

    /// <summary>The grid: origin at the south-west node, rows running north.</summary>
    public GridMetadata Grid { get; }

    /// <summary>The offsets in metres, row-major, the south row first; missing offsets are <see cref="float.NaN"/>.</summary>
    public IReadOnlyList<float> Offsets => _offsets;

    /// <summary>The offsets' source (usually a file name), or <see langword="null"/>.</summary>
    public string? SourceName { get; }

    /// <summary>The variable the offsets were read from, or <see langword="null"/>.</summary>
    public string? VariableName { get; }

    /// <summary>
    /// Reads an offset grid from a NetCDF-CF file
    /// (<see cref="NetCdfDatumOffsetGrid"/>); <see cref="SourceName"/> is the
    /// file's name, without its folder.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="variableName">The offset variable, or <see langword="null"/> for the only one on the grid with length units.</param>
    /// <returns>The grid.</returns>
    /// <exception cref="NetCdfFormatException">The file isn't NetCDF this reader supports.</exception>
    /// <exception cref="CfConventionsException">The file has no usable offset variable or coordinates.</exception>
    /// <exception cref="UnsupportedGridException">The grid isn't a regular latitude/longitude grid.</exception>
    /// <exception cref="NotSupportedException">The variable has several times or levels.</exception>
    public static DatumOffsetGrid Open(string path, string? variableName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return From(NetCdfDatumOffsetGrid.Open(path, variableName), Path.GetFileName(path));
    }

    /// <summary>Wraps an offset grid read from NetCDF.</summary>
    /// <param name="source">The grid read.</param>
    /// <param name="sourceName">The file's name, or <see langword="null"/>.</param>
    /// <returns>The grid.</returns>
    public static DatumOffsetGrid From(NetCdfDatumOffsetGrid source, string? sourceName = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new DatumOffsetGrid(source.Grid, source.Offsets, sourceName, source.VariableName);
    }

    /// <summary>
    /// The offset at a position, interpolated bilinearly between the four
    /// nodes around it.
    /// </summary>
    /// <param name="latitude">The latitude, in degrees.</param>
    /// <param name="longitude">The longitude, in degrees, in any 360° frame.</param>
    /// <param name="offset">The offset in metres, or <see cref="double.NaN"/> when there's none.</param>
    /// <returns>
    /// <see langword="false"/> when the position is outside the grid, or a
    /// node with a share of its interpolation has a missing offset.
    /// </returns>
    public bool TrySample(double latitude, double longitude, out double offset)
    {
        var status = Sample(latitude, longitude, out offset);
        return status == SampleStatus.Sampled;
    }

    /// <summary>Whether a position could be sampled, and why not.</summary>
    internal enum SampleStatus
    {
        /// <summary>The offset was interpolated.</summary>
        Sampled,

        /// <summary>The position is outside the grid.</summary>
        Outside,

        /// <summary>A node with a share of the interpolation has a missing offset.</summary>
        Missing,
    }

    /// <summary>The offset at a position, or why there's none.</summary>
    internal SampleStatus Sample(double latitude, double longitude, out double offset)
    {
        offset = double.NaN;
        if (!double.IsFinite(latitude) || !double.IsFinite(longitude))
        {
            return SampleStatus.Outside;
        }

        int rows = Grid.NumRows, columns = Grid.NumColumns;
        double y = (latitude - Grid.OriginLatitude) / Grid.SpacingLatitudinal;
        double eastward = (((longitude - Grid.OriginLongitude) % 360) + 360) % 360;
        double x = eastward / Grid.SpacingLongitudinal;

        // A position a rounding error west of the origin comes back near 360°.
        double turn = 360 / Grid.SpacingLongitudinal;
        if (x > turn - EdgeTolerance)
        {
            x -= turn;
        }

        double lastColumn = _wraps ? columns : columns - 1;
        if (y < -EdgeTolerance || y > rows - 1 + EdgeTolerance || x < -EdgeTolerance || x > lastColumn + EdgeTolerance)
        {
            return SampleStatus.Outside;
        }

        y = Math.Clamp(y, 0, rows - 1);
        x = Math.Clamp(x, 0, lastColumn);
        int row = Math.Min((int)Math.Floor(y), Math.Max(rows - 2, 0));
        int column = Math.Min((int)Math.Floor(x), _wraps ? columns - 1 : Math.Max(columns - 2, 0));
        double fy = y - row;
        double fx = x - column;
        int nextRow = Math.Min(row + 1, rows - 1);
        int nextColumn = _wraps ? (column + 1) % columns : Math.Min(column + 1, columns - 1);

        double sum = 0;
        bool missing = false;
        void Add(int r, int c, double weight)
        {
            if (weight == 0)
            {
                return;
            }

            float value = _offsets[(r * columns) + c];
            if (float.IsNaN(value))
            {
                missing = true;
                return;
            }

            sum += weight * value;
        }

        // Snap weights within the tolerance to the node, so a position on a
        // node or an edge doesn't depend on its neighbours.
        if (fy < SnapTolerance)
        {
            fy = 0;
        }
        else if (fy > 1 - SnapTolerance)
        {
            fy = 1;
        }

        if (fx < SnapTolerance)
        {
            fx = 0;
        }
        else if (fx > 1 - SnapTolerance)
        {
            fx = 1;
        }

        Add(row, column, (1 - fy) * (1 - fx));
        Add(row, nextColumn, (1 - fy) * fx);
        Add(nextRow, column, fy * (1 - fx));
        Add(nextRow, nextColumn, fy * fx);
        if (missing)
        {
            return SampleStatus.Missing;
        }

        offset = sum;
        return SampleStatus.Sampled;
    }
}
