using System.Globalization;
using EncDotNet.S100.Datasets.Weather;
using EncDotNet.S100.Pipelines.Coverage;

namespace EncDotNet.S100.Datasets.NetCdf;

/// <summary>
/// A vertical datum separation surface in a NetCDF-CF file: one variable of
/// offsets, in metres, on a regular latitude/longitude grid, such as the
/// height of mean sea level above a chart datum (a VDatum-style MSL → LAT or
/// MLLW grid), read whole. It's the input of the gridded datum offset of
/// <c>NetCdfWaterLevelConverter</c> in EncDotNet.S100.Datasets.Pipelines
/// (<c>s100 s104 convert --datum-offset-grid</c>).
/// </summary>
/// <remarks>
/// <para>
/// Nothing here says which datum lies above which: the values are the file's,
/// converted to metres, and the caller states what they mean.
/// </para>
/// <para>
/// The variable is the one named, or else the only numeric variable on the
/// latitude × longitude grid with length units (m, cm, mm or ft) that isn't a
/// coordinate. The coordinates follow the same CF rules as
/// <see cref="NetCdfWaterLevelGrid"/>: 1-D, evenly spaced latitude and
/// longitude, normalised to a south-west origin with rows running north and
/// longitudes within −180° to 180° (a 0° to 360° grid on one side of 180° is
/// shifted, a global one rotated). Packing (<c>scale_factor</c>,
/// <c>add_offset</c>) and missing values (<c>_FillValue</c>,
/// <c>missing_value</c>, the valid range) are applied, with missing offsets as
/// <see cref="float.NaN"/>. Units must be given and be a length; they're
/// converted to metres.
/// </para>
/// <para>
/// Other dimensions (a time or a level) must have length 1: an offset grid is
/// one surface. Curvilinear grids, meshes, projected grids, uneven spacing and
/// a regional grid across the antimeridian throw
/// <see cref="UnsupportedGridException"/>.
/// </para>
/// </remarks>
public sealed class NetCdfDatumOffsetGrid
{
    // Ends the refusal of a curvilinear grid or a mesh.
    private const string RegularOnly = " A datum offset grid must be a regular latitude/longitude grid.";

    private readonly float[] _offsets;

    private NetCdfDatumOffsetGrid(NetCdfVariable variable, GridMetadata grid, float[] offsets)
    {
        VariableName = variable.Name;
        StandardName = variable.GetText("standard_name") is { Length: > 0 } standardName ? standardName : null;
        LongName = variable.GetText("long_name") is { Length: > 0 } longName ? longName : null;
        Units = variable.GetText("units") ?? string.Empty;
        Grid = grid;
        _offsets = offsets;
    }

    /// <summary>The name of the offset variable.</summary>
    public string VariableName { get; }

    /// <summary>The variable's <c>standard_name</c>, or <see langword="null"/> when it has none.</summary>
    public string? StandardName { get; }

    /// <summary>The variable's <c>long_name</c>, or <see langword="null"/> when it has none.</summary>
    public string? LongName { get; }

    /// <summary>The variable's <c>units</c> as the file gives them; <see cref="Offsets"/> are in metres.</summary>
    public string Units { get; }

    /// <summary>
    /// The normalised grid, in degrees (WGS 84): the origin is the south-west
    /// node, rows run north and columns east, and longitudes are within
    /// −180° to 180°.
    /// </summary>
    public GridMetadata Grid { get; }

    /// <summary>
    /// The offsets in metres, row-major on <see cref="Grid"/>
    /// (<c>row × NumColumns + column</c>, the south row first), with missing
    /// offsets as <see cref="float.NaN"/>.
    /// </summary>
    public IReadOnlyList<float> Offsets => _offsets;

    /// <summary>Reads the offset grid of a NetCDF file.</summary>
    /// <param name="path">The file.</param>
    /// <param name="variableName">The offset variable, or <see langword="null"/> to find it.</param>
    /// <returns>The grid; the file is closed.</returns>
    /// <exception cref="NetCdfFormatException">The file isn't NetCDF this reader supports.</exception>
    /// <exception cref="CfConventionsException">
    /// The file has no latitude or longitude coordinate, the variable isn't
    /// there, isn't on the grid or has no length units, or no single variable
    /// is an offset grid.
    /// </exception>
    /// <exception cref="UnsupportedGridException">The grid isn't a regular latitude/longitude grid.</exception>
    /// <exception cref="NotSupportedException">The variable has several times or levels.</exception>
    public static NetCdfDatumOffsetGrid Open(string path, string? variableName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        using var file = NetCdfFile.Open(path);
        return Read(file, variableName);
    }

