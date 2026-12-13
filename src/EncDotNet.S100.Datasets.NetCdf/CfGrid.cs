using System.Globalization;
using EncDotNet.S100.Datasets.Weather;
using EncDotNet.S100.Pipelines.Coverage;

namespace EncDotNet.S100.Datasets.NetCdf;

/// <summary>
/// The CF coordinate rules shared by the NetCDF readers (weather grids and
/// water level): finding latitude, longitude and time, checking that the
/// grid is a regular latitude/longitude grid, and reading CF times.
/// </summary>
internal static class CfGrid
{
    // Relative tolerance for "evenly spaced" coordinates: float32 coordinate
    // values carry about 7 significant digits.
    private const double SpacingTolerance = 1e-3;

    private static readonly string[] LatitudeUnits = ["degrees_north", "degree_north", "degree_n", "degrees_n", "degreen", "degreesn"];
    private static readonly string[] LongitudeUnits = ["degrees_east", "degree_east", "degree_e", "degrees_e", "degreee", "degreese"];

    internal enum Axis
    {
        Latitude,
        Longitude,
    }

    internal static NetCdfVariable? FindAxis(NetCdfFile file, Axis axis)
    {
        string standardName = axis == Axis.Latitude ? "latitude" : "longitude";
        string axisLetter = axis == Axis.Latitude ? "Y" : "X";
        string[] units = axis == Axis.Latitude ? LatitudeUnits : LongitudeUnits;

        NetCdfVariable? Best(Func<NetCdfVariable, bool> matches) =>
            file.Variables.Where(v => v.IsNumeric && matches(v))
                .OrderByDescending(v => v.IsCoordinateVariable)
                .ThenBy(v => v.Dimensions.Count)
                .FirstOrDefault();

        return Best(v => string.Equals(v.GetText("standard_name"), standardName, StringComparison.Ordinal))
            ?? Best(v => units.Contains(v.GetText("units")?.ToLowerInvariant()))
            ?? Best(v => string.Equals(v.GetText("axis"), axisLetter, StringComparison.OrdinalIgnoreCase) && !IsProjected(v));
    }

    /// <summary>
    /// Whether <paramref name="variable"/> holds latitudes or longitudes
    /// (<paramref name="axis"/>): by <c>standard_name</c>, by CF units, or as
    /// a coordinate variable with that <c>axis</c> (CF §4.1, §4.2).
    /// </summary>
    internal static bool IsAxis(NetCdfVariable variable, Axis axis)
    {
        if (!variable.IsNumeric || IsProjected(variable))
            return false;

        string standardName = axis == Axis.Latitude ? "latitude" : "longitude";
        string axisLetter = axis == Axis.Latitude ? "Y" : "X";
        string[] units = axis == Axis.Latitude ? LatitudeUnits : LongitudeUnits;
        return string.Equals(variable.GetText("standard_name"), standardName, StringComparison.Ordinal)
            || units.Contains(variable.GetText("units")?.ToLowerInvariant())
            || (variable.IsCoordinateVariable && string.Equals(variable.GetText("axis"), axisLetter, StringComparison.OrdinalIgnoreCase));
    }

    internal static bool IsProjected(NetCdfVariable variable) =>
        variable.GetText("standard_name") is "projection_x_coordinate" or "projection_y_coordinate" or "grid_latitude" or "grid_longitude";

    internal static void RequireOneDimensional(NetCdfVariable latitude, NetCdfVariable longitude, string? unsupportedNote = null)
    {
        if (latitude.Dimensions.Count >= 2 || longitude.Dimensions.Count >= 2)
        {
            throw new UnsupportedGridException(
                $"The grid is curvilinear: latitude and longitude are 2-D variables ({latitude}, {longitude}). Only regular latitude/longitude grids, with 1-D latitude and longitude coordinates, are supported.{unsupportedNote}");
        }

        if (latitude.Dimensions.Count != 1 || longitude.Dimensions.Count != 1)
        {
            throw new CfConventionsException(
                $"The latitude and longitude coordinates ({latitude}, {longitude}) must each be 1-D variables along their own dimension.");
        }
    }

