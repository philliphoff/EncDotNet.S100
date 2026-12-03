using EncDotNet.S100.Datasets.NetCdf;
using EncDotNet.S100.Datasets.Pipelines.Conversion;
using EncDotNet.S100.Datasets.S104;
using EncDotNet.S100.Datasets.S104.Validation;
using EncDotNet.S100.Datasets.S104.Writing;
using EncDotNet.S100.Hdf5.PureHdf;
using EncDotNet.S100.Pipelines.Coverage;
using static EncDotNet.S100.TestSupport.NetCdfFixtures;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// <see cref="NetCdfWaterLevelConverter"/> with a gridded datum offset
/// (<see cref="S104ConversionOptions.DatumOffsetGrid"/>, #1845): offsets
/// interpolated bilinearly at each node, strict about coverage and range.
/// </summary>
public sealed class NetCdfWaterLevelDatumOffsetGridTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("s104-offset-grid-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string PathFor(string name) => Path.Combine(_directory, name);

    private static S104ConversionOptions Msl => new() { VerticalDatum = 3 };

    private DatumOffsetGrid OffsetGrid(DatumOffsetLayout? layout = null, string name = "offset.nc") =>
        DatumOffsetGrid.Open(WriteDatumOffsetNetCdf(PathFor(name), layout));

    private static S104ConversionOptions Lat(DatumOffsetGrid grid, BoundingBox? bounds = null) =>
        new() { VerticalDatum = 23, DatumOffsetGrid = grid, Bounds = bounds };

    private static (double Latitude, double Longitude) Node(WaterLevelCoverage coverage, int node) =>
        (coverage.OriginLatitude + (node / coverage.NumPointsLongitudinal * coverage.SpacingLatitudinal),
            coverage.OriginLongitude + (node % coverage.NumPointsLongitudinal * coverage.SpacingLongitudinal));

    [Fact]
    public void A_constant_grid_gives_the_same_heights_as_the_constant_offset()
    {
        using var grid = NetCdfWaterLevelGrid.Open(WriteWaterLevelNetCdf4(PathFor("zos.nc")));
        var constant = NetCdfWaterLevelConverter.Convert(grid, new S104ConversionOptions { VerticalDatum = 23, DatumOffset = 1.2 }, Ct);

        var gridded = NetCdfWaterLevelConverter.Convert(grid, Lat(OffsetGrid(new DatumOffsetLayout { Offset = (_, _) => 1.2 })), Ct);

        for (int step = 0; step < constant.Dataset.Coverages.Count; step++)
        {
            var expected = constant.Dataset.Coverages[step].Values;
            var actual = gridded.Dataset.Coverages[step].Values;
            for (int node = 0; node < expected.Length; node++)
            {
                Assert.Equal(expected[node].Trend, actual[node].Trend);
                if (float.IsNaN(expected[node].Height))
                {
                    Assert.True(float.IsNaN(actual[node].Height));
                }
                else
                {
                    Assert.Equal(expected[node].Height, actual[node].Height, 5);
                }
            }
        }

        Assert.Equal(new DatumOffsetRange(1.2, 1.2), constant.DatumOffsets);
        Assert.Equal(1.2, gridded.DatumOffsets?.Minimum ?? double.NaN, 6);
        Assert.Equal(1.2, gridded.DatumOffsets?.Maximum ?? double.NaN, 6);
    }

    [Fact]
    public void A_sloped_grid_gives_the_analytic_bilinear_offset_at_each_node_and_leaves_fill_and_trends()
    {
        using var grid = NetCdfWaterLevelGrid.Open(WriteWaterLevelNetCdf4(PathFor("zos.nc")));
        var plain = NetCdfWaterLevelConverter.Convert(grid, Msl, Ct).Dataset;

        var result = NetCdfWaterLevelConverter.Convert(grid, Lat(OffsetGrid()), Ct);

        var shifted = result.Dataset;
        Assert.Equal(23, shifted.VerticalDatum);
        int moved = 0;
        double minimum = double.PositiveInfinity, maximum = double.NegativeInfinity;
        for (int step = 0; step < plain.Coverages.Count; step++)
        {
            var before = plain.Coverages[step];
            var after = shifted.Coverages[step];
            for (int node = 0; node < before.Values.Length; node++)
            {
                Assert.Equal(before.Values[node].Trend, after.Values[node].Trend);
                if (float.IsNaN(before.Values[node].Height))
                {
                    Assert.True(float.IsNaN(after.Values[node].Height));
                    continue;
                }

                var (latitude, longitude) = Node(after, node);
                double offset = SlopedOffset(latitude, longitude);
                Assert.Equal(before.Values[node].Height + offset, after.Values[node].Height, 4);
                minimum = Math.Min(minimum, offset);
                maximum = Math.Max(maximum, offset);
                moved++;
            }
        }

        Assert.Equal(7 * 23, moved);
        Assert.True(float.IsNaN(shifted.Coverages[4].Values[^1].Height));
        var range = Assert.NotNull(result.DatumOffsets);
        Assert.Equal(minimum, range.Minimum, 5);
        Assert.Equal(maximum, range.Maximum, 5);
        Assert.NotEqual(range.Minimum, range.Maximum, 3);

        var readBack = S104DatasetReaderRoundTrip(shifted);
        Assert.Equal(23, readBack.VerticalDatum);
        Assert.Equal(S104GriddedWriter.HeightFillValue, readBack.Coverages[4].Values[^1].Height);
        Assert.Equal(shifted.Coverages[4].Values[7].Height, readBack.Coverages[4].Values[7].Height, 4);
        Assert.Equal(shifted.MethodWaterLevelProduct, readBack.MethodWaterLevelProduct);
        Assert.Empty(S104DatasetRules.Default.Run(readBack).Findings);
    }

    [Fact]
    public void The_method_records_the_file_variable_interpolation_and_range()
    {
        using var grid = NetCdfWaterLevelGrid.Open(WriteWaterLevelNetCdf4(PathFor("zos.nc")));

        var result = NetCdfWaterLevelConverter.Convert(grid, Lat(OffsetGrid(name: "msl_lat.nc")), Ct);

        var range = Assert.NotNull(result.DatumOffsets);
        var method = result.Dataset.MethodWaterLevelProduct;
        Assert.Contains(
            "and moved to vertical datum 23 (Lowest Astronomical Tide) by a gridded datum offset from file msl_lat.nc, variable msl_above_lat, interpolated bilinearly at each node " +
            "(written height = model height + offset, the offset being the height of the model's datum above it; offsets applied ",
            method);
        Assert.Contains(FormattableString.Invariant($"offsets applied {range.Minimum:+0.###} m to {range.Maximum:+0.###} m)"), method);
        Assert.DoesNotContain(_directory, method);
        Assert.EndsWith("(EncDotNet.S100). Not an official product; not for navigation.", method);
    }

    [Fact]
    public void A_regridded_mesh_gets_the_offset_at_each_regular_node()
    {
        var path = WriteRegridMesh(PathFor("adcirc.nc"), MeshConnectivity.Adcirc);
        using var grid = NetCdfWaterLevelGrid.Open(path, new NetCdfWaterLevelGridOptions { RegridCellSize = 0.01 });
        var plain = NetCdfWaterLevelConverter.Convert(grid, Msl, Ct).Dataset;

        var shifted = NetCdfWaterLevelConverter.Convert(grid, Lat(OffsetGrid()), Ct).Dataset;

        Assert.Contains("interpolated linearly", shifted.MethodWaterLevelProduct);
        Assert.Contains("gridded datum offset", shifted.MethodWaterLevelProduct);
        int moved = 0, filled = 0;
        var before = plain.Coverages[1];
        var after = shifted.Coverages[1];
        for (int node = 0; node < before.Values.Length; node++)
        {
            Assert.Equal(before.Values[node].Trend, after.Values[node].Trend);
            if (float.IsNaN(before.Values[node].Height))
            {
                Assert.True(float.IsNaN(after.Values[node].Height));
                filled++;
                continue;
            }

            var (latitude, longitude) = Node(after, node);
            Assert.Equal(before.Values[node].Height + SlopedOffset(latitude, longitude), after.Values[node].Height, 4);
            moved++;
        }

        Assert.True(moved > 100 && filled > 0, $"{moved} moved, {filled} filled");
        Assert.Empty(S104DatasetRules.Default.Run(S104DatasetReaderRoundTrip(shifted)).Findings);
    }

    [Fact]
    public void A_fill_node_needs_no_offset()
    {
        // Offset node (6, 9) is the only one next to the water level grid's
        // north-east node, which is a fill value at every time.
        using var grid = NetCdfWaterLevelGrid.Open(WriteWaterLevelNetCdf4(PathFor("zos.nc")));

        var dataset = NetCdfWaterLevelConverter.Convert(grid, Lat(OffsetGrid(new DatumOffsetLayout { Missing = [(6, 9)] })), Ct).Dataset;

        Assert.All(dataset.Coverages, c => Assert.True(float.IsNaN(c.Values[^1].Height)));
        Assert.Equal(23 * 7, dataset.Coverages.Sum(c => c.Values.Count(v => float.IsFinite(v.Height))));
    }

    [Fact]
    public void A_node_next_to_a_missing_offset_is_refused()
    {
        // Offset node (1, 1), at 49.97°N 1.53°W, shares the interpolation at
        // the water level grid's south-west node, 50.0°N 1.5°W.
        using var grid = NetCdfWaterLevelGrid.Open(WriteWaterLevelNetCdf4(PathFor("zos.nc")));
        var offsets = OffsetGrid(new DatumOffsetLayout { Missing = [(1, 1)] });

        var error = Assert.Throws<GridConversionException>(() => NetCdfWaterLevelConverter.Convert(grid, Lat(offsets), Ct));

        Assert.Equal(GridConversionError.DatumOffsetUnavailable, error.Error);
        Assert.Contains("1 of the 23 grid nodes written with a water level have no datum offset: 0 lie outside the datum offset grid and 1 interpolate from a missing offset", error.Message);
        Assert.Contains("The first is at latitude 50, longitude -1.5 (next to a missing offset)", error.Message);
        Assert.StartsWith(error.Detail, error.Message);
    }

    [Fact]
    public void Nodes_outside_the_grid_are_refused_and_a_box_inside_it_converts()
    {
        using var grid = NetCdfWaterLevelGrid.Open(WriteWaterLevelNetCdf4(PathFor("zos.nc")));
        var offsets = OffsetGrid(new DatumOffsetLayout { Grid = new Grid(50.0, -1.5, 0.1, 3, 6, Steps: 1) });

        var error = Assert.Throws<GridConversionException>(() => NetCdfWaterLevelConverter.Convert(grid, Lat(offsets), Ct));

        Assert.Equal(GridConversionError.DatumOffsetUnavailable, error.Error);
        Assert.Contains("5 of the 23 grid nodes written with a water level have no datum offset: 5 lie outside the datum offset grid and 0 interpolate", error.Message);
        Assert.Contains("(outside the grid)", error.Message);
        Assert.Contains("-1.5,50,-1,50.2 (west,south,east,north)", error.Message);

        var boxed = NetCdfWaterLevelConverter.Convert(grid, Lat(offsets, new BoundingBox(49.95, -1.55, 50.25, -0.95)), Ct);
        Assert.Equal(3, boxed.Grid.NumRows);
    }

    [Theory]
    [InlineData(25.0)]
    [InlineData(-20.5)]
    public void An_offset_over_the_bound_at_a_node_written_is_refused(double value)
    {
        using var grid = NetCdfWaterLevelGrid.Open(WriteWaterLevelNetCdf4(PathFor("zos.nc")));

        var error = Assert.Throws<GridConversionException>(
            () => NetCdfWaterLevelConverter.Convert(grid, Lat(OffsetGrid(new DatumOffsetLayout { Offset = (_, _) => value })), Ct));

        Assert.Equal(GridConversionError.DatumOffsetOutOfRange, error.Error);
        Assert.Contains("23 of the 23 grid nodes written with a water level an offset over 20 m either way", error.Message);
    }

    [Fact]
    public void An_offset_over_the_bound_only_at_a_fill_node_is_accepted()
    {
        using var grid = NetCdfWaterLevelGrid.Open(WriteWaterLevelNetCdf4(PathFor("zos.nc")));

        var dataset = NetCdfWaterLevelConverter.Convert(
            grid, Lat(OffsetGrid(new DatumOffsetLayout { Offset = (lat, lon) => lat > 50.26 && lon > -1.03 ? 99 : 1 })), Ct).Dataset;

        Assert.Equal(WaterLevel(0, 0, 0) + 1, dataset.Coverages[0].Values[0].Height, 4);
    }

    [Theory]
    [InlineData("cm", 100.0)]
    [InlineData("ft", 1 / 0.3048)]
    public void Offsets_in_other_length_units_give_the_same_heights(string units, double perMetre)
    {
        using var grid = NetCdfWaterLevelGrid.Open(WriteWaterLevelNetCdf4(PathFor("zos.nc")));
        var metres = NetCdfWaterLevelConverter.Convert(grid, Lat(OffsetGrid(name: "m.nc")), Ct).Dataset;

        var other = NetCdfWaterLevelConverter.Convert(
            grid, Lat(OffsetGrid(new DatumOffsetLayout { Units = units, PerMetre = perMetre }, $"{units}.nc")), Ct).Dataset;

        Assert.Equal(metres.Coverages[3].Values[9].Height, other.Coverages[3].Values[9].Height, 4);
    }

    [Fact]
    public void A_0_to_360_offset_grid_samples_minus_180_to_180_water_levels()
    {
        using var grid = NetCdfWaterLevelGrid.Open(WriteWaterLevelNetCdf4(PathFor("zos.nc")));
        var normal = NetCdfWaterLevelConverter.Convert(grid, Lat(OffsetGrid()), Ct).Dataset;
        var read = OffsetGrid(new DatumOffsetLayout { Longitudes0To360 = true }, "east.nc");

        // The reader normalises to −180..180; a grid built in 0..360 directly
        // samples the same values, modulo 360°.
        var spec = DatumOffsetGridSpec;
        var east = new DatumOffsetGrid(
            new GridMetadata
            {
                NumRows = spec.Rows,
                NumColumns = spec.Columns,
                OriginLatitude = spec.South,
                OriginLongitude = spec.West + 360,
                SpacingLatitudinal = spec.Spacing,
                SpacingLongitudinal = spec.Spacing,
            },
            read.Offsets,
            "east.nc",
            read.VariableName);
        var shifted = NetCdfWaterLevelConverter.Convert(grid, Lat(east), Ct).Dataset;

        for (int node = 0; node < normal.Coverages[2].Values.Length; node++)
        {
            Assert.Equal(normal.Coverages[2].Values[node].Height, shifted.Coverages[2].Values[node].Height, 5);
        }
    }

    [Fact]
    public void A_0_to_360_water_level_grid_reads_against_a_minus_180_to_180_offset_grid()
    {
        using var plain = NetCdfWaterLevelGrid.Open(WriteWaterLevelNetCdf4(PathFor("zos.nc")));
        using var wrapped = NetCdfWaterLevelGrid.Open(WriteWaterLevelNetCdf4(PathFor("zos360.nc"), new WaterLevelLayout { Longitudes0To360 = true }));
        var offsets = OffsetGrid();

        var expected = NetCdfWaterLevelConverter.Convert(plain, Lat(offsets), Ct).Dataset;
        var actual = NetCdfWaterLevelConverter.Convert(wrapped, Lat(offsets), Ct).Dataset;

        Assert.Equal(expected.Coverages[1].Values.Select(v => v.Height), actual.Coverages[1].Values.Select(v => v.Height));
    }

    [Fact]
    public void TrySample_works_in_any_longitude_frame_and_across_a_global_grids_seam()
    {
        var regional = new DatumOffsetGrid(
            new GridMetadata { NumRows = 2, NumColumns = 2, OriginLatitude = 10, OriginLongitude = 350, SpacingLatitudinal = 1, SpacingLongitudinal = 1 },
            [0f, 1f, 2f, 3f]);
        Assert.True(regional.TrySample(10.5, -9.5, out double inside));
        Assert.Equal(1.5, inside, 9);
        Assert.True(regional.TrySample(10.5, 350.5, out double same));
        Assert.Equal(1.5, same, 9);
        Assert.False(regional.TrySample(10.5, -8.5, out double outside));
        Assert.True(double.IsNaN(outside));
        Assert.False(regional.TrySample(12, 350, out _));

        // Four columns 90° apart go all the way round: 315°E (−45°) lies
        // half way between the last column (270°E) and the first (0°E).
        var global = new DatumOffsetGrid(
            new GridMetadata { NumRows = 1, NumColumns = 4, OriginLatitude = 0, OriginLongitude = 0, SpacingLatitudinal = 1, SpacingLongitudinal = 90 },
            [0f, 1f, 2f, 3f]);
        Assert.True(global.TrySample(0, -45, out double seam));
        Assert.Equal(1.5, seam, 9);
        Assert.True(global.TrySample(0, 135, out double middle));
        Assert.Equal(1.5, middle, 9);
    }

    [Fact]
    public void A_missing_offset_with_no_share_of_the_interpolation_doesnt_count()
    {
        var grid = new DatumOffsetGrid(
            new GridMetadata { NumRows = 2, NumColumns = 2, OriginLatitude = 0, OriginLongitude = 0, SpacingLatitudinal = 1, SpacingLongitudinal = 1 },
            [5f, float.NaN, 7f, 8f]);

        Assert.True(grid.TrySample(0, 0, out double node));
        Assert.Equal(5, node);
        Assert.True(grid.TrySample(0.5, 0, out double edge));
        Assert.Equal(6, edge, 9);
        Assert.False(grid.TrySample(0.5, 0.5, out _));
    }

    [Fact]
    public void A_constant_offset_with_a_grid_is_refused()
    {
        using var grid = NetCdfWaterLevelGrid.Open(WriteWaterLevelNetCdf4(PathFor("zos.nc")));

        var error = Assert.Throws<ArgumentException>(() => NetCdfWaterLevelConverter.Convert(
            grid, new S104ConversionOptions { VerticalDatum = 23, DatumOffset = 1, DatumOffsetGrid = OffsetGrid() }, Ct));

        Assert.Contains("not both", error.Message);
    }

    [Fact]
    public void An_offset_grid_needs_one_offset_per_node()
    {
        var grid = new GridMetadata { NumRows = 2, NumColumns = 2, OriginLatitude = 0, OriginLongitude = 0, SpacingLatitudinal = 1, SpacingLongitudinal = 1 };

        Assert.Throws<ArgumentException>(() => new DatumOffsetGrid(grid, [1f, 2f, 3f]));
        Assert.Throws<ArgumentException>(() => new DatumOffsetGrid(
            new GridMetadata { NumRows = 2, NumColumns = 2, OriginLatitude = 0, OriginLongitude = 0, SpacingLatitudinal = 0, SpacingLongitudinal = 1 }, [1f, 2f, 3f, 4f]));
    }

    private static S104Dataset S104DatasetReaderRoundTrip(S104Dataset dataset)
    {
        var path = Path.Combine(Path.GetTempPath(), $"s104-offset-grid-{Guid.NewGuid():N}.h5");
        try
        {
            PureHdfWriter.Write(S104GriddedWriter.Encode(dataset), path);
            using var file = PureHdfFile.Open(path);
            return Assert.IsType<S104DatasetData.GriddedCoverage>(S104DatasetReader.ReadAny(file)).Dataset;
        }
        finally
        {
            File.Delete(path);
        }
    }
}
