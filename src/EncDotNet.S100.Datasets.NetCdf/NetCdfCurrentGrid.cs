using System.Globalization;
using EncDotNet.S100.Datasets.Weather;
using EncDotNet.S100.Pipelines.Coverage;

namespace EncDotNet.S100.Datasets.NetCdf;

/// <summary>
/// The surface currents of a NetCDF-CF model file on a regular
/// latitude/longitude grid: the grid, the valid times, the level read, and
/// the speed (knots) and direction (degrees true, toward which the current
/// flows) at each time, read when asked for. It's the input of
/// <c>NetCdfCurrentConverter</c> in EncDotNet.S100.Datasets.Pipelines (and
/// <c>s100 s111 convert</c>), and is kept apart from the weather grid model.
/// </summary>
/// <remarks>
/// <para>
/// <b>Variables.</b> The currents are the variables named in
/// <see cref="NetCdfCurrentGridOptions"/>, or else the first pair of
/// variables on the grid with these CF standard names: eastward and
/// northward velocity (<c>eastward_sea_water_velocity</c> and
/// <c>northward_sea_water_velocity</c>, as HYCOM and Copernicus Marine
/// write); the same at the surface (<c>surface_eastward_sea_water_velocity</c>
/// and <c>surface_northward_sea_water_velocity</c>, as HF radar writes); or
/// speed and direction (<c>sea_water_speed</c> with
/// <c>sea_water_velocity_to_direction</c> or
/// <c>direction_of_sea_water_velocity</c>).
/// </para>
/// <para>
/// <b>Units and direction.</b> Velocities and speeds are converted to knots
/// from m/s, cm/s, km/h or knots; a variable without units is refused.
/// Direction is computed from velocity as <c>atan2(u, v)</c>: the direction
/// toward which the current flows, clockwise from true north (north 0°,
/// east 90°), the convention of S-111 and of CF's <c>_to_direction</c>. A
/// calm current has speed 0 and direction 0. A direction variable must say
/// which way it points in its <c>standard_name</c>; a
/// <c>sea_water_velocity_from_direction</c> is turned round by 180°.
/// Packing and missing values are applied as for
/// <see cref="NetCdfWaterLevelGrid"/>, and a node missing either component
/// is missing in both.
/// </para>
/// <para>
/// <b>Level.</b> A variable with one level is read at that level, and
/// <see cref="Depth"/> is the depth the file gives it (a length-1 vertical
/// coordinate or a scalar one in <c>coordinates</c>), 0 m for the
/// <c>surface_</c> standard names, the depth given in the options, or else
/// <see langword="null"/>: nothing is assumed. A variable with several levels
/// needs a vertical coordinate in units of length with a CF <c>positive</c>
/// direction (or <c>standard_name</c> <c>depth</c> or <c>height</c>); the
/// shallowest level is read unless the options pick another by depth.
/// Terrain-following levels (sigma, s-coordinates) and levels without units
/// are refused, since the surface can't be identified.
/// </para>
/// <para>
/// <b>Grids.</b> The grid rules are those of <see cref="NetCdfWaterLevelGrid"/>:
/// curvilinear grids (ROMS), unstructured meshes (FVCOM, UGRID), projected
/// grids and uneven spacing throw <see cref="UnsupportedGridException"/>.
/// </para>
/// <para>
/// Not for navigation: model output isn't official S-100 data.
/// </para>
/// </remarks>
public sealed class NetCdfCurrentGrid : IDisposable
{
    // Depths that differ by less than this are the same level.
    private const double DepthTolerance = 0.01;

    private static readonly (string First, string[] Second, NetCdfCurrentComponents Components)[] StandardNamePairs =
    [
        ("eastward_sea_water_velocity", ["northward_sea_water_velocity"], NetCdfCurrentComponents.Velocity),
        ("surface_eastward_sea_water_velocity", ["surface_northward_sea_water_velocity"], NetCdfCurrentComponents.Velocity),
        ("sea_water_speed", ["sea_water_velocity_to_direction", "direction_of_sea_water_velocity"], NetCdfCurrentComponents.SpeedAndDirection),
    ];

