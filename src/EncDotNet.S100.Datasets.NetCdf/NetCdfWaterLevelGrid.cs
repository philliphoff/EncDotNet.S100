using System.Globalization;
using EncDotNet.S100.Datasets.Weather;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Coverage;

namespace EncDotNet.S100.Datasets.NetCdf;

/// <summary>
/// A water level (sea surface height) variable of a NetCDF-CF model file on a
/// regular latitude/longitude grid, or regridded to one from a curvilinear
/// grid or a mesh on request: the grid, the valid times, and the heights at
/// each time in metres, read when asked for. It's the input of
/// <c>NetCdfWaterLevelConverter</c> in EncDotNet.S100.Datasets.Pipelines
/// (and <c>s100 s104 convert</c>), and is kept apart from the weather grid
/// model: a water level isn't a weather parameter.
/// </summary>
/// <remarks>
/// <para>
/// The variable is the one named when the grid is opened, or else the first
/// variable on the grid whose <c>standard_name</c> is in
/// <see cref="StandardNames"/>, in that order of preference. The standard
/// name says what the heights are relative to, but nothing here shifts them:
/// they're the file's values, converted to metres.
/// </para>
/// <para>
/// The coordinates follow the same CF rules as <see cref="NetCdfWeatherDataset"/>:
/// 1-D, evenly spaced latitude and longitude, normalised to a south-west
/// origin with rows running north and longitudes within −180° to 180°
/// (rows running south and 0° to 360° longitudes are reordered), and CF
/// time. Packing (<c>scale_factor</c>, <c>add_offset</c>) and missing values
/// (<c>_FillValue</c>, <c>missing_value</c>, the valid range) are applied,
/// with missing heights as <see cref="float.NaN"/>. The units must be a
/// length (m, cm, mm or ft).
/// </para>
/// <para>
/// Curvilinear grids (2-D latitude and longitude, as ROMS writes) and
/// unstructured meshes (latitude and longitude along one node dimension, or
/// a UGRID <c>mesh</c>, as FVCOM and ADCIRC write) are read only when the
/// options give a regrid cell size
/// (<see cref="NetCdfWaterLevelGridOptions.RegridCellSize"/>); without one
/// they throw <see cref="RegridRequiredException"/>. S-104 Edition 2.0.0
/// allows only data coding format 2, a regular grid (Table 10-1, Table 12-2
/// row 1), so the model's own points can't be written as S-104 (unlike S-111,
/// see <see cref="NetCdfCurrentGrid"/>). With a cell size, <see cref="Grid"/>
/// is a regular grid over the model's extent and <see cref="ReadHeights"/>
/// interpolates each step onto it with <see cref="Regridder"/>: bilinearly
/// inside a curvilinear grid cell, barycentrically inside a mesh triangle,
/// with no extrapolation. Nodes outside the model, and nodes whose cell or
/// triangle has a corner on land (a ROMS <c>mask_rho</c> of 0) or a missing
/// height at that step, are missing (<see cref="float.NaN"/>). A mesh is
/// interpolated on the file's own triangles: FVCOM's <c>nv</c> (three ×
/// nele), ADCIRC's <c>element</c> (nele × 3), a variable with <c>cf_role</c>
/// <c>face_node_connectivity</c>, or the UGRID mesh's
/// <c>face_node_connectivity</c> (polygons split into triangles from their
/// first node). Indices are 1-based for <c>nv</c> and <c>element</c> unless a
/// <c>start_index</c> attribute or a 0 among them says otherwise, and 0-based
/// for UGRID unless <c>start_index</c> says otherwise. A mesh without
/// connectivity, and water level on element centres (which the connectivity
/// doesn't join), throw <see cref="UnsupportedGridException"/>: nothing is
/// triangulated here.
/// </para>
/// <para>
/// Projected grids and uneven spacing throw
/// <see cref="UnsupportedGridException"/>. A variable with several levels
/// along another dimension throws <see cref="NotSupportedException"/>;
/// dimensions of length 1 are allowed.
/// </para>
/// <para>
/// Not for navigation: model output isn't official S-100 data.
/// </para>
/// </remarks>
public sealed class NetCdfWaterLevelGrid : IDisposable
{
    private readonly NetCdfVariable _variable;
    private readonly int _timeIndex;
    private readonly bool _longitudeFirst;
    private readonly CfPacking _packing;
    private readonly WeatherGridLayout? _layout;