    internal static void RequireLatitudeLongitudeMapping(NetCdfFile file, NetCdfVariable variable)
    {
        if (variable.GetText("grid_mapping") is not { Length: > 0 } mappingName)
            return;

        // CF §5.6: the attribute names a grid mapping variable (optionally
        // "name: coords" pairs in CF 1.7+); take the first variable named.
        var first = mappingName.Split([' ', ':'], StringSplitOptions.RemoveEmptyEntries)[0];
        var mapping = file.FindVariable(first);

        // A mapping the file doesn't carry says nothing against the 1-D
        // latitude and longitude coordinates the grid is read on: ERDDAP
        // subsets of the IOOS HF radar currents name "wgs84" but leave the
        // variable out (issue #1228).
        if (mapping is null)
            return;

        var gridType = mapping.GetText("grid_mapping_name");
        if (string.Equals(gridType, "latitude_longitude", StringComparison.OrdinalIgnoreCase))
            return;

        throw new UnsupportedGridException(
            $"Variable '{variable.Name}' is on a projected grid (grid_mapping '{first}', grid_mapping_name '{gridType ?? "unknown"}'). Only regular latitude/longitude grids are supported; projected grids such as Lambert conformal or polar stereographic need reprojection, which isn't supported yet.");
    }

    /// <summary>
    /// The 1-D latitude and longitude coordinates of a regular grid. Refuses
    /// a file without them, a curvilinear grid (2-D coordinates) and an
    /// unstructured mesh (both along one node dimension).
    /// <paramref name="unsupportedNote"/>, when given, ends the message
    /// refusing a curvilinear grid or a mesh (say why the caller can't use one).
    /// </summary>
    internal static (NetCdfVariable Latitude, NetCdfVariable Longitude) FindRegularAxes(NetCdfFile file, string? unsupportedNote = null)
    {
        var latitude = FindAxis(file, Axis.Latitude);
        var longitude = FindAxis(file, Axis.Longitude);
        if (latitude is null || longitude is null)
        {
            throw new CfConventionsException(
                $"The file has no {(latitude is null ? "latitude" : "longitude")} coordinate this reader recognises " +
                "(a variable with standard_name 'latitude'/'longitude', axis 'Y'/'X', or units 'degrees_north'/'degrees_east'), " +
                $"so it isn't a CF latitude/longitude grid. Variables found: {ListVariables(file)}.");
        }

        RequireOneDimensional(latitude, longitude, unsupportedNote);
        if (string.Equals(latitude.Dimensions[0].Name, longitude.Dimensions[0].Name, StringComparison.Ordinal))
        {
            throw new UnsupportedGridException(
                $"The grid is an unstructured mesh: latitude and longitude ({latitude}, {longitude}) run along the same dimension, as FVCOM and ADCIRC nodes do. " +
                $"Only regular latitude/longitude grids, with 1-D latitude and longitude along their own dimensions, are supported.{unsupportedNote}");
        }

        return (latitude, longitude);
    }

    /// <summary>The numeric variable <paramref name="name"/>.</summary>
    internal static NetCdfVariable FindNumericVariable(NetCdfFile file, string name)
    {
        var variable = file.FindVariable(name)
            ?? throw new CfConventionsException($"The file has no variable '{name}'. Variables found: {ListVariables(file)}.");
        if (!variable.IsNumeric)
        {
            throw new CfConventionsException($"Variable '{name}' holds {variable.DataType} values, not numbers.");
        }

        return variable;
    }

