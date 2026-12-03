using System.Globalization;
using EncDotNet.S100.Datasets.Weather;
using EncDotNet.S100.Pipelines.Coverage;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Datasets.NetCdf;

/// <summary>
/// The CF interpretation behind <see cref="NetCdfWeatherDataset"/>: finds the
/// coordinates, checks the grid, maps variables to the weather parameter
/// table and builds lazily decoded time steps. See
/// <see cref="NetCdfWeatherDataset"/> for the rules.
/// </summary>
internal static class CfWeatherReader
{
    public sealed record Result(
        WeatherGridSet GridSet,
        IReadOnlyList<DateTime> Times,
        DateTime? ReferenceTime,
        IReadOnlyList<NetCdfIgnoredVariable> Ignored);

    public static Result Read(NetCdfFile file, string? name)
    {
        try
        {
            return ReadCore(file, name);
        }
        catch (UnsupportedGridException e) when (e is not UnsupportedWeatherGridException)
        {
            // CfGrid is shared with the water level reader and throws the
            // neutral type; the weather API promises the weather one.
            throw new UnsupportedWeatherGridException(e.Message, e);
        }
    }

    private static Result ReadCore(NetCdfFile file, string? name)
    {
        var latitude = CfGrid.FindAxis(file, CfGrid.Axis.Latitude);
        var longitude = CfGrid.FindAxis(file, CfGrid.Axis.Longitude);
        if (latitude is null || longitude is null)
        {
            throw new CfConventionsException(
                $"The file has no {(latitude is null ? "latitude" : "longitude")} coordinate this reader recognises " +
                "(a variable with standard_name 'latitude'/'longitude', axis 'Y'/'X', or units 'degrees_north'/'degrees_east'), " +
                $"so it isn't a CF latitude/longitude grid. Variables found: {CfGrid.ListVariables(file)}.");
        }

        CfGrid.RequireOneDimensional(latitude, longitude);
        var time = CfGrid.FindTime(file);
        var times = time is null ? [] : CfGrid.ReadTimes(file, time);
        if (time is not null && times.Count == 0)
            throw new CfConventionsException($"The time coordinate '{time.Name}' has no values, so the fields have no valid time.");
        var referenceTime = CfGrid.FindReferenceTime(file);

        var latitudes = CfGrid.ReadCoordinate(file, latitude);
        var longitudes = CfGrid.ReadCoordinate(file, longitude);
        var latitudeIncrement = CfGrid.RegularIncrement(latitude, latitudes);
        var longitudeIncrement = CfGrid.RegularIncrement(longitude, longitudes);
        var native = new WeatherNativeGrid(
            latitudes.Length,
            longitudes.Length,
            latitudes[0],
            longitudes[0],
            latitudeIncrement,
            longitudeIncrement);

        var latitudeDimension = latitude.Dimensions[0];
        var longitudeDimension = longitude.Dimensions[0];
        var timeDimension = time?.Dimensions.Count == 1 ? time.Dimensions[0] : null;
        var coordinateNames = new HashSet<string>(StringComparer.Ordinal) { latitude.Name, longitude.Name };
        if (time is not null)
            coordinateNames.Add(time.Name);
        foreach (var variable in file.Variables)
        {
            // Cell bounds and auxiliary variables aren't data.
            if (variable.GetText("bounds") is { } bounds)
                coordinateNames.Add(bounds);
        }

        var candidates = new List<Candidate>();
        var ignored = new List<NetCdfIgnoredVariable>();
        foreach (var variable in file.Variables)
        {
            if (coordinateNames.Contains(variable.Name) || variable.IsCoordinateVariable || !variable.IsNumeric)
                continue;

            int latitudeIndex = CfGrid.IndexOf(variable, latitudeDimension);
            int longitudeIndex = CfGrid.IndexOf(variable, longitudeDimension);
            if (latitudeIndex < 0 || longitudeIndex < 0)
            {
                // Scalars and auxiliary variables (crs, forecast_reference_time) aren't on the grid.
                if (variable.Dimensions.Count >= 2)
                    ignored.Add(new(variable.Name, $"isn't on the {latitude.Name} × {longitude.Name} grid"));
                continue;
            }

            CfGrid.RequireLatitudeLongitudeMapping(file, variable);

            int rank = variable.Dimensions.Count;
            if (Math.Max(latitudeIndex, longitudeIndex) != rank - 1 || Math.Min(latitudeIndex, longitudeIndex) != rank - 2)
            {
                ignored.Add(new(variable.Name, $"doesn't end with its {latitude.Name} and {longitude.Name} dimensions"));
                continue;
            }

            int timeIndex = timeDimension is null ? -1 : CfGrid.IndexOf(variable, timeDimension);
            string? extra = null;
            for (int d = 0; d < rank - 2; d++)
            {
                if (d != timeIndex && variable.Dimensions[d].Length != 1)
                {
                    extra = string.Create(CultureInfo.InvariantCulture,
                        $"has {variable.Dimensions[d].Length} levels along '{variable.Dimensions[d].Name}'; only single-level variables are read");
                    break;
                }
            }

            if (extra is not null)
            {
                ignored.Add(new(variable.Name, extra));
                continue;
            }

            if (timeIndex < 0 && times.Count > 1)
            {
                ignored.Add(new(variable.Name, $"has no '{time!.Name}' dimension in a file with {times.Count} time steps"));
                continue;
            }

            candidates.Add(new Candidate(variable, timeIndex, longitudeIndex < latitudeIndex));
        }

        if (time is null && candidates.Count > 0)
        {
            throw new CfConventionsException(
                $"The file has no time coordinate this reader recognises (standard_name 'time', axis 'T', or units '<unit> since <time>'), so its fields have no valid time. Variables found: {CfGrid.ListVariables(file)}.");
        }

        var parameters = BuildParameters(file, candidates, times, native, ignored);
        if (!parameters.Any(p => p.IsKnown))
        {
            throw new CfConventionsException(
                "No variable on the grid has a CF standard_name the weather parameter table knows " +
                $"({string.Join(", ", WeatherParameters.All.SelectMany(d => d.CfStandardNames).Distinct())}). " +
                $"Variables found: {CfGrid.ListVariables(file)}.");
        }

        string model = ModelName(file) ?? (string.IsNullOrWhiteSpace(name) ? "NetCDF" : name);
        var origin = new WeatherOrigin(model, referenceTime ?? times.Min(), file.GetGlobalText("institution"));
        return new Result(new WeatherGridSet(origin, native, parameters), times, referenceTime, ignored);
    }

