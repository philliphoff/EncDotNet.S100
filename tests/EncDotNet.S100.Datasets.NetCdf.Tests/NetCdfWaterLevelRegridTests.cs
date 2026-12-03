using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Coverage;
using static EncDotNet.S100.TestSupport.NetCdfFixtures;

namespace EncDotNet.S100.Datasets.NetCdf.Tests;

/// <summary>
/// Water level on curvilinear grids and meshes regridded to a regular grid on
/// request (#1845): S-104 Edition 2.0.0 allows only a regular grid.
/// </summary>
public sealed class NetCdfWaterLevelRegridTests : IDisposable
{
    private const double CellSize = 0.01;

    private readonly string _dir = Directory.CreateTempSubdirectory("netcdf-wl-regrid-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string PathFor(string name) => Path.Combine(_dir, name);

    private static NetCdfWaterLevelGridOptions Regrid(BoundingBox? bounds = null, string? variable = null) =>
        new() { RegridCellSize = CellSize, RegridBounds = bounds, VariableName = variable };

    private static (double Latitude, double Longitude) NodeAt(GridMetadata grid, int index) =>
        (grid.OriginLatitude + (index / grid.NumColumns * grid.SpacingLatitudinal),
            grid.OriginLongitude + (index % grid.NumColumns * grid.SpacingLongitudinal));

    [Fact]
    public void A_rotated_curvilinear_grid_regrids_a_linear_field_exactly_with_fill_outside_and_on_land()
    {
        using var grid = NetCdfWaterLevelGrid.Open(WriteRegridCurvilinearNetCdf4(PathFor("roms.nc")), Regrid());

        Assert.Equal(NetCdfGridGeometry.Curvilinear, grid.Geometry);
        Assert.NotNull(grid.Regridder);
        Assert.Equal("zeta", grid.VariableName);
        Assert.Equal(CellSize, grid.Grid.SpacingLatitudinal);
        Assert.Equal(0, Math.IEEERemainder(grid.Grid.OriginLatitude, CellSize), 9);
        Assert.Equal(0, Math.IEEERemainder(grid.Grid.OriginLongitude, CellSize), 9);
        Assert.Equal(3, grid.Times.Count);

        var heights = grid.ReadHeights(0, Ct);
        int inside = 0, outside = 0, land = 0;
        for (int i = 0; i < heights.Length; i++)
        {
            var (latitude, longitude) = NodeAt(grid.Grid, i);
            var (row, column) = RhoIndex(latitude, longitude);
            const double margin = 1e-6;
            bool clearlyInside = row > margin && row < RegridRows - 1 - margin && column > margin && column < RegridColumns - 1 - margin;
            bool clearlyOutside = row < -margin || row > RegridRows - 1 + margin || column < -margin || column > RegridColumns - 1 + margin;
            if (clearlyOutside)
            {
                outside++;
                Assert.True(float.IsNaN(heights[i]), $"Node {latitude}, {longitude} is outside the model's grid.");
            }
            else if (clearlyInside)
            {
                int cellRow = (int)Math.Floor(row), cellColumn = (int)Math.Floor(column);
                bool touchesLand = Math.Abs(cellRow + 0.5 - LandRho.Row) < 1 && Math.Abs(cellColumn + 0.5 - LandRho.Column) < 1;
                if (touchesLand)
                {
                    land++;
                    Assert.True(float.IsNaN(heights[i]), $"Node {latitude}, {longitude} is in a cell with a land corner.");
                }
                else
                {
                    inside++;
                    Assert.Equal(LinearLevel(latitude, longitude, 0), heights[i], 4);
                }
            }
        }

        Assert.True(inside > 100, $"{inside} nodes inside");
        Assert.True(outside > 20, $"{outside} nodes outside");
        Assert.True(land > 2, $"{land} nodes on land cells");
    }

    [Fact]
    public void The_weights_serve_every_step_and_a_fill_value_misses_only_its_cells_at_its_step()
    {
        using var grid = NetCdfWaterLevelGrid.Open(WriteRegridCurvilinearNetCdf4(PathFor("roms.nc")), Regrid());
        var regridder = grid.Regridder;

        var steps = Enumerable.Range(0, 3).Select(t => grid.ReadHeights(t, Ct)).ToArray();

        Assert.Same(regridder, grid.Regridder);
        int dryOnly = 0;
        for (int i = 0; i < steps[0].Length; i++)
        {
            var (latitude, longitude) = NodeAt(grid.Grid, i);
            Assert.Equal(float.IsNaN(steps[0][i]), float.IsNaN(steps[2][i]));
            if (float.IsNaN(steps[0][i]))
            {
                Assert.True(float.IsNaN(steps[1][i]));
                continue;
            }

            Assert.Equal(LinearLevel(latitude, longitude, 2), steps[2][i], 4);
            if (float.IsNaN(steps[1][i]))
            {
                // Only the cells around the dry point lose their value at step 1.
                var (row, column) = RhoIndex(latitude, longitude);
                Assert.True(Math.Abs(row - DryRho.Row) <= 1 + 1e-6 && Math.Abs(column - DryRho.Column) <= 1 + 1e-6);
                dryOnly++;
            }
            else
            {
                Assert.Equal(LinearLevel(latitude, longitude, 1), steps[1][i], 4);
            }
        }

        Assert.True(dryOnly > 2, $"{dryOnly} nodes are dry at step 1 only");
    }

    [Fact]
    public void Without_mask_rho_the_land_point_is_interpolated_as_a_value()
    {
        using var grid = NetCdfWaterLevelGrid.Open(WriteRegridCurvilinearNetCdf4(PathFor("roms.nc"), withMask: false), Regrid());
        using var masked = NetCdfWaterLevelGrid.Open(WriteRegridCurvilinearNetCdf4(PathFor("roms-mask.nc")), Regrid());

        Assert.True(grid.Regridder?.CoveredNodeCount > masked.Regridder?.CoveredNodeCount);
    }

    [Theory]
    [InlineData(nameof(MeshConnectivity.Fvcom), false)]
    [InlineData(nameof(MeshConnectivity.Fvcom), true)]
    [InlineData(nameof(MeshConnectivity.Adcirc), false)]
    [InlineData(nameof(MeshConnectivity.Ugrid), false)]
    public void A_triangulated_mesh_regrids_a_linear_field_exactly_with_fill_outside(string mesh, bool netCdf3)
    {
        var connectivity = Enum.Parse<MeshConnectivity>(mesh);
        var path = WriteRegridMesh(PathFor($"{connectivity}.nc"), connectivity, netCdf3);
        using var grid = NetCdfWaterLevelGrid.Open(path, Regrid());

        Assert.Equal(NetCdfGridGeometry.Unstructured, grid.Geometry);
        Assert.Equal("zeta", grid.VariableName);
        Assert.Equal(21, grid.Grid.NumRows); // 50.00 … 50.20
        Assert.Equal(21, grid.Grid.NumColumns); // −1.50 … −1.30
        Assert.Equal(50.0, grid.Grid.OriginLatitude, 9);
        Assert.Equal(-1.5, grid.Grid.OriginLongitude, 9);

        var first = grid.ReadHeights(0, Ct);
        var dry = grid.ReadHeights(1, Ct);
        int hole = 0, dryNodes = 0;
        for (int i = 0; i < first.Length; i++)
        {
            var (latitude, longitude) = NodeAt(grid.Grid, i);
            if (InMeshHole(latitude + 1e-9, longitude + 1e-9) && latitude > 50.15 + 1e-6 && longitude > -1.35 + 1e-6)
            {
                hole++;
                Assert.True(float.IsNaN(first[i]), $"Node {latitude}, {longitude} is in the mesh's hole.");
                continue;
            }

            if (InMeshHole(latitude, longitude))
            {
                continue; // on the hole's edge
            }

            Assert.Equal(LinearLevel(latitude, longitude, 0), first[i], 4);
            if (float.IsNaN(dry[i]))
            {
                dryNodes++;
                var (dryLatitude, dryLongitude) = MeshNode(2, 2);
                Assert.True(Math.Abs(latitude - dryLatitude) < 0.07 && Math.Abs(longitude - dryLongitude) < 0.07);
            }
            else
            {
                Assert.Equal(LinearLevel(latitude, longitude, 1), dry[i], 4);
            }
        }

        Assert.Equal(25, hole); // 5 × 5 nodes past the hole's south-west corner, its outer edges included
        Assert.True(dryNodes > 10, $"{dryNodes} nodes are next to the dry node");
    }

    [Fact]
    public void The_bounds_limit_the_regridded_grid()
    {
        var path = WriteRegridMesh(PathFor("fvcom.nc"), MeshConnectivity.Fvcom);
        using var grid = NetCdfWaterLevelGrid.Open(path, Regrid(new BoundingBox(50.05, -1.45, 50.1, -1.4)));

        Assert.Equal(6, grid.Grid.NumRows);
        Assert.Equal(6, grid.Grid.NumColumns);
        Assert.Equal(50.05, grid.Grid.OriginLatitude, 9);
        Assert.Equal(-1.45, grid.Grid.OriginLongitude, 9);
        Assert.All(grid.ReadHeights(0, Ct), h => Assert.False(float.IsNaN(h)));

        var miss = Assert.Throws<ArgumentException>(() => NetCdfWaterLevelGrid.Open(path, Regrid(new BoundingBox(10, 10, 11, 11))));
        Assert.Contains("misses the model", miss.Message);
    }

    [Fact]
    public void A_mesh_without_connectivity_is_refused_and_not_triangulated()
    {
        var path = WriteRegridMesh(PathFor("nodes.nc"), MeshConnectivity.None);

        var error = Assert.Throws<UnsupportedGridException>(() => NetCdfWaterLevelGrid.Open(path, Regrid()));

        Assert.IsNotType<RegridRequiredException>(error);
        Assert.Contains("no triangles joining its nodes", error.Message);
        Assert.Contains("FVCOM 'nv'", error.Message);
    }

    [Fact]
    public void Water_level_on_element_centres_is_refused()
    {
        var path = WriteRegridMesh(PathFor("fvcom.nc"), MeshConnectivity.Fvcom);

        var error = Assert.Throws<UnsupportedGridException>(() => NetCdfWaterLevelGrid.Open(path, Regrid(variable: "zeta_c")));

        Assert.Contains("mesh's elements", error.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Without_a_cell_size_a_curvilinear_grid_or_mesh_is_refused_with_the_option_named(bool mesh)
    {
        var path = mesh
            ? WriteRegridMesh(PathFor("fvcom.nc"), MeshConnectivity.Fvcom)
            : WriteRegridCurvilinearNetCdf4(PathFor("roms.nc"));

        var error = Assert.Throws<RegridRequiredException>(() => NetCdfWaterLevelGrid.Open(path));

        Assert.Equal(mesh ? NetCdfGridGeometry.Unstructured : NetCdfGridGeometry.Curvilinear, error.Geometry);
        Assert.Contains(mesh ? "unstructured mesh" : "curvilinear", error.Reason);
        Assert.Contains("S-104 Edition 2.0.0 allows only data coding format 2", error.Reason);
        Assert.DoesNotContain("RegridCellSize", error.Reason);
        Assert.StartsWith(error.Reason, error.Message);
        Assert.Contains("RegridCellSize", error.Message);
    }

    [Fact]
    public void A_regular_grid_refuses_a_cell_size()
    {
        var path = WriteWaterLevelNetCdf4(PathFor("zos.nc"));

        var error = Assert.Throws<ArgumentException>(() => NetCdfWaterLevelGrid.Open(path, Regrid()));

        Assert.Contains("already on a regular latitude/longitude grid", error.Message);
    }

    [Fact]
    public void A_cell_size_that_makes_too_many_nodes_is_refused()
    {
        var path = WriteRegridCurvilinearNetCdf4(PathFor("roms.nc"));

        var error = Assert.Throws<ArgumentException>(() =>
            NetCdfWaterLevelGrid.Open(path, new NetCdfWaterLevelGridOptions { RegridCellSize = 1e-5 }));

        Assert.Contains("more than", error.Message);
    }
}