    /// <summary>
    /// Checks that <paramref name="variable"/> is on the latitude/longitude
    /// grid, ends with its latitude and longitude dimensions, and isn't on a
    /// UGRID mesh or a projected grid mapping.
    /// </summary>
    internal static void RequireOnGrid(
        NetCdfFile file,
        NetCdfVariable variable,
        NetCdfVariable latitude,
        NetCdfVariable longitude,
        out int latitudeIndex,
        out int longitudeIndex,
        string? unsupportedNote = null)
    {
        if (variable.FindAttribute("mesh") is not null || variable.FindAttribute("location") is not null)
        {
            throw new UnsupportedGridException(
                $"Variable '{variable.Name}' is on an unstructured (UGRID) mesh ('mesh'/'location' attributes). Only regular latitude/longitude grids are supported.{unsupportedNote}");
        }

        latitudeIndex = IndexOf(variable, latitude.Dimensions[0]);
        longitudeIndex = IndexOf(variable, longitude.Dimensions[0]);
        if (latitudeIndex < 0 || longitudeIndex < 0)
        {
            throw new CfConventionsException(
                $"Variable '{variable}' isn't on the {latitude.Name} × {longitude.Name} grid. Variables found: {ListVariables(file)}.");
        }

        RequireLatitudeLongitudeMapping(file, variable);

        int rank = variable.Dimensions.Count;
        if (Math.Max(latitudeIndex, longitudeIndex) != rank - 1 || Math.Min(latitudeIndex, longitudeIndex) != rank - 2)
        {
            throw new CfConventionsException(
                $"Variable '{variable}' doesn't end with its {latitude.Name} and {longitude.Name} dimensions, so it can't be read as a grid.");
        }
    }

    /// <summary>
    /// The file's valid times and the index of <paramref name="variable"/>'s
    /// time dimension (−1 when it has none, which a single time allows).
    /// <paramref name="subject"/> names what the variable holds in messages,
    /// such as "the water levels".
    /// </summary>
    /// <remarks>
    /// FVCOM's integer <c>Itime</c> and <c>Itime2</c>, when well formed along
    /// one of the variable's dimensions, give exact times and are preferred
    /// over the float <c>time</c>, whatever it says (float32 modified Julian
    /// days resolve only 337.5 s). A file with <c>Itime</c> or <c>Itime2</c>
    /// that can't be read falls back to the <c>Times</c> strings, then to the
    /// CF time coordinate; so does a file whose CF time coordinate is missing
    /// or has units this reader can't parse. Other files are read from the CF
    /// time coordinate alone (<see cref="FvcomTimes"/>).
    /// </remarks>
    internal static (IReadOnlyList<DateTime> Times, int TimeIndex) ReadVariableTimes(NetCdfFile file, NetCdfVariable variable, string subject)
    {
        if (FvcomTimes.ReadIntegerTimes(file, variable) is { } integerTimes)
            return integerTimes;

        var time = FindTime(file);
        if ((FvcomTimes.HasIntegerTimes(file) || !HasReadableUnits(time)) &&
            FvcomTimes.ReadTimeStrings(file, variable) is { } stringTimes)
        {
            return stringTimes;
        }

        if (time is null)
        {
            throw new CfConventionsException(
                $"The file has no time coordinate this reader recognises (standard_name 'time', axis 'T', or units '<unit> since <time>'), so {subject} have no valid time. Variables found: {ListVariables(file)}.");
        }

        var times = ReadTimes(file, time);
        if (times.Count == 0)
        {
            throw new CfConventionsException($"The time coordinate '{time.Name}' has no values, so {subject} have no valid time.");
        }

        int timeIndex = time.Dimensions.Count == 1 ? IndexOf(variable, time.Dimensions[0]) : -1;
        if (timeIndex < 0 && times.Count > 1)
        {
            throw new CfConventionsException($"Variable '{variable.Name}' has no '{time.Name}' dimension in a file with {times.Count} time steps.");
        }

        if (timeIndex >= 0 && variable.Dimensions[timeIndex].Length != times.Count)
        {
            throw new CfConventionsException(
                string.Create(CultureInfo.InvariantCulture,
                    $"Variable '{variable.Name}' has {variable.Dimensions[timeIndex].Length} steps along '{variable.Dimensions[timeIndex].Name}', but the time coordinate '{time.Name}' has {times.Count} values."));
        }

        return (times, timeIndex);
    }