    private NetCdfWaterLevelGrid(
        NetCdfFile file,
        NetCdfVariable variable,
        int timeIndex,
        CfPacking packing,
        IReadOnlyList<DateTime> times,
        WeatherGridLayout? layout,
        bool longitudeFirst,
        LinearRegridder? regridder,
        NetCdfGridGeometry geometry)
    {
        File = file;
        _variable = variable;
        _timeIndex = timeIndex;
        _longitudeFirst = longitudeFirst;
        _packing = packing;
        _layout = layout;
        Times = times;
        ReferenceTime = CfGrid.FindReferenceTime(file);
        Regridder = regridder;
        Geometry = geometry;
        if (regridder is not null)
        {
            Grid = regridder.Grid;
        }
        else if (layout is not null)
        {
            var grid = layout.Grid;
            Grid = new GridMetadata
            {
                NumRows = grid.Rows,
                NumColumns = grid.Columns,
                OriginLatitude = grid.OriginLatitude,
                OriginLongitude = grid.OriginLongitude,
                SpacingLatitudinal = grid.SpacingLatitudinal,
                SpacingLongitudinal = grid.SpacingLongitudinal,
            };
        }
        else
        {
            throw new ArgumentException("A water level grid needs a regular layout or a regridder.", nameof(layout));
        }
    }

    /// <summary>
    /// The CF standard names read as water level when no variable is named,
    /// in order of preference (CF Standard Name Table): heights above the
    /// geoid (Copernicus Marine <c>zos</c>), mean sea level, a geopotential
    /// datum, or a reference datum, and the bare <c>sea_surface_height</c>
    /// some ocean models write. Heights above the reference ellipsoid
    /// (satellite altimetry) aren't picked automatically; name the variable
    /// to read one.
    /// </summary>
    public static IReadOnlyList<string> StandardNames { get; } =
    [
        "sea_surface_height_above_geoid",
        "sea_surface_height_above_mean_sea_level",
        "sea_surface_height_above_geopotential_datum",
        "sea_surface_height_above_reference_datum",
        "water_surface_height_above_reference_datum",
        "sea_surface_height",
    ];

    /// <summary>The file underneath, kept open until the grid is disposed.</summary>
    public NetCdfFile File { get; }

    /// <summary>The file's format.</summary>
    public NetCdfFormat Format => File.Format;

    /// <summary>The name of the water level variable.</summary>
    public string VariableName => _variable.Name;

    /// <summary>The variable's <c>standard_name</c>, or <see langword="null"/> when it has none.</summary>
    public string? StandardName => _variable.GetText("standard_name") is { Length: > 0 } name ? name : null;

    /// <summary>The variable's <c>long_name</c>, or <see langword="null"/> when it has none.</summary>
    public string? LongName => _variable.GetText("long_name") is { Length: > 0 } name ? name : null;

    /// <summary>The variable's <c>units</c> as the file gives them; <see cref="ReadHeights"/> converts them to metres.</summary>
    public string Units => _variable.GetText("units") ?? string.Empty;

    /// <summary>
    /// The normalised grid, in degrees (WGS 84): the origin is the south-west
    /// node, rows run north and columns east, and longitudes are within
    /// −180° to 180°. For a regridded curvilinear grid or mesh, the regular
    /// grid the heights are interpolated onto (<see cref="Regridder"/>).
    /// </summary>
    public GridMetadata Grid { get; }

    /// <summary>
    /// How the file's points are laid out: <see cref="NetCdfGridGeometry.Regular"/>,
    /// or, when regridded, <see cref="NetCdfGridGeometry.Curvilinear"/> or
    /// <see cref="NetCdfGridGeometry.Unstructured"/>.
    /// </summary>
    public NetCdfGridGeometry Geometry { get; }

