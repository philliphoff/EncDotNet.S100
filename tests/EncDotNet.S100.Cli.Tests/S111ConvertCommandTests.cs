using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.Datasets.Pipelines.Conversion;
using EncDotNet.S100.Datasets.S111;
using EncDotNet.S100.Datasets.S111.Validation;
using EncDotNet.S100.Datasets.S111.Writing;
using EncDotNet.S100.Hdf5.PureHdf;
using static EncDotNet.S100.TestSupport.NetCdfFixtures;

namespace EncDotNet.S100.Cli.Tests;

/// <summary>
/// <c>s100 s111 convert</c> (#1845): NetCDF surface current grids written as
/// S-111 regular-grid datasets and read back.
/// </summary>
[Collection(ConsoleCollection.Name)]
public sealed class S111ConvertCommandTests : IDisposable
{
    private const double MetresPerSecondToKnots = 3600.0 / 1852.0;

    private readonly string _directory = Directory.CreateTempSubdirectory("s100-s111-convert-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private string PathFor(string name) => Path.Combine(_directory, name);

    private static DateTime Start => CurrentGrid.Times[0];

    private static double Knots(int row, int column, int step, int depthIndex = 0)
    {
        var (u, v) = CurrentVelocity(row, column, step, depthIndex);
        return Math.Sqrt(u * u + v * v) * MetresPerSecondToKnots;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Converts_a_NetCdf_grid_that_reads_back_and_passes_the_S111_rules(bool netCdf3)
    {
        var layout = new CurrentLayout
        {
            Levels = CurrentLevels.DepthDown,
            GlobalAttributes = netCdf3 ? [] : new() { ["forecast_reference_time"] = "2026-10-24T18:00:00Z" },
        };
        var input = netCdf3 ? WriteCurrentFileNetCdf3(PathFor("uv3.nc"), layout) : WriteCurrentFileNetCdf4(PathFor("uv.nc"), layout);
        var output = PathFor("out/111ZZ00UV.h5");

        var (exit, stdout, stderr) = Run(["s111", "convert", input, "-o", output]);

        Assert.Equal(0, exit);
        Assert.Equal(string.Empty, stdout);
        Assert.Contains("7 time step(s) of 'uo' and 'vo' on a 4 × 6 grid", stderr);
        Assert.Contains("uo in m s-1, eastward_sea_water_velocity", stderr);
        Assert.Contains("directions in degrees true, toward which the current flows", stderr);
        Assert.Contains("Level 0 m below the sea surface (the shallowest of 3 levels)", stderr);
        Assert.Contains("Not for navigation", stderr);
        Assert.Contains(netCdf3 ? "(now: the file has no" : "(the file's forecast_reference_time)", stderr);

        var dataset = Read(output);
        Assert.Equal(2, dataset.DataCodingFormat);
        Assert.Equal(5, dataset.DataDynamicity);
        Assert.Equal(1, dataset.DepthTypeIndex);
        Assert.Equal(0f, dataset.SurfaceCurrentDepth);
        Assert.Equal(48, dataset.VerticalDatum);
        Assert.StartsWith(NetCdfCurrentConverter.MethodPrefix, dataset.MethodCurrentsProduct);
        Assert.Contains("not for navigation", dataset.MethodCurrentsProduct);
        Assert.Contains("(EncDotNet.S100 s100 s111 convert)", dataset.MethodCurrentsProduct);
        if (!netCdf3)
        {
            Assert.Equal("20261024", dataset.IssueDate);
            Assert.Equal("180000Z", dataset.IssueTime);
        }

        Assert.Equal(CurrentGrid.Times, dataset.Coverages.Select(c => c.TimePoint));
        Assert.Equal(Knots(2, 3, 4), dataset.Coverages[4].Values[2 * 6 + 3].Speed, 0.0051);
        Assert.Equal(Current(2, 3).ToDirection, dataset.Coverages[4].Values[2 * 6 + 3].Direction, 0.051);
        Assert.Equal(S111GriddedWriter.FillValue, dataset.Coverages[4].Values[^1].Speed);

        var report = S111SurfaceCurrentRules.Default.Run(dataset);
        Assert.True(report.IsValid);
        Assert.Empty(report.Findings);
    }

    [Fact]
    public void Bbox_from_to_step_depth_and_issue_cut_the_grid_and_times()
    {
        var input = WriteCurrentFileNetCdf4(PathFor("z.nc"), new CurrentLayout { Levels = CurrentLevels.DepthDown });
        var output = PathFor("cut.h5");

        var (exit, _, stderr) = Run([
            "s111", "convert", input, "-o", output, "--depth", "5",
            "--bbox", "-1.35,50.05,-1.05,50.25",
            "--from", "2026-10-25T01:00", "--to", "2026-10-25T05:00Z", "--step", "2h",
            "--data-dynamicity", "4", "--issue", "2026-10-25T00:30Z"]);

        Assert.Equal(0, exit);
        Assert.Contains("(--issue)", stderr);
        Assert.Contains("Level 5 m below the sea surface (--depth of 3 levels), written as surfaceCurrentDepth -5", stderr);
        var dataset = Read(output);
        Assert.Equal(4, dataset.DataDynamicity);
        Assert.Equal(-5f, dataset.SurfaceCurrentDepth);
        Assert.Equal("003000Z", dataset.IssueTime);
        Assert.Equal([Start.AddHours(1), Start.AddHours(3), Start.AddHours(5)], dataset.Coverages.Select(c => c.TimePoint));
        var first = dataset.Coverages[0];
        Assert.Equal(50.1, first.OriginLatitude, 5);
        Assert.Equal(-1.3, first.OriginLongitude, 5);
        Assert.Equal(2, first.NumPointsLatitudinal);
        Assert.Equal(3, first.NumPointsLongitudinal);
        Assert.Equal(Knots(1, 2, 3, depthIndex: 1), dataset.Coverages[1].Values[0].Speed, 0.0051);
        Assert.Empty(S111SurfaceCurrentRules.Default.Run(dataset).Findings);
    }

    [Fact]
    public void Variables_are_read_by_name()
    {
        var input = WriteCurrentFileNetCdf4(PathFor("hycom.nc"), new CurrentLayout
        {
            FirstName = "water_u",
            SecondName = "water_v",
            FirstStandardName = null,
            SecondStandardName = null,
            Units = "cm/s",
            PerMetreSecond = 100,
        });

        var noName = Run(["s111", "convert", input, "-o", PathFor("x.h5"), "--depth", "0"]);
        var named = Run(["s111", "convert", input, "-o", PathFor("uv.h5"), "--depth", "0", "--u-variable", "water_u", "--v-variable", "water_v"]);

        Assert.Equal(2, noName.Exit);
        Assert.Contains("name the variables to read", noName.Stderr);
        Assert.Equal(0, named.Exit);
        Assert.Equal(Knots(1, 1, 2), Read(PathFor("uv.h5")).Coverages[2].Values[1 * 6 + 1].Speed, 0.0051);
    }

    [Fact]
    public void Speed_and_direction_variables_are_read_by_name()
    {
        var input = WriteCurrentFileNetCdf4(PathFor("sd.nc"), new CurrentLayout
        {
            SpeedAndDirection = true,
            FirstName = "spd",
            SecondName = "dir",
            FirstStandardName = "sea_water_speed",
            SecondStandardName = "sea_water_velocity_from_direction",
        });

        var (exit, _, stderr) = Run(["s111", "convert", input, "-o", PathFor("sd.h5"), "--depth", "0", "--speed-variable", "spd", "--direction-variable", "dir"]);

        Assert.Equal(0, exit);
        Assert.Contains("'spd' and 'dir'", stderr);
        Assert.Equal((Current(1, 1).ToDirection + 180) % 360, Read(PathFor("sd.h5")).Coverages[0].Values[1 * 6 + 1].Direction, 0.051);
    }

    [Fact]
    public void HF_radar_surface_currents_need_no_depth()
    {
        var input = WriteCurrentNetCdf4(PathFor("hfr.nc"), hfRadar: true);

        var (exit, _, stderr) = Run(["s111", "convert", input, "-o", PathFor("hfr.h5"), "--data-dynamicity", "1"]);

        Assert.Equal(0, exit);
        Assert.Contains("Level 0 m below the sea surface (the file's only level)", stderr);
        Assert.Equal(1, Read(PathFor("hfr.h5")).DataDynamicity);
    }

    [Fact]
    public void An_unknown_depth_is_refused_with_a_hint_to_use_depth()
    {
        var input = WriteCurrentFileNetCdf4(PathFor("uv.nc"));

        var (exit, _, stderr) = Run(["s111", "convert", input, "-o", PathFor("x.h5")]);
        var (depthExit, _, _) = Run(["s111", "convert", input, "-o", PathFor("y.h5"), "--depth", "1.5"]);

        Assert.Equal(2, exit);
        Assert.EndsWith("give the depth in metres below the sea surface with --depth.\n", stderr);
        Assert.False(File.Exists(PathFor("x.h5")));
        Assert.Equal(0, depthExit);
        Assert.Equal(-1.5f, Read(PathFor("y.h5")).SurfaceCurrentDepth);
    }

    [Fact]
    public void A_depth_between_levels_is_refused()
    {
        var input = WriteCurrentFileNetCdf4(PathFor("z.nc"), new CurrentLayout { Levels = CurrentLevels.DepthDown });

        var (exit, _, stderr) = Run(["s111", "convert", input, "-o", PathFor("x.h5"), "--depth", "7"]);

        Assert.Equal(2, exit);
        Assert.Contains("0, 5, 10 m", stderr);
    }

    [Fact]
    public void Conversion_errors_name_the_commands_options()
    {
        var input = WriteCurrentFileNetCdf4(PathFor("uv.nc"));
        var uneven = WriteCurrentFileNetCdf4(PathFor("uneven.nc"), new CurrentLayout { Hours = [0, 1, 2, 4, 6] });

        var step = Run(["s111", "convert", input, "-o", PathFor("x.h5"), "--depth", "0", "--step", "90m"]);
        var steps = Run(["s111", "convert", uneven, "-o", PathFor("x.h5"), "--depth", "0"]);
        var bbox = Run(["s111", "convert", input, "-o", PathFor("x.h5"), "--depth", "0", "--bbox", "10,10,11,11"]);
        var times = Run(["s111", "convert", input, "-o", PathFor("x.h5"), "--depth", "0", "--from", "2027-01-01"]);

        Assert.Equal(2, step.Exit);
        Assert.Contains("--step must be a multiple of the file's time step", step.Stderr);
        Assert.Equal(
            "Error: The time steps are uneven: 60 min from 2026-10-25T00:00:00Z but 120 min from 2026-10-25T02:00:00Z. S-111 needs a uniform step; pick an even subset with --step (for example --step 120m) or a shorter --from/--to range.\n",
            steps.Stderr);
        Assert.StartsWith("Error: --bbox 10,10,11,11 holds no grid node;", bbox.Stderr);
        Assert.Equal(2, times.Exit);
        Assert.Contains("the file runs from 2026-10-25T00:00:00Z", times.Stderr);
    }

    [Theory]
    [InlineData("staggered")]
    [InlineData("no-angle")]
    [InlineData("s-levels")]
    [InlineData("siglay")]
    [InlineData("sigma")]
    public void Unsupported_grids_and_levels_exit_4(string kind)
    {
        var input = kind switch
        {
            "staggered" => WriteCurvilinearCurrentNetCdf4(PathFor("roms.nc"), new CurvilinearLayout { BadStagger = true }),
            "no-angle" => WriteCurvilinearCurrentNetCdf4(PathFor("roms.nc"), new CurvilinearLayout { Velocity = CurvilinearVelocity.GridXy, WithAngle = false }),
            "s-levels" => WriteCurvilinearCurrentNetCdf4(PathFor("roms.nc"), new CurvilinearLayout { Levels = CurvilinearLevels.SRho }),
            "siglay" => WriteFvcomCurrentNetCdf3(PathFor("fvcom.nc"), sigmaLayers: true),
            _ => WriteCurrentFileNetCdf4(PathFor("sigma.nc"), new CurrentLayout { Levels = CurrentLevels.Sigma }),
        };

        var (exit, _, stderr) = Run(["s111", "convert", input, "-o", PathFor("x.h5")]);

        Assert.Equal(4, exit);
        Assert.StartsWith("Not supported:", stderr);
    }

    [Fact]
    public void A_ROMS_grid_is_written_at_its_own_points_in_data_coding_format_3()
    {
        var input = WriteCurvilinearCurrentNetCdf4(PathFor("roms.nc"));
        var output = PathFor("roms.h5");

        var (exit, stdout, stderr) = Run(["s111", "convert", input, "-o", output, "--depth", "0"]);

        Assert.Equal(0, exit);
        Assert.Equal(string.Empty, stdout);
        Assert.Contains("3 time step(s) of 'u' and 'v' at 11 points", stderr);
        Assert.Contains(
            "Data coding format 3 (ungeorectified grid): the file's currents are on a curvilinear grid (2-D lat_rho, lon_rho), written at the model's own points without interpolation; " +
            "u and v averaged from their staggered points to the rho points, turned from the grid's axes to east and north by the grid angle.",
            stderr);
        var dataset = ReadPoints(output);
        Assert.Equal(3, dataset.DataCodingFormat);
        Assert.Equal(11, dataset.Stations.Count);
        Assert.Equal(0f, dataset.SurfaceCurrentDepth);
        Assert.Contains("not interpolated", dataset.MethodCurrentsProduct);
    }

    [Fact]
    public void A_regular_grid_says_it_is_written_in_data_coding_format_2()
    {
        var (exit, _, stderr) = Run(["s111", "convert", WriteCurrentFileNetCdf4(PathFor("uv.nc")), "-o", PathFor("uv.h5"), "--depth", "0"]);

        Assert.Equal(0, exit);
        Assert.Contains("Data coding format 2 (regular grid): the file's grid is a regular latitude/longitude grid", stderr);
    }

    [Fact]
    public void A_UGRID_mesh_is_cropped_to_the_points_in_the_bbox()
    {
        var input = WriteUgridCurrentNetCdf3(PathFor("ugrid.nc"));
        var output = PathFor("ugrid.h5");

        var (exit, _, stderr) = Run(["s111", "convert", input, "-o", output, "--bbox", "-1.5,50.0,-1.2,50.2"]);

        Assert.Equal(0, exit);
        Assert.Contains("at 3 points", stderr);
        Assert.Contains("an unstructured mesh (mesh_face_lat, mesh_face_lon along one dimension)", stderr);
        Assert.Equal(3, ReadPoints(output).Stations.Count);
    }

    [Fact]
    public void FVCOM_Itime_and_Itime2_give_exact_even_time_steps()
    {
        // FVCOM's float32 modified Julian days drift by minutes; its integer
        // Itime and Itime2 are exact.
        var input = WriteFvcomCurrentNetCdf3(PathFor("fvcom.nc"), timeVariables: FvcomTimeVariables.Integer, floatTime: true);
        var output = PathFor("fvcom.h5");

        var (exit, _, stderr) = Run(["s111", "convert", input, "-o", output, "--depth", "0"]);

        Assert.True(exit == 0, stderr);
        var station = ReadPoints(output).Stations[0];
        Assert.Equal(EncDotNet.S100.TestSupport.NetCdfFixtures.Run, station.StartTime);
        Assert.Equal(EncDotNet.S100.TestSupport.NetCdfFixtures.Run.AddHours(2), station.EndTime);
        Assert.Equal(TimeSpan.FromHours(1), station.TimeRecordInterval);

        var (floatExit, _, floatError) = Run(["s111", "convert", WriteFvcomCurrentNetCdf3(PathFor("float.nc"), floatTime: true), "-o", PathFor("float.h5"), "--depth", "0"]);
        Assert.NotEqual(0, floatExit);
        Assert.Contains("--step", floatError);
    }

    [Fact]
    public void A_bbox_with_no_point_exits_2()
    {
        var input = WriteUgridCurrentNetCdf3(PathFor("ugrid.nc"));
        var output = PathFor("x.h5");

        var (exit, _, stderr) = Run(["s111", "convert", input, "-o", output, "--bbox", "2,51,3,52"]);

        Assert.Equal(2, exit);
        Assert.StartsWith("Error: --bbox 2,51,3,52 holds no point; the file's 5 points span", stderr);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void Curvilinear_velocity_of_unknown_direction_exits_2()
    {
        var input = WriteCurvilinearCurrentNetCdf4(PathFor("roms.nc"), new CurvilinearLayout { Velocity = CurvilinearVelocity.Unnamed });

        var (exit, _, stderr) = Run(["s111", "convert", input, "-o", PathFor("x.h5"), "--u-variable", "u", "--v-variable", "v", "--depth", "0"]);

        Assert.Equal(2, exit);
        Assert.Contains("sea_water_x_velocity", stderr);
    }

    [Fact]
    public void A_file_that_isnt_NetCdf_is_refused()
    {
        var input = PathFor("not.nc");
        File.WriteAllText(input, "not netcdf");

        var (exit, _, stderr) = Run(["s111", "convert", input, "-o", PathFor("x.h5")]);

        Assert.Equal(2, exit);
        Assert.Contains("isn't a NetCDF file", stderr);
    }

    [Theory]
    [InlineData("--data-dynamicity", "0")]
    [InlineData("--data-dynamicity", "11")]
    [InlineData("--u-variable", "uo")]
    [InlineData("--speed-variable", "s")]
    [InlineData("--u-variable", "uo", "--v-variable", "vo", "--speed-variable", "s", "--direction-variable", "d")]
    [InlineData("--depth", "NaN")]
    [InlineData("--bbox", "1,2,3")]
    [InlineData("--bbox", "3,2,1,4")]
    [InlineData("--from", "tomorrow")]
    [InlineData("--from", "2026-10-26", "--to", "2026-10-25")]
    [InlineData("--step", "soon")]
    [InlineData("--step", "19h")]
    [InlineData("--issue", "later")]
    public void Bad_options_are_refused(params string[] options)
    {
        var input = WriteCurrentFileNetCdf4(PathFor("uv.nc"));
        var output = PathFor("x.h5");

        var (exit, _, _) = Run(["s111", "convert", input, "-o", output, "--depth", "0", .. options]);

        Assert.NotEqual(0, exit);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void Output_and_input_are_required()
    {
        var input = WriteCurrentFileNetCdf4(PathFor("uv.nc"));

        Assert.NotEqual(0, Run(["s111", "convert", input, "--depth", "0"]).Exit);
        Assert.NotEqual(0, Run(["s111", "convert", PathFor("missing.nc"), "-o", PathFor("x.h5")]).Exit);
    }

    private static S111Dataset Read(string path)
    {
        using var file = PureHdfFile.Open(path);
        var dataset = S111DatasetReader.Read(file);
        _ = dataset.Coverages.Select(coverage => coverage.Values).ToList();
        return dataset;
    }

    private static S111StationSeriesDataset ReadPoints(string path)
    {
        using var file = PureHdfFile.Open(path);
        return Assert.IsType<S111DatasetData.StationSeries>(S111DatasetReader.ReadAny(file)).Dataset;
    }

    private static (int Exit, string Stdout, string Stderr) Run(string[] args)
    {
        var originalOut = Console.Out;
        var originalError = Console.Error;
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        Console.SetOut(stdout);
        Console.SetError(stderr);
        try
        {
            var exit = CliApp.Build().Run(args);
            return (exit, stdout.ToString().ReplaceLineEndings("\n"), stderr.ToString().ReplaceLineEndings("\n"));
        }
        finally
        {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }
    }
}
