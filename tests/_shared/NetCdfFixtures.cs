using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using PureHDF;
using PureHDF.Filters;
using PureHDF.VOL.Native;

namespace EncDotNet.S100.TestSupport;

/// <summary>
/// Generated NetCDF-CF fixtures for the NetCDF reader and processor (issue
/// #1071): a test-only NetCDF-3 writer (classic and 64-bit offset, record
/// variables) written from the Unidata classic format specification, and a
/// NetCDF-4 writer on PureHDF that lays dimensions out as HDF5 dimension
/// scales with <c>DIMENSION_LIST</c> object references. Real Copernicus data
/// needs an account and attribution, so the wave fixtures only copy its
/// variable names and attributes (<c>VHM0</c>, <c>VMDR</c>, <c>VTPK</c>).
/// </summary>
/// <remarks>
/// The NetCDF-4 writer doesn't write the <c>REFERENCE_LIST</c> back-references
/// on the dimension scales, <c>_Netcdf4Dimid</c> or <c>_NCProperties</c>: the
/// reader doesn't need them, and the NetCDF-C library only uses
/// <c>REFERENCE_LIST</c> to keep the scales attached when it rewrites a file.
/// </remarks>
internal static class NetCdfFixtures
{
    /// <summary>The model run of every fixture, 2026-10-25 00Z.</summary>
    public static readonly DateTime Run = new(2026, 10, 25, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// A regular grid: <paramref name="Rows"/> latitudes from
    /// <paramref name="South"/> and <paramref name="Columns"/> longitudes from
    /// <paramref name="West"/>, <paramref name="Spacing"/> degrees apart, with
    /// <paramref name="Steps"/> time steps <paramref name="StepHours"/> apart
    /// from <see cref="Run"/>.
    /// </summary>
    public sealed record Grid(double South, double West, double Spacing, int Rows, int Columns, int Steps = 3, int StepHours = 3)
    {
        /// <summary>The latitudes, south to north.</summary>
        public double[] Latitudes => Enumerable.Range(0, Rows).Select(r => Math.Round(South + r * Spacing, 6)).ToArray();

        /// <summary>The longitudes, west to east.</summary>
        public double[] Longitudes => Enumerable.Range(0, Columns).Select(c => Math.Round(West + c * Spacing, 6)).ToArray();

        /// <summary>The valid times.</summary>
        public DateTime[] Times => Enumerable.Range(0, Steps).Select(t => Run.AddHours(t * StepHours)).ToArray();
    }

    /// <summary>The grid over IHO S-101 test cell 101AA00DS0020 (62.00°E to 62.17°E, 32.30°S to 32.13°S).</summary>
    public static Grid ChartGrid { get; } = new(-32.31, 61.99, 0.01, 20, 20);

    /// <summary>A coarser 5 × 5 wind grid over the same cell.</summary>
    public static Grid ChartWindGrid { get; } = new(-32.29, 62.005, 0.04, 5, 5);

    /// <summary>Significant wave height at a node: 0.5 m in the south-west, rising north-east and with time.</summary>
    public static double WaveHeight(int row, int column, int step) => 0.5 + 0.15 * (row + column) + 0.5 * step;

    /// <summary>The direction waves come from: 250° turning 10° a step.</summary>
    public static double WaveDirection(int row, int column, int step) => 250 + 10 * step;

    /// <summary>The peak period: 8 s rising 0.1 s a column.</summary>
    public static double WavePeriod(int row, int column, int step) => 8 + 0.1 * column;

    /// <summary>The wind at a node, in knots, and the direction it blows from: 15 kn veering 4° a node, plus 5 kn a step.</summary>
    public static (double Knots, double FromDirection) Wind(int row, int column, int step, int columns)
    {
        int i = row * columns + column;
        return (15 + i + 5 * step, 200 + 4.0 * i);
    }

    /// <summary>The sea surface temperature at a node, in °C: 14 °C in the south-west, warming 0.5 °C a column east and 0.2 °C a row north.</summary>
    public static double SeaTemperatureCelsius(int row, int column) => 14 + 0.5 * column + 0.2 * row;

    /// <summary>
    /// The (row, column) of the one wave node with no data in every wave
    /// fixture: the north-east corner.
    /// </summary>
    public static (int Row, int Column) MissingNode(Grid grid) => (grid.Rows - 1, grid.Columns - 1);

    // -----------------------------------------------------------------
    // Fixtures
    // -----------------------------------------------------------------

    /// <summary>
    /// Writes a Copernicus-style NetCDF-4 wave file: <c>VHM0</c> (packed
    /// <c>short</c>, scale 0.001, with a <c>_FillValue</c>), <c>VMDR</c> and
    /// <c>VTPK</c> (<c>float</c>), on (time, latitude, longitude), chunked one
    /// step a chunk with shuffle and deflate.
    /// </summary>
    /// <param name="path">Where to write the file.</param>
    /// <param name="grid">The grid; <see cref="ChartGrid"/> by default.</param>
    /// <param name="northToSouth">Whether latitudes run north to south, as many models write them.</param>
    /// <param name="dimensionList">Whether variables carry <c>DIMENSION_LIST</c>; without it the reader matches dimensions by length.</param>
    /// <param name="globalAttributes">Extra or replacement global attributes.</param>
    public static string WriteWaveNetCdf4(
        string path,
        Grid? grid = null,
        bool northToSouth = false,
        bool dimensionList = true,
        IReadOnlyDictionary<string, object>? globalAttributes = null)
    {
        grid ??= ChartGrid;
        var file = WaveFile(grid, northToSouth, packedHeight: true, globalAttributes);
        WriteNetCdf4(path, file, dimensionList);
        return path;
    }

    /// <summary>
    /// Writes a NetCDF-4 wind file of 10 m <c>eastward_wind</c> and
    /// <c>northward_wind</c> (<c>u10</c>, <c>v10</c>, m s-1) on (time, height,
    /// latitude, longitude), with a length-1 <c>height</c> of 10 m.
    /// </summary>
    /// <param name="path">Where to write the file.</param>
    /// <param name="grid">The grid; <see cref="ChartWindGrid"/> by default.</param>
    public static string WriteWindNetCdf4(string path, Grid? grid = null)
    {
        grid ??= ChartWindGrid;
        WriteNetCdf4(path, WindFile(grid), dimensionList: true);
        return path;
    }

    /// <summary>
    /// Writes a GHRSST-style NetCDF-4 sea surface temperature analysis (the
    /// layout of NOAA's Geo-polar Blended and NASA's MUR analyses on ERDDAP):
    /// one daily step of <c>analysed_sst</c>, a
    /// <c>sea_surface_foundation_temperature</c> in <paramref name="units"/>,
    /// packed as <c>short</c> with scale 0.01 and offset 20 (in those units),
    /// with the north-east corner as land (<c>_FillValue</c>).
    /// </summary>
    /// <param name="path">Where to write the file.</param>
    /// <param name="units">The <c>units</c> attribute; the values are written in it.</param>
    /// <param name="grid">The grid; <see cref="ChartGrid"/> with one step by default.</param>
    public static string WriteSstNetCdf4(string path, string units = "degree_C", Grid? grid = null)
    {
        grid ??= ChartGrid with { Steps = 1, StepHours = 24 };
        Func<double, double> convert = units switch
        {
            "degree_C" or "Celsius" or "degC" => c => c,
            "K" or "kelvin" => c => c + 273.15,
            "degree_F" or "degF" => c => c * 9 / 5 + 32,
            _ => throw new ArgumentException($"No fixture conversion to '{units}'.", nameof(units)),
        };

        int rows = grid.Rows, cols = grid.Columns, steps = grid.Steps;
        var missing = MissingNode(grid);
        const double scale = 0.01, offset = 20;
        var data = new double[steps * rows * cols];
        for (int t = 0; t < steps; t++)
        {
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    data[(t * rows + r) * cols + c] = (r, c) == missing
                        ? -32768
                        : Math.Round((convert(SeaTemperatureCelsius(r, c)) - offset) / scale);
                }
            }
        }

        var file = new FixtureFile
        {
            Dimensions = [new("time", steps), new("lat", rows), new("lon", cols)],
            GlobalAttributes = new Dictionary<string, object>
            {
                ["Conventions"] = "CF-1.6, ACDD-1.3",
                ["title"] = "Sea-Surface Temperature, Geo-polar Blended Analysis (synthetic test data)",
                ["institution"] = "NOAA (synthetic)",
                ["source"] = "Geo-polar Blended",
            },
            Variables =
            [
                new("time", FixtureType.Double, ["time"], grid.Times.Select(t => (t - DateTime.UnixEpoch).TotalSeconds).ToArray(),
                    new() { ["units"] = "seconds since 1970-01-01T00:00:00Z", ["standard_name"] = "time", ["axis"] = "T" }),
                new("lat", FixtureType.Float, ["lat"], grid.Latitudes,
                    new() { ["units"] = "degrees_north", ["standard_name"] = "latitude", ["axis"] = "Y" }),
                new("lon", FixtureType.Float, ["lon"], grid.Longitudes,
                    new() { ["units"] = "degrees_east", ["standard_name"] = "longitude", ["axis"] = "X" }),
                new("analysed_sst", FixtureType.Short, ["time", "lat", "lon"], data,
                    new()
                    {
                        ["units"] = units,
                        ["standard_name"] = "sea_surface_foundation_temperature",
                        ["long_name"] = "analysed sea surface temperature",
                        ["_FillValue"] = new short[] { -32768 },
                        ["scale_factor"] = new[] { scale },
                        ["add_offset"] = new[] { offset },
                    }),
            ],
        };

