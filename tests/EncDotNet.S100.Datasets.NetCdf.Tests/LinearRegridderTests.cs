using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Coverage;

namespace EncDotNet.S100.Datasets.NetCdf.Tests;

/// <summary>
/// <see cref="LinearRegridder"/> (#1845): linear interpolation from
/// curvilinear cells and mesh triangles onto a regular grid.
/// </summary>
public sealed class LinearRegridderTests
{
    private static double Field(double latitude, double longitude) => 1 + (3 * longitude) - (2 * latitude);

    [Fact]
    public void The_grid_nodes_are_whole_multiples_of_the_cell_size_inside_the_box()
    {
        var grid = LinearRegridder.CreateGrid(new BoundingBox(50.013, -1.517, 50.1, -1.4), 0.02);

        Assert.Equal(50.02, grid.OriginLatitude, 9);
        Assert.Equal(-1.50, grid.OriginLongitude, 9);
        Assert.Equal(5, grid.NumRows); // 50.02 … 50.10
        Assert.Equal(6, grid.NumColumns); // −1.50 … −1.40
        Assert.Equal(0.02, grid.SpacingLatitudinal);
        Assert.Equal(0.02, grid.SpacingLongitudinal);
    }

    [Fact]
    public void A_cell_size_too_large_or_too_small_for_the_box_is_refused()
    {
        var box = new BoundingBox(50.001, -1.509, 50.009, -1.501);

        Assert.Contains("no grid node", Assert.Throws<ArgumentException>(() => LinearRegridder.CreateGrid(box, 0.01)).Message);
        Assert.Contains("more than", Assert.Throws<ArgumentException>(() => LinearRegridder.CreateGrid(new BoundingBox(0, 0, 10, 10), 0.001)).Message);
        Assert.Throws<ArgumentOutOfRangeException>(() => LinearRegridder.CreateGrid(box, 0));
    }

    [Fact]
    public void Barycentric_weights_give_a_linear_field_back_and_nothing_outside_the_triangles()
    {
        // Two triangles over the square (0, 0)–(1, 1): (0,0),(1,0),(1,1) and (0,0),(1,1),(0,1),
        // the second missing its north-west corner's half: (0,1) is moved to (0.2, 1).
        double[] latitudes = [0, 0, 1, 1];
        double[] longitudes = [0, 1, 1, 0.2];
        int[] triangles = [0, 1, 2, 0, 2, 3];
        var grid = new GridMetadata { NumRows = 11, NumColumns = 11, OriginLatitude = 0, OriginLongitude = 0, SpacingLatitudinal = 0.1, SpacingLongitudinal = 0.1 };

        var regridder = LinearRegridder.ForTriangles(latitudes, longitudes, triangles, [], grid);
        var values = regridder.Apply(Enumerable.Range(0, 4).Select(i => (float)Field(latitudes[i], longitudes[i])).ToArray());

        for (int row = 0; row < 11; row++)
        {
            for (int column = 0; column < 11; column++)
            {
                double latitude = row * 0.1, longitude = column * 0.1;
                float value = values[(row * 11) + column];
                bool outside = longitude < 0.2 * latitude - 1e-9;
                if (outside)
                {
                    Assert.True(float.IsNaN(value), $"({latitude}, {longitude}) is outside the mesh.");
                }
                else
                {
                    Assert.Equal(Field(latitude, longitude), value, 5);
                }
            }
        }

        Assert.Equal(4, regridder.SourceCount);
        Assert.Equal(values.Count(v => !float.IsNaN(v)), regridder.CoveredNodeCount);
    }

    [Fact]
    public void Inverse_bilinear_weights_give_a_linear_field_back_in_a_skewed_quadrilateral()
    {
        // One cell that is no parallelogram, row-major: (0, 0), (0, 1), (1, 0), (1, 1).
        double[] latitudes = [0, 0.1, 0.9, 1.0];
        double[] longitudes = [0, 1.0, -0.2, 1.3];
        var grid = new GridMetadata { NumRows = 21, NumColumns = 31, OriginLatitude = -0.5, OriginLongitude = -0.5, SpacingLatitudinal = 0.1, SpacingLongitudinal = 0.1 };

        var regridder = LinearRegridder.ForCurvilinearGrid(latitudes, longitudes, 2, 2, [], grid);
        var values = regridder.Apply(Enumerable.Range(0, 4).Select(i => (float)Field(latitudes[i], longitudes[i])).ToArray());

        int covered = 0;
        for (int i = 0; i < values.Length; i++)
        {
            if (float.IsNaN(values[i]))
            {
                continue;
            }

            covered++;
            double latitude = -0.5 + (i / 31 * 0.1), longitude = -0.5 + (i % 31 * 0.1);
            Assert.Equal(Field(latitude, longitude), values[i], 5);
        }

        // The cell holds about 1.2 square degrees: some 120 nodes at 0.1°.
        Assert.InRange(covered, 100, 140);
        Assert.Equal(covered, regridder.CoveredNodeCount);
    }