    private readonly NetCdfVariable _first;
    private readonly NetCdfVariable _second;
    private readonly CfPacking _firstPacking;
    private readonly CfPacking _secondPacking;
    private readonly int _timeIndex;
    private readonly bool _longitudeFirst;
    private readonly IReadOnlyDictionary<int, int>? _levelIndex;
    private readonly WeatherGridLayout _layout;
    private readonly double _directionOffset;

    private NetCdfCurrentGrid(
        NetCdfFile file,
        Selection selection,
        int timeIndex,
        bool longitudeFirst,
        Level level,
        WeatherGridLayout layout,
        IReadOnlyList<DateTime> times)
    {
        File = file;
        _first = selection.First;
        _second = selection.Second;
        _firstPacking = selection.FirstPacking;
        _secondPacking = selection.SecondPacking;
        _directionOffset = selection.DirectionOffset;
        Components = selection.Components;
        _timeIndex = timeIndex;
        _longitudeFirst = longitudeFirst;
        _levelIndex = level.Dimension >= 0 ? new Dictionary<int, int> { [level.Dimension] = level.Index } : null;
        Depth = level.Depth;
        LevelCount = level.Count;
        _layout = layout;
        Times = times;
        ReferenceTime = CfGrid.FindReferenceTime(file);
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

    /// <summary>The file underneath, kept open until the grid is disposed.</summary>
    public NetCdfFile File { get; }

    /// <summary>The file's format.</summary>
    public NetCdfFormat Format => File.Format;

    /// <summary>Whether the currents are read from velocity or from speed and direction.</summary>
    public NetCdfCurrentComponents Components { get; }

    /// <summary>
    /// The variables read: eastward then northward velocity, or speed then
    /// direction (<see cref="Components"/>).
    /// </summary>
    public IReadOnlyList<string> VariableNames => [_first.Name, _second.Name];

    /// <summary>The variables' <c>standard_name</c>s, in the order of <see cref="VariableNames"/>; <see langword="null"/> for none.</summary>
    public IReadOnlyList<string?> StandardNames => [StandardNameOf(_first), StandardNameOf(_second)];

    /// <summary>The variables' <c>units</c> as the file gives them, in the order of <see cref="VariableNames"/>.</summary>
    public IReadOnlyList<string> Units => [_first.GetText("units") ?? string.Empty, _second.GetText("units") ?? string.Empty];

    /// <summary>
    /// The depth of the level read, in metres below the sea surface (0 at
    /// the surface, negative above it), or <see langword="null"/> when the
    /// file doesn't say and none was given.
    /// </summary>
    public double? Depth { get; }

    /// <summary>The number of levels the variables have: 1 for a single level.</summary>
    public int LevelCount { get; }

    /// <summary>
    /// The normalised grid, in degrees (WGS 84): the origin is the south-west
    /// node, rows run north and columns east, and longitudes are within
    /// −180° to 180°.
    /// </summary>
    public GridMetadata Grid { get; }

    /// <summary>The valid times, in UTC, in the file's order; one per step <see cref="ReadCurrents"/> reads.</summary>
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

    /// <summary>Opens a NetCDF file and finds its surface currents.</summary>
    /// <param name="path">The file.</param>
    /// <param name="options">The variables and level to read, or <see langword="null"/> to find them.</param>
    /// <returns>The grid; dispose it to close the file.</returns>
    /// <exception cref="NetCdfFormatException">The file isn't NetCDF this reader supports.</exception>
    /// <exception cref="CfConventionsException">
    /// The file has no latitude, longitude or time coordinate; a variable
    /// isn't there, isn't on the grid or has no speed units; no pair of
    /// variables has current standard names; a direction doesn't say which
    /// way it points; or the depth asked for isn't the file's.
    /// </exception>
    /// <exception cref="UnsupportedGridException">The grid isn't a regular latitude/longitude grid.</exception>
    /// <exception cref="NotSupportedException">The surface level can't be identified among several.</exception>
    /// <exception cref="ArgumentException">The options name one variable of a pair, or both pairs.</exception>
    public static NetCdfCurrentGrid Open(string path, NetCdfCurrentGridOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        CheckOptions(options);
        return Read(NetCdfFile.Open(path), options);
    }

    /// <summary>Opens a NetCDF stream and finds its surface currents.</summary>
    /// <param name="stream">A readable, seekable stream.</param>
    /// <param name="options">The variables and level to read, or <see langword="null"/> to find them.</param>
    /// <param name="leaveOpen">Whether to leave the stream open when the grid is disposed.</param>
    /// <returns>The grid; dispose it to close the file.</returns>
    /// <exception cref="NetCdfFormatException">The stream isn't NetCDF this reader supports.</exception>
    /// <exception cref="CfConventionsException">See <see cref="Open(string, NetCdfCurrentGridOptions?)"/>.</exception>
    /// <exception cref="UnsupportedGridException">The grid isn't a regular latitude/longitude grid.</exception>
    /// <exception cref="NotSupportedException">The surface level can't be identified among several.</exception>
    /// <exception cref="ArgumentException">The options name one variable of a pair, or both pairs.</exception>
    public static NetCdfCurrentGrid Open(Stream stream, NetCdfCurrentGridOptions? options = null, bool leaveOpen = false)
    {
        CheckOptions(options);
        return Read(NetCdfFile.Open(stream, leaveOpen), options);
    }

    /// <summary>
    /// Finds the surface currents of an open NetCDF file. The grid takes
    /// ownership of the file and disposes it, also when this throws.
    /// </summary>
    /// <param name="file">The file.</param>
    /// <param name="options">The variables and level to read, or <see langword="null"/> to find them.</param>
    /// <returns>The grid.</returns>
    /// <exception cref="CfConventionsException">See <see cref="Open(string, NetCdfCurrentGridOptions?)"/>.</exception>
    /// <exception cref="UnsupportedGridException">The grid isn't a regular latitude/longitude grid.</exception>
    /// <exception cref="NotSupportedException">The surface level can't be identified among several.</exception>
    /// <exception cref="ArgumentException">The options name one variable of a pair, or both pairs.</exception>
    public static NetCdfCurrentGrid Read(NetCdfFile file, NetCdfCurrentGridOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(file);
        try
        {
            CheckOptions(options);
            return ReadCore(file, options ?? new NetCdfCurrentGridOptions());
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Reads the currents at one time: speeds in knots and directions in
    /// degrees true toward which the current flows, row-major on
    /// <see cref="Grid"/>, with missing currents as <see cref="float.NaN"/>.
    /// </summary>
    /// <param name="timeIndex">The index into <see cref="Times"/>.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The currents at that time.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeIndex"/> isn't an index into <see cref="Times"/>.</exception>
    public NetCdfCurrentStep ReadCurrents(int timeIndex, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(timeIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(timeIndex, Times.Count);
        cancellationToken.ThrowIfCancellationRequested();

        var first = CfGrid.ReadStep(File, _first, _timeIndex, timeIndex, _levelIndex, _longitudeFirst, _firstPacking, _layout);
        cancellationToken.ThrowIfCancellationRequested();
        var second = CfGrid.ReadStep(File, _second, _timeIndex, timeIndex, _levelIndex, _longitudeFirst, _secondPacking, _layout);

        var speeds = new float[first.Length];
        var directions = new float[first.Length];
        for (int i = 0; i < first.Length; i++)
        {
            if (Components == NetCdfCurrentComponents.Velocity)
            {
                (speeds[i], directions[i]) = CurrentVectors.FromComponents(first[i], second[i]);
            }
            else if (float.IsNaN(first[i]) || float.IsNaN(second[i]))
            {
                (speeds[i], directions[i]) = (float.NaN, float.NaN);
            }
            else
            {
                speeds[i] = CurrentVectors.ToKnots(first[i]);
                directions[i] = CurrentVectors.Normalize(second[i] + _directionOffset);
            }
        }

        return new NetCdfCurrentStep(speeds, directions);
    }

    /// <summary>Closes the file.</summary>
    public void Dispose() => File.Dispose();

    private static string? StandardNameOf(NetCdfVariable variable) =>
        variable.GetText("standard_name") is { Length: > 0 } name ? name : null;

    private static void CheckOptions(NetCdfCurrentGridOptions? options)
    {
        if (options is null)
        {
            return;
        }

        bool velocity = !string.IsNullOrWhiteSpace(options.EastwardVariable) || !string.IsNullOrWhiteSpace(options.NorthwardVariable);
        bool speed = !string.IsNullOrWhiteSpace(options.SpeedVariable) || !string.IsNullOrWhiteSpace(options.DirectionVariable);
        if (velocity && speed)
        {
            throw new ArgumentException("Name either the eastward and northward velocity variables or the speed and direction variables, not both.", nameof(options));
        }

        if (velocity && (string.IsNullOrWhiteSpace(options.EastwardVariable) || string.IsNullOrWhiteSpace(options.NorthwardVariable)))
        {
            throw new ArgumentException("Name both the eastward and the northward velocity variable.", nameof(options));
        }

        if (speed && (string.IsNullOrWhiteSpace(options.SpeedVariable) || string.IsNullOrWhiteSpace(options.DirectionVariable)))
        {
            throw new ArgumentException("Name both the speed and the direction variable.", nameof(options));
        }

        if (options.Depth is { } depth && !double.IsFinite(depth))
        {
            throw new ArgumentException("The depth must be a finite number of metres.", nameof(options));
        }
    }

    private static NetCdfCurrentGrid ReadCore(NetCdfFile file, NetCdfCurrentGridOptions options)
    {
        var (latitude, longitude) = CfGrid.FindRegularAxes(file);
        var (first, second, components) = FindVariables(file, options, latitude, longitude);
        CfGrid.RequireOnGrid(file, first, latitude, longitude, out int latitudeIndex, out int longitudeIndex);
        CfGrid.RequireOnGrid(file, second, latitude, longitude, out _, out _);
        if (!first.Dimensions.Select(d => d.Name).SequenceEqual(second.Dimensions.Select(d => d.Name), StringComparer.Ordinal))
        {
            throw new CfConventionsException(
                $"Variables '{first}' and '{second}' aren't on the same dimensions, so they can't be read as one current.");
        }

        var (times, timeIndex) = CfGrid.ReadVariableTimes(file, first, "the currents");
        var level = FindLevel(file, first, second, timeIndex, options.Depth);
        var selection = components == NetCdfCurrentComponents.Velocity
            ? new Selection(first, second, Packing(first, WeatherUnit.MetresPerSecond), Packing(second, WeatherUnit.MetresPerSecond), components, 0)
            : new Selection(first, second, Packing(first, WeatherUnit.MetresPerSecond), Packing(second, WeatherUnit.DegreesTrue), components, DirectionOffset(second));

        return new NetCdfCurrentGrid(
            file,
            selection,
            timeIndex,
            longitudeIndex < latitudeIndex,
            level,
            CfGrid.RegularLayout(file, latitude, longitude),
            times);
    }

    private static (NetCdfVariable First, NetCdfVariable Second, NetCdfCurrentComponents Components) FindVariables(
        NetCdfFile file, NetCdfCurrentGridOptions options, NetCdfVariable latitude, NetCdfVariable longitude)
    {
        if (!string.IsNullOrWhiteSpace(options.EastwardVariable) && !string.IsNullOrWhiteSpace(options.NorthwardVariable))
        {
            return (CfGrid.FindNumericVariable(file, options.EastwardVariable.Trim()),
                CfGrid.FindNumericVariable(file, options.NorthwardVariable.Trim()),
                NetCdfCurrentComponents.Velocity);
        }

        if (!string.IsNullOrWhiteSpace(options.SpeedVariable) && !string.IsNullOrWhiteSpace(options.DirectionVariable))
        {
            return (CfGrid.FindNumericVariable(file, options.SpeedVariable.Trim()),
                CfGrid.FindNumericVariable(file, options.DirectionVariable.Trim()),
                NetCdfCurrentComponents.SpeedAndDirection);
        }

        foreach (var (firstName, secondNames, components) in StandardNamePairs)
        {
            var first = FindOne(file, latitude, longitude, [firstName]);
            var second = FindOne(file, latitude, longitude, secondNames);
            if (first is not null && second is not null)
            {
                return (first, second, components);
            }

            if (first is not null || second is not null)
            {
                var found = first ?? second;
                var missing = first is null ? firstName : string.Join("' or '", secondNames);
                throw new CfConventionsException(
                    $"Variable '{found?.Name}' has standard_name '{found?.GetText("standard_name")}', but no variable on the grid has '{missing}' to go with it; name the variables to read.");
            }
        }

        throw new CfConventionsException(
            $"No pair of variables on the {latitude.Name} × {longitude.Name} grid has current standard_names " +
            "(eastward_sea_water_velocity and northward_sea_water_velocity, their surface_ forms, or sea_water_speed and sea_water_velocity_to_direction); " +
            $"name the variables to read. Variables found: {CfGrid.ListVariables(file)}.");
    }

    private static NetCdfVariable? FindOne(NetCdfFile file, NetCdfVariable latitude, NetCdfVariable longitude, string[] standardNames)
    {
        var matches = file.Variables
            .Where(v => v.IsNumeric && !v.IsCoordinateVariable &&
                standardNames.Contains(v.GetText("standard_name"), StringComparer.Ordinal) &&
                CfGrid.IndexOf(v, latitude.Dimensions[0]) >= 0 && CfGrid.IndexOf(v, longitude.Dimensions[0]) >= 0)
            .ToList();
        if (matches.Count > 1)
        {
            throw new CfConventionsException(
                $"Several variables have standard_name '{string.Join("' or '", standardNames)}' ({string.Join(", ", matches.Select(m => m.Name))}); name the ones to read.");
        }

        return matches.Count == 1 ? matches[0] : null;
    }

    private static CfPacking Packing(NetCdfVariable variable, WeatherUnit unit)
    {
        var units = variable.GetText("units");
        var quantity = unit == WeatherUnit.DegreesTrue ? "directions can't be read as degrees" : "speeds can't be read as knots";
        var accepted = unit == WeatherUnit.DegreesTrue ? "degrees" : "m/s, cm/s, km/h or knots";
        if (string.IsNullOrWhiteSpace(units))
        {
            throw new CfConventionsException(
                $"Variable '{variable.Name}' has no units, so its {quantity}. CF requires units on a current ({accepted}).");
        }

        var conversion = CfUnits.ConversionTo(units, unit)
            ?? throw new CfConventionsException(
                $"Variable '{variable.Name}' has units '{units}', which this reader doesn't convert ({accepted}).");
        return CfPacking.For(variable, conversion);
    }

    // CF: sea_water_velocity_to_direction (alias direction_of_sea_water_velocity)
    // is the direction the water moves toward; a _from_direction is turned round.
    private static double DirectionOffset(NetCdfVariable direction) => direction.GetText("standard_name") switch
    {
        "sea_water_velocity_to_direction" or "direction_of_sea_water_velocity" => 0,
        "sea_water_velocity_from_direction" => 180,
        var other => throw new CfConventionsException(
            $"Direction variable '{direction.Name}' has {(other is null ? "no standard_name" : $"standard_name '{other}'")}, so it doesn't say whether it is the direction the current flows toward or comes from. " +
            "Use a variable with standard_name sea_water_velocity_to_direction (or _from_direction), or the eastward and northward velocity."),
    };

    private static Level FindLevel(NetCdfFile file, NetCdfVariable first, NetCdfVariable second, int timeIndex, double? requested)
    {
        int rank = first.Dimensions.Count;
        var levelDimensions = Enumerable.Range(0, rank - 2)
            .Where(d => d != timeIndex && first.Dimensions[d].Length != 1)
            .ToList();
        if (levelDimensions.Count > 1)
        {
            throw new NotSupportedException(
                $"Variable '{first.Name}' has several dimensions besides time, latitude and longitude ({string.Join(", ", levelDimensions.Select(d => first.Dimensions[d].Name))}); only one level dimension can be read.");
        }

        if (levelDimensions.Count == 0)
        {
            double? fileDepth = SingleLevelDepth(file, first)
                ?? (IsSurfaceName(first) && IsSurfaceName(second) ? 0 : null);
            if (requested is { } given && fileDepth is { } known && Math.Abs(given - known) > DepthTolerance)
            {
                throw new CfConventionsException(
                    string.Create(CultureInfo.InvariantCulture,
                        $"Variable '{first.Name}' has one level, at {known:0.###} m below the sea surface, not {given:0.###} m."));
            }

            return new Level(-1, 0, 1, fileDepth ?? requested);
        }

        int dimension = levelDimensions[0];
        var name = first.Dimensions[dimension].Name;
        var coordinate = file.FindVariable(name) is { IsCoordinateVariable: true, IsNumeric: true } found
            ? found
            : throw new NotSupportedException(
                $"Variable '{first.Name}' has {first.Dimensions[dimension].Length} levels along '{name}', which has no coordinate variable, so the surface level can't be identified.");
        var depths = Depths(file, coordinate)
            ?? throw new NotSupportedException(
                $"Variable '{first.Name}' has {first.Dimensions[dimension].Length} levels along '{name}', whose coordinate ({coordinate.GetText("standard_name") ?? coordinate.GetText("units") ?? "no units"}) isn't a depth or height in units of length with a 'positive' direction " +
                "(terrain-following sigma or s-levels, for example), so the surface level can't be identified. Only z-levels are supported.");

        int index;
        if (requested is { } wanted)
        {
            index = Array.FindIndex(depths, d => Math.Abs(d - wanted) <= DepthTolerance);
            if (index < 0)
            {
                throw new CfConventionsException(
                    string.Create(CultureInfo.InvariantCulture,
                        $"Variable '{first.Name}' has no level at {wanted:0.###} m; its levels along '{name}' are at {string.Join(", ", depths.Select(d => d.ToString("0.###", CultureInfo.InvariantCulture)))} m below the sea surface."));
            }
        }
        else
        {
            double shallowest = depths.Min();
            index = Array.IndexOf(depths, shallowest);
        }

        return new Level(dimension, index, depths.Length, depths[index]);
    }

    private static bool IsSurfaceName(NetCdfVariable variable) =>
        variable.GetText("standard_name")?.StartsWith("surface_", StringComparison.Ordinal) == true;

    // The depth of a length-1 vertical dimension or a scalar vertical
    // coordinate named in "coordinates", or null when the file gives none.
    private static double? SingleLevelDepth(NetCdfFile file, NetCdfVariable variable)
    {
        var verticals = new List<NetCdfVariable>();
        foreach (var dimension in variable.Dimensions)
        {
            if (dimension.Length == 1 && file.FindVariable(dimension.Name) is { IsNumeric: true } coordinate && IsVertical(coordinate))
            {
                verticals.Add(coordinate);
            }
        }

        if (variable.GetText("coordinates") is { } coordinates)
        {
            foreach (var name in coordinates.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (file.FindVariable(name) is { Dimensions.Count: 0, IsNumeric: true } scalar && IsVertical(scalar))
                {
                    verticals.Add(scalar);
                }
            }
        }

        foreach (var vertical in verticals)
        {
            if (Depths(file, vertical) is [var depth])
            {
                return depth;
            }
        }

        return null;
    }

    private static bool IsVertical(NetCdfVariable coordinate) =>
        string.Equals(coordinate.GetText("axis"), "Z", StringComparison.OrdinalIgnoreCase)
        || coordinate.GetText("standard_name") is "height" or "depth" or "altitude"
        || coordinate.GetText("positive") is not null;

    // A vertical coordinate's values as metres below the sea surface, or null
    // when it isn't a length with a known direction (CF §4.3).
    private static double[]? Depths(NetCdfFile file, NetCdfVariable coordinate)
    {
        var positive = coordinate.GetText("positive");
        var standardName = coordinate.GetText("standard_name");
        bool down;
        if (string.Equals(positive, "down", StringComparison.OrdinalIgnoreCase) || (positive is null && standardName == "depth"))
        {
            down = true;
        }
        else if (string.Equals(positive, "up", StringComparison.OrdinalIgnoreCase) || (positive is null && standardName is "height" or "altitude"))
        {
            down = false;
        }
        else
        {
            return null;
        }

        var units = coordinate.GetText("units");
        if (string.IsNullOrWhiteSpace(units) || CfUnits.FactorTo(units, WeatherUnit.Metres) is not { } factor)
        {
            return null;
        }

        var values = CfGrid.UnpackCoordinate(coordinate, file.ReadAll(coordinate));
        if (values.Length == 0 || values.Any(v => !double.IsFinite(v)))
        {
            return null;
        }

        return values.Select(v => (down ? v : -v) * factor).ToArray();
    }

    private sealed record Selection(
        NetCdfVariable First,
        NetCdfVariable Second,
        CfPacking FirstPacking,
        CfPacking SecondPacking,
        NetCdfCurrentComponents Components,
        double DirectionOffset);

    private readonly record struct Level(int Dimension, int Index, int Count, double? Depth);
}
