using System.Globalization;
using EncDotNet.S100.Datasets.Weather;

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

    internal static bool IsProjected(NetCdfVariable variable) =>
        variable.GetText("standard_name") is "projection_x_coordinate" or "projection_y_coordinate" or "grid_latitude" or "grid_longitude";

    internal static void RequireOneDimensional(NetCdfVariable latitude, NetCdfVariable longitude)
    {
        if (latitude.Dimensions.Count >= 2 || longitude.Dimensions.Count >= 2)
        {
            throw new UnsupportedWeatherGridException(
                $"The grid is curvilinear: latitude and longitude are 2-D variables ({latitude}, {longitude}). Only regular latitude/longitude grids, with 1-D latitude and longitude coordinates, are supported.");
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

        throw new UnsupportedWeatherGridException(
            $"Variable '{variable.Name}' is on a projected grid (grid_mapping '{first}', grid_mapping_name '{gridType ?? "unknown"}'). Only regular latitude/longitude grids are supported; projected grids such as Lambert conformal or polar stereographic need reprojection, which isn't supported yet.");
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
            throw new UnsupportedWeatherGridException(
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
                throw new UnsupportedWeatherGridException(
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