    // ---------------------------------------------------------------
    // Parameters
    // ---------------------------------------------------------------

    private static List<WeatherParameter> BuildParameters(
        NetCdfFile file,
        List<Candidate> candidates,
        IReadOnlyList<DateTime> times,
        WeatherNativeGrid native,
        List<NetCdfIgnoredVariable> ignored)
    {
        // Known parameters first, best standard name first, so the preferred
        // variable keeps the canonical id when two map to it.
        var mapped = new List<(Candidate Candidate, WeatherParameterDefinition? Definition, WeatherLevel Level, CfUnitConversion Conversion, int Preference)>();
        foreach (var candidate in candidates)
        {
            var variable = candidate.Variable;
            var level = FindLevel(file, variable);
            var standardName = variable.GetText("standard_name");
            var definition = standardName is null ? null : WeatherParameters.FindByCfStandardName(standardName);
            var conversion = CfUnitConversion.Identity;
            if (definition is not null)
            {
                var resolvedLevel = level ?? definition.Level ?? WeatherLevel.Surface;
                if (definition.Level is { } required && resolvedLevel != required)
                {
                    definition = null; // the same quantity at another level is an unknown parameter
                }
                else if (CfUnits.ConversionTo(variable.GetText("units"), definition.Unit) is { } c)
                {
                    conversion = c;
                    level = resolvedLevel;
                }
                else
                {
                    ignored.Add(new(variable.Name,
                        $"has standard_name '{standardName}' but units '{variable.GetText("units")}', which can't be converted to {WeatherUnits.GetLabel(definition.Unit)}; read as an unknown parameter"));
                    definition = null;
                }
            }

            int preference = definition is null
                ? int.MaxValue
                : IndexOf(definition.CfStandardNames, standardName!.Trim());
            mapped.Add((candidate, definition, level ?? WeatherLevel.Surface, conversion, preference));
        }

        var seen = new HashSet<(string, WeatherLevel)>();
        var parameters = new List<WeatherParameter>(mapped.Count);
        foreach (var entry in mapped.OrderBy(m => m.Preference).ThenBy(m => candidates.IndexOf(m.Candidate)))
        {
            var variable = entry.Candidate.Variable;
            var steps = BuildSteps(file, entry.Candidate, times, native, entry.Conversion);
            if (entry.Definition is { } definition && seen.Add((definition.Id, entry.Level)))
            {
                parameters.Add(new WeatherParameter(definition, entry.Level, steps, sourceName: variable.Name));
                continue;
            }

            string id = $"netcdf:{variable.Name}";
            if (!seen.Add((id, entry.Level)))
                continue;
            parameters.Add(new WeatherParameter(id, variable.GetText("units") ?? string.Empty, entry.Level, steps, sourceName: variable.Name));
        }

        // Keep the file's order for display.
        return parameters
            .OrderBy(p => candidates.FindIndex(c => c.Variable.Name == p.SourceName))
            .ToList();
    }