    /// <summary>
    /// The layout that normalises the regular grid on
    /// <paramref name="latitude"/> and <paramref name="longitude"/>: south-west
    /// origin, rows north, longitudes within −180° to 180°.
    /// </summary>
    /// <exception cref="UnsupportedGridException">The grid isn't regular, or the layout can't normalise it.</exception>
    internal static WeatherGridLayout RegularLayout(NetCdfFile file, NetCdfVariable latitude, NetCdfVariable longitude)
    {
        var latitudes = ReadCoordinate(file, latitude);
        var longitudes = ReadCoordinate(file, longitude);
        var native = new WeatherNativeGrid(
            latitudes.Length,
            longitudes.Length,
            latitudes[0],
            longitudes[0],
            RegularIncrement(latitude, latitudes),
            RegularIncrement(longitude, longitudes));
        try
        {
            return WeatherGridLayout.Create(native);
        }
        catch (UnsupportedWeatherGridException e)
        {
            // The layout is shared with the weather model; a product grid
            // reports the same reason under the neutral type.
            throw new UnsupportedGridException(e.Message, e);
        }
    }

    /// <summary>
    /// Reads one time step of a gridded variable, unpacked and normalised to
    /// <paramref name="layout"/>: row-major, south row first, missing values
    /// as NaN. <paramref name="fixedIndices"/> gives the index along each
    /// other leading dimension (a level), or 0 when the array is shorter.
    /// </summary>
    internal static float[] ReadStep(
        NetCdfFile file,
        NetCdfVariable variable,
        int timeDimension,
        int step,
        IReadOnlyDictionary<int, int>? fixedIndices,
        bool longitudeFirst,
        CfPacking packing,
        WeatherGridLayout layout)
    {
        int rank = variable.Dimensions.Count;
        var start = new long[rank];
        var count = new long[rank];
        for (int d = 0; d < rank; d++)
        {
            if (d == timeDimension)
            {
                start[d] = step;
                count[d] = 1;
            }
            else if (fixedIndices is not null && fixedIndices.TryGetValue(d, out int index))
            {
                start[d] = index;
                count[d] = 1;
            }
            else
            {
                count[d] = variable.Dimensions[d].Length;
            }
        }

        var raw = file.Read(variable, start, count);
        var native = layout.Native;
        int rows = native.Rows, columns = native.Columns;
        var values = new float[raw.Length];
        for (int i = 0; i < raw.Length; i++)
        {
            // Longitude-major variables are transposed into latitude rows.
            int destination = longitudeFirst ? (i % rows) * columns + i / rows : i;
            values[destination] = packing.Unpack(raw[i]);
        }

        return layout.Normalize(values);
    }

    private static bool HasReadableUnits(NetCdfVariable? time)
    {
        if (time?.GetText("units") is not { } units)
            return false;

        try
        {
            CfTimeUnits.Parse(units, time.GetText("calendar"));
            return true;
        }
        catch (CfConventionsException)
        {
            return false;
        }
    }

    internal static NetCdfVariable? FindTime(NetCdfFile file)
    {
        static bool IsReferenceOrPeriod(NetCdfVariable v) =>
            v.GetText("standard_name") is "forecast_reference_time" or "forecast_period";

        static bool HasTimeUnits(NetCdfVariable v) =>
            v.GetText("units") is { } units && units.Contains(" since ", StringComparison.OrdinalIgnoreCase);

        NetCdfVariable? Best(Func<NetCdfVariable, bool> matches) =>
            file.Variables.Where(v => v.IsNumeric && v.Dimensions.Count <= 1 && !IsReferenceOrPeriod(v) && matches(v))
                .OrderByDescending(v => v.IsCoordinateVariable)
                .FirstOrDefault();

        return Best(v => string.Equals(v.GetText("standard_name"), "time", StringComparison.Ordinal))
            ?? Best(v => string.Equals(v.GetText("axis"), "T", StringComparison.OrdinalIgnoreCase))
            ?? Best(v => v.IsCoordinateVariable && HasTimeUnits(v));
    }