        WriteNetCdf4(path, file, dimensionList: true);
        return path;
    }

    /// <summary>The fixture surface current at a node: the speed in knots and the direction it sets to.</summary>
    public static (double Knots, double ToDirection) Current(int row, int column) => (0.5 + 0.25 * column, 45 + 10 * row);

    /// <summary>
    /// Writes a NetCDF-4 surface current file on <see cref="ChartGrid"/> (one
    /// step by default), with the north-east corner as land (<c>_FillValue</c>).
    /// HYCOM-style by default: <c>water_u</c> and <c>water_v</c> as
    /// <c>eastward_sea_water_velocity</c> and <c>northward_sea_water_velocity</c>
    /// on a length-1 <c>depth</c> of 0 m. With <paramref name="hfRadar"/>, as the
    /// IOOS HF radar files come from ERDDAP: the <c>surface_</c> standard names,
    /// no depth, a <c>grid_mapping</c> naming a <c>wgs84</c> variable the file
    /// leaves out, and a <c>source</c> listing every radial file.
    /// </summary>
    /// <param name="path">Where to write the file.</param>
    /// <param name="hfRadar">Whether to write the HF radar form.</param>
    /// <param name="grid">The grid; <see cref="ChartGrid"/> with one step by default.</param>
    public static string WriteCurrentNetCdf4(string path, bool hfRadar = false, Grid? grid = null)
    {
        grid ??= ChartGrid with { Steps = 1, StepHours = 1 };
        int rows = grid.Rows, cols = grid.Columns, steps = grid.Steps;
        var missing = MissingNode(grid);
        const double fill = -999;
        var u = new double[steps * rows * cols];
        var v = new double[steps * rows * cols];
        for (int t = 0; t < steps; t++)
        {
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    int i = (t * rows + r) * cols + c;
                    if ((r, c) == missing)
                    {
                        u[i] = v[i] = fill;
                        continue;
                    }

                    var (knots, to) = Current(r, c);
                    double speed = knots * 1852.0 / 3600.0;
                    double radians = to * Math.PI / 180;
                    u[i] = speed * Math.Sin(radians);
                    v[i] = speed * Math.Cos(radians);
                }
            }
        }

        string prefix = hfRadar ? "surface_" : string.Empty;
        string[] dims = hfRadar ? ["time", "lat", "lon"] : ["time", "depth", "lat", "lon"];
        var component = (string standardName) =>
        {
            var attributes = new Dictionary<string, object> { ["units"] = "m s-1", ["standard_name"] = prefix + standardName, ["_FillValue"] = new[] { (float)fill } };
            if (hfRadar)
                attributes["grid_mapping"] = "wgs84";
            return attributes;
        };

        var variables = new List<FixtureVariable>
        {
            new("time", FixtureType.Double, ["time"], grid.Times.Select(t => (t - DateTime.UnixEpoch).TotalSeconds).ToArray(),
                new() { ["units"] = "seconds since 1970-01-01T00:00:00Z", ["standard_name"] = "time", ["axis"] = "T" }),
            new("lat", FixtureType.Float, ["lat"], grid.Latitudes,
                new() { ["units"] = "degrees_north", ["standard_name"] = "latitude", ["axis"] = "Y" }),
            new("lon", FixtureType.Float, ["lon"], grid.Longitudes,
                new() { ["units"] = "degrees_east", ["standard_name"] = "longitude", ["axis"] = "X" }),
        };
        if (!hfRadar)
            variables.Add(new("depth", FixtureType.Double, ["depth"], [0.0], new() { ["units"] = "m", ["standard_name"] = "depth", ["positive"] = "down", ["axis"] = "Z" }));
        variables.Add(new("water_u", FixtureType.Float, dims, u, component("eastward_sea_water_velocity")));
        variables.Add(new("water_v", FixtureType.Float, dims, v, component("northward_sea_water_velocity")));

        var file = new FixtureFile
        {
            Dimensions = hfRadar
                ? [new("time", steps), new("lat", rows), new("lon", cols)]
                : [new("time", steps), new("depth", 1), new("lat", rows), new("lon", cols)],
            GlobalAttributes = hfRadar
                ? new Dictionary<string, object>
                {
                    ["Conventions"] = "CF-1.6, ACDD-1.3",
                    ["title"] = "Currents, HF Radar, US East Coast and Gulf of Mexico, RTV, Near-Real Time, 2012-present, Hourly, 6km (synthetic)",
                    ["institution"] = "DOC/NOAA/NESDIS/OSPO > Office of Satellite and Product Operations, NESDIS, NOAA, U.S. Department of Commerce.",
                    ["creator_name"] = "NOAA IOOS Surface Currents Program",
                    ["source"] = string.Join(", ", Enumerable.Range(1, 12).Select(i => $"RDLm_SITE{i}_2026_11_04_0200.ruv")),
                }
                : new Dictionary<string, object>
                {
                    ["Conventions"] = "CF-1.6",
                    ["title"] = "HYCOM surface currents (synthetic test data)",
                    ["institution"] = "Naval Research Laboratory",
                    ["source"] = "HYCOM archive file, GLBz0.04",
                },
            Variables = variables,
        };

        WriteNetCdf4(path, file, dimensionList: true);
        return path;
    }

    /// <summary>The current grid: 4 × 6 nodes 0.1° apart from 50.0°N 1.5°W, with 7 hourly steps.</summary>
    public static Grid CurrentGrid { get; } = new(50.0, -1.5, 0.1, 4, 6, Steps: 7, StepHours: 1);

    /// <summary>How the vertical coordinate of <see cref="CurrentFile"/> is written.</summary>
    public enum CurrentLevels
    {
        /// <summary>No vertical dimension.</summary>
        None,

        /// <summary>A <c>depth</c> coordinate, <c>positive</c> down, 0, 5, 10 … m.</summary>
        DepthDown,

        /// <summary>A <c>z</c> coordinate, <c>positive</c> up, −10, −5, 0 m (deepest first).</summary>
        HeightUp,

        /// <summary>An <c>s_rho</c> coordinate, <c>ocean_s_coordinate_g2</c>, dimensionless.</summary>
        Sigma,

        /// <summary>A length-1 vertical dimension with no coordinate variable.</summary>
        UnknownSingle,
    }

    /// <summary>How <see cref="CurrentFile"/> lays out its variables.</summary>
    public sealed record CurrentLayout
    {
        /// <summary>Whether to write speed and direction instead of eastward and northward velocity.</summary>
        public bool SpeedAndDirection { get; init; }

        /// <summary>The first variable's name (u, or the speed).</summary>
        public string FirstName { get; init; } = "uo";

        /// <summary>The second variable's name (v, or the direction).</summary>
        public string SecondName { get; init; } = "vo";

        /// <summary>The first variable's <c>standard_name</c>, or <see langword="null"/> for none.</summary>
        public string? FirstStandardName { get; init; } = "eastward_sea_water_velocity";

        /// <summary>The second variable's <c>standard_name</c>, or <see langword="null"/> for none.</summary>
        public string? SecondStandardName { get; init; } = "northward_sea_water_velocity";

        /// <summary>The <c>units</c> of the speed or velocity, or <see langword="null"/> for none.</summary>
        public string? Units { get; init; } = "m s-1";

        /// <summary>The stored value of one metre a second in <see cref="Units"/> (100 for cm/s).</summary>
        public double PerMetreSecond { get; init; } = 1;

        /// <summary>The vertical coordinate.</summary>
        public CurrentLevels Levels { get; init; }

        /// <summary>The number of levels of <see cref="Levels"/> (1 for <see cref="CurrentLevels.UnknownSingle"/>).</summary>
        public int LevelCount { get; init; } = 3;

        /// <summary>The valid times, in hours after <see cref="Run"/>; the grid's steps by default.</summary>
        public double[]? Hours { get; init; }

        /// <summary>
        /// The eastward and northward velocity at a node, step and level, in
        /// m/s; <see cref="CurrentVelocity"/> by default.
        /// </summary>
        public Func<int, int, int, int, (double U, double V)>? Velocity { get; init; }

        /// <summary>Extra global attributes.</summary>
        public Dictionary<string, object> GlobalAttributes { get; init; } = [];
    }

    /// <summary>
    /// The default velocity of <see cref="CurrentFile"/>, in m/s: the current
    /// of <see cref="Current"/> plus 0.1 kn an hour, halved at each level
    /// below the surface.
    /// </summary>
    public static (double U, double V) CurrentVelocity(int row, int column, int step, int depthIndex)
    {
        var (knots, to) = Current(row, column);
        double speed = (knots + 0.1 * step) * Math.Pow(0.5, depthIndex) * 1852.0 / 3600.0;
        double radians = to * Math.PI / 180;
        return (speed * Math.Sin(radians), speed * Math.Cos(radians));
    }

    /// <summary>
    /// A model surface current file on <paramref name="grid"/>
    /// (<see cref="CurrentGrid"/> by default): <c>uo</c> and <c>vo</c> on
    /// (time, latitude, longitude), or with a vertical dimension, with the
    /// north-east node missing (<c>_FillValue</c>). Levels are indexed from
    /// the surface down whatever order the file stores them in.
    /// </summary>
    public static FixtureFile CurrentFile(CurrentLayout? layout = null, Grid? grid = null)
    {
        layout ??= new CurrentLayout();
        grid ??= CurrentGrid;
        var velocity = layout.Velocity ?? CurrentVelocity;
        var hours = layout.Hours ?? Enumerable.Range(0, grid.Steps).Select(t => (double)(t * grid.StepHours)).ToArray();
        int rows = grid.Rows, cols = grid.Columns, steps = hours.Length;
        int levels = layout.Levels switch
        {
            CurrentLevels.None => 1,
            CurrentLevels.UnknownSingle => 1,
            _ => layout.LevelCount,
        };
        var missing = MissingNode(grid);
        const double fill = -9999;
        var first = new double[steps * levels * rows * cols];
        var second = new double[first.Length];
        for (int t = 0; t < steps; t++)
        {
            for (int k = 0; k < levels; k++)
            {
                // HeightUp stores the deepest level first.
                int depthIndex = layout.Levels == CurrentLevels.HeightUp ? levels - 1 - k : k;
                for (int r = 0; r < rows; r++)
                {
                    for (int c = 0; c < cols; c++)
                    {
                        int i = ((t * levels + k) * rows + r) * cols + c;
                        if ((r, c) == missing)
                        {
                            first[i] = second[i] = fill;
                            continue;
                        }

                        var (u, v) = velocity(r, c, t, depthIndex);
                        if (layout.SpeedAndDirection)
                        {
                            first[i] = Math.Sqrt(u * u + v * v) * layout.PerMetreSecond;
                            double to = Math.Atan2(u, v) * 180 / Math.PI;
                            second[i] = to < 0 ? to + 360 : to;
                        }
                        else
                        {
                            first[i] = u * layout.PerMetreSecond;
                            second[i] = v * layout.PerMetreSecond;
                        }
                    }
                }
            }
        }

        Dictionary<string, object> Attributes(string? standardName, string? units)
        {
            var attributes = new Dictionary<string, object> { ["_FillValue"] = new[] { (float)fill } };
            if (standardName is not null)
                attributes["standard_name"] = standardName;
            if (units is not null)
                attributes["units"] = units;
            return attributes;
        }

        var dimensions = new List<FixtureDimension> { new("time", steps, Unlimited: true) };
        var variables = new List<FixtureVariable>
        {
            new("time", FixtureType.Double, ["time"], hours,
                new() { ["units"] = "hours since 2026-10-25 00:00:00", ["standard_name"] = "time", ["axis"] = "T", ["calendar"] = "standard" }),
        };
        string? levelName = layout.Levels switch
        {
            CurrentLevels.DepthDown => "depth",
            CurrentLevels.HeightUp => "z",
            CurrentLevels.Sigma => "s_rho",
            CurrentLevels.UnknownSingle => "level",
            _ => null,
        };
        if (levelName is not null)
        {
            dimensions.Add(new(levelName, levels));
        }

        switch (layout.Levels)
        {
            case CurrentLevels.DepthDown:
                variables.Add(new("depth", FixtureType.Float, ["depth"], Enumerable.Range(0, levels).Select(k => 5.0 * k).ToArray(),
                    new() { ["units"] = "m", ["standard_name"] = "depth", ["positive"] = "down", ["axis"] = "Z" }));
                break;
            case CurrentLevels.HeightUp:
                variables.Add(new("z", FixtureType.Float, ["z"], Enumerable.Range(0, levels).Select(k => -5.0 * (levels - 1 - k)).ToArray(),
                    new() { ["units"] = "m", ["standard_name"] = "height", ["positive"] = "up", ["axis"] = "Z" }));
                break;
            case CurrentLevels.Sigma:
                variables.Add(new("s_rho", FixtureType.Double, ["s_rho"], Enumerable.Range(0, levels).Select(k => -(k + 0.5) / levels).ToArray(),
                    new() { ["standard_name"] = "ocean_s_coordinate_g2", ["positive"] = "up", ["axis"] = "Z" }));
                break;
        }

        dimensions.Add(new("latitude", rows));
        dimensions.Add(new("longitude", cols));
        variables.Add(new("latitude", FixtureType.Float, ["latitude"], grid.Latitudes,
            new() { ["units"] = "degrees_north", ["standard_name"] = "latitude", ["axis"] = "Y" }));
        variables.Add(new("longitude", FixtureType.Float, ["longitude"], grid.Longitudes,
            new() { ["units"] = "degrees_east", ["standard_name"] = "longitude", ["axis"] = "X" }));
        string[] dims = levelName is null ? ["time", "latitude", "longitude"] : ["time", levelName, "latitude", "longitude"];
        variables.Add(new(layout.FirstName, FixtureType.Float, dims, first, Attributes(layout.FirstStandardName, layout.Units)));
        variables.Add(new(layout.SecondName, FixtureType.Float, dims, second,
            Attributes(layout.SecondStandardName, layout.SpeedAndDirection ? "degree" : layout.Units)));

        var global = new Dictionary<string, object>
        {
            ["Conventions"] = "CF-1.8",
            ["title"] = "Surface current forecast (synthetic test data)",
            ["source"] = "Synthetic ocean model",
            ["institution"] = "Synthetic test centre",
        };
        foreach (var (key, value) in layout.GlobalAttributes)
            global[key] = value;

        return new FixtureFile { Dimensions = dimensions, GlobalAttributes = global, Variables = variables };
    }

    /// <summary>Writes <see cref="CurrentFile"/> as NetCDF-4.</summary>
    public static string WriteCurrentFileNetCdf4(string path, CurrentLayout? layout = null, Grid? grid = null)
    {
        WriteNetCdf4(path, CurrentFile(layout, grid));
        return path;
    }

    /// <summary>Writes <see cref="CurrentFile"/> as NetCDF-3 classic, with time as the record dimension.</summary>
    public static string WriteCurrentFileNetCdf3(string path, CurrentLayout? layout = null, Grid? grid = null)
    {
        WriteNetCdf3(path, CurrentFile(layout, grid));
        return path;
    }

    /// <summary>
    /// Writes an ERDDAP-style NetCDF-3 wave file: <c>time</c> as the record
    /// dimension (seconds since 1970), a length-1 <c>depth</c>, latitudes north
    /// to south and longitudes 0 to 360, and <c>Thgt</c>, <c>Tdir</c> and
    /// <c>Tper</c> as <c>float</c> record variables with a <c>_FillValue</c>.
    /// </summary>
    /// <param name="path">Where to write the file.</param>
    /// <param name="grid">The grid; <see cref="ChartGrid"/> by default.</param>
    /// <param name="offset64">Whether to write the 64-bit offset format (<c>CDF\x02</c>).</param>
    public static string WriteWaveNetCdf3(string path, Grid? grid = null, bool offset64 = false)
    {
        grid ??= ChartGrid;
        var lats = grid.Latitudes.Reverse().ToArray();
        var lons = grid.Longitudes.Select(l => l < 0 ? l + 360 : l).ToArray();
        int rows = grid.Rows, cols = grid.Columns, steps = grid.Steps;
        var missing = MissingNode(grid);

        double[] Field(Func<int, int, int, double> value)
        {
            var data = new double[steps * rows * cols];
            for (int t = 0; t < steps; t++)
            {
                for (int fileRow = 0; fileRow < rows; fileRow++)
                {
                    int row = rows - 1 - fileRow; // north to south
                    for (int c = 0; c < cols; c++)
                        data[(t * rows + fileRow) * cols + c] = (row, c) == missing ? -9999 : value(row, c, t);
                }
            }

            return data;
        }

        var file = new FixtureFile
        {
            Dimensions = [new("time", steps, Unlimited: true), new("depth", 1), new("latitude", rows), new("longitude", cols)],
            GlobalAttributes = new Dictionary<string, object>
            {
                ["Conventions"] = "COARDS, CF-1.6, ACDD-1.3",
                ["title"] = "Wave Watch 3 (synthetic test data)",
                ["institution"] = "NOAA (synthetic)",
                ["source"] = "WW3",
                ["cdm_data_type"] = "Grid",
            },
            Variables =
            [
                new("time", FixtureType.Double, ["time"], grid.Times.Select(t => (t - DateTime.UnixEpoch).TotalSeconds).ToArray(),
                    new() { ["units"] = "seconds since 1970-01-01T00:00:00Z", ["standard_name"] = "time", ["axis"] = "T", ["calendar"] = "Gregorian" }),
                new("depth", FixtureType.Float, ["depth"], [0.0],
                    new() { ["units"] = "m", ["standard_name"] = "depth", ["positive"] = "down", ["axis"] = "Z" }),
                new("latitude", FixtureType.Float, ["latitude"], lats,
                    new() { ["units"] = "degrees_north", ["standard_name"] = "latitude", ["axis"] = "Y" }),
                new("longitude", FixtureType.Float, ["longitude"], lons,
                    new() { ["units"] = "degrees_east", ["standard_name"] = "longitude", ["axis"] = "X" }),
                new("Thgt", FixtureType.Float, ["time", "depth", "latitude", "longitude"], Field(WaveHeight),
                    new() { ["units"] = "meters", ["standard_name"] = "sea_surface_wave_significant_height", ["_FillValue"] = new[] { -9999f } }),
                new("Tdir", FixtureType.Float, ["time", "depth", "latitude", "longitude"], Field(WaveDirection),
                    new() { ["units"] = "degrees_true", ["standard_name"] = "sea_surface_wave_from_direction", ["_FillValue"] = new[] { -9999f } }),
                new("Tper", FixtureType.Float, ["time", "depth", "latitude", "longitude"], Field(WavePeriod),
                    new() { ["units"] = "s", ["long_name"] = "peak period", ["_FillValue"] = new[] { -9999f } }),
            ],
        };

        WriteNetCdf3(path, file, offset64);
        return path;
    }

    // -----------------------------------------------------------------
    // Water level (issue #1845)
    // -----------------------------------------------------------------

    /// <summary>
    /// The water level grid: 4 × 6 nodes 0.1° apart from 50.0°N 1.5°W, west
    /// of Greenwich so 0 to 360 longitudes cross 360°, with 7 hourly steps.
    /// </summary>
    public static Grid WaterLevelGrid { get; } = new(50.0, -1.5, 0.1, 4, 6, Steps: 7, StepHours: 1);

    /// <summary>
    /// The water level at a node, in metres above the model's datum: a
    /// 0.5 m semi-diurnal tide (12.42 h) plus a slope of 2 cm a row north and
    /// −1 cm a column east.
    /// </summary>
    public static double WaterLevel(int row, int column, double hours) =>
        0.5 * Math.Sin(2 * Math.PI * hours / 12.42) + 0.02 * row - 0.01 * column;

    /// <summary>How <see cref="WaterLevelFile"/> lays out its variable.</summary>
    public sealed record WaterLevelLayout
    {
        /// <summary>The variable's name.</summary>
        public string Name { get; init; } = "zos";

        /// <summary>Its <c>standard_name</c>, or <see langword="null"/> for none.</summary>
        public string? StandardName { get; init; } = "sea_surface_height_above_geoid";

        /// <summary>Its <c>units</c>, or <see langword="null"/> for none.</summary>
        public string? Units { get; init; } = "m";

        /// <summary>The stored value of one metre in <see cref="Units"/> (100 for cm).</summary>
        public double PerMetre { get; init; } = 1;

        /// <summary>Whether the variable is a packed <c>short</c> (scale 0.001, offset 0.25, in <see cref="Units"/>).</summary>
        public bool Packed { get; init; }

        /// <summary>Whether latitudes run north to south.</summary>
        public bool NorthToSouth { get; init; }

        /// <summary>Whether longitudes are written 0 to 360.</summary>
        public bool Longitudes0To360 { get; init; }

        /// <summary>The length of a <c>depth</c> dimension before latitude, or 0 for none.</summary>
        public int Levels { get; init; }

        /// <summary>The valid times, in hours after <see cref="Run"/>; the grid's steps by default.</summary>
        public double[]? Hours { get; init; }

        /// <summary>Extra global attributes.</summary>
        public Dictionary<string, object> GlobalAttributes { get; init; } = [];
    }

    /// <summary>
    /// A model water level file on <paramref name="grid"/>: <c>zos</c>
    /// (<see cref="WaterLevel"/>) on (time, latitude, longitude) by default,
    /// with the north-east node missing (<c>_FillValue</c>).
    /// </summary>
    public static FixtureFile WaterLevelFile(Grid grid, WaterLevelLayout? layout = null)
    {
        layout ??= new WaterLevelLayout();
        var hours = layout.Hours ?? Enumerable.Range(0, grid.Steps).Select(t => (double)(t * grid.StepHours)).ToArray();
        int rows = grid.Rows, cols = grid.Columns, steps = hours.Length, levels = Math.Max(1, layout.Levels);
        var lats = layout.NorthToSouth ? grid.Latitudes.Reverse().ToArray() : grid.Latitudes;
        var lons = layout.Longitudes0To360 ? grid.Longitudes.Select(l => l < 0 ? l + 360 : l).ToArray() : grid.Longitudes;
        var missing = MissingNode(grid);
        const double scale = 0.001, offset = 0.25;
        double fill = layout.Packed ? -32767 : -9999;

        // With 0 to 360 longitudes the file's columns start at the first
        // longitude east of 0°: the grid's west columns move to the end.
        int[] columnOrder = Enumerable.Range(0, cols).ToArray();
        if (layout.Longitudes0To360)
        {
            columnOrder = columnOrder.OrderBy(c => lons[c]).ToArray();
            lons = columnOrder.Select(c => lons[c]).ToArray();
        }

        var data = new double[steps * levels * rows * cols];
        for (int t = 0; t < steps; t++)
        {
            for (int k = 0; k < levels; k++)
            {
                for (int fileRow = 0; fileRow < rows; fileRow++)
                {
                    int row = layout.NorthToSouth ? rows - 1 - fileRow : fileRow;
                    for (int fileColumn = 0; fileColumn < cols; fileColumn++)
                    {
                        int column = columnOrder[fileColumn];
                        double value = WaterLevel(row, column, hours[t]) * layout.PerMetre;
                        data[((t * levels + k) * rows + fileRow) * cols + fileColumn] = (row, column) == missing
                            ? fill
                            : layout.Packed ? Math.Round((value - offset) / scale) : value;
                    }
                }
            }
        }

        var attributes = new Dictionary<string, object> { ["long_name"] = "Sea surface height" };
        if (layout.StandardName is not null)
            attributes["standard_name"] = layout.StandardName;
        if (layout.Units is not null)
            attributes["units"] = layout.Units;
        if (layout.Packed)
        {
            attributes["_FillValue"] = new short[] { -32767 };
            attributes["scale_factor"] = new[] { scale };
            attributes["add_offset"] = new[] { offset };
        }
        else
        {
            attributes["_FillValue"] = new[] { -9999f };
        }

        string[] dims = layout.Levels > 0 ? ["time", "depth", "latitude", "longitude"] : ["time", "latitude", "longitude"];
        var dimensions = new List<FixtureDimension> { new("time", steps, Unlimited: true) };
        var variables = new List<FixtureVariable>
        {
            new("time", FixtureType.Double, ["time"], hours,
                new() { ["units"] = "hours since 2026-10-25 00:00:00", ["standard_name"] = "time", ["axis"] = "T", ["calendar"] = "standard" }),
        };
        if (layout.Levels > 0)
        {
            dimensions.Add(new("depth", layout.Levels));
            variables.Add(new("depth", FixtureType.Float, ["depth"], Enumerable.Range(0, layout.Levels).Select(k => 5.0 * k).ToArray(),
                new() { ["units"] = "m", ["standard_name"] = "depth", ["positive"] = "down", ["axis"] = "Z" }));
        }

        dimensions.Add(new("latitude", rows));
        dimensions.Add(new("longitude", cols));
        variables.Add(new("latitude", FixtureType.Float, ["latitude"], lats,
            new() { ["units"] = "degrees_north", ["standard_name"] = "latitude", ["axis"] = "Y" }));
        variables.Add(new("longitude", FixtureType.Float, ["longitude"], lons,
            new() { ["units"] = "degrees_east", ["standard_name"] = "longitude", ["axis"] = "X" }));
        variables.Add(new(layout.Name, layout.Packed ? FixtureType.Short : FixtureType.Float, dims, data, attributes));

        var global = new Dictionary<string, object>
        {
            ["Conventions"] = "CF-1.8",
            ["title"] = "Sea surface height forecast (synthetic test data)",
            ["source"] = "Synthetic ocean model",
            ["institution"] = "Synthetic test centre",
        };
        foreach (var (key, value) in layout.GlobalAttributes)
            global[key] = value;

        return new FixtureFile { Dimensions = dimensions, GlobalAttributes = global, Variables = variables };
    }

    /// <summary>Writes <see cref="WaterLevelFile"/> as NetCDF-4.</summary>
    public static string WriteWaterLevelNetCdf4(string path, WaterLevelLayout? layout = null, Grid? grid = null)
    {
        WriteNetCdf4(path, WaterLevelFile(grid ?? WaterLevelGrid, layout));
        return path;
    }

    /// <summary>Writes <see cref="WaterLevelFile"/> as NetCDF-3 classic, with time as the record dimension.</summary>
    public static string WriteWaterLevelNetCdf3(string path, WaterLevelLayout? layout = null, Grid? grid = null)
    {
        WriteNetCdf3(path, WaterLevelFile(grid ?? WaterLevelGrid, layout));
        return path;
    }

    /// <summary>
    /// Writes a ROMS-style NetCDF-4 file: <c>zeta</c> on (ocean_time, eta_rho,
    /// xi_rho) with 2-D <c>lat_rho</c> and <c>lon_rho</c>, a curvilinear grid.
    /// </summary>
    public static string WriteCurvilinearWaterLevelNetCdf4(string path)
    {
        const int eta = 3, xi = 4;
        var lat = new double[eta * xi];
        var lon = new double[eta * xi];
        for (int j = 0; j < eta; j++)
        {
            for (int i = 0; i < xi; i++)
            {
                lat[j * xi + i] = 50 + 0.1 * j + 0.01 * i;
                lon[j * xi + i] = -1.5 + 0.1 * i - 0.01 * j;
            }
        }

        WriteNetCdf4(path, new FixtureFile
        {
            Dimensions = [new("ocean_time", 2), new("eta_rho", eta), new("xi_rho", xi)],
            GlobalAttributes = new Dictionary<string, object> { ["Conventions"] = "CF-1.4", ["title"] = "ROMS-style (synthetic test data)" },
            Variables =
            [
                new("ocean_time", FixtureType.Double, ["ocean_time"], [0, 3600],
                    new() { ["units"] = "seconds since 2026-10-25 00:00:00", ["standard_name"] = "time" }),
                new("lat_rho", FixtureType.Double, ["eta_rho", "xi_rho"], lat, new() { ["units"] = "degree_north", ["standard_name"] = "latitude" }),
                new("lon_rho", FixtureType.Double, ["eta_rho", "xi_rho"], lon, new() { ["units"] = "degree_east", ["standard_name"] = "longitude" }),
                new("zeta", FixtureType.Float, ["ocean_time", "eta_rho", "xi_rho"], new double[2 * eta * xi],
                    new() { ["units"] = "meter", ["standard_name"] = "sea_surface_height", ["coordinates"] = "lon_rho lat_rho ocean_time" }),
            ],
        });
        return path;
    }

    /// <summary>
    /// Writes an FVCOM-style NetCDF-4 file: <c>zeta</c> on (time, node) with
    /// <c>lat</c> and <c>lon</c> along <c>node</c>, an unstructured mesh.
    /// </summary>
    public static string WriteUnstructuredWaterLevelNetCdf4(string path)
    {
        const int nodes = 5;
        WriteNetCdf4(path, new FixtureFile
        {
            Dimensions = [new("time", 2), new("node", nodes)],
            GlobalAttributes = new Dictionary<string, object> { ["Conventions"] = "CF-1.0", ["title"] = "FVCOM-style (synthetic test data)" },
            Variables =
            [
                new("time", FixtureType.Double, ["time"], [0, 1],
                    new() { ["units"] = "hours since 2026-10-25 00:00:00", ["standard_name"] = "time" }),
                new("lat", FixtureType.Float, ["node"], [50.0, 50.1, 50.3, 50.35, 50.6], new() { ["units"] = "degrees_north", ["standard_name"] = "latitude" }),
                new("lon", FixtureType.Float, ["node"], [-1.5, -1.45, -1.2, -1.1, -1.05], new() { ["units"] = "degrees_east", ["standard_name"] = "longitude" }),
                new("zeta", FixtureType.Float, ["time", "node"], new double[2 * nodes],
                    new() { ["units"] = "meters", ["standard_name"] = "sea_surface_height_above_geoid" }),
            ],
        });
        return path;
    }

    // -----------------------------------------------------------------
    // Water level to regrid: curvilinear and mesh (issue #1845)
    // -----------------------------------------------------------------

    /// <summary>
    /// The water level of the regridding fixtures, in metres: linear in
    /// latitude and longitude (so linear interpolation gives it back exactly)
    /// and rising 0.1 m a step.
    /// </summary>
    public static double LinearLevel(double latitude, double longitude, int step) =>
        0.3 + (2.0 * (longitude + 1.5)) - (1.5 * (latitude - 50)) + (0.1 * step);

    /// <summary>The rho grid of <see cref="RegridCurvilinearFile"/>: 6 (eta) × 8 (xi) points.</summary>
    public const int RegridRows = 6;

    /// <inheritdoc cref="RegridRows"/>
    public const int RegridColumns = 8;

    /// <summary>The angle of <see cref="RegridCurvilinearFile"/>'s grid from east, counter-clockwise, in degrees.</summary>
    public const double RegridAngle = 30;

    /// <summary>The rho point of <see cref="RegridCurvilinearFile"/> that is missing (fill value) at step 1 only.</summary>
    public static (int Row, int Column) DryRho => (4, 5);

    /// <summary>
    /// The fractional (row, column) of a position on <see cref="RegridCurvilinearFile"/>'s
    /// grid: the inverse of <see cref="RhoPosition"/> at <see cref="RegridAngle"/>.
    /// </summary>
    public static (double Row, double Column) RhoIndex(double latitude, double longitude)
    {
        double a = RegridAngle * Math.PI / 180;
        double dLat = (latitude - 50) / 0.02, dLon = (longitude + 1.5) / 0.02;
        return ((dLat * Math.Cos(a)) - (dLon * Math.Sin(a)), (dLat * Math.Sin(a)) + (dLon * Math.Cos(a)));
    }

    /// <summary>
    /// A ROMS-style water level file to regrid: <c>zeta</c>
    /// (<see cref="LinearLevel"/>) on (ocean_time, eta_rho, xi_rho) with 2-D
    /// <c>lat_rho</c>/<c>lon_rho</c> on a grid turned <see cref="RegridAngle"/>
    /// from east (<see cref="RhoPosition"/>), 3 hourly steps, a
    /// <c>mask_rho</c> marking <see cref="LandRho"/> as land (its zeta is 0,
    /// as ROMS writes), and <see cref="DryRho"/> a <c>_FillValue</c> at step 1.
    /// </summary>
    public static FixtureFile RegridCurvilinearFile(bool withMask = true)
    {
        int points = RegridRows * RegridColumns, steps = PointHours.Length;
        var lat = new double[points];
        var lon = new double[points];
        var mask = new double[points];
        for (int row = 0; row < RegridRows; row++)
        {
            for (int column = 0; column < RegridColumns; column++)
            {
                var (latitude, longitude) = RhoPosition(row, column, RegridAngle);
                lat[(row * RegridColumns) + column] = latitude;
                lon[(row * RegridColumns) + column] = longitude;
                mask[(row * RegridColumns) + column] = (row, column) == LandRho ? 0 : 1;
            }
        }

        var zeta = new double[steps * points];
        for (int t = 0; t < steps; t++)
        {
            for (int i = 0; i < points; i++)
            {
                int row = i / RegridColumns, column = i % RegridColumns;
                zeta[(t * points) + i] = (row, column) == LandRho ? 0
                    : (row, column) == DryRho && t == 1 ? 1e37
                    : LinearLevel(lat[i], lon[i], t);
            }
        }

        var variables = new List<FixtureVariable>
        {
            new("ocean_time", FixtureType.Double, ["ocean_time"], PointHours.Select(h => h * 3600).ToArray(),
                new() { ["units"] = "seconds since 2026-10-25 00:00:00", ["standard_name"] = "time" }),
            new("lat_rho", FixtureType.Double, ["eta_rho", "xi_rho"], lat, new() { ["units"] = "degree_north", ["standard_name"] = "latitude" }),
            new("lon_rho", FixtureType.Double, ["eta_rho", "xi_rho"], lon, new() { ["units"] = "degree_east", ["standard_name"] = "longitude" }),
        };
        if (withMask)
        {
            variables.Add(new("mask_rho", FixtureType.Double, ["eta_rho", "xi_rho"], mask, new() { ["long_name"] = "mask on RHO-points", ["flag_values"] = new[] { 0.0, 1.0 } }));
        }

        variables.Add(new("zeta", FixtureType.Float, ["ocean_time", "eta_rho", "xi_rho"], zeta,
            new() { ["units"] = "meter", ["standard_name"] = "sea_surface_height", ["coordinates"] = "lon_rho lat_rho ocean_time", ["_FillValue"] = new[] { 1e37f } }));

        return new FixtureFile
        {
            Dimensions = [new("ocean_time", steps, Unlimited: true), new("eta_rho", RegridRows), new("xi_rho", RegridColumns)],
            GlobalAttributes = new Dictionary<string, object> { ["Conventions"] = "CF-1.4", ["title"] = "ROMS-style water level (synthetic test data)" },
            Variables = variables,
        };
    }

    /// <summary>Writes <see cref="RegridCurvilinearFile"/> as NetCDF-4.</summary>
    public static string WriteRegridCurvilinearNetCdf4(string path, bool withMask = true)
    {
        WriteNetCdf4(path, RegridCurvilinearFile(withMask));
        return path;
    }

    /// <summary>How <see cref="RegridMeshFile"/> joins its nodes into triangles.</summary>
    public enum MeshConnectivity
    {
        /// <summary>FVCOM: <c>nv</c> (three, nele), 1-based, with element centres <c>lonc</c>/<c>latc</c> and a <c>zeta_c</c> on them.</summary>
        Fvcom,

        /// <summary>ADCIRC: <c>element</c> (nele, nvertex), 1-based, nodes <c>x</c>/<c>y</c>.</summary>
        Adcirc,

        /// <summary>UGRID 1.0: a <c>mesh</c> whose <c>face_node_connectivity</c> is 0-based, and <c>zeta</c> on its nodes.</summary>
        Ugrid,

        /// <summary>No connectivity: nodes only.</summary>
        None,
    }

    /// <summary>The mesh of <see cref="RegridMeshFile"/>: 5 × 5 nodes, 0.05° apart from 50°N 1.5°W.</summary>
    public const int MeshSide = 5;

    /// <summary>The node of <see cref="RegridMeshFile"/> missing (fill value) at step 1 only: the centre.</summary>
    public const int DryNode = (2 * MeshSide) + 2;

    /// <summary>
    /// The position of mesh node (<paramref name="i"/> east, <paramref name="j"/> north):
    /// a 0.05° lattice from 50°N 1.5°W whose inner nodes are moved up to 0.012°,
    /// so the triangles aren't all alike; the outline and the hole's corner stay square.
    /// </summary>
    public static (double Latitude, double Longitude) MeshNode(int i, int j)
    {
        bool inner = i is > 0 and < MeshSide - 1 && j is > 0 and < MeshSide - 1 && !(i == MeshSide - 2 && j == MeshSide - 2);
        double jitterLon = inner ? 0.006 * ((((i * 7) + (j * 3)) % 5) - 2) : 0;
        double jitterLat = inner ? 0.006 * ((((i * 3) + (j * 5)) % 5) - 2) : 0;
        return (50 + (0.05 * j) + jitterLat, -1.5 + (0.05 * i) + jitterLon);
    }

    /// <summary>
    /// Whether a position lies in the north-east square of <see cref="RegridMeshFile"/>,
    /// which has no triangles (outside the mesh).
    /// </summary>
    public static bool InMeshHole(double latitude, double longitude) =>
        latitude > 50.15 && longitude > -1.35;

    /// <summary>
    /// The triangles of <see cref="RegridMeshFile"/>, 0-based, three nodes
    /// each: two per lattice square, except the north-east square (a hole).
    /// </summary>
    public static int[] MeshTriangles()
    {
        var triangles = new List<int>();
        for (int j = 0; j < MeshSide - 1; j++)
        {
            for (int i = 0; i < MeshSide - 1; i++)
            {
                if (i == MeshSide - 2 && j == MeshSide - 2)
                {
                    continue;
                }

                int a = (j * MeshSide) + i, b = a + 1, c = a + MeshSide + 1, d = a + MeshSide;
                triangles.AddRange([a, b, c, a, c, d]);
            }
        }

        return [.. triangles];
    }

    /// <summary>
    /// A mesh water level file to regrid: <c>zeta</c> (<see cref="LinearLevel"/>)
    /// on (time, node) at the <see cref="MeshNode"/> positions, 3 hourly
    /// steps, <see cref="DryNode"/> a <c>_FillValue</c> at step 1, joined into
    /// <see cref="MeshTriangles"/> as <paramref name="connectivity"/> says.
    /// </summary>
    public static FixtureFile RegridMeshFile(MeshConnectivity connectivity)
    {
        int nodes = MeshSide * MeshSide, steps = PointHours.Length;
        var lat = new double[nodes];
        var lon = new double[nodes];
        for (int n = 0; n < nodes; n++)
        {
            (lat[n], lon[n]) = MeshNode(n % MeshSide, n / MeshSide);
        }

        var zeta = new double[steps * nodes];
        for (int t = 0; t < steps; t++)
        {
            for (int n = 0; n < nodes; n++)
            {
                zeta[(t * nodes) + n] = n == DryNode && t == 1 ? -99999 : LinearLevel(lat[n], lon[n], t);
            }
        }

        var triangles = MeshTriangles();
        int elements = triangles.Length / 3;
        string nodeDimension = connectivity == MeshConnectivity.Ugrid ? "nMesh_node" : "node";
        var dimensions = new List<FixtureDimension> { new("time", steps, Unlimited: true), new(nodeDimension, nodes) };
        var zetaAttributes = new Dictionary<string, object>
        {
            ["units"] = "m",
            ["standard_name"] = "sea_surface_height_above_geoid",
            ["_FillValue"] = new[] { -99999f },
        };
        var variables = new List<FixtureVariable>
        {
            new("time", FixtureType.Double, ["time"], PointHours, new() { ["units"] = "hours since 2026-10-25 00:00:00", ["standard_name"] = "time" }),
        };
        var (lonName, latName) = connectivity switch
        {
            MeshConnectivity.Adcirc => ("x", "y"),
            MeshConnectivity.Ugrid => ("mesh_node_lon", "mesh_node_lat"),
            _ => ("lon", "lat"),
        };
        variables.Add(new(lonName, FixtureType.Double, [nodeDimension], lon, new() { ["units"] = "degrees_east", ["standard_name"] = "longitude" }));
        variables.Add(new(latName, FixtureType.Double, [nodeDimension], lat, new() { ["units"] = "degrees_north", ["standard_name"] = "latitude" }));

        switch (connectivity)
        {
            case MeshConnectivity.Fvcom:
                {
                    dimensions.Add(new("three", 3));
                    dimensions.Add(new("nele", elements));
                    var nv = new double[3 * elements];
                    for (int e = 0; e < elements; e++)
                    {
                        for (int k = 0; k < 3; k++)
                        {
                            nv[(k * elements) + e] = triangles[(3 * e) + k] + 1;
                        }
                    }

                    variables.Add(new("nv", FixtureType.Int, ["three", "nele"], nv, new() { ["long_name"] = "nodes surrounding element" }));
                    var lonc = Enumerable.Range(0, elements).Select(e => Enumerable.Range(0, 3).Average(k => lon[triangles[(3 * e) + k]])).ToArray();
                    var latc = Enumerable.Range(0, elements).Select(e => Enumerable.Range(0, 3).Average(k => lat[triangles[(3 * e) + k]])).ToArray();
                    variables.Add(new("lonc", FixtureType.Double, ["nele"], lonc, new() { ["units"] = "degrees_east", ["standard_name"] = "longitude" }));
                    variables.Add(new("latc", FixtureType.Double, ["nele"], latc, new() { ["units"] = "degrees_north", ["standard_name"] = "latitude" }));
                    var zetaC = new double[steps * elements];
                    for (int t = 0; t < steps; t++)
                    {
                        for (int e = 0; e < elements; e++)
                        {
                            zetaC[(t * elements) + e] = LinearLevel(latc[e], lonc[e], t);
                        }
                    }

                    variables.Add(new("zeta_c", FixtureType.Float, ["time", "nele"], zetaC, new() { ["units"] = "m", ["long_name"] = "Water surface elevation at element centres" }));
                    break;
                }

            case MeshConnectivity.Adcirc:
                dimensions.Add(new("nele", elements));
                dimensions.Add(new("nvertex", 3));
                variables.Add(new("element", FixtureType.Int, ["nele", "nvertex"], triangles.Select(n => (double)(n + 1)).ToArray(),
                    new() { ["long_name"] = "element", ["units"] = "nondimensional" }));
                break;

            case MeshConnectivity.Ugrid:
                dimensions.Add(new("nMesh_face", elements));
                dimensions.Add(new("nMaxMesh_face_nodes", 3));
                variables.Add(new("mesh", FixtureType.Int, [], [0], new()
                {
                    ["cf_role"] = "mesh_topology",
                    ["topology_dimension"] = new[] { 2 },
                    ["node_coordinates"] = $"{lonName} {latName}",
                    ["face_node_connectivity"] = "mesh_face_nodes",
                }));
                variables.Add(new("mesh_face_nodes", FixtureType.Int, ["nMesh_face", "nMaxMesh_face_nodes"], triangles.Select(n => (double)n).ToArray(),
                    new() { ["cf_role"] = "face_node_connectivity", ["start_index"] = new[] { 0 } }));
                zetaAttributes["mesh"] = "mesh";
                zetaAttributes["location"] = "node";
                break;
        }

        variables.Add(new("zeta", FixtureType.Float, ["time", nodeDimension], zeta, zetaAttributes));
        return new FixtureFile
        {
            Dimensions = dimensions,
            GlobalAttributes = new Dictionary<string, object> { ["Conventions"] = "CF-1.8", ["title"] = $"{connectivity} mesh water level (synthetic test data)" },
            Variables = variables,
        };
    }

    /// <summary>Writes <see cref="RegridMeshFile"/> as NetCDF-4, or NetCDF-3 classic when <paramref name="netCdf3"/>.</summary>
    public static string WriteRegridMesh(string path, MeshConnectivity connectivity, bool netCdf3 = false)
    {
        var file = RegridMeshFile(connectivity);
        if (netCdf3)
        {
            WriteNetCdf3(path, file);
        }
        else
        {
            WriteNetCdf4(path, file);
        }

        return path;
    }

    // -----------------------------------------------------------------
    // Datum offset grids (issue #1845)
    // -----------------------------------------------------------------

    /// <summary>
    /// The datum offset grid: 7 × 10 nodes 0.07° apart from 49.9°N 1.6°W, so
    /// it covers <see cref="WaterLevelGrid"/> (50.0°N to 50.3°N, 1.5°W to
    /// 1.0°W) and <see cref="RegridMeshFile"/> with nodes between theirs.
    /// </summary>
    public static Grid DatumOffsetGridSpec { get; } = new(49.9, -1.6, 0.07, 7, 10, Steps: 1);

    /// <summary>
    /// A bilinear offset surface, in metres: bilinear interpolation between
    /// its own values gives it back exactly anywhere.
    /// </summary>
    public static double SlopedOffset(double latitude, double longitude) =>
        1.0 + (0.8 * (latitude - 50)) - (0.4 * (longitude + 1.5)) + (2.0 * (latitude - 50) * (longitude + 1.5));

    /// <summary>How <see cref="DatumOffsetFile"/> lays out its grid.</summary>
    public sealed record DatumOffsetLayout
    {
        /// <summary>The grid; <see cref="DatumOffsetGridSpec"/> by default.</summary>
        public Grid? Grid { get; init; }

        /// <summary>The offset at a position, in metres; <see cref="SlopedOffset"/> by default.</summary>
        public Func<double, double, double>? Offset { get; init; }

        /// <summary>The variable's name.</summary>
        public string Name { get; init; } = "msl_above_lat";

        /// <summary>Its <c>units</c>, or <see langword="null"/> for none.</summary>
        public string? Units { get; init; } = "m";

        /// <summary>The stored value of one metre in <see cref="Units"/> (100 for cm).</summary>
        public double PerMetre { get; init; } = 1;

        /// <summary>Whether longitudes are written 0 to 360.</summary>
        public bool Longitudes0To360 { get; init; }

        /// <summary>Whether latitudes run north to south.</summary>
        public bool NorthToSouth { get; init; }

        /// <summary>Nodes (row, column on the normalised grid) written as the fill value.</summary>
        public (int Row, int Column)[] Missing { get; init; } = [];

        /// <summary>The length of a leading <c>time</c> dimension, or 0 for none.</summary>
        public int Times { get; init; }

        /// <summary>Another variable on the grid with length units, or <see langword="null"/>.</summary>
        public string? SecondVariable { get; init; }
    }

    /// <summary>
    /// A datum offset file: one variable of offsets (<see cref="SlopedOffset"/>
    /// by default) on (latitude, longitude), in double precision, with a
    /// <c>_FillValue</c> of −9999.
    /// </summary>
    public static FixtureFile DatumOffsetFile(DatumOffsetLayout? layout = null)
    {
        layout ??= new DatumOffsetLayout();
        var grid = layout.Grid ?? DatumOffsetGridSpec;
        var offset = layout.Offset ?? SlopedOffset;
        int rows = grid.Rows, cols = grid.Columns, times = Math.Max(1, layout.Times);
        var latitudes = grid.Latitudes;
        var longitudes = grid.Longitudes;
        var fileLatitudes = layout.NorthToSouth ? latitudes.Reverse().ToArray() : latitudes;
        int[] columnOrder = Enumerable.Range(0, cols).ToArray();
        var fileLongitudes = longitudes;
        if (layout.Longitudes0To360)
        {
            var wrapped = longitudes.Select(l => l < 0 ? l + 360 : l).ToArray();
            columnOrder = columnOrder.OrderBy(c => wrapped[c]).ToArray();
            fileLongitudes = columnOrder.Select(c => wrapped[c]).ToArray();
        }

        const double fill = -9999;
        var data = new double[times * rows * cols];
        for (int t = 0; t < times; t++)
        {
            for (int fileRow = 0; fileRow < rows; fileRow++)
            {
                int row = layout.NorthToSouth ? rows - 1 - fileRow : fileRow;
                for (int fileColumn = 0; fileColumn < cols; fileColumn++)
                {
                    int column = columnOrder[fileColumn];
                    data[((t * rows) + fileRow) * cols + fileColumn] = layout.Missing.Contains((row, column))
                        ? fill
                        : offset(latitudes[row], longitudes[column]) * layout.PerMetre;
                }
            }
        }

        var attributes = new Dictionary<string, object>
        {
            ["long_name"] = "Height of mean sea level above lowest astronomical tide",
            ["_FillValue"] = new[] { fill },
        };
        if (layout.Units is not null)
            attributes["units"] = layout.Units;

        var dimensions = new List<FixtureDimension>();
        var variables = new List<FixtureVariable>();
        string[] dims = ["latitude", "longitude"];
        if (layout.Times > 0)
        {
            dimensions.Add(new("time", layout.Times));
            variables.Add(new("time", FixtureType.Double, ["time"], Enumerable.Range(0, layout.Times).Select(t => (double)t).ToArray(),
                new() { ["units"] = "hours since 2026-10-25 00:00:00", ["standard_name"] = "time", ["axis"] = "T" }));
            dims = ["time", "latitude", "longitude"];
        }

        dimensions.Add(new("latitude", rows));
        dimensions.Add(new("longitude", cols));
        variables.Add(new("latitude", FixtureType.Double, ["latitude"], fileLatitudes,
            new() { ["units"] = "degrees_north", ["standard_name"] = "latitude", ["axis"] = "Y" }));
        variables.Add(new("longitude", FixtureType.Double, ["longitude"], fileLongitudes,
            new() { ["units"] = "degrees_east", ["standard_name"] = "longitude", ["axis"] = "X" }));
        variables.Add(new(layout.Name, FixtureType.Double, dims, data, attributes));
        if (layout.SecondVariable is { } second)
        {
            variables.Add(new(second, FixtureType.Double, dims, data.Select(v => v == fill ? fill : v / 2).ToArray(),
                new() { ["units"] = "m", ["_FillValue"] = new[] { fill } }));
        }

        return new FixtureFile
        {
            Dimensions = dimensions,
            GlobalAttributes = new() { ["Conventions"] = "CF-1.8", ["title"] = "Datum separation (synthetic test data)" },
            Variables = variables,
        };
    }

    /// <summary>Writes <see cref="DatumOffsetFile"/> as NetCDF-4, or NetCDF-3 classic.</summary>
    public static string WriteDatumOffsetNetCdf(string path, DatumOffsetLayout? layout = null, bool netCdf3 = false)
    {
        var file = DatumOffsetFile(layout);
        if (netCdf3)
        {
            WriteNetCdf3(path, file);
        }
        else
        {
            WriteNetCdf4(path, file);
        }

        return path;
    }

    // -----------------------------------------------------------------
    // Curvilinear (ROMS) and unstructured (FVCOM, UGRID) currents
    // -----------------------------------------------------------------

    /// <summary>The velocity components of <see cref="CurvilinearCurrentFile"/> and their names.</summary>
    public enum CurvilinearVelocity
    {
        /// <summary>ROMS <c>u</c> and <c>v</c> on staggered u and v points, along the grid (<c>sea_water_x_velocity_at_u_location</c>).</summary>
        RomsStaggered,

        /// <summary>ROMS <c>u</c> and <c>v</c> on staggered points without standard names.</summary>
        RomsStaggeredUnnamed,

        /// <summary><c>u</c> and <c>v</c> on rho points along the grid (<c>sea_water_x_velocity</c>, <c>sea_water_y_velocity</c>).</summary>
        GridXy,

        /// <summary><c>u_eastward</c> and <c>v_northward</c> on rho points (<c>eastward_sea_water_velocity</c>).</summary>
        EastNorth,

        /// <summary><c>u</c> and <c>v</c> on rho points without standard names.</summary>
        Unnamed,
    }

    /// <summary>The vertical coordinate of <see cref="CurvilinearCurrentFile"/>.</summary>
    public enum CurvilinearLevels
    {
        /// <summary>No vertical dimension.</summary>
        None,

        /// <summary>ROMS <c>s_rho</c>, <c>ocean_s_coordinate_g2</c>, at the layer centres −5/6, −1/2, −1/6.</summary>
        SRho,

        /// <summary>An <c>ocean_sigma_coordinate</c> at 0, −0.5, −1: the first level is the surface.</summary>
        SigmaWithSurface,
    }

    /// <summary>How <see cref="CurvilinearCurrentFile"/> is laid out.</summary>
    public sealed record CurvilinearLayout
    {
        /// <summary>The velocity components.</summary>
        public CurvilinearVelocity Velocity { get; init; } = CurvilinearVelocity.RomsStaggered;

        /// <summary>The vertical coordinate.</summary>
        public CurvilinearLevels Levels { get; init; }

        /// <summary>The angle from east to the grid's xi axis, counter-clockwise, in degrees.</summary>
        public double AngleDegrees { get; init; } = 30;

        /// <summary>Whether to write the <c>angle</c> variable (in radians).</summary>
        public bool WithAngle { get; init; } = true;

        /// <summary>Whether to write <c>mask_rho</c> with the rho point (2, 2) as land.</summary>
        public bool WithMask { get; init; } = true;

        /// <summary>Whether to give <c>v</c> one point too few along xi, so it isn't a ROMS staggered grid.</summary>
        public bool BadStagger { get; init; }
    }

    /// <summary>The rho grid of <see cref="CurvilinearCurrentFile"/>: 5 (eta) × 6 (xi) points.</summary>
    public const int RhoRows = 5;

    /// <inheritdoc cref="RhoRows"/>
    public const int RhoColumns = 6;

    /// <summary>The rho point <see cref="CurvilinearLayout.WithMask"/> marks as land.</summary>
    public static (int Row, int Column) LandRho => (2, 2);

    /// <summary>The hours after <see cref="Run"/> of the curvilinear and mesh fixtures' 3 steps.</summary>
    public static double[] PointHours { get; } = [0, 1, 2];

    /// <summary>
    /// The position of rho point (<paramref name="row"/>, <paramref name="column"/>)
    /// of a grid turned <paramref name="angleDegrees"/> counter-clockwise from east,
    /// 0.02° between points, from 50°N 1.5°W.
    /// </summary>
    public static (double Latitude, double Longitude) RhoPosition(double row, double column, double angleDegrees)
    {
        double a = angleDegrees * Math.PI / 180;
        return (50 + 0.02 * (column * Math.Sin(a) + row * Math.Cos(a)), -1.5 + 0.02 * (column * Math.Cos(a) - row * Math.Sin(a)));
    }

    /// <summary>
    /// The true current at rho point (<paramref name="row"/>, <paramref name="column"/>)
    /// and step <paramref name="step"/>: eastward and northward m/s, linear in
    /// the indices so averaging staggered points gives it back exactly.
    /// </summary>
    public static (double East, double North) RhoCurrent(double row, double column, int step) =>
        (0.3 + 0.05 * column + 0.1 * step, 0.2 + 0.04 * row);

    /// <summary>
    /// A ROMS-style curvilinear current file: a rho grid of
    /// <see cref="RhoRows"/> × <see cref="RhoColumns"/> points turned by
    /// <see cref="CurvilinearLayout.AngleDegrees"/>, with <c>lat_rho</c>,
    /// <c>lon_rho</c>, <c>angle</c> and <c>mask_rho</c>, and velocity as
    /// <see cref="CurvilinearLayout.Velocity"/> says: on staggered u and v
    /// points (with <c>lat_u</c>, <c>lon_u</c>, <c>lat_v</c>, <c>lon_v</c>) or
    /// on rho points, along the grid or east and north. The current is
    /// <see cref="RhoCurrent"/> everywhere.
    /// </summary>
    public static FixtureFile CurvilinearCurrentFile(CurvilinearLayout? layout = null)
    {
        layout ??= new CurvilinearLayout();
        const int m = RhoRows, l = RhoColumns;
        double angle = layout.AngleDegrees * Math.PI / 180;
        double cos = Math.Cos(angle), sin = Math.Sin(angle);
        int steps = PointHours.Length;
        int levels = layout.Levels == CurvilinearLevels.None ? 1 : 3;
        bool staggered = layout.Velocity is CurvilinearVelocity.RomsStaggered or CurvilinearVelocity.RomsStaggeredUnnamed;

        (double U, double V) Grid(double row, double column, int step)
        {
            var (east, north) = RhoCurrent(row, column, step);
            return (east * cos + north * sin, -east * sin + north * cos);
        }

        double[] Positions(int rows, int columns, double rowOffset, double columnOffset, bool latitude) =>
            Enumerable.Range(0, rows * columns).Select(i =>
            {
                var (lat, lon) = RhoPosition(i / columns + rowOffset, i % columns + columnOffset, layout.AngleDegrees);
                return latitude ? lat : lon;
            }).ToArray();

        // Every level holds the same current: only the level chosen matters.
        double[] Field(int rows, int columns, Func<int, int, int, double> value)
        {
            var values = new double[steps * levels * rows * columns];
            for (int t = 0; t < steps; t++)
                for (int k = 0; k < levels; k++)
                    for (int i = 0; i < rows * columns; i++)
                        values[((t * levels + k) * rows * columns) + i] = value(i / columns, i % columns, t);
            return values;
        }

        var dimensions = new List<FixtureDimension>
        {
            new("ocean_time", steps, Unlimited: true),
            new("eta_rho", m),
            new("xi_rho", l),
        };
        var variables = new List<FixtureVariable>
        {
            new("ocean_time", FixtureType.Double, ["ocean_time"], PointHours.Select(h => h * 3600).ToArray(),
                new() { ["units"] = "seconds since 2026-10-25 00:00:00", ["standard_name"] = "time", ["calendar"] = "gregorian" }),
            new("lat_rho", FixtureType.Double, ["eta_rho", "xi_rho"], Positions(m, l, 0, 0, true),
                new() { ["units"] = "degree_north", ["standard_name"] = "latitude", ["long_name"] = "latitude of RHO-points" }),
            new("lon_rho", FixtureType.Double, ["eta_rho", "xi_rho"], Positions(m, l, 0, 0, false),
                new() { ["units"] = "degree_east", ["standard_name"] = "longitude", ["long_name"] = "longitude of RHO-points" }),
        };
        if (layout.WithAngle)
        {
            variables.Add(new("angle", FixtureType.Double, ["eta_rho", "xi_rho"], Enumerable.Repeat(angle, m * l).ToArray(),
                new() { ["units"] = "radians", ["long_name"] = "angle between XI-axis and EAST", ["coordinates"] = "lon_rho lat_rho" }));
        }

        if (layout.WithMask)
        {
            variables.Add(new("mask_rho", FixtureType.Double, ["eta_rho", "xi_rho"],
                Enumerable.Range(0, m * l).Select(i => (i / l, i % l) == LandRho ? 0.0 : 1.0).ToArray(),
                new() { ["long_name"] = "mask on RHO-points", ["flag_values"] = new[] { 0.0, 1.0 }, ["coordinates"] = "lon_rho lat_rho" }));
        }

        string? levelName = layout.Levels switch
        {
            CurvilinearLevels.SRho => "s_rho",
            CurvilinearLevels.SigmaWithSurface => "sigma",
            _ => null,
        };
        if (levelName is not null)
        {
            dimensions.Add(new(levelName, levels));
            double[] values = layout.Levels == CurvilinearLevels.SRho ? [-5.0 / 6, -0.5, -1.0 / 6] : [0, -0.5, -1];
            variables.Add(new(levelName, FixtureType.Double, [levelName], values,
                new()
                {
                    ["standard_name"] = layout.Levels == CurvilinearLevels.SRho ? "ocean_s_coordinate_g2" : "ocean_sigma_coordinate",
                    ["positive"] = "up",
                    ["long_name"] = "S-coordinate at RHO-points",
                }));
        }

        string[] Dims(string eta, string xi) => levelName is null ? ["ocean_time", eta, xi] : ["ocean_time", levelName, eta, xi];
        string Coordinates(string point) => $"lon_{point} lat_{point}{(levelName is null ? string.Empty : $" {levelName}")} ocean_time";
        Dictionary<string, object> Attributes(string? standardName, string point)
        {
            var attributes = new Dictionary<string, object>
            {
                ["units"] = "meter second-1",
                ["_FillValue"] = new[] { 1e37f },
                ["coordinates"] = Coordinates(point),
            };
            if (standardName is not null)
                attributes["standard_name"] = standardName;
            return attributes;
        }

        if (staggered)
        {
            int vColumns = layout.BadStagger ? l - 1 : l;
            dimensions.Add(new("eta_u", m));
            dimensions.Add(new("xi_u", l - 1));
            dimensions.Add(new("eta_v", m - 1));
            dimensions.Add(new("xi_v", vColumns));
            variables.Add(new("lat_u", FixtureType.Double, ["eta_u", "xi_u"], Positions(m, l - 1, 0, 0.5, true), new() { ["units"] = "degree_north", ["standard_name"] = "latitude" }));
            variables.Add(new("lon_u", FixtureType.Double, ["eta_u", "xi_u"], Positions(m, l - 1, 0, 0.5, false), new() { ["units"] = "degree_east", ["standard_name"] = "longitude" }));
            variables.Add(new("lat_v", FixtureType.Double, ["eta_v", "xi_v"], Positions(m - 1, vColumns, 0.5, 0, true), new() { ["units"] = "degree_north", ["standard_name"] = "latitude" }));
            variables.Add(new("lon_v", FixtureType.Double, ["eta_v", "xi_v"], Positions(m - 1, vColumns, 0.5, 0, false), new() { ["units"] = "degree_east", ["standard_name"] = "longitude" }));
            bool named = layout.Velocity == CurvilinearVelocity.RomsStaggered;
            variables.Add(new("u", FixtureType.Float, Dims("eta_u", "xi_u"),
                Field(m, l - 1, (row, column, t) => Grid(row, column + 0.5, t).U),
                Attributes(named ? "sea_water_x_velocity_at_u_location" : null, "u")));
            variables.Add(new("v", FixtureType.Float, Dims("eta_v", "xi_v"),
                Field(m - 1, vColumns, (row, column, t) => Grid(row + 0.5, column, t).V),
                Attributes(named ? "sea_water_y_velocity_at_v_location" : null, "v")));
        }
        else
        {
            bool eastNorth = layout.Velocity == CurvilinearVelocity.EastNorth;
            var (uName, vName, uStandard, vStandard) = layout.Velocity switch
            {
                CurvilinearVelocity.EastNorth => ("u_eastward", "v_northward", "eastward_sea_water_velocity", "northward_sea_water_velocity"),
                CurvilinearVelocity.GridXy => ("u", "v", "sea_water_x_velocity", "sea_water_y_velocity"),
                _ => ("u", "v", (string?)null, (string?)null),
            };
            variables.Add(new(uName, FixtureType.Float, Dims("eta_rho", "xi_rho"),
                Field(m, l, (row, column, t) => eastNorth ? RhoCurrent(row, column, t).East : Grid(row, column, t).U),
                Attributes(uStandard, "rho")));
            variables.Add(new(vName, FixtureType.Float, Dims("eta_rho", "xi_rho"),
                Field(m, l, (row, column, t) => eastNorth ? RhoCurrent(row, column, t).North : Grid(row, column, t).V),
                Attributes(vStandard, "rho")));
        }

        return new FixtureFile
        {
            Dimensions = dimensions,
            GlobalAttributes = new Dictionary<string, object>
            {
                ["Conventions"] = "CF-1.4",
                ["title"] = "ROMS-style currents (synthetic test data)",
                ["type"] = "ROMS/TOMS history file",
            },
            Variables = variables,
        };
    }

    /// <summary>Writes <see cref="CurvilinearCurrentFile"/> as NetCDF-4.</summary>
    public static string WriteCurvilinearCurrentNetCdf4(string path, CurvilinearLayout? layout = null)
    {
        WriteNetCdf4(path, CurvilinearCurrentFile(layout));
        return path;
    }

    /// <summary>Writes <see cref="CurvilinearCurrentFile"/> as NetCDF-3 classic.</summary>
    public static string WriteCurvilinearCurrentNetCdf3(string path, CurvilinearLayout? layout = null)
    {
        WriteNetCdf3(path, CurvilinearCurrentFile(layout));
        return path;
    }

    /// <summary>The element centres of the mesh fixtures: longitude and latitude.</summary>
    public static (double Latitude, double Longitude)[] MeshElements { get; } =
    [
        (50.05, -1.45), (50.10, -1.30), (50.20, -1.20), (50.30, -1.40), (50.40, -1.10),
    ];

    /// <summary>The mesh element missing (fill values) at every step.</summary>
    public const int DryElement = 3;

    /// <summary>The current at mesh element <paramref name="element"/> and step <paramref name="step"/>, eastward and northward m/s.</summary>
    public static (double East, double North) MeshCurrent(int element, int step) =>
        (0.1 * (element + 1) + 0.05 * step, element % 2 == 0 ? -0.2 : 0.3);

    /// <summary>
    /// An FVCOM-style mesh current file: nodes (<c>lon</c>, <c>lat</c>) and
    /// element centres (<c>lonc</c>, <c>latc</c> along <c>nele</c>), with
    /// <c>u</c> and <c>v</c> (<c>eastward_/northward_sea_water_velocity</c>)
    /// on (time, nele) and, when <paramref name="sigmaLayers"/>, on (time,
    /// siglay, nele) with FVCOM's 2-D <c>siglay</c>. Times are modified Julian
    /// days in a double <c>time</c>, or a float one when
    /// <paramref name="floatTime"/> (as FVCOM writes it), with FVCOM's
    /// <c>Itime</c>, <c>Itime2</c> and <c>Times</c> as
    /// <paramref name="timeVariables"/> asks. Element <see cref="DryElement"/>
    /// is missing.
    /// </summary>
    public static FixtureFile FvcomCurrentFile(
        bool sigmaLayers = false,
        FvcomTimeVariables timeVariables = FvcomTimeVariables.None,
        bool floatTime = false)
    {
        int elements = MeshElements.Length, nodes = elements + 2, steps = PointHours.Length;
        int layers = sigmaLayers ? 2 : 1;
        double mjdRun = (Run - Mjd0).TotalDays;
        double[] Field(bool east)
        {
            var values = new double[steps * layers * elements];
            for (int t = 0; t < steps; t++)
                for (int k = 0; k < layers; k++)
                    for (int e = 0; e < elements; e++)
                    {
                        var (u, v) = MeshCurrent(e, t);
                        values[((t * layers) + k) * elements + e] = e == DryElement ? -999 : east ? u : v;
                    }
            return values;
        }

        string[] dims = sigmaLayers ? ["time", "siglay", "nele"] : ["time", "nele"];
        var dimensions = new List<FixtureDimension> { new("time", steps, Unlimited: true), new("node", nodes), new("nele", elements) };
        var variables = new List<FixtureVariable>
        {
            new("time", floatTime ? FixtureType.Float : FixtureType.Double, ["time"], PointHours.Select(h => mjdRun + h / 24).ToArray(),
                new() { ["units"] = "days since 1858-11-17 00:00:00", ["long_name"] = "time", ["format"] = "modified julian day (MJD)", ["time_zone"] = "UTC" }),
            new("lon", FixtureType.Float, ["node"], Enumerable.Range(0, nodes).Select(n => -1.5 + 0.08 * n).ToArray(),
                new() { ["units"] = "degrees_east", ["standard_name"] = "longitude", ["long_name"] = "nodal longitude" }),
            new("lat", FixtureType.Float, ["node"], Enumerable.Range(0, nodes).Select(n => 50.0 + 0.07 * n).ToArray(),
                new() { ["units"] = "degrees_north", ["standard_name"] = "latitude", ["long_name"] = "nodal latitude" }),
            new("lonc", FixtureType.Float, ["nele"], MeshElements.Select(e => e.Longitude).ToArray(),
                new() { ["units"] = "degrees_east", ["standard_name"] = "longitude", ["long_name"] = "zonal longitude" }),
            new("latc", FixtureType.Float, ["nele"], MeshElements.Select(e => e.Latitude).ToArray(),
                new() { ["units"] = "degrees_north", ["standard_name"] = "latitude", ["long_name"] = "zonal latitude" }),
            new("zeta", FixtureType.Float, ["time", "node"], new double[steps * nodes],
                new() { ["units"] = "meters", ["standard_name"] = "sea_surface_height_above_geoid" }),
        };
        if (timeVariables.HasFlag(FvcomTimeVariables.Integer))
        {
            // FVCOM src/mod_nctools.F ITIME_OBJECT, ITIME2_OBJECT; src/mod_time.F TIME2NCITIME.
            var times = PointHours.Select(h => Run.AddHours(h)).ToArray();
            variables.Add(new("Itime", FixtureType.Int, ["time"], times.Select(t => Math.Floor((t - Mjd0).TotalDays)).ToArray(),
                new() { ["units"] = "days since 1858-11-17 00:00:00", ["format"] = "modified julian day (MJD)", ["time_zone"] = "UTC" }));
            variables.Add(new("Itime2", FixtureType.Int, ["time"], times.Select(t => (double)(long)t.TimeOfDay.TotalMilliseconds).ToArray(),
                new() { ["units"] = "msec since 00:00:00", ["time_zone"] = "UTC" }));
        }

        if (timeVariables.HasFlag(FvcomTimeVariables.Strings))
        {
            // FVCOM src/mod_nctools.F DATETIME_OBJECT.
            dimensions.Add(new("DateStrLen", 26));
            variables.Add(new("Times", FixtureType.Char, ["time", "DateStrLen"],
                CharValues(PointHours.Select(h => Run.AddHours(h).ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff", CultureInfo.InvariantCulture)), 26),
                new() { ["time_zone"] = "UTC" }));
        }

        if (sigmaLayers)
        {
            dimensions.Add(new("siglay", layers));
            variables.Add(new("siglay", FixtureType.Float, ["siglay", "node"], Enumerable.Range(0, layers * nodes).Select(i => -(i / nodes + 0.5) / layers).ToArray(),
                new() { ["standard_name"] = "ocean_sigma/general_coordinate", ["positive"] = "up", ["long_name"] = "Sigma Layers" }));
        }

        variables.Add(new("u", FixtureType.Float, dims, Field(east: true),
            new() { ["units"] = "meters s-1", ["standard_name"] = "eastward_sea_water_velocity", ["_FillValue"] = new[] { -999f } }));
        variables.Add(new("v", FixtureType.Float, dims, Field(east: false),
            new() { ["units"] = "meters s-1", ["standard_name"] = "northward_sea_water_velocity", ["_FillValue"] = new[] { -999f } }));

        return new FixtureFile
        {
            Dimensions = dimensions,
            GlobalAttributes = new Dictionary<string, object>
            {
                ["Conventions"] = "CF-1.0",
                ["title"] = "FVCOM-style currents (synthetic test data)",
                ["source"] = "FVCOM_3.0",
            },
            Variables = variables,
        };
    }

    /// <summary>The FVCOM time variables an <see cref="FvcomCurrentFile"/> carries besides <c>time</c>.</summary>
    [Flags]
    public enum FvcomTimeVariables
    {
        /// <summary>Only <c>time</c>.</summary>
        None = 0,

        /// <summary><c>Itime</c> (whole days since MJD 0) and <c>Itime2</c> (milliseconds into the day).</summary>
        Integer = 1,

        /// <summary><c>Times(time, DateStrLen)</c> strings, <c>YYYY-MM-DDThh:mm:ss.ffffff</c>.</summary>
        Strings = 2,
    }

    /// <summary>The epoch of modified Julian days, 1858-11-17 00:00 UTC.</summary>
    public static readonly DateTime Mjd0 = new(1858, 11, 17, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// Writes <see cref="FvcomCurrentFile"/> as NetCDF-3 classic, as FVCOM
    /// does; its 2-D <c>siglay</c> shares the name of a dimension, which
    /// NetCDF-4 only allows for a coordinate variable.
    /// </summary>
    public static string WriteFvcomCurrentNetCdf3(
        string path,
        bool sigmaLayers = false,
        FvcomTimeVariables timeVariables = FvcomTimeVariables.None,
        bool floatTime = false)
    {
        WriteNetCdf3(path, FvcomCurrentFile(sigmaLayers, timeVariables, floatTime));
        return path;
    }

    /// <summary>Writes <see cref="FvcomCurrentFile"/> as NetCDF-4.</summary>
    public static string WriteFvcomCurrentNetCdf4(
        string path,
        bool sigmaLayers = false,
        FvcomTimeVariables timeVariables = FvcomTimeVariables.None,
        bool floatTime = false)
    {
        WriteNetCdf4(path, FvcomCurrentFile(sigmaLayers, timeVariables, floatTime));
        return path;
    }

    /// <summary>
    /// A UGRID 1.0 mesh current file (NetCDF-3): a <c>mesh</c> variable
    /// (<c>cf_role</c> <c>mesh_topology</c>) naming <c>node_coordinates</c>
    /// and <c>face_coordinates</c>, and <c>us</c> and <c>vs</c>
    /// (<c>surface_eastward_/northward_sea_water_velocity</c>, cm/s) on the
    /// faces with <c>mesh</c> and <c>location</c> attributes. The faces are
    /// <see cref="MeshElements"/> with <see cref="MeshCurrent"/>; none is dry.
    /// </summary>
    public static string WriteUgridCurrentNetCdf3(string path)
    {
        int faces = MeshElements.Length, nodes = faces + 2, steps = PointHours.Length;
        double[] Field(bool east) => Enumerable.Range(0, steps * faces)
            .Select(i => { var (u, v) = MeshCurrent(i % faces, i / faces); return 100 * (east ? u : v); })
            .ToArray();

        WriteNetCdf3(path, new FixtureFile
        {
            Dimensions = [new("time", steps, Unlimited: true), new("nMesh_node", nodes), new("nMesh_face", faces)],
            GlobalAttributes = new Dictionary<string, object> { ["Conventions"] = "CF-1.8 UGRID-1.0", ["title"] = "UGRID currents (synthetic test data)" },
            Variables =
            [
                new("time", FixtureType.Double, ["time"], PointHours, new() { ["units"] = "hours since 2026-10-25 00:00:00", ["standard_name"] = "time" }),
                new("mesh", FixtureType.Int, [], [0], new()
                {
                    ["cf_role"] = "mesh_topology",
                    ["topology_dimension"] = new[] { 2 },
                    ["node_coordinates"] = "mesh_node_lon mesh_node_lat",
                    ["face_coordinates"] = "mesh_face_lon mesh_face_lat",
                }),
                new("mesh_node_lon", FixtureType.Double, ["nMesh_node"], Enumerable.Range(0, nodes).Select(n => -1.5 + 0.08 * n).ToArray(), new() { ["standard_name"] = "longitude", ["units"] = "degrees_east" }),
                new("mesh_node_lat", FixtureType.Double, ["nMesh_node"], Enumerable.Range(0, nodes).Select(n => 50.0 + 0.07 * n).ToArray(), new() { ["standard_name"] = "latitude", ["units"] = "degrees_north" }),
                new("mesh_face_lon", FixtureType.Double, ["nMesh_face"], MeshElements.Select(e => e.Longitude).ToArray(), new() { ["standard_name"] = "longitude", ["units"] = "degrees_east" }),
                new("mesh_face_lat", FixtureType.Double, ["nMesh_face"], MeshElements.Select(e => e.Latitude).ToArray(), new() { ["standard_name"] = "latitude", ["units"] = "degrees_north" }),
                new("us", FixtureType.Float, ["time", "nMesh_face"], Field(east: true),
                    new() { ["standard_name"] = "surface_eastward_sea_water_velocity", ["units"] = "cm s-1", ["mesh"] = "mesh", ["location"] = "face" }),
                new("vs", FixtureType.Float, ["time", "nMesh_face"], Field(east: false),
                    new() { ["standard_name"] = "surface_northward_sea_water_velocity", ["units"] = "cm s-1", ["mesh"] = "mesh", ["location"] = "face" }),
            ],
        });
        return path;
    }

    // -----------------------------------------------------------------
    // File models
    // -----------------------------------------------------------------

    /// <summary>The value type of a fixture variable.</summary>
    public enum FixtureType
    {
        /// <summary>16-bit integer.</summary>
        Short,

        /// <summary>32-bit integer.</summary>
        Int,

        /// <summary>32-bit float.</summary>
        Float,

        /// <summary>64-bit float.</summary>
        Double,

        /// <summary>
        /// Characters (<c>NC_CHAR</c>), one character code per value, the last
        /// dimension the string length. NetCDF-4 writes them as one
        /// variable-length string (<c>NC_STRING</c>) per index of the other
        /// dimensions: PureHDF can't write netCDF-C's one-byte strings
        /// beside other text, so genuine NetCDF-4 <c>NC_CHAR</c> files are in
        /// <c>tests/datasets/NetCDF</c>.
        /// </summary>
        Char,
    }

    /// <summary>The character codes of <paramref name="texts"/>, each padded with NULs to <paramref name="length"/>.</summary>
    public static double[] CharValues(IEnumerable<string> texts, int length) =>
        texts.SelectMany(t => t.PadRight(length, '\0')[..length].Select(c => (double)c)).ToArray();

    /// <summary>A fixture dimension.</summary>
    public sealed record FixtureDimension(string Name, int Length, bool Unlimited = false);

    /// <summary>A fixture variable: its values row-major along <paramref name="Dimensions"/>.</summary>
    public sealed record FixtureVariable(
        string Name,
        FixtureType Type,
        string[] Dimensions,
        double[] Values,
        Dictionary<string, object> Attributes);

    /// <summary>A fixture file.</summary>
    public sealed class FixtureFile
    {
        /// <summary>The dimensions; at most one unlimited, which comes first.</summary>
        public required List<FixtureDimension> Dimensions { get; init; }

        /// <summary>Global attributes: strings, or arrays of float, double, short or int.</summary>
        public required Dictionary<string, object> GlobalAttributes { get; init; }

        /// <summary>The variables.</summary>
        public required List<FixtureVariable> Variables { get; init; }
    }

    /// <summary>The Copernicus-style wave file model.</summary>
    public static FixtureFile WaveFile(Grid grid, bool northToSouth, bool packedHeight, IReadOnlyDictionary<string, object>? globalAttributes = null)
    {
        var lats = northToSouth ? grid.Latitudes.Reverse().ToArray() : grid.Latitudes;
        int rows = grid.Rows, cols = grid.Columns, steps = grid.Steps;
        var missing = MissingNode(grid);
        const double fill = -32767;

        double[] Field(Func<int, int, int, double> value, double scale, double missingValue)
        {
            var data = new double[steps * rows * cols];
            for (int t = 0; t < steps; t++)
            {
                for (int fileRow = 0; fileRow < rows; fileRow++)
                {
                    int row = northToSouth ? rows - 1 - fileRow : fileRow;
                    for (int c = 0; c < cols; c++)
                    {
                        data[(t * rows + fileRow) * cols + c] = (row, c) == missing
                            ? missingValue
                            : scale == 1 ? value(row, c, t) : Math.Round(value(row, c, t) / scale);
                    }
                }
            }

            return data;
        }

        string[] dims = ["time", "latitude", "longitude"];
        var attributes = new Dictionary<string, object>
        {
            ["Conventions"] = "CF-1.6",
            ["title"] = "Global Ocean Waves Analysis and Forecast (synthetic test data)",
            ["institution"] = "Synthetic test centre",
            ["source"] = "MFWAM",
            ["forecast_reference_time"] = "2026-10-25T00:00:00Z",
        };
        foreach (var (key, value) in globalAttributes ?? new Dictionary<string, object>())
            attributes[key] = value;

        return new FixtureFile
        {
            Dimensions = [new("time", steps), new("latitude", rows), new("longitude", cols)],
            GlobalAttributes = attributes,
            Variables =
            [
                new("time", FixtureType.Double, ["time"], grid.Times.Select(t => (t - new DateTime(1950, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalHours).ToArray(),
                    new() { ["units"] = "hours since 1950-01-01", ["standard_name"] = "time", ["axis"] = "T", ["calendar"] = "standard" }),
                new("latitude", FixtureType.Float, ["latitude"], lats,
                    new() { ["units"] = "degrees_north", ["standard_name"] = "latitude", ["axis"] = "Y" }),
                new("longitude", FixtureType.Float, ["longitude"], grid.Longitudes,
                    new() { ["units"] = "degrees_east", ["standard_name"] = "longitude", ["axis"] = "X" }),
                packedHeight
                    ? new("VHM0", FixtureType.Short, dims, Field(WaveHeight, 0.001, fill),
                        new() { ["units"] = "m", ["standard_name"] = "sea_surface_wave_significant_height", ["long_name"] = "Spectral significant wave height (Hm0)", ["_FillValue"] = new short[] { -32767 }, ["scale_factor"] = new[] { 0.001 }, ["add_offset"] = new[] { 0.0 } })
                    : new("VHM0", FixtureType.Float, dims, Field(WaveHeight, 1, fill),
                        new() { ["units"] = "m", ["standard_name"] = "sea_surface_wave_significant_height", ["_FillValue"] = new[] { -32767f } }),
                new("VMDR", FixtureType.Float, dims, Field(WaveDirection, 1, fill),
                    new() { ["units"] = "degree", ["standard_name"] = "sea_surface_wave_from_direction", ["long_name"] = "Mean wave direction from (Mdir)", ["_FillValue"] = new[] { -32767f } }),
                new("VTPK", FixtureType.Float, dims, Field(WavePeriod, 1, fill),
                    new() { ["units"] = "s", ["standard_name"] = "sea_surface_wave_period_at_variance_spectral_density_maximum", ["long_name"] = "Wave period at spectral peak / peak period (Tp)", ["_FillValue"] = new[] { -32767f } }),
            ],
        };
    }

    /// <summary>The 10 m wind file model.</summary>
    public static FixtureFile WindFile(Grid grid)
    {
        int rows = grid.Rows, cols = grid.Columns, steps = grid.Steps;
        var u = new double[steps * rows * cols];
        var v = new double[steps * rows * cols];
        for (int t = 0; t < steps; t++)
        {
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    var (knots, from) = Wind(r, c, t, cols);
                    double speed = knots * 1852.0 / 3600.0;
                    double radians = from * Math.PI / 180;
                    int i = (t * rows + r) * cols + c;
                    u[i] = -speed * Math.Sin(radians);
                    v[i] = -speed * Math.Cos(radians);
                }
            }
        }

        string[] dims = ["time", "height", "latitude", "longitude"];
        return new FixtureFile
        {
            Dimensions = [new("time", steps), new("height", 1), new("latitude", rows), new("longitude", cols)],
            GlobalAttributes = new Dictionary<string, object>
            {
                ["Conventions"] = "CF-1.8",
                ["title"] = "10 m wind (synthetic test data)",
                ["source"] = "Synthetic wind model",
            },
            Variables =
            [
                new("time", FixtureType.Int, ["time"], grid.Times.Select(t => (t - Run).TotalHours).ToArray(),
                    new() { ["units"] = "hours since 2026-10-25 00:00:00", ["standard_name"] = "time" }),
                new("height", FixtureType.Float, ["height"], [10.0],
                    new() { ["units"] = "m", ["standard_name"] = "height", ["positive"] = "up", ["axis"] = "Z" }),
                new("latitude", FixtureType.Double, ["latitude"], grid.Latitudes,
                    new() { ["units"] = "degrees_north", ["standard_name"] = "latitude" }),
                new("longitude", FixtureType.Double, ["longitude"], grid.Longitudes,
                    new() { ["units"] = "degrees_east", ["standard_name"] = "longitude" }),
                new("u10", FixtureType.Float, dims, u, new() { ["units"] = "m s-1", ["standard_name"] = "eastward_wind" }),
                new("v10", FixtureType.Float, dims, v, new() { ["units"] = "m s-1", ["standard_name"] = "northward_wind" }),
            ],
        };
    }

    // -----------------------------------------------------------------
    // NetCDF-4 writer (PureHDF)
    // -----------------------------------------------------------------

    /// <summary>
    /// Writes <paramref name="model"/> as NetCDF-4: each dimension a dimension
    /// scale (its coordinate variable, or an empty pure dimension), each
    /// multi-dimensional variable chunked one slice of its first dimension a
    /// chunk, with shuffle and deflate.
    /// </summary>
    public static void WriteNetCdf4(string path, FixtureFile model, bool dimensionList = true, IReadOnlyList<H5Filter>? filters = null)
    {
        var file = new H5File();
        foreach (var (key, value) in model.GlobalAttributes)
            file.Attributes[key] = AttributeValue(value);

        var scales = new Dictionary<string, H5Dataset>(StringComparer.Ordinal);
        foreach (var dimension in model.Dimensions)
        {
            var coordinate = model.Variables.FirstOrDefault(v => v.Name == dimension.Name && v.Dimensions is [var only] && only == dimension.Name);
            H5Dataset dataset;
            if (coordinate is not null)
            {
                dataset = new H5Dataset(TypedArray(coordinate.Type, coordinate.Values, [dimension.Length]));
                foreach (var (key, value) in coordinate.Attributes)
                    dataset.Attributes[key] = AttributeValue(value);
                dataset.Attributes["NAME"] = dimension.Name;
            }
            else
            {
                dataset = new H5Dataset(new float[dimension.Length]);
                dataset.Attributes["NAME"] = $"This is a netCDF dimension but not a netCDF variable. {dimension.Length,10}";
            }

            dataset.Attributes["CLASS"] = "DIMENSION_SCALE";
            scales[dimension.Name] = dataset;
            file[dimension.Name] = dataset;
        }

        foreach (var variable in model.Variables)
        {
            if (scales.ContainsKey(variable.Name))
                continue;

            var lengths = variable.Dimensions.Select(d => model.Dimensions.Single(x => x.Name == d).Length).ToArray();
            var variableDimensions = variable.Dimensions;
            H5Dataset dataset;
            if (variable.Type == FixtureType.Char)
            {
                // One variable-length string per row of the last dimension.
                int length = lengths[^1];
                var texts = Enumerable.Range(0, variable.Values.Length / length)
                    .Select(i => new string(variable.Values.AsSpan(i * length, length).ToArray().Select(c => (char)c).ToArray()).TrimEnd('\0'))
                    .ToArray();
                dataset = new H5Dataset(texts);
                variableDimensions = variable.Dimensions[..^1];
            }
            else if (lengths.Length >= 2)
            {
                var chunks = lengths.Select((l, i) => i == 0 ? 1u : (uint)l).ToArray();
                dataset = new H5Dataset(
                    TypedArray(variable.Type, variable.Values, lengths),
                    chunks: chunks,
                    datasetCreation: new H5DatasetCreation(Filters: filters?.ToList() ?? [ShuffleFilter.Id, DeflateFilter.Id]));
            }
            else
            {
                dataset = new H5Dataset(TypedArray(variable.Type, variable.Values, lengths));
            }

            foreach (var (key, value) in variable.Attributes)
                dataset.Attributes[key] = AttributeValue(value);
            if (dimensionList && variableDimensions.Length > 0)
            {
                dataset.Attributes["DIMENSION_LIST"] = variableDimensions
                    .Select(d => new H5ObjectReference[] { scales[d] })
                    .ToArray();
            }

            file[variable.Name] = dataset;
        }

        file.Write(path);
    }

    private static object AttributeValue(object value) => value switch
    {
        // A one-element array is written as a scalar, as the NetCDF library does.
        float[] { Length: 1 } a => a[0],
        double[] { Length: 1 } a => a[0],
        short[] { Length: 1 } a => a[0],
        int[] { Length: 1 } a => a[0],
        _ => value,
    };

    private static Array TypedArray(FixtureType type, double[] values, int[] lengths)
    {
        var elementType = type switch
        {
            FixtureType.Short => typeof(short),
            FixtureType.Int => typeof(int),
            FixtureType.Float => typeof(float),
            _ => typeof(double),
        };

        var array = Array.CreateInstance(elementType, lengths.Length == 0 ? [1] : lengths);
        var flat = type switch
        {
            FixtureType.Short => (Array)values.Select(v => (short)v).ToArray(),
            FixtureType.Int => values.Select(v => (int)v).ToArray(),
            FixtureType.Float => values.Select(v => (float)v).ToArray(),
            _ => values.ToArray(),
        };

        Buffer.BlockCopy(flat, 0, array, 0, Buffer.ByteLength(flat));
        return array;
    }

    // -----------------------------------------------------------------
    // NetCDF-3 writer (Unidata classic format specification)
    // -----------------------------------------------------------------

    /// <summary>
    /// Writes <paramref name="model"/> as NetCDF-3 classic (<c>CDF\x01</c>) or
    /// 64-bit offset (<c>CDF\x02</c>): the header, then the fixed-size
    /// variables, then the records, each record holding one slab of every
    /// record variable (padded to 4 bytes unless there's only one).
    /// </summary>
    public static void WriteNetCdf3(string path, FixtureFile model, bool offset64 = false)
    {
        var record = model.Dimensions.FirstOrDefault(d => d.Unlimited);
        int numRecords = record?.Length ?? 0;
        bool IsRecord(FixtureVariable v) => record is not null && v.Dimensions.Length > 0 && v.Dimensions[0] == record.Name;
        int Length(string d) => model.Dimensions.Single(x => x.Name == d).Length;

        long SlabBytes(FixtureVariable v)
        {
            long elements = 1;
            foreach (var d in v.Dimensions.Skip(IsRecord(v) ? 1 : 0))
                elements *= Length(d);
            return elements * Size(v.Type);
        }

        var recordVariables = model.Variables.Where(IsRecord).ToList();
        long Pad(long n) => (n + 3) & ~3L;

        // Pass 1 sizes the header with placeholder offsets; pass 2 writes it.
        var begins = new Dictionary<string, long>();
        byte[] header = Header(model, begins, offset64, numRecords, IsRecord, SlabBytes);
        long offset = header.Length;
        foreach (var v in model.Variables.Where(v => !IsRecord(v)))
        {
            begins[v.Name] = offset;
            offset += Pad(SlabBytes(v));
        }

        foreach (var v in recordVariables)
        {
            begins[v.Name] = offset;
            offset += recordVariables.Count == 1 ? SlabBytes(v) : Pad(SlabBytes(v));
        }

        header = Header(model, begins, offset64, numRecords, IsRecord, SlabBytes);

        using var stream = File.Create(path);
        stream.Write(header);
        foreach (var v in model.Variables.Where(v => !IsRecord(v)))
        {
            var bytes = Encode(v.Type, v.Values);
            stream.Write(bytes);
            stream.Write(new byte[Pad(bytes.Length) - bytes.Length]);
        }

        for (int r = 0; r < numRecords; r++)
        {
            foreach (var v in recordVariables)
            {
                int perRecord = (int)(SlabBytes(v) / Size(v.Type));
                var bytes = Encode(v.Type, v.Values.AsSpan(r * perRecord, perRecord).ToArray());
                stream.Write(bytes);
                if (recordVariables.Count > 1)
                    stream.Write(new byte[Pad(bytes.Length) - bytes.Length]);
            }
        }

    }

    private static byte[] Header(
        FixtureFile model,
        Dictionary<string, long> begins,
        bool offset64,
        int numRecords,
        Func<FixtureVariable, bool> isRecord,
        Func<FixtureVariable, long> slabBytes)
    {
        var buffer = new MemoryStream();
        void Int(int value)
        {
            Span<byte> b = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(b, value);
            buffer.Write(b);
        }

        void Long(long value)
        {
            Span<byte> b = stackalloc byte[8];
            BinaryPrimitives.WriteInt64BigEndian(b, value);
            buffer.Write(b);
        }

        void Name(string name)
        {
            var bytes = Encoding.UTF8.GetBytes(name);
            Int(bytes.Length);
            buffer.Write(bytes);
            buffer.Write(new byte[((bytes.Length + 3) & ~3) - bytes.Length]);
        }

        void Attributes(Dictionary<string, object> attributes)
        {
            if (attributes.Count == 0)
            {
                Int(0);
                Int(0);
                return;
            }

            Int(0x0C);
            Int(attributes.Count);
            foreach (var (key, value) in attributes)
            {
                Name(key);
                byte[] bytes;
                int count;
                switch (value)
                {
                    case string text:
                        Int(2);
                        bytes = Encoding.UTF8.GetBytes(text);
                        count = bytes.Length;
                        break;
                    case short[] shorts:
                        Int(3);
                        bytes = Encode(FixtureType.Short, shorts.Select(s => (double)s).ToArray());
                        count = shorts.Length;
                        break;
                    case int[] ints:
                        Int(4);
                        bytes = Encode(FixtureType.Int, ints.Select(s => (double)s).ToArray());
                        count = ints.Length;
                        break;
                    case float[] floats:
                        Int(5);
                        bytes = Encode(FixtureType.Float, floats.Select(s => (double)s).ToArray());
                        count = floats.Length;
                        break;
                    case double[] doubles:
                        Int(6);
                        bytes = Encode(FixtureType.Double, doubles);
                        count = doubles.Length;
                        break;
                    default:
                        throw new ArgumentException($"Unsupported attribute value {value.GetType().Name}.");
                }

                Int(count);
                buffer.Write(bytes);
                buffer.Write(new byte[((bytes.Length + 3) & ~3) - bytes.Length]);
            }
        }

        buffer.Write("CDF"u8);
        buffer.WriteByte(offset64 ? (byte)2 : (byte)1);
        Int(numRecords);

        Int(0x0A);
        Int(model.Dimensions.Count);
        foreach (var d in model.Dimensions)
        {
            Name(d.Name);
            Int(d.Unlimited ? 0 : d.Length);
        }

        Attributes(model.GlobalAttributes);

        Int(0x0B);
        Int(model.Variables.Count);
        foreach (var v in model.Variables)
        {
            Name(v.Name);
            Int(v.Dimensions.Length);
            foreach (var d in v.Dimensions)
                Int(model.Dimensions.FindIndex(x => x.Name == d));
            Attributes(v.Attributes);
            Int(v.Type switch { FixtureType.Char => 2, FixtureType.Short => 3, FixtureType.Int => 4, FixtureType.Float => 5, _ => 6 });
            Int((int)((slabBytes(v) + 3) & ~3L));
            long begin = begins.GetValueOrDefault(v.Name);
            if (offset64)
                Long(begin);
            else
                Int((int)begin);
        }

        return buffer.ToArray();
    }

    private static int Size(FixtureType type) => type switch
    {
        FixtureType.Char => 1,
        FixtureType.Short => 2,
        FixtureType.Int or FixtureType.Float => 4,
        _ => 8,
    };

    private static byte[] Encode(FixtureType type, double[] values)
    {
        int size = Size(type);
        var bytes = new byte[values.Length * size];
        for (int i = 0; i < values.Length; i++)
        {
            var span = bytes.AsSpan(i * size, size);
            switch (type)
            {
                case FixtureType.Char: span[0] = (byte)values[i]; break;
                case FixtureType.Short: BinaryPrimitives.WriteInt16BigEndian(span, (short)values[i]); break;
                case FixtureType.Int: BinaryPrimitives.WriteInt32BigEndian(span, (int)values[i]); break;
                case FixtureType.Float: BinaryPrimitives.WriteSingleBigEndian(span, (float)values[i]); break;
                default: BinaryPrimitives.WriteDoubleBigEndian(span, values[i]); break;
            }
        }

        return bytes;
    }
}
