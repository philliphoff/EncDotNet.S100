using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Weather;
using EncDotNet.S100.Pipelines.Coverage;

namespace EncDotNet.S100.Datasets.NetCdf;

/// <summary>
/// The surface currents of a NetCDF-CF model file: where the values are (a
/// regular latitude/longitude grid, or the points of a curvilinear grid or
/// an unstructured mesh), the valid times, the level read, and the speed
/// (knots) and direction (degrees true, toward which the current flows) at
/// each time, read when asked for. It's the input of
/// <c>NetCdfCurrentConverter</c> in EncDotNet.S100.Datasets.Pipelines (and
/// <c>s100 s111 convert</c>), and is kept apart from the weather grid model.
/// </summary>
/// <remarks>
/// <para>
/// <b>Variables.</b> The currents are the variables named in
/// <see cref="NetCdfCurrentGridOptions"/>, or else the first pair of
/// variables with these CF standard names: eastward and northward velocity
/// (<c>eastward_sea_water_velocity</c> and <c>northward_sea_water_velocity</c>,
/// as HYCOM, Copernicus Marine and FVCOM write); the same at the surface
/// (<c>surface_eastward_sea_water_velocity</c> and
/// <c>surface_northward_sea_water_velocity</c>, as HF radar writes); the
/// grid's x and y velocity (<c>sea_water_x_velocity</c> and
/// <c>sea_water_y_velocity</c>, or their <c>_at_u_location</c> and
/// <c>_at_v_location</c> forms, as ROMS writes); or speed and direction
/// (<c>sea_water_speed</c> with <c>sea_water_velocity_to_direction</c> or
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
/// <b>Where the values are.</b> The latitude and longitude of the variables
/// come from their UGRID <c>mesh</c> (the <c>node_coordinates</c> or
/// <c>face_coordinates</c> of their <c>location</c>), their CF
/// <c>coordinates</c> attribute, or the file's latitude and longitude along
/// their dimensions (<see cref="Geometry"/>). A regular grid is normalised
/// as <see cref="NetCdfWaterLevelGrid"/> does (<see cref="Grid"/>). A
/// curvilinear grid (2-D latitude and longitude) and an unstructured mesh
/// (latitude and longitude along one node or element dimension, such as
/// FVCOM's <c>lonc</c>/<c>latc</c> on <c>nele</c>) are read at their own
/// points (<see cref="Points"/>): nothing is interpolated. Points without a
/// position, and points a ROMS <c>mask_rho</c> marks as land, are left out.
/// </para>
/// <para>
/// <b>Grid-relative velocity.</b> Velocity whose standard names say east and
/// north is used as it is. On a curvilinear grid, velocity along the grid's
/// axes (<c>sea_water_x_velocity</c>, or ROMS's <c>u</c> and <c>v</c> on
/// staggered points, which are along the grid by definition) is turned to
/// east and north with the grid's <c>angle</c> (ROMS: the angle from east to
/// the grid's x axis, counter-clockwise, at rho points; or CF
/// <c>angle_of_rotation_from_east_to_x</c>): east = u cos θ − v sin θ,
/// north = u sin θ + v cos θ. A curvilinear grid whose velocity names don't
/// say which, or whose grid-relative velocity has no angle, is refused.
/// </para>
/// <para>
/// <b>Staggered grids.</b> ROMS puts <c>u</c> and <c>v</c> on their own
/// points of an Arakawa C grid: <c>u</c> on (eta_rho, xi_rho − 1) and
/// <c>v</c> on (eta_rho − 1, xi_rho) for a rho grid of (eta_rho, xi_rho),
/// the dimensions of <c>angle</c>. Such a pair is averaged to the inner rho
/// points (each the mean of the two u points and the two v points around
/// it, as ROMS's own <c>u2rho</c>/<c>v2rho</c> do), then turned to east and
/// north. Velocity on two different sets of points that don't have this
/// shape, or without an <c>angle</c> to find the rho grid, is refused with
/// <see cref="UnsupportedGridException"/>: different points are never mixed.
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
/// Terrain-following levels (sigma, s-coordinates; CF Appendix D) are
/// refused, since a level's depth changes with the water depth, except a
/// level at s = 0, which is the sea surface by definition (z = η there). ROMS
/// <c>s_rho</c> and FVCOM <c>siglay</c> are layer centres, so their top level
/// isn't the surface and is refused too; levels without units are refused.
/// </para>
/// <para>
/// Projected grids, uneven spacing on a regular grid and regular grids across
/// the antimeridian throw <see cref="UnsupportedGridException"/>.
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
        ("sea_water_x_velocity", ["sea_water_y_velocity"], NetCdfCurrentComponents.Velocity),
        ("sea_water_x_velocity_at_u_location", ["sea_water_y_velocity_at_v_location"], NetCdfCurrentComponents.Velocity),
        ("sea_water_speed", ["sea_water_velocity_to_direction", "direction_of_sea_water_velocity"], NetCdfCurrentComponents.SpeedAndDirection),
    ];

    // CF Appendix D: the terrain-following (dimensionless) vertical coordinates.
    private static readonly string[] TerrainFollowingNames =
    [
        "ocean_sigma_coordinate",
        "ocean_s_coordinate",
        "ocean_s_coordinate_g1",
        "ocean_s_coordinate_g2",
        "ocean_double_sigma_coordinate",
        "atmosphere_sigma_coordinate",
    ];

    private readonly NetCdfVariable _first;
    private readonly NetCdfVariable _second;
    private readonly CfPacking _firstPacking;
    private readonly CfPacking _secondPacking;
    private readonly int _timeIndex;
    private readonly IReadOnlyDictionary<int, int>? _firstLevel;
    private readonly IReadOnlyDictionary<int, int>? _secondLevel;
    private readonly double _directionOffset;
    private readonly RegularLayout? _regular;
    private readonly PointLayout? _points;

    private NetCdfCurrentGrid(
        NetCdfFile file,
        Selection selection,
        int timeIndex,
        Level level,
        RegularLayout? regular,
        PointLayout? points,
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
        _firstLevel = LevelIndex(_first, level);
        _secondLevel = LevelIndex(_second, level);
        Depth = level.Depth;
        LevelCount = level.Count;
        _regular = regular;
        _points = points;
        Times = times;
        ReferenceTime = CfGrid.FindReferenceTime(file);
        if (regular is not null)
        {
            Geometry = NetCdfGridGeometry.Regular;
            var grid = regular.Layout.Grid;
            Grid = new GridMetadata
            {
                NumRows = grid.Rows,
                NumColumns = grid.Columns,
                OriginLatitude = grid.OriginLatitude,
                OriginLongitude = grid.OriginLongitude,
                SpacingLatitudinal = grid.SpacingLatitudinal,
                SpacingLongitudinal = grid.SpacingLongitudinal,
            };
            CoordinateNames = [regular.Latitude, regular.Longitude];
            Points = [];
        }
        else if (points is not null)
        {
            Geometry = points.Geometry;
            CoordinateNames = [points.Latitude, points.Longitude];
            Points = points.Positions;
            AveragedFromStaggeredPoints = points.Staggering is not null;
            RotatedToEastAndNorth = points.Angles is not null;
        }
        else
        {
            throw new InvalidOperationException("A current grid needs a regular layout or points.");
        }
    }

    /// <summary>The file underneath, kept open until the grid is disposed.</summary>
    public NetCdfFile File { get; }

    /// <summary>The file's format.</summary>
    public NetCdfFormat Format => File.Format;

    /// <summary>Whether the currents are read from velocity or from speed and direction.</summary>
    public NetCdfCurrentComponents Components { get; }

    /// <summary>
    /// The variables read: eastward (or grid x) then northward (or grid y)
    /// velocity, or speed then direction (<see cref="Components"/>).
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

    /// <summary>How the values are laid out: a regular grid, or the points of a curvilinear grid or a mesh.</summary>
    public NetCdfGridGeometry Geometry { get; }

    /// <summary>
    /// For a <see cref="NetCdfGridGeometry.Regular"/> grid, the normalised
    /// grid in degrees (WGS 84): the origin is the south-west node, rows run
    /// north and columns east, and longitudes are within −180° to 180°.
    /// <see langword="null"/> for a curvilinear grid or a mesh, whose values
    /// are at <see cref="Points"/>.
    /// </summary>
    public GridMetadata? Grid { get; }

    /// <summary>
    /// For a curvilinear grid or a mesh, the position of each value
    /// <see cref="ReadCurrents"/> returns, in order, in degrees (WGS 84) with
    /// longitudes within −180° to 180°: the file's own points (for a
    /// staggered ROMS grid, the inner rho points). Empty for a regular grid.
    /// </summary>
    public IReadOnlyList<GeoPosition> Points { get; }

    /// <summary>The latitude and longitude variables the positions come from, in that order.</summary>
    public IReadOnlyList<string> CoordinateNames { get; }

    /// <summary>
    /// Whether the velocities were on the staggered u and v points of a ROMS
    /// grid and were averaged to its rho points.
    /// </summary>
    public bool AveragedFromStaggeredPoints { get; }

    /// <summary>
    /// Whether the velocities were along a curvilinear grid's axes and were
    /// turned to east and north with the grid's angle.
    /// </summary>
    public bool RotatedToEastAndNorth { get; }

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
    /// The variables have no latitude, longitude or time coordinate; a
    /// variable isn't there, isn't on the grid or has no speed units; no
    /// pair of variables has current standard names; a direction doesn't say
    /// which way it points; the velocity on a curvilinear grid doesn't say
    /// whether it is east and north or along the grid; or the depth asked for
    /// isn't the file's.
    /// </exception>
    /// <exception cref="UnsupportedGridException">
    /// The grid is projected, unevenly spaced or across the antimeridian; or
    /// the velocities are on different points that aren't a ROMS staggered
    /// grid, or along the grid's axes with no angle to turn them.
    /// </exception>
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
    /// <exception cref="UnsupportedGridException">See <see cref="Open(string, NetCdfCurrentGridOptions?)"/>.</exception>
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
    /// <exception cref="UnsupportedGridException">See <see cref="Open(string, NetCdfCurrentGridOptions?)"/>.</exception>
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
    /// <see cref="Grid"/> for a regular grid or in the order of
    /// <see cref="Points"/> otherwise, with missing currents as
    /// <see cref="float.NaN"/>.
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

        float[] first, second;
        if (_regular is { } regular)
        {
            first = CfGrid.ReadStep(File, _first, _timeIndex, timeIndex, _firstLevel, regular.LongitudeFirst, _firstPacking, regular.Layout);
            cancellationToken.ThrowIfCancellationRequested();
            second = CfGrid.ReadStep(File, _second, _timeIndex, timeIndex, _secondLevel, regular.LongitudeFirst, _secondPacking, regular.Layout);
        }
        else if (_points is { } points)
        {
            var firstSlab = CfPoints.ReadSlab(File, _first, _timeIndex, timeIndex, _firstLevel, _firstPacking);
            cancellationToken.ThrowIfCancellationRequested();
            var secondSlab = CfPoints.ReadSlab(File, _second, _timeIndex, timeIndex, _secondLevel, _secondPacking);
            if (points.Staggering is { } staggering)
            {
                (firstSlab, secondSlab) = staggering.ToRho(firstSlab, secondSlab);
            }

            first = new float[points.Indices.Length];
            second = new float[points.Indices.Length];
            for (int p = 0; p < first.Length; p++)
            {
                int index = points.Indices[p];
                (first[p], second[p]) = points.Angles is { } angles
                    ? Rotate(firstSlab[index], secondSlab[index], angles[index])
                    : (firstSlab[index], secondSlab[index]);
            }
        }
        else
        {
            throw new InvalidOperationException("A current grid needs a regular layout or points.");
        }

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

    // ROMS: angle is from east to the grid's xi axis, counter-clockwise, so a
    // grid vector (u along xi, v along eta) turns to east and north by it.
    private static (float East, float North) Rotate(float u, float v, double angle)
    {
        double cos = Math.Cos(angle), sin = Math.Sin(angle);
        return ((float)((u * cos) - (v * sin)), (float)((u * sin) + (v * cos)));
    }

    private static IReadOnlyDictionary<int, int>? LevelIndex(NetCdfVariable variable, Level level)
    {
        if (level.DimensionName is not { } name)
        {
            return null;
        }

        int dimension = variable.Dimensions.ToList().FindIndex(d => string.Equals(d.Name, name, StringComparison.Ordinal));
        return dimension >= 0 ? new Dictionary<int, int> { [dimension] = level.Index } : null;
    }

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
        var (first, second, components) = FindVariables(file, options);
        var placement = CfPoints.Locate(file, first);
        var selection = components == NetCdfCurrentComponents.Velocity
            ? new Selection(first, second, Packing(first, WeatherUnit.MetresPerSecond), Packing(second, WeatherUnit.MetresPerSecond), components, 0)
            : new Selection(first, second, Packing(first, WeatherUnit.MetresPerSecond), Packing(second, WeatherUnit.DegreesTrue), components, DirectionOffset(second));

        if (placement.Geometry == NetCdfGridGeometry.Regular)
        {
            var (latitude, longitude) = (placement.Latitude, placement.Longitude);
            CfGrid.RequireOnGrid(file, first, latitude, longitude, out int latitudeIndex, out int longitudeIndex);
            CfGrid.RequireOnGrid(file, second, latitude, longitude, out _, out _);
            if (!first.Dimensions.Select(d => d.Name).SequenceEqual(second.Dimensions.Select(d => d.Name), StringComparer.Ordinal))
            {
                throw new CfConventionsException(
                    $"Variables '{first}' and '{second}' aren't on the same dimensions, so they can't be read as one current.");
            }

            var (times, timeIndex) = CfGrid.ReadVariableTimes(file, first, "the currents");
            var level = FindLevel(file, first, second, timeIndex, 2, options.Depth);
            var regular = new RegularLayout(CfGrid.RegularLayout(file, latitude, longitude), longitudeIndex < latitudeIndex, latitude.Name, longitude.Name);
            return new NetCdfCurrentGrid(file, selection, timeIndex, level, regular, null, times);
        }

        var points = PointLayoutFor(file, placement, first, second, components);
        var (pointTimes, pointTimeIndex) = CfGrid.ReadVariableTimes(file, first, "the currents");
        var pointLevel = FindLevel(file, first, second, pointTimeIndex, placement.SpatialRank, options.Depth);
        return new NetCdfCurrentGrid(file, selection, pointTimeIndex, pointLevel, null, points, pointTimes);
    }

    private static PointLayout PointLayoutFor(
        NetCdfFile file, CfPoints.Placement placement, NetCdfVariable first, NetCdfVariable second, NetCdfCurrentComponents components)
    {
        int spatialRank = placement.SpatialRank;
        RequireTrailing(first, placement);
        var secondPlacement = CfPoints.Locate(file, second);
        bool samePoints = SameDimensions(placement.Latitude, secondPlacement.Latitude);
        if (samePoints)
        {
            RequireTrailing(second, secondPlacement);
        }

        var leading = first.Dimensions.Take(first.Dimensions.Count - spatialRank).Select(d => d.Name);
        var secondLeading = second.Dimensions.Take(second.Dimensions.Count - spatialRank).Select(d => d.Name);
        if (!leading.SequenceEqual(secondLeading, StringComparer.Ordinal))
        {
            throw new CfConventionsException(
                $"Variables '{first}' and '{second}' don't have the same time and level dimensions, so they can't be read as one current.");
        }

        Staggering? staggering = null;
        CfPoints.Placement positions = placement;
        NetCdfVariable? angle;
        if (samePoints)
        {
            angle = FindAngle(file, placement.Latitude.Dimensions);
        }
        else
        {
            // Two sets of points: only a ROMS Arakawa C grid is read, averaged to rho points.
            (staggering, positions, angle) = Staggered(file, placement, secondPlacement, first, second, components);
        }

        bool gridRelative = components == NetCdfCurrentComponents.Velocity &&
            IsGridRelative(first, second, positions.Geometry, staggering is not null);
        double[]? angles = null;
        if (gridRelative)
        {
            if (angle is null)
            {
                throw new UnsupportedGridException(
                    $"Variables '{first.Name}' and '{second.Name}' are velocities along the grid's axes, but the file has no angle between the grid and east ('angle', or standard_name angle_of_rotation_from_east_to_x) on {DescribeDimensions(positions.Latitude)}, so they can't be turned to east and north.");
            }

            angles = ReadAngles(file, angle);
        }

        var latitudes = CfPoints.ReadCoordinate(file, positions.Latitude);
        var longitudes = CfPoints.ReadCoordinate(file, positions.Longitude);
        var mask = positions.Geometry == NetCdfGridGeometry.Curvilinear ? FindMask(file, positions.Latitude.Dimensions) : null;
        var indices = new List<int>();
        var located = new List<GeoPosition>();
        int rows = positions.Geometry == NetCdfGridGeometry.Curvilinear ? (int)positions.Latitude.Dimensions[0].Length : 1;
        int columns = latitudes.Length / Math.Max(rows, 1);
        for (int index = 0; index < latitudes.Length; index++)
        {
            if (staggering is not null)
            {
                // Rho points on the edge have no u or v point on one side.
                int row = index / columns, column = index % columns;
                if (row == 0 || row == rows - 1 || column == 0 || column == columns - 1)
                {
                    continue;
                }
            }

            double latitude = latitudes[index], longitude = longitudes[index];
            if (!double.IsFinite(latitude) || !double.IsFinite(longitude) || Math.Abs(latitude) > 90 ||
                (mask is not null && !(mask[index] > 0)) ||
                (angles is not null && !double.IsFinite(angles[index])))
            {
                continue;
            }

            indices.Add(index);
            located.Add(new GeoPosition(latitude, CfPoints.NormalizeLongitude(longitude)));
        }

        if (indices.Count == 0)
        {
            throw new CfConventionsException(
                $"Variables '{first.Name}' and '{second.Name}' have no point with a valid latitude and longitude ({positions.Latitude.Name}, {positions.Longitude.Name}).");
        }

        return new PointLayout(positions.Geometry, [.. indices], located, angles, staggering, positions.Latitude.Name, positions.Longitude.Name);
    }

    // ROMS (Hedström 2018, "ROMS grid"): u on (eta_rho, xi_u = xi_rho − 1),
    // v on (eta_v = eta_rho − 1, xi_rho); the rho grid is that of 'angle'.
    private static (Staggering Staggering, CfPoints.Placement Rho, NetCdfVariable Angle) Staggered(
        NetCdfFile file,
        CfPoints.Placement first,
        CfPoints.Placement second,
        NetCdfVariable u,
        NetCdfVariable v,
        NetCdfCurrentComponents components)
    {
        var refusal = $"Variables '{u}' and '{v}' are on different points ({first.Latitude.Name}, {first.Longitude.Name} and {second.Latitude.Name}, {second.Longitude.Name}). ";
        if (components != NetCdfCurrentComponents.Velocity ||
            first.Geometry != NetCdfGridGeometry.Curvilinear || second.Geometry != NetCdfGridGeometry.Curvilinear)
        {
            throw new UnsupportedGridException(refusal + "Only the velocity of a ROMS staggered (Arakawa C) grid can be brought to common points; values on different points are never mixed.");
        }

        var angle = file.Variables.FirstOrDefault(IsAngle);
        if (angle is null || angle.Dimensions.Count != 2)
        {
            throw new UnsupportedGridException(refusal +
                "They look like a staggered (Arakawa C) grid, but the file has no 2-D 'angle' on the rho points to find the rho grid and turn the velocity to east and north, so they can't be averaged to common points.");
        }

        long rows = angle.Dimensions[0].Length, columns = angle.Dimensions[1].Length;
        var uShape = u.Dimensions.Skip(u.Dimensions.Count - 2).Select(d => d.Length).ToArray();
        var vShape = v.Dimensions.Skip(v.Dimensions.Count - 2).Select(d => d.Length).ToArray();
        if (rows < 3 || columns < 3 ||
            uShape[0] != rows || uShape[1] != columns - 1 ||
            vShape[0] != rows - 1 || vShape[1] != columns)
        {
            throw new UnsupportedGridException(refusal +
                string.Create(CultureInfo.InvariantCulture,
                    $"A ROMS staggered grid has u on {rows} × {columns - 1} points and v on {rows - 1} × {columns} for the {rows} × {columns} rho grid of '{angle.Name}', but these are {uShape[0]} × {uShape[1]} and {vShape[0]} × {vShape[1]}, so they can't be averaged to rho points."));
        }

        var rho = CfPoints.Locate(file, angle);
        if (rho.Geometry != NetCdfGridGeometry.Curvilinear || !SameDimensions(rho.Latitude, angle))
        {
            throw new UnsupportedGridException(refusal + $"The file has no 2-D latitude and longitude on the rho points of '{angle.Name}'.");
        }

        return (new Staggering((int)rows, (int)columns), rho, angle);
    }

    private static bool IsGridRelative(NetCdfVariable first, NetCdfVariable second, NetCdfGridGeometry geometry, bool staggered)
    {
        string? firstName = StandardNameOf(first), secondName = StandardNameOf(second);
        if (firstName is not null && secondName is not null)
        {
            if (firstName.StartsWith("sea_water_x_velocity", StringComparison.Ordinal) &&
                secondName.StartsWith("sea_water_y_velocity", StringComparison.Ordinal))
            {
                return geometry == NetCdfGridGeometry.Curvilinear;
            }

            if (firstName.Contains("eastward", StringComparison.Ordinal) && secondName.Contains("northward", StringComparison.Ordinal))
            {
                return false;
            }
        }

        // ROMS u and v on staggered points are along the grid by definition;
        // a mesh has no grid axes, so its components can only be east and north.
        if (staggered)
        {
            return true;
        }

        if (geometry != NetCdfGridGeometry.Curvilinear)
        {
            return false;
        }

        throw new CfConventionsException(
            $"Variables '{first.Name}' and '{second.Name}' are on a curvilinear grid, but their standard_names ({firstName ?? "none"}, {secondName ?? "none"}) don't say whether they are eastward and northward " +
            "or along the grid's axes (sea_water_x_velocity, sea_water_y_velocity), so the direction of the current isn't known. Add the standard_names to the file.");
    }

    private static bool IsAngle(NetCdfVariable variable) =>
        variable.IsNumeric && variable.Dimensions.Count == 2 &&
        (string.Equals(variable.Name, "angle", StringComparison.Ordinal) ||
            string.Equals(variable.GetText("standard_name"), "angle_of_rotation_from_east_to_x", StringComparison.Ordinal));

    private static NetCdfVariable? FindAngle(NetCdfFile file, IReadOnlyList<NetCdfDimension> dimensions) =>
        file.Variables.FirstOrDefault(v => IsAngle(v) && SameDimensions(v, dimensions));

    private static double[] ReadAngles(NetCdfFile file, NetCdfVariable angle)
    {
        var units = angle.GetText("units");
        double factor = units?.ToLowerInvariant() switch
        {
            "radian" or "radians" or "rad" => 1,
            "degree" or "degrees" or "deg" => Math.PI / 180,
            _ => throw new CfConventionsException(
                $"The grid angle '{angle.Name}' has {(units is null ? "no units" : $"units '{units}'")}; it needs radians or degrees to turn the velocity to east and north."),
        };
        return CfPoints.ReadCoordinate(file, angle).Select(a => a * factor).ToArray();
    }

    // ROMS mask_rho: 1 water, 0 land.
    private static double[]? FindMask(NetCdfFile file, IReadOnlyList<NetCdfDimension> dimensions) =>
        file.FindVariable("mask_rho") is { IsNumeric: true } mask && SameDimensions(mask, dimensions)
            ? CfPoints.ReadCoordinate(file, mask)
            : null;

    private static void RequireTrailing(NetCdfVariable variable, CfPoints.Placement placement)
    {
        var horizontal = placement.Latitude.Dimensions.Select(d => d.Name).ToList();
        var trailing = variable.Dimensions.Skip(variable.Dimensions.Count - horizontal.Count).Select(d => d.Name);
        if (variable.Dimensions.Count < horizontal.Count || !trailing.SequenceEqual(horizontal, StringComparer.Ordinal))
        {
            throw new CfConventionsException(
                $"Variable '{variable}' doesn't end with the dimensions of its positions {DescribeDimensions(placement.Latitude)}, in that order, so it can't be read point by point.");
        }
    }

    private static bool SameDimensions(NetCdfVariable variable, NetCdfVariable other) =>
        SameDimensions(variable, other.Dimensions);

    private static bool SameDimensions(NetCdfVariable variable, IReadOnlyList<NetCdfDimension> dimensions) =>
        variable.Dimensions.Select(d => d.Name).SequenceEqual(dimensions.Select(d => d.Name), StringComparer.Ordinal);

    private static string DescribeDimensions(NetCdfVariable variable) =>
        $"({string.Join(", ", variable.Dimensions.Select(d => d.Name))})";

    private static (NetCdfVariable First, NetCdfVariable Second, NetCdfCurrentComponents Components) FindVariables(
        NetCdfFile file, NetCdfCurrentGridOptions options)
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
            var first = FindOne(file, [firstName]);
            var second = FindOne(file, secondNames);
            if (first is not null && second is not null)
            {
                return (first, second, components);
            }

            if (first is not null || second is not null)
            {
                var found = first ?? second;
                var missing = first is null ? firstName : string.Join("' or '", secondNames);
                throw new CfConventionsException(
                    $"Variable '{found?.Name}' has standard_name '{found?.GetText("standard_name")}', but no variable has '{missing}' to go with it; name the variables to read.");
            }
        }

        throw new CfConventionsException(
            "No pair of variables has current standard_names " +
            "(eastward_sea_water_velocity and northward_sea_water_velocity, their surface_ forms, sea_water_x_velocity and sea_water_y_velocity, or sea_water_speed and sea_water_velocity_to_direction); " +
            $"name the variables to read. Variables found: {CfGrid.ListVariables(file)}.");
    }

    private static NetCdfVariable? FindOne(NetCdfFile file, string[] standardNames)
    {
        var matches = file.Variables
            .Where(v => v.IsNumeric && !v.IsCoordinateVariable && v.Dimensions.Count > 0 &&
                standardNames.Contains(v.GetText("standard_name"), StringComparer.Ordinal))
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

    private static Level FindLevel(NetCdfFile file, NetCdfVariable first, NetCdfVariable second, int timeIndex, int spatialRank, double? requested)
    {
        int rank = first.Dimensions.Count;
        var levelDimensions = Enumerable.Range(0, rank - spatialRank)
            .Where(d => d != timeIndex && first.Dimensions[d].Length != 1)
            .ToList();
        if (levelDimensions.Count > 1)
        {
            throw new NotSupportedException(
                $"Variable '{first.Name}' has several dimensions besides time and its horizontal ones ({string.Join(", ", levelDimensions.Select(d => first.Dimensions[d].Name))}); only one level dimension can be read.");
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

            return new Level(null, 0, 1, fileDepth ?? requested);
        }

        int dimension = levelDimensions[0];
        var name = first.Dimensions[dimension].Name;
        var coordinate = file.FindVariable(name) switch
        {
            { IsCoordinateVariable: true, IsNumeric: true } found => found,

            // FVCOM's siglay is (siglay, node): sigma layers whose top sits below the surface.
            { } layers when layers.GetText("standard_name") is { } standardName &&
                (TerrainFollowingNames.Contains(standardName, StringComparer.Ordinal) || standardName.StartsWith("ocean_sigma", StringComparison.Ordinal)) =>
                throw new NotSupportedException(
                    $"Variable '{first.Name}' has {first.Dimensions[dimension].Length} levels along '{name}', a terrain-following coordinate ({standardName}) that varies with position, with no level at s = 0, the sea surface. Only z-levels, or a terrain-following level at s = 0, are supported."),
            _ => throw new NotSupportedException(
                $"Variable '{first.Name}' has {first.Dimensions[dimension].Length} levels along '{name}', which has no coordinate variable, so the surface level can't be identified."),
        };
        if (TerrainFollowingSurface(file, coordinate) is { } surface)
        {
            return SurfaceOnly(first, coordinate, surface, requested);
        }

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

        return new Level(name, index, depths.Length, depths[index]);
    }

    // CF Appendix D: on every ocean terrain-following coordinate z = η at
    // s = 0 (or sigma = 0), the free surface. Returns the index of that
    // level, −1 when the coordinate has none, or null when it isn't
    // terrain-following.
    private static int? TerrainFollowingSurface(NetCdfFile file, NetCdfVariable coordinate)
    {
        if (!TerrainFollowingNames.Contains(coordinate.GetText("standard_name"), StringComparer.Ordinal))
        {
            return null;
        }

        var values = CfGrid.UnpackCoordinate(coordinate, file.ReadAll(coordinate));
        return Array.FindIndex(values, v => Math.Abs(v) < 1e-9);
    }

    private static Level SurfaceOnly(NetCdfVariable variable, NetCdfVariable coordinate, int surface, double? requested)
    {
        var standardName = coordinate.GetText("standard_name");
        int count = (int)coordinate.Dimensions[0].Length;
        if (surface < 0)
        {
            throw new NotSupportedException(
                $"Variable '{variable.Name}' has {count} terrain-following levels along '{coordinate.Name}' ({standardName}). " +
                "A level's depth there changes with the water depth (CF Appendix D), and none is at s = 0, the sea surface: ROMS s_rho and FVCOM siglay are the centres of layers, so even the top one is below the surface by a fraction of the local depth. " +
                "The surface level can't be identified. Only z-levels, or a terrain-following level at s = 0, are supported.");
        }

        if (requested is { } given && Math.Abs(given) > DepthTolerance)
        {
            throw new CfConventionsException(
                string.Create(CultureInfo.InvariantCulture,
                    $"Variable '{variable.Name}' is on terrain-following levels along '{coordinate.Name}', whose depths change with the water depth; only its level at s = 0, the sea surface, can be read, not {given:0.###} m."));
        }

        return new Level(coordinate.Name, surface, count, 0);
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
            if (TerrainFollowingSurface(file, vertical) is 0)
            {
                return 0;
            }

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

    private readonly record struct Level(string? DimensionName, int Index, int Count, double? Depth);

    private sealed record RegularLayout(WeatherGridLayout Layout, bool LongitudeFirst, string Latitude, string Longitude);

    private sealed record PointLayout(
        NetCdfGridGeometry Geometry,
        int[] Indices,
        IReadOnlyList<GeoPosition> Positions,
        double[]? Angles,
        Staggering? Staggering,
        string Latitude,
        string Longitude);

    // A ROMS Arakawa C grid of Rows × Columns rho points.
    private sealed record Staggering(int Rows, int Columns)
    {
        // The velocity at the inner rho points: the mean of the u points
        // either side along xi and of the v points either side along eta
        // (ROMS u2rho/v2rho). Edge rho points stay NaN.
        public (float[] U, float[] V) ToRho(float[] u, float[] v)
        {
            var uRho = new float[Rows * Columns];
            var vRho = new float[Rows * Columns];
            Array.Fill(uRho, float.NaN);
            Array.Fill(vRho, float.NaN);
            for (int row = 1; row < Rows - 1; row++)
            {
                for (int column = 1; column < Columns - 1; column++)
                {
                    int index = (row * Columns) + column;
                    uRho[index] = 0.5f * (u[(row * (Columns - 1)) + column - 1] + u[(row * (Columns - 1)) + column]);
                    vRho[index] = 0.5f * (v[((row - 1) * Columns) + column] + v[(row * Columns) + column]);
                }
            }

            return (uRho, vRho);
        }
    }
}
