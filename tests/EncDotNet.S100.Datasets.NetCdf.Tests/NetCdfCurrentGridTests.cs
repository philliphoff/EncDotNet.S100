using EncDotNet.S100.Pipelines.Coverage;
using static EncDotNet.S100.TestSupport.NetCdfFixtures;

namespace EncDotNet.S100.Datasets.NetCdf.Tests;

/// <summary>Surface currents read from NetCDF-CF model files (issue #1845).</summary>
public sealed class NetCdfCurrentGridTests : IDisposable
{
    private const double MetresPerSecondToKnots = 3600.0 / 1852.0;

    private readonly string _dir = Directory.CreateTempSubdirectory("netcdf-uv-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string PathFor(string name) => Path.Combine(_dir, name);

    private static Grid G => CurrentGrid;

    private static int Node(int row, int column) => row * G.Columns + column;

    private static double Knots(int row, int column, int step, int depthIndex = 0)
    {
        var (u, v) = CurrentVelocity(row, column, step, depthIndex);
        return Math.Sqrt(u * u + v * v) * MetresPerSecondToKnots;
    }

    [Fact]
    public void Eastward_and_northward_velocity_read_as_speed_in_knots_and_direction_toward()
    {
        using var grid = NetCdfCurrentGrid.Open(WriteCurrentFileNetCdf4(PathFor("uv.nc")));

        Assert.Equal(NetCdfFormat.NetCdf4, grid.Format);
        Assert.Equal(NetCdfCurrentComponents.Velocity, grid.Components);
        Assert.Equal(["uo", "vo"], grid.VariableNames);
        Assert.Equal(["eastward_sea_water_velocity", "northward_sea_water_velocity"], grid.StandardNames);
        Assert.Equal(["m s-1", "m s-1"], grid.Units);
        Assert.Equal(G.Times, grid.Times);
        Assert.Equal(4, grid.Grid.NumRows);
        Assert.Equal(6, grid.Grid.NumColumns);
        Assert.Equal(1, grid.LevelCount);
        Assert.Null(grid.Depth);

        var step = grid.ReadCurrents(3, Ct);
        Assert.Equal(Knots(2, 4, 3), step.Speeds[Node(2, 4)], 4);
        Assert.Equal(Current(2, 4).ToDirection, step.Directions[Node(2, 4)], 3);
        Assert.True(float.IsNaN(step.Speeds[^1]), "The _FillValue node is missing.");
        Assert.True(float.IsNaN(step.Directions[^1]));
    }

    [Theory]
    [InlineData(1.0, 1.0, 45.0)]
    [InlineData(1.0, -1.0, 135.0)]
    [InlineData(-1.0, -1.0, 225.0)]
    [InlineData(-1.0, 1.0, 315.0)]
    [InlineData(0.0, 1.0, 0.0)]
    [InlineData(1.0, 0.0, 90.0)]
    [InlineData(0.0, -1.0, 180.0)]
    [InlineData(-1.0, 0.0, 270.0)]
    public void The_direction_is_where_the_current_flows_toward_in_each_quadrant(double u, double v, double expected)
    {
        var path = WriteCurrentFileNetCdf4(PathFor("quadrant.nc"), new CurrentLayout { Velocity = (_, _, _, _) => (u, v) });
        using var grid = NetCdfCurrentGrid.Open(path);

        var step = grid.ReadCurrents(0, Ct);

        Assert.Equal(Math.Sqrt(u * u + v * v) * MetresPerSecondToKnots, step.Speeds[0], 4);
        Assert.Equal(expected, step.Directions[0], 3);
    }

    [Fact]
    public void A_calm_current_has_speed_and_direction_zero()
    {
        var path = WriteCurrentFileNetCdf4(PathFor("calm.nc"), new CurrentLayout { Velocity = (_, _, _, _) => (0, 0) });
        using var grid = NetCdfCurrentGrid.Open(path);

        var step = grid.ReadCurrents(0, Ct);

        Assert.Equal(0f, step.Speeds[0]);
        Assert.Equal(0f, step.Directions[0]);
    }

    [Theory]
    [InlineData(1.0f, 0.0f, 90.0f)]
    [InlineData(-1e-7f, 1.0f, 0.0f)]
    [InlineData(float.NaN, 1.0f, float.NaN)]
    public void Components_wrap_to_0_up_to_360(float u, float v, float expected)
    {
        var (_, direction) = CurrentVectors.FromComponents(u, v);

        Assert.Equal(expected, direction, 3);
        Assert.True(direction < 360f || float.IsNaN(direction));
    }

    [Fact]
    public void Centimetres_per_second_are_converted_to_knots()
    {
        var path = WriteCurrentFileNetCdf4(PathFor("cms.nc"), new CurrentLayout { Units = "cm s-1", PerMetreSecond = 100 });
        using var grid = NetCdfCurrentGrid.Open(path);

        var step = grid.ReadCurrents(2, Ct);

        Assert.Equal(Knots(1, 3, 2), step.Speeds[Node(1, 3)], 3);
        Assert.Equal(Current(1, 3).ToDirection, step.Directions[Node(1, 3)], 3);
    }

    [Fact]
    public void A_NetCdf3_file_reads_the_same()
    {
        using var grid = NetCdfCurrentGrid.Open(WriteCurrentFileNetCdf3(PathFor("uv3.nc")));

        Assert.Equal(NetCdfFormat.Classic, grid.Format);
        Assert.Equal(Knots(3, 1, 6), grid.ReadCurrents(6, Ct).Speeds[Node(3, 1)], 4);
    }

    [Fact]
    public void Speed_and_direction_toward_are_read_as_given()
    {
        var path = WriteCurrentFileNetCdf4(PathFor("sd.nc"), new CurrentLayout
        {
            SpeedAndDirection = true,
            FirstName = "speed",
            SecondName = "dir",
            FirstStandardName = "sea_water_speed",
            SecondStandardName = "sea_water_velocity_to_direction",
        });
        using var grid = NetCdfCurrentGrid.Open(path);

        Assert.Equal(NetCdfCurrentComponents.SpeedAndDirection, grid.Components);
        var step = grid.ReadCurrents(1, Ct);
        Assert.Equal(Knots(2, 2, 1), step.Speeds[Node(2, 2)], 4);
        Assert.Equal(Current(2, 2).ToDirection, step.Directions[Node(2, 2)], 3);
    }

    [Fact]
    public void A_direction_from_is_turned_round()
    {
        var path = WriteCurrentFileNetCdf4(PathFor("from.nc"), new CurrentLayout
        {
            SpeedAndDirection = true,
            FirstName = "speed",
            SecondName = "dir",
            FirstStandardName = "sea_water_speed",
            SecondStandardName = "sea_water_velocity_from_direction",
        });
        using var grid = NetCdfCurrentGrid.Open(path, new NetCdfCurrentGridOptions { SpeedVariable = "speed", DirectionVariable = "dir" });

        var step = grid.ReadCurrents(0, Ct);

        Assert.Equal((Current(0, 0).ToDirection + 180) % 360, step.Directions[0], 3);
    }

    [Fact]
    public void A_direction_that_doesnt_say_toward_or_from_is_refused()
    {
        var path = WriteCurrentFileNetCdf4(PathFor("dir.nc"), new CurrentLayout
        {
            SpeedAndDirection = true,
            FirstName = "speed",
            SecondName = "dir",
            FirstStandardName = null,
            SecondStandardName = null,
        });

        var error = Assert.Throws<CfConventionsException>(() =>
            NetCdfCurrentGrid.Open(path, new NetCdfCurrentGridOptions { SpeedVariable = "speed", DirectionVariable = "dir" }));

        Assert.Contains("toward or comes from", error.Message);
    }

    [Fact]
    public void Variables_without_standard_names_are_read_when_named()
    {
        var path = WriteCurrentFileNetCdf4(PathFor("named.nc"), new CurrentLayout
        {
            FirstName = "water_u",
            SecondName = "water_v",
            FirstStandardName = null,
            SecondStandardName = null,
        });

        Assert.Throws<CfConventionsException>(() => NetCdfCurrentGrid.Open(path));
        using var grid = NetCdfCurrentGrid.Open(path, new NetCdfCurrentGridOptions { EastwardVariable = "water_u", NorthwardVariable = "water_v" });
        Assert.Equal(Knots(0, 5, 0), grid.ReadCurrents(0, Ct).Speeds[Node(0, 5)], 4);
    }

    [Fact]
    public void Half_a_pair_is_refused()
    {
        var path = WriteCurrentFileNetCdf4(PathFor("half.nc"), new CurrentLayout { SecondStandardName = null });

        var error = Assert.Throws<CfConventionsException>(() => NetCdfCurrentGrid.Open(path));

        Assert.Contains("northward_sea_water_velocity", error.Message);
    }

    [Fact]
    public void Missing_units_are_refused()
    {
        var path = WriteCurrentFileNetCdf4(PathFor("nounits.nc"), new CurrentLayout { Units = null });

        var error = Assert.Throws<CfConventionsException>(() => NetCdfCurrentGrid.Open(path));

        Assert.Contains("has no units", error.Message);
    }

    [Fact]
    public void Units_that_arent_a_speed_are_refused()
    {
        var path = WriteCurrentFileNetCdf4(PathFor("metres.nc"), new CurrentLayout { Units = "m" });

        var error = Assert.Throws<CfConventionsException>(() => NetCdfCurrentGrid.Open(path));

        Assert.Contains("units 'm'", error.Message);
    }

    [Theory]
    [InlineData("water_u", null, null, null)]
    [InlineData("water_u", null, "speed", "dir")]
    public void Conflicting_options_are_refused(string? u, string? v, string? speed, string? direction)
    {
        var path = WriteCurrentFileNetCdf4(PathFor("opts.nc"));

        Assert.Throws<ArgumentException>(() => NetCdfCurrentGrid.Open(path, new NetCdfCurrentGridOptions
        {
            EastwardVariable = u,
            NorthwardVariable = v,
            SpeedVariable = speed,
            DirectionVariable = direction,
        }));
    }

    [Fact]
    public void HF_radar_surface_currents_are_at_the_surface()
    {
        using var grid = NetCdfCurrentGrid.Open(WriteCurrentNetCdf4(PathFor("hfr.nc"), hfRadar: true));

        Assert.Equal(0.0, grid.Depth);
        Assert.Equal(["surface_eastward_sea_water_velocity", "surface_northward_sea_water_velocity"], grid.StandardNames);
        var step = grid.ReadCurrents(0, Ct);
        Assert.Equal(Current(3, 2).Knots, step.Speeds[3 * 20 + 2], 4);
        Assert.Equal(Current(3, 2).ToDirection, step.Directions[3 * 20 + 2], 3);
    }

    [Fact]
    public void A_single_depth_level_gives_its_depth()
    {
        using var grid = NetCdfCurrentGrid.Open(
            WriteCurrentNetCdf4(PathFor("hycom.nc")),
            new NetCdfCurrentGridOptions { EastwardVariable = "water_u", NorthwardVariable = "water_v" });

        Assert.Equal(0.0, grid.Depth);
        Assert.Equal(1, grid.LevelCount);
    }

    [Fact]
    public void A_depth_that_conflicts_with_the_files_single_level_is_refused()
    {
        var path = WriteCurrentNetCdf4(PathFor("hycom.nc"));

        var error = Assert.Throws<CfConventionsException>(() => NetCdfCurrentGrid.Open(path, new NetCdfCurrentGridOptions { Depth = 10 }));

        Assert.Contains("one level, at 0 m", error.Message);
    }

    [Fact]
    public void A_single_level_of_unknown_depth_takes_the_depth_given()
    {
        var path = WriteCurrentFileNetCdf4(PathFor("level.nc"), new CurrentLayout { Levels = CurrentLevels.UnknownSingle });

        using (var unknown = NetCdfCurrentGrid.Open(path))
        {
            Assert.Null(unknown.Depth);
        }

        using var grid = NetCdfCurrentGrid.Open(path, new NetCdfCurrentGridOptions { Depth = 2.5 });
        Assert.Equal(2.5, grid.Depth);
    }

    [Fact]
    public void Several_depth_levels_read_the_shallowest()
    {
        var path = WriteCurrentFileNetCdf4(PathFor("z.nc"), new CurrentLayout { Levels = CurrentLevels.DepthDown });
        using var grid = NetCdfCurrentGrid.Open(path);

        Assert.Equal(3, grid.LevelCount);
        Assert.Equal(0.0, grid.Depth);
        Assert.Equal(Knots(1, 1, 0, depthIndex: 0), grid.ReadCurrents(0, Ct).Speeds[Node(1, 1)], 4);
    }

    [Fact]
    public void Heights_positive_up_read_the_level_nearest_the_surface()
    {
        var path = WriteCurrentFileNetCdf4(PathFor("up.nc"), new CurrentLayout { Levels = CurrentLevels.HeightUp });
        using var grid = NetCdfCurrentGrid.Open(path);

        Assert.Equal(0.0, grid.Depth);
        Assert.Equal(Knots(1, 1, 4, depthIndex: 0), grid.ReadCurrents(4, Ct).Speeds[Node(1, 1)], 4);
    }

    [Fact]
    public void A_depth_picks_its_level()
    {
        var path = WriteCurrentFileNetCdf4(PathFor("z5.nc"), new CurrentLayout { Levels = CurrentLevels.DepthDown });
        using var grid = NetCdfCurrentGrid.Open(path, new NetCdfCurrentGridOptions { Depth = 5 });

        Assert.Equal(5.0, grid.Depth);
        Assert.Equal(Knots(1, 1, 0, depthIndex: 1), grid.ReadCurrents(0, Ct).Speeds[Node(1, 1)], 4);
    }

    [Fact]
    public void A_depth_between_levels_is_refused_with_the_levels()
    {
        var path = WriteCurrentFileNetCdf4(PathFor("z7.nc"), new CurrentLayout { Levels = CurrentLevels.DepthDown });

        var error = Assert.Throws<CfConventionsException>(() => NetCdfCurrentGrid.Open(path, new NetCdfCurrentGridOptions { Depth = 7 }));

        Assert.Contains("0, 5, 10 m", error.Message);
    }

    [Fact]
    public void Terrain_following_levels_are_refused()
    {
        var path = WriteCurrentFileNetCdf4(PathFor("sigma.nc"), new CurrentLayout { Levels = CurrentLevels.Sigma });

        var error = Assert.Throws<NotSupportedException>(() => NetCdfCurrentGrid.Open(path));

        Assert.Contains("Only z-levels are supported", error.Message);
    }

    [Fact]
    public void A_curvilinear_grid_is_refused()
    {
        var path = WriteCurvilinearWaterLevelNetCdf4(PathFor("roms.nc"));

        var error = Assert.Throws<UnsupportedGridException>(() => NetCdfCurrentGrid.Open(path));

        Assert.Contains("curvilinear", error.Message);
    }

    [Fact]
    public void An_unstructured_mesh_is_refused()
    {
        var path = WriteUnstructuredWaterLevelNetCdf4(PathFor("fvcom.nc"));

        var error = Assert.Throws<UnsupportedGridException>(() => NetCdfCurrentGrid.Open(path));

        Assert.Contains("unstructured mesh", error.Message);
    }

    [Fact]
    public void A_time_outside_the_file_is_refused()
    {
        using var grid = NetCdfCurrentGrid.Open(WriteCurrentFileNetCdf4(PathFor("t.nc")));

        Assert.Throws<ArgumentOutOfRangeException>(() => grid.ReadCurrents(7, Ct));
    }
}