    /// <summary>Reads the offset grid of a NetCDF stream.</summary>
    /// <param name="stream">A readable, seekable stream.</param>
    /// <param name="variableName">The offset variable, or <see langword="null"/> to find it.</param>
    /// <param name="leaveOpen">Whether to leave the stream open.</param>
    /// <returns>The grid.</returns>
    /// <exception cref="NetCdfFormatException">The stream isn't NetCDF this reader supports.</exception>
    /// <exception cref="CfConventionsException">See <see cref="Open(string, string?)"/>.</exception>
    /// <exception cref="UnsupportedGridException">The grid isn't a regular latitude/longitude grid.</exception>
    /// <exception cref="NotSupportedException">The variable has several times or levels.</exception>
    public static NetCdfDatumOffsetGrid Open(Stream stream, string? variableName = null, bool leaveOpen = false)
    {
        using var file = NetCdfFile.Open(stream, leaveOpen);
        return Read(file, variableName);
    }

    /// <summary>
    /// Reads the offset grid of an open NetCDF file. The file stays open; the
    /// caller disposes it.
    /// </summary>
    /// <param name="file">The file.</param>
    /// <param name="variableName">The offset variable, or <see langword="null"/> to find it.</param>
    /// <returns>The grid.</returns>
    /// <exception cref="CfConventionsException">See <see cref="Open(string, string?)"/>.</exception>
    /// <exception cref="UnsupportedGridException">The grid isn't a regular latitude/longitude grid.</exception>
    /// <exception cref="NotSupportedException">The variable has several times or levels.</exception>
    public static NetCdfDatumOffsetGrid Read(NetCdfFile file, string? variableName = null)
    {
        ArgumentNullException.ThrowIfNull(file);
        var name = string.IsNullOrWhiteSpace(variableName) ? null : variableName.Trim();

        var (latitude, longitude) = CfGrid.FindRegularAxes(file, RegularOnly);
        var variable = name is null
            ? FindOffsetVariable(file, latitude, longitude)
            : CfGrid.FindNumericVariable(file, name);
        CfGrid.RequireOnGrid(file, variable, latitude, longitude, out int latitudeIndex, out int longitudeIndex, RegularOnly);

        var fixedIndices = new Dictionary<int, int>();
        for (int d = 0; d < variable.Dimensions.Count - 2; d++)
        {
            if (variable.Dimensions[d].Length != 1)
            {
                throw new NotSupportedException(
                    string.Create(CultureInfo.InvariantCulture,
                        $"Variable '{variable.Name}' has {variable.Dimensions[d].Length} values along '{variable.Dimensions[d].Name}'; a datum offset grid is one surface, so other dimensions must have length 1."));
            }

            fixedIndices[d] = 0;
        }

        var units = variable.GetText("units");
        if (string.IsNullOrWhiteSpace(units))
        {
            throw new CfConventionsException(
                $"Variable '{variable.Name}' has no units, so its offsets can't be read as metres. A datum offset grid needs length units (m, cm, mm or ft).");
        }

        var conversion = CfUnits.ConversionTo(units, WeatherUnit.Metres)
            ?? throw new CfConventionsException(
                $"Variable '{variable.Name}' has units '{units}', which aren't a length this reader converts to metres (m, cm, mm or ft), so it can't be read as a datum offset.");
        var packing = CfPacking.For(variable, conversion);
        var layout = CfGrid.RegularLayout(file, latitude, longitude);
        var offsets = CfGrid.ReadStep(file, variable, -1, 0, fixedIndices, longitudeIndex < latitudeIndex, packing, layout);

        var normalised = layout.Grid;
        var grid = new GridMetadata
        {
            NumRows = normalised.Rows,
            NumColumns = normalised.Columns,
            OriginLatitude = normalised.OriginLatitude,
            OriginLongitude = normalised.OriginLongitude,
            SpacingLatitudinal = normalised.SpacingLatitudinal,
            SpacingLongitudinal = normalised.SpacingLongitudinal,
        };
        return new NetCdfDatumOffsetGrid(variable, grid, offsets);
    }

    // The only non-coordinate numeric variable on the grid with length units.
    private static NetCdfVariable FindOffsetVariable(NetCdfFile file, NetCdfVariable latitude, NetCdfVariable longitude)
    {
        var candidates = file.Variables
            .Where(v => v.IsNumeric && !v.IsCoordinateVariable &&
                CfGrid.IndexOf(v, latitude.Dimensions[0]) >= 0 && CfGrid.IndexOf(v, longitude.Dimensions[0]) >= 0 &&
                v.GetText("units") is { Length: > 0 } units && CfUnits.ConversionTo(units, WeatherUnit.Metres) is not null)
            .ToList();
        return candidates.Count switch
        {
            1 => candidates[0],
            0 => throw new CfConventionsException(
                $"No variable on the {latitude.Name} × {longitude.Name} grid has length units (m, cm, mm or ft), so the file has no datum offset to read. Variables found: {CfGrid.ListVariables(file)}."),
            _ => throw new CfConventionsException(
                $"Several variables on the {latitude.Name} × {longitude.Name} grid have length units ({string.Join(", ", candidates.Select(c => c.Name))}); name the offset variable to read."),
        };
    }
}