    /// <summary>
    /// The regridder that interpolates the file's curvilinear grid or mesh
    /// onto <see cref="Grid"/>, built once and used for every step; or
    /// <see langword="null"/> for a regular grid, read as it is.
    /// </summary>
    public LinearRegridder? Regridder { get; }

    /// <summary>The valid times, in UTC, in the file's order; one per step <see cref="ReadHeights"/> reads.</summary>
    public IReadOnlyList<DateTime> Times { get; }

    /// <summary>
    /// The model run (UTC) from a <c>forecast_reference_time</c> variable or
    /// global attribute, or <see langword="null"/> when the file has none.
    /// </summary>
    public DateTime? ReferenceTime { get; }

    /// <summary>The ACDD global <c>date_issued</c> attribute (UTC), or <see langword="null"/>.</summary>
    public DateTime? DateIssued => CfTimeUnits.ParseTime(File.GetGlobalText("date_issued"));

    /// <summary>The ACDD global <c>date_created</c> attribute (UTC), or <see langword="null"/>.</summary>
    public DateTime? DateCreated => CfTimeUnits.ParseTime(File.GetGlobalText("date_created"));

    /// <summary>The global <c>title</c> attribute.</summary>
    public string? Title => File.GetGlobalText("title");

    /// <summary>The global <c>source</c> attribute: usually the model.</summary>
    public string? Source => File.GetGlobalText("source");

    /// <summary>The global <c>institution</c> attribute.</summary>
    public string? Institution => File.GetGlobalText("institution");

    /// <summary>Opens a NetCDF file and finds its water level variable.</summary>
    /// <param name="path">The file.</param>
    /// <param name="options">The variable to read and whether to regrid; <see langword="null"/> for the defaults.</param>
    /// <returns>The grid; dispose it to close the file.</returns>
    /// <exception cref="NetCdfFormatException">The file isn't NetCDF this reader supports.</exception>
    /// <exception cref="CfConventionsException">
    /// The file has no latitude, longitude or time coordinate, the variable
    /// isn't there, isn't on the grid or has no length units, no variable
    /// has a water level standard name, or a mesh's connectivity names a node
    /// that isn't there.
    /// </exception>
    /// <exception cref="RegridRequiredException">The grid is curvilinear or a mesh and no regrid cell size was given.</exception>
    /// <exception cref="UnsupportedGridException">The grid isn't a regular latitude/longitude grid and can't be regridded.</exception>
    /// <exception cref="NotSupportedException">The variable has several levels.</exception>
    /// <exception cref="ArgumentException">
    /// A regrid cell size was given for a regular grid, or puts no node or
    /// too many nodes (<see cref="LinearRegridder.MaxNodes"/>) on the model's
    /// extent, or the regrid bounds miss it.
    /// </exception>
    public static NetCdfWaterLevelGrid Open(string path, NetCdfWaterLevelGridOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return Read(NetCdfFile.Open(path), options);
    }

    /// <summary>Opens a NetCDF stream and finds its water level variable.</summary>
    /// <param name="stream">A readable, seekable stream.</param>
    /// <param name="options">The variable to read and whether to regrid; <see langword="null"/> for the defaults.</param>
    /// <param name="leaveOpen">Whether to leave the stream open when the grid is disposed.</param>
    /// <returns>The grid; dispose it to close the file.</returns>
    /// <exception cref="NetCdfFormatException">The stream isn't NetCDF this reader supports.</exception>
    /// <exception cref="CfConventionsException">See <see cref="Open(string, NetCdfWaterLevelGridOptions?)"/>.</exception>
    /// <exception cref="RegridRequiredException">The grid is curvilinear or a mesh and no regrid cell size was given.</exception>
    /// <exception cref="UnsupportedGridException">The grid isn't a regular latitude/longitude grid and can't be regridded.</exception>
    /// <exception cref="NotSupportedException">The variable has several levels.</exception>
    /// <exception cref="ArgumentException">See <see cref="Open(string, NetCdfWaterLevelGridOptions?)"/>.</exception>
    public static NetCdfWaterLevelGrid Open(Stream stream, NetCdfWaterLevelGridOptions? options = null, bool leaveOpen = false) =>
        Read(NetCdfFile.Open(stream, leaveOpen), options);

