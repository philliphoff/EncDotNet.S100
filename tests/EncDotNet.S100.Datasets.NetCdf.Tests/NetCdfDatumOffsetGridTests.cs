using EncDotNet.S100.Pipelines.Coverage;
using static EncDotNet.S100.TestSupport.NetCdfFixtures;

namespace EncDotNet.S100.Datasets.NetCdf.Tests;

/// <summary>Datum offset (separation) grids read from NetCDF-CF files (issue #1845).</summary>
public sealed class NetCdfDatumOffsetGridTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("netcdf-offset-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string PathFor(string name) => Path.Combine(_dir, name);

    private static Grid G => DatumOffsetGridSpec;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_offset_grid_reads_in_metres_on_the_normalised_grid(bool netCdf3)
    {
        var grid = NetCdfDatumOffsetGrid.Open(WriteDatumOffsetNetCdf(PathFor("offset.nc"), netCdf3: netCdf3));

        Assert.Equal("msl_above_lat", grid.VariableName);
        Assert.Equal("m", grid.Units);
        Assert.Equal(G.Rows, grid.Grid.NumRows);
        Assert.Equal(G.Columns, grid.Grid.NumColumns);
        Assert.Equal(G.South, grid.Grid.OriginLatitude, 9);
        Assert.Equal(G.West, grid.Grid.OriginLongitude, 9);
        Assert.Equal(G.Spacing, grid.Grid.SpacingLatitudinal, 9);
        Assert.Equal(G.Spacing, grid.Grid.SpacingLongitudinal, 9);
        Assert.Equal(SlopedOffset(G.Latitudes[2], G.Longitudes[3]), grid.Offsets[(2 * G.Columns) + 3], 5);
    }

    [Fact]
    public void North_to_south_rows_and_0_to_360_longitudes_are_normalised()
    {
        var grid = NetCdfDatumOffsetGrid.Open(WriteDatumOffsetNetCdf(PathFor("offset.nc"), new DatumOffsetLayout
        {
            NorthToSouth = true,
            Longitudes0To360 = true,
        }));

        Assert.Equal(G.West, grid.Grid.OriginLongitude, 6);
        Assert.Equal(G.South, grid.Grid.OriginLatitude, 9);
        for (int row = 0; row < G.Rows; row++)
        {
            for (int column = 0; column < G.Columns; column++)
            {
                Assert.Equal(SlopedOffset(G.Latitudes[row], G.Longitudes[column]), grid.Offsets[(row * G.Columns) + column], 5);
            }
        }
    }

    [Theory]
    [InlineData("cm", 100.0)]
    [InlineData("ft", 1 / 0.3048)]
    [InlineData("mm", 1000.0)]
    public void Length_units_are_converted_to_metres(string units, double perMetre)
    {
        var grid = NetCdfDatumOffsetGrid.Open(WriteDatumOffsetNetCdf(PathFor("offset.nc"), new DatumOffsetLayout { Units = units, PerMetre = perMetre }));

        Assert.Equal(units, grid.Units);
        Assert.Equal(SlopedOffset(G.Latitudes[1], G.Longitudes[1]), grid.Offsets[G.Columns + 1], 4);
    }

    [Theory]
    [InlineData("degC")]
    [InlineData("m s-1")]
    [InlineData("furlongs")]
    [InlineData(null)]
    public void Units_that_arent_a_length_are_refused(string? units)
    {
        var path = WriteDatumOffsetNetCdf(PathFor("offset.nc"), new DatumOffsetLayout { Units = units });

        Assert.Throws<CfConventionsException>(() => NetCdfDatumOffsetGrid.Open(path, "msl_above_lat"));
        Assert.Throws<CfConventionsException>(() => NetCdfDatumOffsetGrid.Open(path));
    }

    [Fact]
    public void Fill_values_read_as_NaN()
    {
        var grid = NetCdfDatumOffsetGrid.Open(WriteDatumOffsetNetCdf(PathFor("offset.nc"), new DatumOffsetLayout { Missing = [(3, 4)] }));

        Assert.True(float.IsNaN(grid.Offsets[(3 * G.Columns) + 4]));
        Assert.Equal(1, grid.Offsets.Count(float.IsNaN));
    }

    [Fact]
    public void Several_candidates_need_a_name()
    {
        var path = WriteDatumOffsetNetCdf(PathFor("offset.nc"), new DatumOffsetLayout { SecondVariable = "mllw_above_lat" });

        var error = Assert.Throws<CfConventionsException>(() => NetCdfDatumOffsetGrid.Open(path));
        Assert.Contains("msl_above_lat, mllw_above_lat", error.Message);
        Assert.Contains("name the offset variable", error.Message);

        var named = NetCdfDatumOffsetGrid.Open(path, "mllw_above_lat");
        Assert.Equal("mllw_above_lat", named.VariableName);
        Assert.Equal(SlopedOffset(G.Latitudes[0], G.Longitudes[0]) / 2, named.Offsets[0], 5);
    }

    [Fact]
    public void A_time_of_length_1_is_allowed_but_several_are_refused()
    {
        var one = NetCdfDatumOffsetGrid.Open(WriteDatumOffsetNetCdf(PathFor("one.nc"), new DatumOffsetLayout { Times = 1 }));
        Assert.Equal(SlopedOffset(G.Latitudes[0], G.Longitudes[0]), one.Offsets[0], 5);

        var path = WriteDatumOffsetNetCdf(PathFor("two.nc"), new DatumOffsetLayout { Times = 2 });
        var error = Assert.Throws<NotSupportedException>(() => NetCdfDatumOffsetGrid.Open(path));
        Assert.Contains("one surface", error.Message);
    }

    [Fact]
    public void A_curvilinear_grid_is_refused()
    {
        var path = WriteCurvilinearWaterLevelNetCdf4(PathFor("roms.nc"));

        var error = Assert.Throws<UnsupportedGridException>(() => NetCdfDatumOffsetGrid.Open(path, "zeta"));
        Assert.Contains("datum offset grid must be a regular", error.Message);
    }
}