    internal static IReadOnlyList<DateTime> ReadTimes(NetCdfFile file, NetCdfVariable time)
    {
        var units = time.GetText("units")
            ?? throw new CfConventionsException($"The time coordinate '{time.Name}' has no units, so its values can't be read as times.");
        var parsed = CfTimeUnits.Parse(units, time.GetText("calendar"));
        var values = UnpackCoordinate(time, file.ReadAll(time));
        var result = new DateTime[values.Length];
        for (int i = 0; i < values.Length; i++)
            result[i] = parsed.ToUtc(values[i]);
        return result;
    }

    internal static DateTime? FindReferenceTime(NetCdfFile file)
    {
        foreach (var variable in file.Variables)
        {
            if (!string.Equals(variable.GetText("standard_name"), "forecast_reference_time", StringComparison.Ordinal) ||
                !variable.IsNumeric || variable.Dimensions.Count > 1 || variable.GetText("units") is not { } units)
            {
                continue;
            }

            var values = file.ReadAll(variable);
            if (values.Length > 0 && double.IsFinite(values[0]))
                return CfTimeUnits.Parse(units, variable.GetText("calendar")).ToUtc(UnpackCoordinate(variable, values)[0]);
        }

        foreach (var name in (string[])["forecast_reference_time", "reference_time", "run_time", "model_run_time"])
        {
            if (CfTimeUnits.ParseTime(file.GetGlobalText(name)) is { } time)
                return time;
        }

        return null;
    }

    internal static double[] ReadCoordinate(NetCdfFile file, NetCdfVariable coordinate)
    {
        var values = UnpackCoordinate(coordinate, file.ReadAll(coordinate));
        if (values.Length < 2)
        {
            throw new UnsupportedGridException(
                string.Create(CultureInfo.InvariantCulture,
                    $"The '{coordinate.Name}' coordinate has {values.Length} point(s); a grid needs at least two along latitude and longitude to know its spacing."));
        }

        return values;
    }

    internal static double[] UnpackCoordinate(NetCdfVariable coordinate, double[] raw)
    {
        double scale = coordinate.FindAttribute("scale_factor")?.FirstNumber ?? 1;
        double offset = coordinate.FindAttribute("add_offset")?.FirstNumber ?? 0;
        if (scale == 1 && offset == 0)
            return raw;
        return raw.Select(v => v * scale + offset).ToArray();
    }

    internal static double RegularIncrement(NetCdfVariable coordinate, double[] values)
    {
        double increment = (values[^1] - values[0]) / (values.Length - 1);
        double tolerance = Math.Abs(increment) * SpacingTolerance + 1e-9;
        for (int i = 1; i < values.Length; i++)
        {
            double step = values[i] - values[i - 1];
            if (!double.IsFinite(step) || Math.Abs(step - increment) > tolerance)
            {
                throw new UnsupportedGridException(
                    string.Create(CultureInfo.InvariantCulture,
                        $"The '{coordinate.Name}' coordinate isn't evenly spaced (step {step:0.######}° between points {i - 1} and {i}, against {increment:0.######}° on average), so the grid isn't a regular latitude/longitude grid (it may be a Gaussian grid). Only regular grids are supported."));
            }
        }

        return increment;
    }

    internal static int IndexOf(NetCdfVariable variable, NetCdfDimension dimension)
    {
        for (int i = 0; i < variable.Dimensions.Count; i++)
        {
            if (string.Equals(variable.Dimensions[i].Name, dimension.Name, StringComparison.Ordinal))
                return i;
        }

        return -1;
    }

    internal static string ListVariables(NetCdfFile file)
    {
        if (file.Variables.Count == 0)
            return "none";

        return string.Join(", ", file.Variables.Select(v =>
            v.GetText("standard_name") is { } standardName ? $"{v} [{standardName}]" : v.ToString()));
    }
}
