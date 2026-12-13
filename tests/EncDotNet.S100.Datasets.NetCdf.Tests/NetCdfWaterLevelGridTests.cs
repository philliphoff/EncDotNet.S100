using EncDotNet.S100.Pipelines.Coverage;
using static EncDotNet.S100.TestSupport.NetCdfFixtures;

namespace EncDotNet.S100.Datasets.NetCdf.Tests;

/// <summary>Water level grids read from NetCDF-CF model files (issue #1845).</summary>
public sealed class NetCdfWaterLevelGridTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("netcdf-wl-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string PathFor(string name) => Path.Combine(_dir, name);

    private static Grid G => WaterLevelGrid;

    [Fact]
    public void A_NetCdf4_zos_file_reads_as_a_water_level_grid()
    {
        using var grid = NetCdfWaterLevelGrid.Open(WriteWaterLevelNetCdf4(PathFor("zos.nc")));

        Assert.Equal(NetCdfFormat.NetCdf4, grid.Format);
        Assert.Equal("zos", grid.VariableName);
        Assert.Equal("sea_surface_height_above_geoid", grid.StandardName);
        Assert.Equal("m", grid.Units);
        Assert.Equal(G.Times, grid.Times);
        Assert.Null(grid.ReferenceTime);
        Assert.Equal(4, grid.Grid.NumRows);
        Assert.Equal(6, grid.Grid.NumColumns);
        Assert.Equal(50.0, grid.Grid.OriginLatitude, 5);
        Assert.Equal(-1.5, grid.Grid.OriginLongitude, 5);
        Assert.Equal(0.1, grid.Grid.SpacingLatitudinal, 5);
        Assert.Equal(0.1, grid.Grid.SpacingLongitudinal, 5);

        var heights = grid.ReadHeights(3, Ct);
        Assert.Equal(WaterLevel(2, 4, 3), heights[2 * 6 + 4], 4);
        Assert.True(float.IsNaN(heights[^1]), "The _FillValue node is missing.");
    }

    [Fact]
    public void A_NetCdf3_file_with_a_record_time_reads_the_same()
    {
        using var grid = NetCdfWaterLevelGrid.Open(WriteWaterLevelNetCdf3(PathFor("zos3.nc")));

        Assert.Equal(NetCdfFormat.Classic, grid.Format);
        Assert.Equal(7, grid.Times.Count);
        Assert.Equal(WaterLevel(1, 2, 6), grid.ReadHeights(6, Ct)[1 * 6 + 2], 4);
        Assert.True(float.IsNaN(grid.ReadHeights(0, Ct)[^1]));
    }

    [Theory]
    [InlineData("sea_surface_height_above_mean_sea_level")]
    [InlineData("sea_surface_height_above_geopotential_datum")]
    [InlineData("sea_surface_height_above_reference_datum")]
    [InlineData("water_surface_height_above_reference_datum")]
    [InlineData("sea_surface_height")]
    public void Each_water_level_standard_name_is_found(string standardName)
    {
        var path = WriteWaterLevelNetCdf4(PathFor("ssh.nc"), new WaterLevelLayout { Name = "ssh", StandardName = standardName });

        using var grid = NetCdfWaterLevelGrid.Open(path);

        Assert.Equal("ssh", grid.VariableName);
        Assert.Equal(standardName, grid.StandardName);
    }

    [Fact]
    public void A_variable_without_a_known_standard_name_is_read_when_named()
    {
        var path = WriteWaterLevelNetCdf4(PathFor("zeta.nc"), new WaterLevelLayout { Name = "zeta", StandardName = null });

        var error = Assert.Throws<CfConventionsException>(() => NetCdfWaterLevelGrid.Open(path));
        Assert.Contains("name the variable", error.Message);
        Assert.Contains("zeta(time, latitude, longitude)", error.Message);

        using var grid = NetCdfWaterLevelGrid.Open(path, new NetCdfWaterLevelGridOptions { VariableName = "zeta" });
        Assert.Equal("zeta", grid.VariableName);
        Assert.Null(grid.StandardName);
        Assert.Equal(WaterLevel(0, 0, 1), grid.ReadHeights(1, Ct)[0], 4);
    }

    [Fact]
    public void A_variable_the_file_lacks_is_reported()
    {
        var path = WriteWaterLevelNetCdf4(PathFor("zos.nc"));

        var error = Assert.Throws<CfConventionsException>(() => NetCdfWaterLevelGrid.Open(path, new NetCdfWaterLevelGridOptions { VariableName = "eta" }));

        Assert.Contains("no variable 'eta'", error.Message);
    }

    [Theory]
    [InlineData("cm", 100)]
    [InlineData("mm", 1000)]
    [InlineData("ft", 1 / 0.3048)]
    [InlineData("meters", 1)]
    public void Units_convert_to_metres(string units, double perMetre)
    {
        var path = WriteWaterLevelNetCdf4(PathFor("units.nc"), new WaterLevelLayout { Units = units, PerMetre = perMetre });

        using var grid = NetCdfWaterLevelGrid.Open(path);

        Assert.Equal(units, grid.Units);
        Assert.Equal(WaterLevel(3, 1, 2), grid.ReadHeights(2, Ct)[3 * 6 + 1], 3);
    }

    [Fact]
    public void Missing_or_non_length_units_are_refused()
    {
        var none = WriteWaterLevelNetCdf4(PathFor("none.nc"), new WaterLevelLayout { Units = null });
        var seconds = WriteWaterLevelNetCdf4(PathFor("s.nc"), new WaterLevelLayout { Units = "s" });

        Assert.Contains("has no units", Assert.Throws<CfConventionsException>(() => NetCdfWaterLevelGrid.Open(none)).Message);
        Assert.Contains("units 's'", Assert.Throws<CfConventionsException>(() => NetCdfWaterLevelGrid.Open(seconds)).Message);
    }

    [Fact]
    public void Scale_offset_and_fill_value_are_applied()
    {
        var path = WriteWaterLevelNetCdf4(PathFor("packed.nc"), new WaterLevelLayout { Packed = true });

        using var grid = NetCdfWaterLevelGrid.Open(path);
        var heights = grid.ReadHeights(4, Ct);

        Assert.Equal(WaterLevel(2, 3, 4), heights[2 * 6 + 3], 3);
        Assert.True(float.IsNaN(heights[^1]));
    }

    [Fact]
    public void Packed_centimetres_scale_before_converting()
    {
        var path = WriteWaterLevelNetCdf3(PathFor("packed-cm.nc"), new WaterLevelLayout { Packed = true, Units = "cm", PerMetre = 100 });

        using var grid = NetCdfWaterLevelGrid.Open(path);

        Assert.Equal(WaterLevel(1, 1, 5), grid.ReadHeights(5, Ct)[1 * 6 + 1], 4);
    }

    [Fact]
    public void North_to_south_rows_and_0_to_360_longitudes_are_normalised()
    {
        var path = WriteWaterLevelNetCdf3(PathFor("n2s.nc"), new WaterLevelLayout { NorthToSouth = true, Longitudes0To360 = true });

        using var grid = NetCdfWaterLevelGrid.Open(path);
        var heights = grid.ReadHeights(2, Ct);

        Assert.Equal(50.0, grid.Grid.OriginLatitude, 4);
        Assert.Equal(-1.5, grid.Grid.OriginLongitude, 4);
        Assert.Equal(0.1, grid.Grid.SpacingLatitudinal, 4);
        Assert.Equal(WaterLevel(0, 0, 2), heights[0], 4);
        Assert.Equal(WaterLevel(3, 0, 2), heights[3 * 6], 4);
        Assert.True(float.IsNaN(heights[^1]), "The north-east node is still the missing one.");
    }

    [Fact]
    public void A_global_0_to_360_grid_is_rotated_to_minus_180()
    {
        var global = new Grid(-10, 0, 90, 2, 4, Steps: 2);
        var path = WriteWaterLevelNetCdf4(PathFor("global.nc"), new WaterLevelLayout(), global);

        using var grid = NetCdfWaterLevelGrid.Open(path);
        var heights = grid.ReadHeights(0, Ct);

        Assert.Equal(-180, grid.Grid.OriginLongitude, 6);
        Assert.Equal(WaterLevel(0, 2, 0), heights[0], 4);
        Assert.Equal(WaterLevel(0, 0, 0), heights[2], 4);
    }

    [Fact]
    public void A_length_one_depth_is_allowed()
    {
        var path = WriteWaterLevelNetCdf4(PathFor("depth1.nc"), new WaterLevelLayout { Levels = 1 });

        using var grid = NetCdfWaterLevelGrid.Open(path);

        Assert.Equal(WaterLevel(1, 2, 3), grid.ReadHeights(3, Ct)[1 * 6 + 2], 4);
    }

    [Fact]
    public void Several_levels_are_refused()
    {
        var path = WriteWaterLevelNetCdf4(PathFor("depth3.nc"), new WaterLevelLayout { Levels = 3 });

        var error = Assert.Throws<NotSupportedException>(() => NetCdfWaterLevelGrid.Open(path));

        Assert.Contains("3 levels along 'depth'", error.Message);
    }

    [Fact]
    public void A_curvilinear_grid_is_refused()
    {
        var path = WriteCurvilinearWaterLevelNetCdf4(PathFor("roms.nc"));

        var error = Assert.Throws<RegridRequiredException>(() => NetCdfWaterLevelGrid.Open(path, new NetCdfWaterLevelGridOptions { VariableName = "zeta" }));

        Assert.Contains("curvilinear", error.Message);
        Assert.Contains("S-104 Edition 2.0.0 allows only data coding format 2", error.Message);
    }

    [Fact]
    public void An_unstructured_mesh_is_refused()
    {
        var path = WriteUnstructuredWaterLevelNetCdf4(PathFor("fvcom.nc"));

        var error = Assert.Throws<RegridRequiredException>(() => NetCdfWaterLevelGrid.Open(path));

        Assert.Contains("unstructured mesh", error.Message);
        Assert.Contains("S-104 Edition 2.0.0 allows only data coding format 2", error.Message);
        Assert.DoesNotContain("weather", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_regional_grid_across_the_antimeridian_is_refused_without_naming_weather()
    {
        var path = WriteWaterLevelNetCdf4(PathFor("dateline.nc"), grid: new Grid(50.0, 179.8, 0.1, 4, 6, Steps: 2, StepHours: 1));

        var error = Assert.Throws<UnsupportedGridException>(() => NetCdfWaterLevelGrid.Open(path));

        Assert.Contains("antimeridian", error.Message);
        Assert.DoesNotContain("weather", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Uneven_times_are_read_as_they_are()
    {
        var path = WriteWaterLevelNetCdf4(PathFor("uneven.nc"), new WaterLevelLayout { Hours = [0, 1, 3, 4] });

        using var grid = NetCdfWaterLevelGrid.Open(path);

        Assert.Equal([Run, Run.AddHours(1), Run.AddHours(3), Run.AddHours(4)], grid.Times);
    }

    [Fact]
    public void Reference_and_creation_times_come_from_the_attributes()
    {
        var path = WriteWaterLevelNetCdf4(PathFor("meta.nc"), new WaterLevelLayout
        {
            GlobalAttributes = new()
            {
                ["forecast_reference_time"] = "2026-10-24T18:00:00Z",
                ["date_created"] = "2026-10-24T21:30:00Z",
            },
        });

        using var grid = NetCdfWaterLevelGrid.Open(path);

        Assert.Equal(new DateTime(2026, 10, 24, 18, 0, 0, DateTimeKind.Utc), grid.ReferenceTime);
        Assert.Equal(new DateTime(2026, 10, 24, 21, 30, 0, DateTimeKind.Utc), grid.DateCreated);
        Assert.Null(grid.DateIssued);
        Assert.Equal("Synthetic ocean model", grid.Source);
    }

    [Fact]
    public void A_wave_file_has_no_water_level()
    {
        var path = WriteWaveNetCdf4(PathFor("waves.nc"));

        var error = Assert.Throws<CfConventionsException>(() => NetCdfWaterLevelGrid.Open(path));

        Assert.Contains("water level standard_name", error.Message);
    }

    [Fact]
    public void A_time_index_outside_the_times_throws()
    {
        using var grid = NetCdfWaterLevelGrid.Open(WriteWaterLevelNetCdf4(PathFor("zos.nc")));

        Assert.Throws<ArgumentOutOfRangeException>(() => grid.ReadHeights(7, Ct));
    }
}