    private static WeatherTimeStep[] BuildSteps(
        NetCdfFile file,
        Candidate candidate,
        IReadOnlyList<DateTime> times,
        WeatherNativeGrid native,
        CfUnitConversion unit)
    {
        var variable = candidate.Variable;
        var packing = CfPacking.For(variable, unit);
        if (candidate.TimeIndex < 0)
            return [new WeatherTimeStep(times[0], ct => Decode(file, candidate, -1, native, packing, ct))];

        int count = (int)variable.Dimensions[candidate.TimeIndex].Length;
        var steps = new WeatherTimeStep[Math.Min(count, times.Count)];
        for (int t = 0; t < steps.Length; t++)
        {
            int index = t;
            steps[t] = new WeatherTimeStep(times[t], ct => Decode(file, candidate, index, native, packing, ct));
        }

        return steps;
    }

    // Reads one time slice in the file's row-major latitude × longitude order,
    // with missing values as NaN and packing and unit conversion applied.
    private static float[] Decode(NetCdfFile file, Candidate candidate, int timeStep, WeatherNativeGrid native, CfPacking packing, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var variable = candidate.Variable;
        int rank = variable.Dimensions.Count;
        var start = new long[rank];
        var count = new long[rank];
        for (int d = 0; d < rank; d++)
            count[d] = d == candidate.TimeIndex ? 1 : variable.Dimensions[d].Length;
        if (candidate.TimeIndex >= 0)
            start[candidate.TimeIndex] = timeStep;

        var raw = file.Read(variable, start, count);
        var values = new float[raw.Length];
        int rows = native.Rows, columns = native.Columns;
        for (int i = 0; i < raw.Length; i++)
        {
            // Lon-major files are transposed into latitude rows.
            int destination = candidate.LongitudeFirst ? (i % rows) * columns + i / rows : i;
            values[destination] = packing.Unpack(raw[i]);
        }

        return values;
    }

    // A single height or depth from a length-1 vertical dimension or a scalar
    // coordinate named in "coordinates"; null when the variable has none.
    private static WeatherLevel? FindLevel(NetCdfFile file, NetCdfVariable variable)
    {
        var verticals = new List<NetCdfVariable>();
        foreach (var dimension in variable.Dimensions)
        {
            if (dimension.Length == 1 && file.FindVariable(dimension.Name) is { } coordinate && IsVertical(coordinate))
                verticals.Add(coordinate);
        }

        if (variable.GetText("coordinates") is { } coordinates)
        {
            foreach (var name in coordinates.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (file.FindVariable(name) is { Dimensions.Count: 0 } scalar && IsVertical(scalar))
                    verticals.Add(scalar);
            }
        }

        foreach (var vertical in verticals)
        {
            var values = file.ReadAll(vertical);
            if (values.Length == 0 || !double.IsFinite(values[0]))
                continue;

            double value = CfGrid.UnpackCoordinate(vertical, values)[0];
            double factor = CfUnits.FactorTo(vertical.GetText("units"), WeatherUnit.Metres) ?? 1;
            double metres = value * factor;
            bool down = string.Equals(vertical.GetText("positive"), "down", StringComparison.OrdinalIgnoreCase)
                || vertical.GetText("standard_name") == "depth";
            if (Math.Abs(metres) < 1e-6)
                return WeatherLevel.Surface;
            if (!down)
                return WeatherLevel.AboveGround(Length.FromMetres(metres));
            return WeatherLevel.Other(string.Create(CultureInfo.InvariantCulture, $"{metres:0.###} m below surface"));
        }

        return null;
    }

    // The longest global attribute text taken as a model name. Longer ones are
    // descriptions or lists: HF radar "source" names every radial file, and
    // satellite analyses list their input sensors.
    internal const int MaxModelNameLength = 80;

    // The first of source, institution, creator_name and title that reads as
    // a name, or else the first one given.
    private static string? ModelName(NetCdfFile file)
    {
        string?[] candidates =
        [
            file.GetGlobalText("source"),
            file.GetGlobalText("institution"),
            file.GetGlobalText("creator_name"),
            file.GetGlobalText("title"),
        ];
        return candidates.FirstOrDefault(c => c is { Length: <= MaxModelNameLength })
            ?? candidates.FirstOrDefault(c => c is not null);
    }

    private static bool IsVertical(NetCdfVariable coordinate) =>
        string.Equals(coordinate.GetText("axis"), "Z", StringComparison.OrdinalIgnoreCase)
        || coordinate.GetText("standard_name") is "height" or "depth" or "altitude"
        || coordinate.GetText("positive") is not null;

    private static int IndexOf(IReadOnlyList<string> names, string name)
    {
        for (int i = 0; i < names.Count; i++)
        {
            if (string.Equals(names[i], name, StringComparison.Ordinal))
                return i;
        }

        return int.MaxValue;
    }

    private sealed record Candidate(NetCdfVariable Variable, int TimeIndex, bool LongitudeFirst);
}