    /// <summary>
    /// Finds the water level variable of an open NetCDF file. The grid takes
    /// ownership of the file and disposes it, also when this throws.
    /// </summary>
    /// <param name="file">The file.</param>
    /// <param name="options">The variable to read and whether to regrid; <see langword="null"/> for the defaults.</param>
    /// <returns>The grid.</returns>
    /// <exception cref="CfConventionsException">See <see cref="Open(string, NetCdfWaterLevelGridOptions?)"/>.</exception>
    /// <exception cref="RegridRequiredException">The grid is curvilinear or a mesh and no regrid cell size was given.</exception>
    /// <exception cref="UnsupportedGridException">The grid isn't a regular latitude/longitude grid and can't be regridded.</exception>
    /// <exception cref="NotSupportedException">The variable has several levels.</exception>
    /// <exception cref="ArgumentException">See <see cref="Open(string, NetCdfWaterLevelGridOptions?)"/>.</exception>
    public static NetCdfWaterLevelGrid Read(NetCdfFile file, NetCdfWaterLevelGridOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(file);
        try
        {
            return ReadCore(file, options ?? new NetCdfWaterLevelGridOptions());
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Reads the heights at one time, in metres: row-major on <see cref="Grid"/>
    /// (<c>row × NumColumns + column</c>, the south row first), with missing
    /// heights as <see cref="float.NaN"/>. A regridded grid interpolates
    /// the step's heights with <see cref="Regridder"/>.
    /// </summary>
    /// <param name="timeIndex">The index into <see cref="Times"/>.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>A new array of <c>NumRows × NumColumns</c> heights.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeIndex"/> isn't an index into <see cref="Times"/>.</exception>
    public float[] ReadHeights(int timeIndex, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(timeIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(timeIndex, Times.Count);
        cancellationToken.ThrowIfCancellationRequested();

        if (Regridder is not null)
        {
            return Regridder.Apply(CfPoints.ReadSlab(File, _variable, _timeIndex, timeIndex, null, _packing));
        }

        return _layout is null
            ? throw new InvalidOperationException("The grid has no layout.")
            : CfGrid.ReadStep(File, _variable, _timeIndex, timeIndex, null, _longitudeFirst, _packing, _layout);
    }

    /// <summary>Closes the file.</summary>
    public void Dispose() => File.Dispose();

    /// <summary>
    /// The end of the message refusing a curvilinear grid or an unstructured
    /// mesh: S-104 Edition 2.0.0 Table 10-1 and Table 12-2 (row 1) allow only
    /// data coding format 2, a regular grid, and §10.2.2.6 leaves out the
    /// <c>Positioning</c> group that would hold each point's position.
    /// </summary>
    internal const string PointSetRefusal =
        " S-104 Edition 2.0.0 allows only data coding format 2, a regular grid (Table 10-1), so the model's own points can't be written as they are.";

    /// <summary>What <see cref="RegridRequiredException"/> suggests after <see cref="PointSetRefusal"/>.</summary>
    internal const string RegridSuggestion =
        " Give a regrid cell size (NetCdfWaterLevelGridOptions.RegridCellSize) to interpolate them linearly to a regular grid.";

    private const string ConnectivityNames = "FVCOM 'nv', ADCIRC 'element', a variable with cf_role 'face_node_connectivity', or a UGRID mesh's face_node_connectivity";

    private static NetCdfWaterLevelGrid ReadCore(NetCdfFile file, NetCdfWaterLevelGridOptions options)
    {
        var variableName = string.IsNullOrWhiteSpace(options.VariableName) ? null : options.VariableName.Trim();
        if (options.RegridCellSize is { } size && (!double.IsFinite(size) || size <= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(options), size, "The regrid cell size must be a positive number of degrees.");
        }

        if (PointGeometry(file) is { } geometry)
        {
            if (options.RegridCellSize is not { } cellSize)
            {
                throw Refusal(file, geometry);
            }

            return ReadRegridded(file, variableName, cellSize, options.RegridBounds);
        }

        var (latitude, longitude) = CfGrid.FindRegularAxes(file, PointSetRefusal);
        var variable = variableName is null
            ? FindByStandardName(file, latitude, longitude)
            : CfGrid.FindNumericVariable(file, variableName);
        CfGrid.RequireOnGrid(file, variable, latitude, longitude, out int latitudeIndex, out int longitudeIndex, PointSetRefusal);

        var (times, timeIndex) = CfGrid.ReadVariableTimes(file, variable, "the water levels");
        RequireOneLevel(variable, timeIndex, 2);
        var packing = PackingFor(variable);
        var layout = CfGrid.RegularLayout(file, latitude, longitude);
        if (options.RegridCellSize is not null)
        {
            throw new ArgumentException(
                $"Variable '{variable.Name}' is already on a regular latitude/longitude grid ({latitude.Name}, {longitude.Name}); a regrid cell size applies only to a curvilinear grid or an unstructured mesh, and a regular grid is converted as it is.",
                nameof(options));
        }

        return new NetCdfWaterLevelGrid(
            file, variable, timeIndex, packing, times, layout, longitudeIndex < latitudeIndex, null, NetCdfGridGeometry.Regular);
    }

    // The geometry of the file's own latitude and longitude when they make a
    // curvilinear grid (2-D) or a mesh (both along one dimension), the cases
    // CfGrid.FindRegularAxes refuses; null otherwise.
    private static NetCdfGridGeometry? PointGeometry(NetCdfFile file)
    {
        var latitude = CfGrid.FindAxis(file, CfGrid.Axis.Latitude);
        var longitude = CfGrid.FindAxis(file, CfGrid.Axis.Longitude);
        if (latitude is null || longitude is null)
        {
            return null;
        }

        if (latitude.Dimensions.Count >= 2 || longitude.Dimensions.Count >= 2)
        {
            return NetCdfGridGeometry.Curvilinear;
        }

        return latitude.Dimensions.Count == 1 && longitude.Dimensions.Count == 1 &&
            string.Equals(latitude.Dimensions[0].Name, longitude.Dimensions[0].Name, StringComparison.Ordinal)
            ? NetCdfGridGeometry.Unstructured
            : null;
    }

    private static RegridRequiredException Refusal(NetCdfFile file, NetCdfGridGeometry geometry)
    {
        try
        {
            CfGrid.FindRegularAxes(file, PointSetRefusal);
        }
        catch (UnsupportedGridException e)
        {
            return new RegridRequiredException(e.Message, RegridSuggestion, geometry);
        }

        // FindRegularAxes refuses every file PointGeometry classifies.
        throw new InvalidOperationException("The grid was classified as curvilinear or a mesh, but its axes read as a regular grid.");
    }

    private static NetCdfWaterLevelGrid ReadRegridded(NetCdfFile file, string? variableName, double cellSize, BoundingBox? bounds)
    {
        var variable = variableName is null
            ? FindByStandardName(file)
            : CfGrid.FindNumericVariable(file, variableName);
        var placement = CfPoints.Locate(file, variable);
        if (placement.Geometry == NetCdfGridGeometry.Regular)
        {
            throw new ArgumentException(
                $"Variable '{variable.Name}' is on a regular latitude/longitude grid ({placement.Latitude.Name}, {placement.Longitude.Name}); a regrid cell size applies only to a curvilinear grid or an unstructured mesh, and a regular grid is converted as it is.",
                nameof(variableName));
        }

        var horizontal = placement.Latitude.Dimensions.Select(d => d.Name).ToList();
        var trailing = variable.Dimensions.Skip(variable.Dimensions.Count - horizontal.Count).Select(d => d.Name);
        if (variable.Dimensions.Count < horizontal.Count || !trailing.SequenceEqual(horizontal, StringComparer.Ordinal))
        {
            throw new CfConventionsException(
                $"Variable '{variable}' doesn't end with the dimensions of its positions ({string.Join(", ", horizontal)}), in that order, so it can't be read point by point.");
        }

        var (times, timeIndex) = CfGrid.ReadVariableTimes(file, variable, "the water levels");
        RequireOneLevel(variable, timeIndex, placement.SpatialRank);
        var packing = PackingFor(variable);

        var latitudes = CfPoints.ReadCoordinate(file, placement.Latitude);
        var longitudes = CfPoints.ReadCoordinate(file, placement.Longitude);
        var valid = new bool[latitudes.Length];
        var mask = placement.Geometry == NetCdfGridGeometry.Curvilinear ? CfPoints.FindMask(file, placement.Latitude.Dimensions) : null;
        double south = double.PositiveInfinity, west = double.PositiveInfinity;
        double north = double.NegativeInfinity, east = double.NegativeInfinity;
        for (int i = 0; i < latitudes.Length; i++)
        {
            if (Math.Abs(longitudes[i]) > 180)
            {
                longitudes[i] = CfPoints.NormalizeLongitude(longitudes[i]);
            }

            valid[i] = double.IsFinite(latitudes[i]) && double.IsFinite(longitudes[i]) && Math.Abs(latitudes[i]) <= 90 &&
                (mask is null || mask[i] > 0);
            if (valid[i])
            {
                south = Math.Min(south, latitudes[i]);
                north = Math.Max(north, latitudes[i]);
                west = Math.Min(west, longitudes[i]);
                east = Math.Max(east, longitudes[i]);
            }
        }

        if (!(south <= north))
        {
            throw new CfConventionsException(
                $"Variable '{variable.Name}' has no point with a valid latitude and longitude ({placement.Latitude.Name}, {placement.Longitude.Name}) that isn't masked as land.");
        }

        var extent = new BoundingBox(south, west, north, east);
        if (bounds is not null)
        {
            var clipped = new BoundingBox(
                Math.Max(south, bounds.SouthLatitude),
                Math.Max(west, bounds.WestLongitude),
                Math.Min(north, bounds.NorthLatitude),
                Math.Min(east, bounds.EastLongitude));
            if (clipped.SouthLatitude > clipped.NorthLatitude || clipped.WestLongitude > clipped.EastLongitude)
            {
                throw new ArgumentException(
                    string.Create(CultureInfo.InvariantCulture,
                        $"The bounding box {bounds.WestLongitude:0.######},{bounds.SouthLatitude:0.######},{bounds.EastLongitude:0.######},{bounds.NorthLatitude:0.######} misses the model, whose points span {west:0.######},{south:0.######},{east:0.######},{north:0.######} (west,south,east,north)."),
                    nameof(bounds));
            }

            extent = clipped;
        }

        var grid = LinearRegridder.CreateGrid(extent, cellSize);
        LinearRegridder regridder;
        if (placement.Geometry == NetCdfGridGeometry.Curvilinear)
        {
            int rows = (int)placement.Latitude.Dimensions[0].Length;
            int columns = (int)placement.Latitude.Dimensions[1].Length;
            regridder = LinearRegridder.ForCurvilinearGrid(latitudes, longitudes, rows, columns, valid, grid);
        }
        else
        {
            var triangles = FindTriangles(file, variable, placement);
            regridder = LinearRegridder.ForTriangles(latitudes, longitudes, triangles, valid, grid);
        }

        return new NetCdfWaterLevelGrid(file, variable, timeIndex, packing, times, null, false, regridder, placement.Geometry);
    }

    // The mesh's triangles as 0-based node indices, three per triangle, from
    // the file's own connectivity (UGRID 1.0 face_node_connectivity, FVCOM
    // nv, ADCIRC element); polygons are split into a fan from their first node.
    private static int[] FindTriangles(NetCdfFile file, NetCdfVariable variable, CfPoints.Placement placement)
    {
        var nodeDimension = placement.Latitude.Dimensions[0];
        int nodeCount = (int)nodeDimension.Length;
        NetCdfVariable? connectivity;
        int? defaultStart;
        bool transposed;
        if (variable.GetText("mesh") is { Length: > 0 } meshName && file.FindVariable(meshName) is { } mesh)
        {
            var location = variable.GetText("location");
            if (!string.Equals(location, "node", StringComparison.Ordinal))
            {
                throw new UnsupportedGridException(
                    $"Variable '{variable.Name}' is on the {location}s of mesh '{meshName}'. Regridding interpolates linearly between the nodes the mesh's faces join, so it needs water level on the nodes.");
            }

            connectivity = mesh.GetText("face_node_connectivity") is { Length: > 0 } name ? file.FindVariable(name) : null;
            defaultStart = 0;
            transposed = connectivity is { Dimensions.Count: 2 } &&
                string.Equals(mesh.GetText("face_dimension"), connectivity.Dimensions[1].Name, StringComparison.Ordinal);
        }
        else
        {
            connectivity = file.Variables.FirstOrDefault(v =>
                    v.IsNumeric && v.Dimensions.Count == 2 &&
                    string.Equals(v.GetText("cf_role"), "face_node_connectivity", StringComparison.Ordinal))
                ?? file.Variables.FirstOrDefault(v =>
                    v.IsNumeric && v.Dimensions.Count == 2 && v.Name is "nv" or "element");
            defaultStart = null;
            transposed = connectivity is { Dimensions.Count: 2 } &&
                connectivity.Dimensions[0].Length == 3 &&
                (connectivity.Dimensions[1].Length != 3 || connectivity.Dimensions[0].Name is "three");
        }

        if (connectivity is null || connectivity.Dimensions.Count != 2 || !connectivity.IsNumeric)
        {
            throw new UnsupportedGridException(
                $"Variable '{variable.Name}' is on an unstructured mesh ({placement.Latitude.Name}, {placement.Longitude.Name}), but the file has no triangles joining its nodes ({ConnectivityNames}), so it can't be interpolated: regridding uses the model's own triangles and doesn't make its own.");
        }

        var elementDimension = connectivity.Dimensions[transposed ? 1 : 0];
        int elements = (int)elementDimension.Length;
        int vertices = (int)connectivity.Dimensions[transposed ? 0 : 1].Length;
        if (string.Equals(elementDimension.Name, nodeDimension.Name, StringComparison.Ordinal) ||
            string.Equals(connectivity.Dimensions[transposed ? 0 : 1].Name, nodeDimension.Name, StringComparison.Ordinal))
        {
            throw new UnsupportedGridException(
                $"Variable '{variable.Name}' is on the mesh's elements ({nodeDimension.Name}), not on the nodes that '{connectivity.Name}' joins. Regridding interpolates linearly between nodes, so it needs water level on the nodes.");
        }

        if (vertices < 3)
        {
            throw new CfConventionsException(
                string.Create(CultureInfo.InvariantCulture,
                    $"The mesh connectivity '{connectivity.Name}' has {vertices} nodes per element; a face needs at least three."));
        }

        var raw = file.ReadAll(connectivity);
        double? fill = connectivity.FindAttribute("_FillValue")?.FirstNumber;
        bool IsFill(double value) => !double.IsFinite(value) || (fill is { } f && value == f);

        int start = connectivity.FindAttribute("start_index")?.FirstNumber is { } given
            ? (int)given
            : defaultStart ?? (raw.Any(value => !IsFill(value) && value == 0) ? 0 : 1);

        var triangles = new List<int>(elements * 3);
        var face = new List<int>(vertices);
        for (int element = 0; element < elements; element++)
        {
            face.Clear();
            for (int k = 0; k < vertices; k++)
            {
                double value = raw[transposed ? (k * elements) + element : (element * vertices) + k];
                if (IsFill(value) || value < start)
                {
                    continue;
                }

                long node = (long)value - start;
                if (node >= nodeCount)
                {
                    throw new CfConventionsException(
                        string.Create(CultureInfo.InvariantCulture,
                            $"Element {element} of the mesh connectivity '{connectivity.Name}' names node {(long)value} (start index {start}), but '{nodeDimension.Name}' has {nodeCount} nodes."));
                }

                face.Add((int)node);
            }

            for (int k = 1; k + 1 < face.Count; k++)
            {
                triangles.Add(face[0]);
                triangles.Add(face[k]);
                triangles.Add(face[k + 1]);
            }
        }

        return [.. triangles];
    }

    private static void RequireOneLevel(NetCdfVariable variable, int timeIndex, int spatialRank)
    {
        for (int d = 0; d < variable.Dimensions.Count - spatialRank; d++)
        {
            if (d != timeIndex && variable.Dimensions[d].Length != 1)
            {
                throw new NotSupportedException(
                    string.Create(CultureInfo.InvariantCulture,
                        $"Variable '{variable.Name}' has {variable.Dimensions[d].Length} levels along '{variable.Dimensions[d].Name}'; only a single level of water level can be read."));
            }
        }
    }

    private static CfPacking PackingFor(NetCdfVariable variable)
    {
        var units = variable.GetText("units");
        if (string.IsNullOrWhiteSpace(units))
        {
            throw new CfConventionsException(
                $"Variable '{variable.Name}' has no units, so its heights can't be read as metres. CF requires units on a water level (m, cm, mm or ft).");
        }

        var conversion = CfUnits.ConversionTo(units, WeatherUnit.Metres)
            ?? throw new CfConventionsException(
                $"Variable '{variable.Name}' has units '{units}', which aren't a length this reader converts to metres (m, cm, mm or ft).");
        return CfPacking.For(variable, conversion);
    }

    // A curvilinear grid or mesh: the variable with a water level standard
    // name anywhere in the file (its own coordinates say where it is).
    private static NetCdfVariable FindByStandardName(NetCdfFile file)
    {
        foreach (var standardName in StandardNames)
        {
            var matches = file.Variables
                .Where(v => v.IsNumeric && !v.IsCoordinateVariable &&
                    string.Equals(v.GetText("standard_name"), standardName, StringComparison.Ordinal))
                .ToList();
            if (matches.Count == 1)
            {
                return matches[0];
            }

            if (matches.Count > 1)
            {
                throw new CfConventionsException(
                    $"Several variables have standard_name '{standardName}' ({string.Join(", ", matches.Select(m => m.Name))}); name the one to read.");
            }
        }

        throw new CfConventionsException(
            $"No variable has a water level standard_name ({string.Join(", ", StandardNames)}); name the variable to read. Variables found: {CfGrid.ListVariables(file)}.");
    }

    private static NetCdfVariable FindByStandardName(NetCdfFile file, NetCdfVariable latitude, NetCdfVariable longitude)
    {
        foreach (var standardName in StandardNames)
        {
            var matches = file.Variables
                .Where(v => v.IsNumeric && !v.IsCoordinateVariable &&
                    string.Equals(v.GetText("standard_name"), standardName, StringComparison.Ordinal) &&
                    CfGrid.IndexOf(v, latitude.Dimensions[0]) >= 0 && CfGrid.IndexOf(v, longitude.Dimensions[0]) >= 0)
                .ToList();
            if (matches.Count == 1)
            {
                return matches[0];
            }

            if (matches.Count > 1)
            {
                throw new CfConventionsException(
                    $"Several variables have standard_name '{standardName}' ({string.Join(", ", matches.Select(m => m.Name))}); name the one to read.");
            }
        }

        throw new CfConventionsException(
            $"No variable on the {latitude.Name} × {longitude.Name} grid has a water level standard_name ({string.Join(", ", StandardNames)}); " +
            $"name the variable to read. Variables found: {CfGrid.ListVariables(file)}.");
    }
}
