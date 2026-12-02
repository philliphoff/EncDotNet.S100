using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Datasets.Weather.Tests;

/// <summary>
/// <see cref="WeatherGrid.Extent"/>: GRIB2 and CF values are at the grid
/// points, and the fills draw each cell centred on its point, so the extent
/// runs half a spacing past the outer points, clamped to the poles (#1849).
/// </summary>
public sealed class WeatherGridExtentTests
{
    [Fact]
    public void Regional_grid_runs_half_a_cell_past_the_outer_points()
    {
        // Points at 32–40 N and 76–68 W, every 0.25°.
        var grid = new WeatherGrid(33, 33, 32, -76, 0.25, 0.25);

        Assert.Equal(new BoundingBox(31.875, -76.125, 40.125, -67.875), grid.Extent);
    }

    [Fact]
    public void Global_grid_stops_at_the_poles()
    {
        // GFS 0.25°: 721 rows from 90 S to 90 N, 1440 columns from 180 W.
        var grid = new WeatherGrid(721, 1440, -90, -180, 0.25, 0.25);

        Assert.Equal(new BoundingBox(-90, -180.125, 90, 179.875), grid.Extent);
    }

    [Fact]
    public void Coverage_source_reports_the_grid_extent()
    {
        var set = new WeatherGridSet(TestGrids.Origin, TestGrids.Regular(2, 3), [TestGrids.Parameter(WeatherParameters.WaveHeight, (0, new float[6]))]);
        var source = new WeatherCoverageSource(set, "test", set.Parameters);

        Assert.Equal(new BoundingBox(-0.5, -0.5, 1.5, 2.5), source.Metadata.NativeExtent);
        Assert.Equal(set.Grid.Extent, source.Metadata.NativeExtent);
        Assert.Equal(source.Metadata.GridMetadata.CellExtent, source.Metadata.NativeExtent);
    }
}
