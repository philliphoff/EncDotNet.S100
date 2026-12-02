using System.Globalization;
using EncDotNet.S100.Datasets.Weather;
using EncDotNet.S100.Pipelines.Coverage;

namespace EncDotNet.S100.Datasets.NetCdf;

/// <summary>
/// A water level (sea surface height) variable of a NetCDF-CF model file on a
/// regular latitude/longitude grid: the grid, the valid times, and the
/// heights at each time in metres, read when asked for. It's the input of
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
/// Curvilinear grids (2-D latitude and longitude, as ROMS writes), unstructured
/// meshes (latitude and longitude along one node dimension, or a UGRID
/// <c>mesh</c>, as FVCOM writes), projected grids and uneven spacing throw
/// <see cref="UnsupportedGridException"/>. The curvilinear and mesh refusals
/// say why: S-104 Edition 2.0.0 allows only
/// data coding format 2, a regular grid, so the model's own points can't be
/// written as S-104 (unlike S-111, see <see cref="NetCdfCurrentGrid"/>), and
/// regridding isn't supported. A variable with several
/// levels along another dimension throws <see cref="NotSupportedException"/>;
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
    private readonly WeatherGridLayout _layout;

    private NetCdfWaterLevelGrid(
        NetCdfFile file,
        NetCdfVariable variable,
        int timeIndex,
        bool longitudeFirst,
        CfPacking packing,
        WeatherGridLayout layout,
        IReadOnlyList<DateTime> times,
        DateTime? referenceTime)
    {
        File = file;
        _variable = variable;
        _timeIndex = timeIndex;
        _longitudeFirst = longitudeFirst;
        _packing = packing;
        _layout = layout;
        Times = times;
        ReferenceTime = referenceTime;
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
    /// −180° to 180°.
    /// </summary>
    public GridMetadata Grid { get; }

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
    /// <param name="variableName">The variable to read, or <see langword="null"/> to find one by <see cref="StandardNames"/>.</param>
    /// <returns>The grid; dispose it to close the file.</returns>
    /// <exception cref="NetCdfFormatException">The file isn't NetCDF this reader supports.</exception>
    /// <exception cref="CfConventionsException">
    /// The file has no latitude, longitude or time coordinate, the variable
    /// isn't there, isn't on the grid or has no length units, or no variable
    /// has a water level standard name.
    /// </exception>
    /// <exception cref="UnsupportedGridException">The grid isn't a regular latitude/longitude grid.</exception>
    /// <exception cref="NotSupportedException">The variable has several levels.</exception>
    public static NetCdfWaterLevelGrid Open(string path, string? variableName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return Read(NetCdfFile.Open(path), variableName);
    }

    /// <summary>Opens a NetCDF stream and finds its water level variable.</summary>
    /// <param name="stream">A readable, seekable stream.</param>
    /// <param name="variableName">The variable to read, or <see langword="null"/> to find one by <see cref="StandardNames"/>.</param>
    /// <param name="leaveOpen">Whether to leave the stream open when the grid is disposed.</param>
    /// <returns>The grid; dispose it to close the file.</returns>
    /// <exception cref="NetCdfFormatException">The stream isn't NetCDF this reader supports.</exception>
    /// <exception cref="CfConventionsException">See <see cref="Open(string, string?)"/>.</exception>
    /// <exception cref="UnsupportedGridException">The grid isn't a regular latitude/longitude grid.</exception>
    /// <exception cref="NotSupportedException">The variable has several levels.</exception>
    public static NetCdfWaterLevelGrid Open(Stream stream, string? variableName = null, bool leaveOpen = false) =>
        Read(NetCdfFile.Open(stream, leaveOpen), variableName);

    /// <summary>
    /// Finds the water level variable of an open NetCDF file. The grid takes
    /// ownership of the file and disposes it, also when this throws.
    /// </summary>
    /// <param name="file">The file.</param>
    /// <param name="variableName">The variable to read, or <see langword="null"/> to find one by <see cref="StandardNames"/>.</param>
    /// <returns>The grid.</returns>
    /// <exception cref="CfConventionsException">See <see cref="Open(string, string?)"/>.</exception>
    /// <exception cref="UnsupportedGridException">The grid isn't a regular latitude/longitude grid.</exception>
    /// <exception cref="NotSupportedException">The variable has several levels.</exception>
    public static NetCdfWaterLevelGrid Read(NetCdfFile file, string? variableName = null)
    {
        ArgumentNullException.ThrowIfNull(file);
        try
        {
            return ReadCore(file, string.IsNullOrWhiteSpace(variableName) ? null : variableName.Trim());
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
    /// heights as <see cref="float.NaN"/>.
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

        return CfGrid.ReadStep(File, _variable, _timeIndex, timeIndex, null, _longitudeFirst, _packing, _layout);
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
        " S-104 Edition 2.0.0 allows only data coding format 2, a regular grid (Table 10-1), so the model's own points can't be written; they would need regridding to a regular grid, which isn't supported.";

    private static NetCdfWaterLevelGrid ReadCore(NetCdfFile file, string? variableName)
    {
        var (latitude, longitude) = CfGrid.FindRegularAxes(file, PointSetRefusal);
        var variable = variableName is null
            ? FindByStandardName(file, latitude, longitude)
            : CfGrid.FindNumericVariable(file, variableName);
        CfGrid.RequireOnGrid(file, variable, latitude, longitude, out int latitudeIndex, out int longitudeIndex, PointSetRefusal);

        var (times, timeIndex) = CfGrid.ReadVariableTimes(file, variable, "the water levels");

        int rank = variable.Dimensions.Count;
        for (int d = 0; d < rank - 2; d++)
        {
            if (d != timeIndex && variable.Dimensions[d].Length != 1)
            {
                throw new NotSupportedException(
                    string.Create(CultureInfo.InvariantCulture,
                        $"Variable '{variable.Name}' has {variable.Dimensions[d].Length} levels along '{variable.Dimensions[d].Name}'; only a single level of water level can be read."));
            }
        }

        var units = variable.GetText("units");
        if (string.IsNullOrWhiteSpace(units))
        {
            throw new CfConventionsException(
                $"Variable '{variable.Name}' has no units, so its heights can't be read as metres. CF requires units on a water level (m, cm, mm or ft).");
        }

        var conversion = CfUnits.ConversionTo(units, WeatherUnit.Metres)
            ?? throw new CfConventionsException(
                $"Variable '{variable.Name}' has units '{units}', which aren't a length this reader converts to metres (m, cm, mm or ft).");

        return new NetCdfWaterLevelGrid(
            file,
            variable,
            timeIndex,
            longitudeIndex < latitudeIndex,
            CfPacking.For(variable, conversion),
            CfGrid.RegularLayout(file, latitude, longitude),
            times,
            CfGrid.FindReferenceTime(file));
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
