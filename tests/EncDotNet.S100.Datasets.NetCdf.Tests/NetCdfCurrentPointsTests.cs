using EncDotNet.S100.Pipelines.Coverage;
using static EncDotNet.S100.TestSupport.NetCdfFixtures;

namespace EncDotNet.S100.Datasets.NetCdf.Tests;

/// <summary>Currents on curvilinear grids and unstructured meshes, read at the model's own points (issue #1845).</summary>
public sealed class NetCdfCurrentPointsTests : IDisposable
{
    private const double MetresPerSecondToKnots = 3600.0 / 1852.0;

    private readonly string _dir = Directory.CreateTempSubdirectory("netcdf-points-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string PathFor(string name) => Path.Combine(_dir, name);

    private static double Knots(double east, double north) => Math.Sqrt(east * east + north * north) * MetresPerSecondToKnots;

    private static double Toward(double east, double north) => (Math.Atan2(east, north) * 180 / Math.PI + 360) % 360;

    // The rho points read, in row-major order: all of them, or the inner ones
    // of a staggered grid; never the land point.
    private static List<(int Row, int Column)> RhoPoints(bool inner) =>
        [.. Enumerable.Range(0, RhoRows * RhoColumns)
            .Select(i => (Row: i / RhoColumns, Column: i % RhoColumns))
            .Where(p => !inner || (p.Row > 0 && p.Row < RhoRows - 1 && p.Column > 0 && p.Column < RhoColumns - 1))
            .Where(p => p != LandRho)];

    private static void AssertCurrents(NetCdfCurrentGrid grid, List<(int Row, int Column)> expected, double angleDegrees)
    {
        Assert.Equal(expected.Count, grid.Points.Count);
        for (int k = 0; k < expected.Count; k++)
        {
            var (latitude, longitude) = RhoPosition(expected[k].Row, expected[k].Column, angleDegrees);
            Assert.Equal(latitude, grid.Points[k].Latitude, 9);
            Assert.Equal(longitude, grid.Points[k].Longitude, 9);
        }

        for (int t = 0; t < PointHours.Length; t++)
        {
            var step = grid.ReadCurrents(t, Ct);
            Assert.Equal(expected.Count, step.Speeds.Count);
            for (int k = 0; k < expected.Count; k++)
            {
                var (east, north) = RhoCurrent(expected[k].Row, expected[k].Column, t);
                Assert.Equal(Knots(east, north), step.Speeds[k], 3);
                Assert.Equal(Toward(east, north), step.Directions[k], 2);
            }
        }
    }

    [Fact]
    public void ROMS_staggered_velocity_is_averaged_to_inner_rho_points_and_turned_to_east_and_north()
    {
        using var grid = NetCdfCurrentGrid.Open(WriteCurvilinearCurrentNetCdf4(PathFor("roms.nc")));

        Assert.Equal(NetCdfGridGeometry.Curvilinear, grid.Geometry);
        Assert.Null(grid.Grid);
        Assert.True(grid.AveragedFromStaggeredPoints);
        Assert.True(grid.RotatedToEastAndNorth);
        Assert.Equal(["lat_rho", "lon_rho"], grid.CoordinateNames);
        Assert.Equal(["u", "v"], grid.VariableNames);
        Assert.Equal(PointHours.Select(h => Run.AddHours(h)), grid.Times);

        // 3 × 4 inner rho points, less the land point.
        AssertCurrents(grid, RhoPoints(inner: true), 30);
        Assert.Equal(11, grid.Points.Count);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(90.0)]
    [InlineData(-135.0)]
    public void The_grid_angle_turns_the_velocity_whatever_it_is(double angleDegrees)
    {
        var path = WriteCurvilinearCurrentNetCdf3(PathFor("angle.nc"), new CurvilinearLayout { AngleDegrees = angleDegrees });
        using var grid = NetCdfCurrentGrid.Open(path);

        AssertCurrents(grid, RhoPoints(inner: true), angleDegrees);
    }

    [Fact]
    public void Staggered_velocity_without_standard_names_is_along_the_grid()
    {
        var path = WriteCurvilinearCurrentNetCdf4(PathFor("unnamed.nc"), new CurvilinearLayout { Velocity = CurvilinearVelocity.RomsStaggeredUnnamed });
        using var grid = NetCdfCurrentGrid.Open(path, new NetCdfCurrentGridOptions { EastwardVariable = "u", NorthwardVariable = "v" });

        Assert.True(grid.RotatedToEastAndNorth);
        AssertCurrents(grid, RhoPoints(inner: true), 30);
    }

    [Fact]
    public void Grid_x_and_y_velocity_on_rho_points_is_turned_without_averaging()
    {
        var path = WriteCurvilinearCurrentNetCdf4(PathFor("xy.nc"), new CurvilinearLayout { Velocity = CurvilinearVelocity.GridXy });
        using var grid = NetCdfCurrentGrid.Open(path);

        Assert.False(grid.AveragedFromStaggeredPoints);
        Assert.True(grid.RotatedToEastAndNorth);
        AssertCurrents(grid, RhoPoints(inner: false), 30);
    }

    [Fact]
    public void Eastward_and_northward_velocity_on_a_curvilinear_grid_is_not_turned()
    {
        var path = WriteCurvilinearCurrentNetCdf4(PathFor("en.nc"), new CurvilinearLayout { Velocity = CurvilinearVelocity.EastNorth, WithAngle = false });
        using var grid = NetCdfCurrentGrid.Open(path);

        Assert.False(grid.RotatedToEastAndNorth);
        AssertCurrents(grid, RhoPoints(inner: false), 30);
    }

    [Fact]
    public void Without_a_mask_every_point_is_read()
    {
        var path = WriteCurvilinearCurrentNetCdf4(PathFor("nomask.nc"), new CurvilinearLayout { Velocity = CurvilinearVelocity.GridXy, WithMask = false });
        using var grid = NetCdfCurrentGrid.Open(path);

        Assert.Equal(RhoRows * RhoColumns, grid.Points.Count);
    }

    [Fact]
    public void Curvilinear_velocity_that_doesnt_say_its_direction_is_refused()
    {
        var path = WriteCurvilinearCurrentNetCdf4(PathFor("unknown.nc"), new CurvilinearLayout { Velocity = CurvilinearVelocity.Unnamed });

        var error = Assert.Throws<CfConventionsException>(
            () => NetCdfCurrentGrid.Open(path, new NetCdfCurrentGridOptions { EastwardVariable = "u", NorthwardVariable = "v" }));

        Assert.Contains("sea_water_x_velocity", error.Message);
    }

    [Fact]
    public void Grid_relative_velocity_without_an_angle_is_refused()
    {
        var path = WriteCurvilinearCurrentNetCdf4(PathFor("noangle.nc"), new CurvilinearLayout { Velocity = CurvilinearVelocity.GridXy, WithAngle = false });

        var error = Assert.Throws<UnsupportedGridException>(() => NetCdfCurrentGrid.Open(path));

        Assert.Contains("no angle between the grid and east", error.Message);
    }

    [Fact]
    public void Staggered_velocity_without_an_angle_is_refused()
    {
        var path = WriteCurvilinearCurrentNetCdf4(PathFor("staggered-noangle.nc"), new CurvilinearLayout { WithAngle = false });

        var error = Assert.Throws<UnsupportedGridException>(() => NetCdfCurrentGrid.Open(path));

        Assert.Contains("no 2-D 'angle'", error.Message);
    }

    [Fact]
    public void Staggered_points_that_arent_a_ROMS_grid_are_refused_not_mixed()
    {
        var path = WriteCurvilinearCurrentNetCdf4(PathFor("badstagger.nc"), new CurvilinearLayout { BadStagger = true });

        var error = Assert.Throws<UnsupportedGridException>(() => NetCdfCurrentGrid.Open(path));

        Assert.Contains("are on different points", error.Message);
        Assert.Contains("5 × 5", error.Message);
    }

    [Fact]
    public void ROMS_s_levels_are_refused_because_none_is_the_surface()
    {
        var path = WriteCurvilinearCurrentNetCdf4(PathFor("srho.nc"), new CurvilinearLayout { Levels = CurvilinearLevels.SRho });

        var error = Assert.Throws<NotSupportedException>(() => NetCdfCurrentGrid.Open(path));

        Assert.Contains("s = 0", error.Message);
        Assert.Contains("Only z-levels", error.Message);
    }

    [Fact]
    public void A_terrain_following_level_at_s_0_is_read_as_the_surface()
    {
        var path = WriteCurvilinearCurrentNetCdf4(PathFor("sigma0.nc"), new CurvilinearLayout { Levels = CurvilinearLevels.SigmaWithSurface });
        using var grid = NetCdfCurrentGrid.Open(path);

        Assert.Equal(0, grid.Depth);
        Assert.Equal(3, grid.LevelCount);
        AssertCurrents(grid, RhoPoints(inner: true), 30);
    }

    [Fact]
    public void A_depth_below_the_surface_on_terrain_following_levels_is_refused()
    {
        var path = WriteCurvilinearCurrentNetCdf4(PathFor("sigma5.nc"), new CurvilinearLayout { Levels = CurvilinearLevels.SigmaWithSurface });

        Assert.Throws<CfConventionsException>(() => NetCdfCurrentGrid.Open(path, new NetCdfCurrentGridOptions { Depth = 5 }));
    }

    [Fact]
    public void FVCOM_velocity_is_read_at_the_element_centres()
    {
        using var grid = NetCdfCurrentGrid.Open(WriteFvcomCurrentNetCdf4(PathFor("fvcom.nc")), new NetCdfCurrentGridOptions { Depth = 0 });

        Assert.Equal(NetCdfGridGeometry.Unstructured, grid.Geometry);
        Assert.Null(grid.Grid);
        Assert.False(grid.AveragedFromStaggeredPoints);
        Assert.False(grid.RotatedToEastAndNorth);
        Assert.Equal(["latc", "lonc"], grid.CoordinateNames);
        Assert.Equal(MeshElements.Length, grid.Points.Count);
        Assert.Equal(MeshElements[2].Latitude, grid.Points[2].Latitude, 5);
        Assert.Equal(MeshElements[2].Longitude, grid.Points[2].Longitude, 5);
        Assert.Equal(PointHours.Length, grid.Times.Count);
        Assert.Equal(Run.AddHours(2), grid.Times[2], TimeSpan.FromSeconds(1));

        var step = grid.ReadCurrents(1, Ct);
        var (east, north) = MeshCurrent(4, 1);
        Assert.Equal(Knots(east, north), step.Speeds[4], 3);
        Assert.Equal(Toward(east, north), step.Directions[4], 2);
        Assert.True(float.IsNaN(step.Speeds[DryElement]));
    }

    [Fact]
    public void FVCOM_sigma_layers_are_refused()
    {
        var path = WriteFvcomCurrentNetCdf3(PathFor("siglay.nc"), sigmaLayers: true);

        var error = Assert.Throws<NotSupportedException>(() => NetCdfCurrentGrid.Open(path));

        Assert.Contains("terrain-following", error.Message);
        Assert.Contains("Only z-levels", error.Message);
    }

    [Fact]
    public void UGRID_face_velocity_is_read_at_the_face_coordinates()
    {
        using var grid = NetCdfCurrentGrid.Open(WriteUgridCurrentNetCdf3(PathFor("ugrid.nc")));

        Assert.Equal(NetCdfGridGeometry.Unstructured, grid.Geometry);
        Assert.Equal(["mesh_face_lat", "mesh_face_lon"], grid.CoordinateNames);
        Assert.Equal(0, grid.Depth);
        Assert.Equal(MeshElements.Length, grid.Points.Count);

        var step = grid.ReadCurrents(2, Ct);
        for (int e = 0; e < MeshElements.Length; e++)
        {
            var (east, north) = MeshCurrent(e, 2);
            Assert.Equal(Knots(east, north), step.Speeds[e], 3);
            Assert.Equal(Toward(east, north), step.Directions[e], 2);
        }
    }
}