    [Fact]
    public void A_missing_corner_makes_only_the_nodes_of_its_cells_missing()
    {
        // A 3 × 3 point grid of 2 × 2 cells, 1° apart; the corner point (0, 0) is NaN.
        double[] latitudes = [0, 0, 0, 1, 1, 1, 2, 2, 2];
        double[] longitudes = [0, 1, 2, 0, 1, 2, 0, 1, 2];
        var grid = new GridMetadata { NumRows = 5, NumColumns = 5, OriginLatitude = 0.25, OriginLongitude = 0.25, SpacingLatitudinal = 0.5, SpacingLongitudinal = 0.5 };
        var regridder = LinearRegridder.ForCurvilinearGrid(latitudes, longitudes, 3, 3, [], grid);
        var source = Enumerable.Range(0, 9).Select(i => (float)Field(latitudes[i], longitudes[i])).ToArray();
        source[0] = float.NaN;

        var values = regridder.Apply(source);

        // Nodes 0.25 and 0.75 lie in the south-west cell; 1.25 and 1.75 don't.
        Assert.True(float.IsNaN(values[0]));
        Assert.True(float.IsNaN(values[(1 * 5) + 1]));
        Assert.Equal(Field(1.25, 0.25), values[(2 * 5) + 0], 5);
        Assert.Equal(Field(0.25, 1.25), values[2], 5);
        Assert.Equal(Field(1.75, 1.75), values[(3 * 5) + 3], 5);
        Assert.True(float.IsNaN(values[(4 * 5) + 4]), "The node at 2.25 is outside the grid.");
    }

    [Fact]
    public void A_masked_point_leaves_its_cells_out_and_the_weights_serve_every_step()
    {
        double[] latitudes = [0, 0, 0, 1, 1, 1];
        double[] longitudes = [0, 1, 2, 0, 1, 2];
        bool[] valid = [true, true, false, true, true, true];
        var grid = new GridMetadata { NumRows = 2, NumColumns = 4, OriginLatitude = 0.5, OriginLongitude = 0.25, SpacingLatitudinal = 0.25, SpacingLongitudinal = 0.5 };
        var regridder = LinearRegridder.ForCurvilinearGrid(latitudes, longitudes, 2, 3, valid, grid);

        for (int step = 0; step < 3; step++)
        {
            var values = regridder.Apply(Enumerable.Range(0, 6).Select(i => (float)(Field(latitudes[i], longitudes[i]) + step)).ToArray());

            Assert.Equal(Field(0.5, 0.25) + step, values[0], 5);
            Assert.Equal(Field(0.5, 0.75) + step, values[1], 5);
            Assert.True(float.IsNaN(values[2]), "The east cell has a masked corner.");
            Assert.True(float.IsNaN(values[3]));
        }
    }

    [Fact]
    public void A_cell_across_the_antimeridian_is_refused()
    {
        double[] latitudes = [0, 0, 1, 1];
        double[] longitudes = [179.5, -179.5, -179.5, 179.5];
        var grid = new GridMetadata { NumRows = 2, NumColumns = 2, OriginLatitude = 0, OriginLongitude = 179, SpacingLatitudinal = 1, SpacingLongitudinal = 1 };

        var error = Assert.Throws<UnsupportedGridException>(() => LinearRegridder.ForCurvilinearGrid(latitudes, longitudes, 2, 2, [], grid));

        Assert.Contains("antimeridian", error.Message);
    }

    [Fact]
    public void Apply_needs_one_value_per_source_point()
    {
        var grid = new GridMetadata { NumRows = 1, NumColumns = 1, OriginLatitude = 0, OriginLongitude = 0, SpacingLatitudinal = 1, SpacingLongitudinal = 1 };
        var regridder = LinearRegridder.ForTriangles([0, 0, 1], [0, 1, 0], [0, 1, 2], [], grid);

        Assert.Throws<ArgumentException>(() => regridder.Apply([1f, 2f]));
        Assert.Throws<ArgumentException>(() => LinearRegridder.ForTriangles([0, 0, 1], [0, 1, 0], [0, 1, 3], [], grid));
    }
}
