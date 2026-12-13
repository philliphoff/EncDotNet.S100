using EncDotNet.S100.Datasets.NetCdf;
using EncDotNet.S100.Datasets.Pipelines.Conversion;
using EncDotNet.S100.Datasets.S104;
using EncDotNet.S100.Datasets.S104.Validation;
using EncDotNet.S100.Datasets.S104.Writing;
using EncDotNet.S100.Hdf5.PureHdf;
using static EncDotNet.S100.TestSupport.NetCdfFixtures;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// <see cref="NetCdfWaterLevelConverter"/> (#1845): NetCDF water level grids
/// to S-104 regular-grid datasets, with the times, area, trends, issue time
/// and metadata a host would otherwise work out itself.
/// </summary>
public sealed class NetCdfWaterLevelConverterTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("s104-netcdf-convert-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateTime Start => WaterLevelGrid.Times[0];

    private string PathFor(string name) => Path.Combine(_directory, name);

    private static S104ConversionOptions Msl => new() { VerticalDatum = 3 };

    [Fact]
    public void A_regridded_curvilinear_grid_converts_with_interpolated_heights_trends_and_method()
    {
        var path = WriteRegridCurvilinearNetCdf4(PathFor("roms.nc"));
        using var grid = NetCdfWaterLevelGrid.Open(path, new NetCdfWaterLevelGridOptions { RegridCellSize = 0.01 });

        var result = NetCdfWaterLevelConverter.Convert(grid, new S104ConversionOptions { VerticalDatum = 3, TrendThreshold = 0.05 }, Ct);

        var dataset = result.Dataset;
        Assert.Equal(2, dataset.DataCodingFormat);
        Assert.Contains(
            "converted to metres, interpolated linearly (bilinearly within the cells of the model's curvilinear grid, without extrapolation) to a regular grid of 0.01° cells and not moved to another datum",
            dataset.MethodWaterLevelProduct);
        Assert.Equal(grid.Grid.NumRows, result.Grid.NumRows);
        Assert.Equal(grid.Grid.NumColumns, result.Grid.NumColumns);
        Assert.Equal(3, dataset.Coverages.Count);

        var expected = grid.ReadHeights(2, Ct);
        var last = dataset.Coverages[2].Values;
        int increasing = 0, unknownNearDry = 0;
        for (int node = 0; node < last.Length; node++)
        {
            if (float.IsNaN(expected[node]))
            {
                Assert.True(float.IsNaN(last[node].Height));
                continue;
            }

            Assert.Equal(expected[node], last[node].Height, 5);

            // The level rises 0.1 m an hour, above the 0.05 m/h threshold; a
            // node whose only neighbouring step is missing has no trend.
            var firstValue = dataset.Coverages[0].Values[node];
            if (firstValue.Trend == S104WaterLevelTrends.Unknown)
            {
                unknownNearDry++;
            }
            else
            {
                Assert.Equal(S104WaterLevelTrends.Increasing, firstValue.Trend);
                increasing++;
            }
        }

        Assert.True(increasing > 100);
        Assert.True(unknownNearDry > 2, "Nodes next to the point dry at step 1 have no trend at step 0.");
        Assert.True(S104DatasetRules.Default.Run(dataset).IsValid);
    }

    [Fact]
    public void Converts_every_time_and_node_with_the_metadata()
    {
        var path = WriteWaterLevelNetCdf4(PathFor("zos.nc"), new WaterLevelLayout
        {
            GlobalAttributes = new() { ["title"] = "Solent model", ["forecast_reference_time"] = "2026-10-24T18:00:00Z" },
        });
        using var grid = NetCdfWaterLevelGrid.Open(path);

        var result = NetCdfWaterLevelConverter.Convert(grid, new S104ConversionOptions { VerticalDatum = 3, SourceName = "zos.nc" }, Ct);

        var dataset = result.Dataset;
        Assert.Equal(2, dataset.DataCodingFormat);
        Assert.Equal(4326, dataset.HorizontalCRS);
        Assert.Equal(3, dataset.VerticalDatum);
        Assert.Equal(S104ConversionOptions.DefaultDataDynamicity, dataset.DataDynamicity);
        Assert.Equal(S104ConversionOptions.DefaultTrendThreshold, dataset.WaterLevelTrendThreshold);
        Assert.Equal(S104WaterLevelTrends.DefaultTrendIntervalMinutes, dataset.TrendInterval);
        Assert.Equal(
            $"{NetCdfWaterLevelConverter.MethodPrefix} (Solent model): zos.nc, variable zos, standard_name sea_surface_height_above_geoid, " +
            "converted to metres and not moved to another datum (EncDotNet.S100). Not an official product; not for navigation.",
            dataset.MethodWaterLevelProduct);

        Assert.Equal(WaterLevelGrid.Times, result.Times);
        Assert.Equal(TimeSpan.FromHours(1), result.Step);
        Assert.Equal((4, 6), (result.Grid.NumRows, result.Grid.NumColumns));
        Assert.Equal(50.0, result.Grid.OriginLatitude, 5);
        Assert.Equal(-1.5, result.Grid.OriginLongitude, 5);
        Assert.Equal(7, dataset.Coverages.Count);
        Assert.Equal(WaterLevel(2, 3, 4), dataset.Coverages[4].Values[(2 * 6) + 3].Height, 4);
        Assert.True(float.IsNaN(dataset.Coverages[4].Values[^1].Height));
        Assert.Equal(S104WaterLevelTrends.Unknown, dataset.Coverages[4].Values[^1].Trend);

        // The tide rises 0.25 m/h at the start and falls near 6 h.
        Assert.Equal(S104WaterLevelTrends.Increasing, dataset.Coverages[0].Values[0].Trend);
        Assert.Equal(S104WaterLevelTrends.Steady, dataset.Coverages[3].Values[0].Trend);
        Assert.Equal(S104WaterLevelTrends.Decreasing, dataset.Coverages[6].Values[0].Trend);

        Assert.Equal(new DateTime(2026, 10, 24, 18, 0, 0, DateTimeKind.Utc), result.IssueTime);
        Assert.Equal(IssueTimeSource.ForecastReferenceTime, result.IssueTimeSource);
        Assert.Equal(("20261024", "180000Z"), (dataset.IssueDate, dataset.IssueTime));

        var report = S104DatasetRules.Default.Run(S104DatasetReaderRoundTrip(dataset));
        Assert.Empty(report.Findings);
    }

    [Fact]
    public void The_method_names_the_host_and_leaves_out_a_missing_source()
    {
        using var grid = NetCdfWaterLevelGrid.Open(WriteWaterLevelNetCdf3(PathFor("zos3.nc")));

        var result = NetCdfWaterLevelConverter.Convert(grid, new S104ConversionOptions { VerticalDatum = 3, ConvertedBy = "SoundCharts for ArcGIS" }, Ct);

        var method = result.Dataset.MethodWaterLevelProduct;
        Assert.StartsWith(NetCdfWaterLevelConverter.MethodPrefix, method);
        Assert.Contains("): variable zos, standard_name sea_surface_height_above_geoid, ", method);
        Assert.EndsWith(
            "converted to metres and not moved to another datum (SoundCharts for ArcGIS). Not an official product; not for navigation.",
            method);
    }

    [Fact]
    public void Bounds_from_to_and_step_cut_the_grid_and_times()
    {
        using var grid = NetCdfWaterLevelGrid.Open(WriteWaterLevelNetCdf4(PathFor("zos.nc")));

        var result = NetCdfWaterLevelConverter.Convert(grid, new S104ConversionOptions
        {
            VerticalDatum = 3,
            Bounds = new BoundingBox(50.05, -1.35, 50.25, -1.05),
            From = Start.AddHours(1),
            To = Start.AddHours(5),
            Step = TimeSpan.FromHours(2),
            DataDynamicity = 3,
            TrendThreshold = 0.1,
        }, Ct);

        Assert.Equal([Start.AddHours(1), Start.AddHours(3), Start.AddHours(5)], result.Times);
        Assert.Equal(TimeSpan.FromHours(2), result.Step);
        Assert.Equal((2, 3), (result.Grid.NumRows, result.Grid.NumColumns));
        Assert.Equal(50.1, result.Grid.OriginLatitude, 5);
        Assert.Equal(-1.3, result.Grid.OriginLongitude, 5);
        var dataset = result.Dataset;
        Assert.Equal(3, dataset.DataDynamicity);
        Assert.Equal(0.1, dataset.WaterLevelTrendThreshold);
        Assert.All(dataset.Coverages, c => Assert.Equal((50.1, -1.3, 2, 3), (Math.Round(c.OriginLatitude, 5), Math.Round(c.OriginLongitude, 5), c.NumPointsLatitudinal, c.NumPointsLongitudinal)));
        Assert.Equal(WaterLevel(1, 2, 3), dataset.Coverages[1].Values[0].Height, 4);
        Assert.Equal(WaterLevel(2, 4, 3), dataset.Coverages[1].Values[(1 * 3) + 2].Height, 4);
    }

    [Fact]
    public void Times_of_unspecified_kind_are_read_as_utc()
    {
        using var grid = NetCdfWaterLevelGrid.Open(WriteWaterLevelNetCdf4(PathFor("zos.nc")));

        var result = NetCdfWaterLevelConverter.Convert(grid, new S104ConversionOptions
        {
            VerticalDatum = 3,
            From = DateTime.SpecifyKind(Start.AddHours(5), DateTimeKind.Unspecified),
            IssueTime = new DateTime(2026, 10, 25, 0, 30, 0, DateTimeKind.Unspecified),
        }, Ct);

        Assert.Equal([Start.AddHours(5), Start.AddHours(6)], result.Times);
        Assert.Equal(DateTimeKind.Utc, result.IssueTime.Kind);
        Assert.Equal("003000Z", result.Dataset.IssueTime);
    }

    [Fact]
    public void Trends_use_the_files_own_neighbours_when_steps_are_skipped()
    {
        // At 0 h the tide rises 0.24 m in the first hour: increasing. Over
        // 0 h to 3 h (0.16 m/h) it would be steady; the file's own next step
        // gives the closer rate.
        using var grid = NetCdfWaterLevelGrid.Open(WriteWaterLevelNetCdf4(PathFor("zos.nc")));

        var result = NetCdfWaterLevelConverter.Convert(grid, new S104ConversionOptions { VerticalDatum = 3, Step = TimeSpan.FromHours(3) }, Ct);

        Assert.Equal(3, result.Dataset.Coverages.Count);
        Assert.Equal(S104WaterLevelTrends.Increasing, result.Dataset.Coverages[0].Values[0].Trend);
        Assert.Equal(S104WaterLevelTrends.Steady, result.Dataset.Coverages[1].Values[0].Trend);
    }

    [Fact]
    public void Trends_at_the_ends_of_a_time_range_use_the_times_outside_it()
    {
        using var grid = NetCdfWaterLevelGrid.Open(WriteWaterLevelNetCdf4(PathFor("zos.nc")));
        var all = NetCdfWaterLevelConverter.Convert(grid, Msl, Ct).Dataset;

        var cut = NetCdfWaterLevelConverter.Convert(grid, new S104ConversionOptions { VerticalDatum = 3, From = Start.AddHours(2), To = Start.AddHours(4) }, Ct).Dataset;

        Assert.Equal(
            all.Coverages.Skip(2).Take(3).Select(c => c.Values.Select(v => v.Trend).ToArray()),
            cut.Coverages.Select(c => c.Values.Select(v => v.Trend).ToArray()));
    }

    [Fact]
    public void Uneven_steps_are_refused_with_a_suggested_step()
    {
        using var grid = NetCdfWaterLevelGrid.Open(WriteWaterLevelNetCdf4(PathFor("uneven.nc"), new WaterLevelLayout { Hours = [0, 1, 2, 4, 6] }));

        var error = Assert.Throws<GridConversionException>(() => NetCdfWaterLevelConverter.Convert(grid, Msl, Ct));
        var stepped = NetCdfWaterLevelConverter.Convert(grid, new S104ConversionOptions { VerticalDatum = 3, From = Start.AddHours(2), Step = TimeSpan.FromHours(2) }, Ct);

        Assert.Equal(GridConversionError.UnevenSteps, error.Error);
        Assert.Equal(TimeSpan.FromHours(2), error.SuggestedStep);
        Assert.Equal(
            "The time steps are uneven: 60 min from 2026-10-25T00:00:00Z but 120 min from 2026-10-25T02:00:00Z. S-104 needs a uniform step",
            error.Detail);
        Assert.StartsWith(error.Detail, error.Message);
        Assert.Contains("120 min", error.Message);
        Assert.DoesNotContain("--", error.Message);
        Assert.Equal([Start.AddHours(2), Start.AddHours(4), Start.AddHours(6)], stepped.Times);
    }

    [Fact]
    public void A_step_the_file_cant_give_is_refused()
    {
        using var grid = NetCdfWaterLevelGrid.Open(WriteWaterLevelNetCdf4(PathFor("zos.nc")));

        var error = Assert.Throws<GridConversionException>(
            () => NetCdfWaterLevelConverter.Convert(grid, new S104ConversionOptions { VerticalDatum = 3, Step = TimeSpan.FromMinutes(90) }, Ct));

        Assert.Equal(GridConversionError.StepNotInFile, error.Error);
        Assert.Equal("The file has no time 90 min after 2026-10-25T00:00:00Z (the next is 2026-10-25T03:00:00Z)", error.Detail);
        Assert.Contains("multiple of the file's time step", error.Message);
        Assert.DoesNotContain("--", error.Message);
    }

    [Fact]
    public void A_step_that_isnt_whole_seconds_or_is_too_tooLongis_refused()
    {
        DateTime[] fractional = [Start, Start.AddMilliseconds(1500), Start.AddMilliseconds(3000)];
        DateTime[] tooLong = [Start, Start.AddHours(19), Start.AddHours(38)];

        var first = Assert.Throws<GridConversionException>(() => GridConversion.SelectTimes(fractional, null, null, null, "S-104"));
        var second = Assert.Throws<GridConversionException>(() => GridConversion.SelectTimes(tooLong, null, null, null, "S-104"));

        Assert.Equal(GridConversionError.StepNotEncodable, first.Error);
        Assert.Equal(GridConversionError.StepNotEncodable, second.Error);
        Assert.Equal("The file's time step is 1140 min; S-104 needs a whole number of seconds, at most 65535 (18 h 12 min).", second.Detail);
    }

    [Fact]
    public void Times_out_of_order_are_refused()
    {
        DateTime[] times = [Start, Start.AddHours(2), Start.AddHours(1)];

        var error = Assert.Throws<GridConversionException>(() => GridConversion.SelectTimes(times, null, null, null, "S-104"));

        Assert.Equal(GridConversionError.TimesNotIncreasing, error.Error);
        Assert.Equal(error.Message, error.Detail);
    }

    [Fact]
    public void An_empty_time_range_is_refused_naming_the_files_times()
    {
        using var grid = NetCdfWaterLevelGrid.Open(WriteWaterLevelNetCdf4(PathFor("zos.nc")));

        var error = Assert.Throws<GridConversionException>(
            () => NetCdfWaterLevelConverter.Convert(grid, new S104ConversionOptions { VerticalDatum = 3, From = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc) }, Ct));

        Assert.Equal(GridConversionError.NoTimeInRange, error.Error);
        Assert.Contains("the file runs from 2026-10-25T00:00:00Z to 2026-10-25T06:00:00Z", error.Message);
    }

    [Fact]
    public void A_box_outside_the_grid_is_refused_with_the_grids_extent()
    {
        using var grid = NetCdfWaterLevelGrid.Open(WriteWaterLevelNetCdf4(PathFor("zos.nc")));
        var box = new BoundingBox(10, 10, 11, 11);

        var error = Assert.Throws<GridConversionException>(
            () => NetCdfWaterLevelConverter.Convert(grid, new S104ConversionOptions { VerticalDatum = 3, Bounds = box }, Ct));

        Assert.Equal(GridConversionError.NoNodeInBounds, error.Error);
        Assert.Equal(box, error.Bounds);
        Assert.Equal("the grid's nodes span -1.5,50,-1,50.299999 (west,south,east,north).", error.Detail);
        Assert.Equal($"The bounding box 10,10,11,11 holds no grid node; {error.Detail}", error.Message);
    }

    [Fact]
    public void A_box_of_missing_heights_is_refused()
    {
        // The north-east node (50.3°N 1.0°W) is a fill value at every time.
        using var grid = NetCdfWaterLevelGrid.Open(WriteWaterLevelNetCdf4(PathFor("zos.nc")));

        var error = Assert.Throws<GridConversionException>(
            () => NetCdfWaterLevelConverter.Convert(grid, new S104ConversionOptions { VerticalDatum = 3, Bounds = new BoundingBox(50.25, -1.05, 50.35, -0.95) }, Ct));

        Assert.Equal(GridConversionError.NoValues, error.Error);
        Assert.Contains("every height is missing", error.Message);
    }

    [Theory]
    [InlineData("options")]
    [InlineData("reference")]
    [InlineData("issued")]
    [InlineData("created")]
    [InlineData("now")]
    public void The_issue_time_comes_from_the_options_then_the_files_attributes_then_now(string expected)
    {
        var attributes = new Dictionary<string, object>();
        if (expected is "reference" or "options")
            attributes["forecast_reference_time"] = "2026-10-24T18:00:00Z";
        if (expected is "reference" or "options" or "issued")
            attributes["date_issued"] = "2026-10-24T19:00:00Z";
        if (expected is not "now")
            attributes["date_created"] = "2026-10-24T20:00:00Z";
        using var grid = NetCdfWaterLevelGrid.Open(WriteWaterLevelNetCdf4(PathFor("zos.nc"), new WaterLevelLayout { GlobalAttributes = attributes }));
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 2, 8, 15, 30, 750, TimeSpan.Zero));
        var options = new S104ConversionOptions
        {
            VerticalDatum = 3,
            IssueTime = expected == "options" ? new DateTime(2026, 10, 25, 0, 30, 0, DateTimeKind.Utc) : null,
            TimeProvider = clock,
        };

        var result = NetCdfWaterLevelConverter.Convert(grid, options, Ct);

        var (source, time) = expected switch
        {
            "options" => (IssueTimeSource.Options, new DateTime(2026, 10, 25, 0, 30, 0)),
            "reference" => (IssueTimeSource.ForecastReferenceTime, new DateTime(2026, 10, 24, 18, 0, 0)),
            "issued" => (IssueTimeSource.DateIssued, new DateTime(2026, 10, 24, 19, 0, 0)),
            "created" => (IssueTimeSource.DateCreated, new DateTime(2026, 10, 24, 20, 0, 0)),
            _ => (IssueTimeSource.Now, new DateTime(2026, 12, 2, 8, 15, 30)),
        };
        Assert.Equal(source, result.IssueTimeSource);
        Assert.Equal(time, result.IssueTime);
        Assert.Equal(DateTimeKind.Utc, result.IssueTime.Kind);
    }

    [Theory]
    [InlineData(0, 5, 0.2)]
    [InlineData(3, 4, 0.2)]
    [InlineData(3, 6, 0.2)]
    [InlineData(3, 5, -0.1)]
    public void Out_of_range_options_are_refused(int datum, int dynamicity, double threshold)
    {
        using var grid = NetCdfWaterLevelGrid.Open(WriteWaterLevelNetCdf4(PathFor("zos.nc")));
        var options = new S104ConversionOptions { VerticalDatum = datum, DataDynamicity = dynamicity, TrendThreshold = threshold };

        Assert.Throws<ArgumentOutOfRangeException>(() => NetCdfWaterLevelConverter.Convert(grid, options, Ct));
    }

    [Fact]
    public void A_reversed_time_range_or_box_is_refused()
    {
        using var grid = NetCdfWaterLevelGrid.Open(WriteWaterLevelNetCdf4(PathFor("zos.nc")));

        Assert.Throws<ArgumentException>(() => NetCdfWaterLevelConverter.Convert(grid, new S104ConversionOptions { VerticalDatum = 3, From = Start.AddHours(2), To = Start }, Ct));
        Assert.Throws<ArgumentException>(() => NetCdfWaterLevelConverter.Convert(grid, new S104ConversionOptions { VerticalDatum = 3, Bounds = new BoundingBox(51, -1, 50, 0) }, Ct));
    }

    [Theory]
    [InlineData(1.2)]
    [InlineData(-0.35)]
    [InlineData(0.0)]
    public void A_datum_offset_moves_every_height_but_not_fill_values_or_trends(double offset)
    {
        using var grid = NetCdfWaterLevelGrid.Open(WriteWaterLevelNetCdf4(PathFor("zos.nc")));
        var plain = NetCdfWaterLevelConverter.Convert(grid, Msl, Ct).Dataset;

        var shifted = NetCdfWaterLevelConverter.Convert(grid, new S104ConversionOptions { VerticalDatum = 23, DatumOffset = offset }, Ct).Dataset;

        Assert.Equal(23, shifted.VerticalDatum);
        Assert.Equal(plain.Coverages.Count, shifted.Coverages.Count);
        int moved = 0;
        for (int step = 0; step < plain.Coverages.Count; step++)
        {
            var before = plain.Coverages[step].Values;
            var after = shifted.Coverages[step].Values;
            for (int node = 0; node < before.Length; node++)
            {
                Assert.Equal(before[node].Trend, after[node].Trend);
                if (float.IsNaN(before[node].Height))
                {
                    Assert.True(float.IsNaN(after[node].Height));
                    continue;
                }

                Assert.Equal((float)(before[node].Height + offset), after[node].Height);
                moved++;
            }
        }

        Assert.True(moved > 100);
        Assert.Equal(WaterLevel(2, 3, 4) + offset, shifted.Coverages[4].Values[(2 * 6) + 3].Height, 4);

        var readBack = S104DatasetReaderRoundTrip(shifted);
        Assert.Equal(23, readBack.VerticalDatum);
        Assert.Equal(S104GriddedWriter.HeightFillValue, readBack.Coverages[4].Values[^1].Height);
        Assert.Equal(WaterLevel(2, 3, 4) + offset, readBack.Coverages[4].Values[(2 * 6) + 3].Height, 4);
        Assert.Equal(shifted.MethodWaterLevelProduct, readBack.MethodWaterLevelProduct);
        Assert.Empty(S104DatasetRules.Default.Run(readBack).Findings);
    }

    [Theory]
    [InlineData(1.2, "moved to vertical datum 23 (Lowest Astronomical Tide) by a constant datum offset of +1.2 m (written height = model height + 1.2 m; the model's datum lies 1.2 m above it)")]
    [InlineData(-0.35, "moved to vertical datum 23 (Lowest Astronomical Tide) by a constant datum offset of -0.35 m (written height = model height - 0.35 m; the model's datum lies 0.35 m below it)")]
    [InlineData(0.0, "and not moved to another datum")]
    public void A_datum_offset_is_recorded_in_the_method(double offset, string expected)
    {
        using var grid = NetCdfWaterLevelGrid.Open(WriteWaterLevelNetCdf4(PathFor("zos.nc")));

        var dataset = NetCdfWaterLevelConverter.Convert(grid, new S104ConversionOptions { VerticalDatum = 23, DatumOffset = offset }, Ct).Dataset;

        Assert.Contains(expected, dataset.MethodWaterLevelProduct);
        Assert.EndsWith("(EncDotNet.S100). Not an official product; not for navigation.", dataset.MethodWaterLevelProduct);
    }

    [Fact]
    public void A_datum_offset_moves_the_heights_of_a_regridded_mesh()
    {
        var path = WriteRegridMesh(PathFor("adcirc.nc"), MeshConnectivity.Adcirc);
        using var grid = NetCdfWaterLevelGrid.Open(path, new NetCdfWaterLevelGridOptions { RegridCellSize = 0.01 });
        var plain = NetCdfWaterLevelConverter.Convert(grid, Msl, Ct).Dataset;

        var shifted = NetCdfWaterLevelConverter.Convert(grid, new S104ConversionOptions { VerticalDatum = 23, DatumOffset = -1.5 }, Ct).Dataset;

        Assert.Contains("interpolated linearly", shifted.MethodWaterLevelProduct);
        Assert.Contains("constant datum offset of -1.5 m", shifted.MethodWaterLevelProduct);
        int moved = 0, filled = 0;
        for (int node = 0; node < plain.Coverages[1].Values.Length; node++)
        {
            var before = plain.Coverages[1].Values[node];
            var after = shifted.Coverages[1].Values[node];
            Assert.Equal(before.Trend, after.Trend);
            if (float.IsNaN(before.Height))
            {
                Assert.True(float.IsNaN(after.Height));
                filled++;
            }
            else
            {
                Assert.Equal((float)(before.Height - 1.5), after.Height);
                moved++;
            }
        }

        Assert.True(moved > 100 && filled > 0, $"{moved} moved, {filled} filled");
        Assert.Empty(S104DatasetRules.Default.Run(S104DatasetReaderRoundTrip(shifted)).Findings);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(20.001)]
    [InlineData(-120)]
    public void A_datum_offset_that_isnt_finite_or_is_too_large_is_refused(double offset)
    {
        using var grid = NetCdfWaterLevelGrid.Open(WriteWaterLevelNetCdf4(PathFor("zos.nc")));

        var error = Assert.Throws<ArgumentOutOfRangeException>(
            () => NetCdfWaterLevelConverter.Convert(grid, new S104ConversionOptions { VerticalDatum = 23, DatumOffset = offset }, Ct));

        Assert.Contains("datum offset", error.Message);
    }

    [Theory]
    [InlineData(20.0)]
    [InlineData(-20.0)]
    public void A_datum_offset_at_the_bound_is_accepted(double offset)
    {
        using var grid = NetCdfWaterLevelGrid.Open(WriteWaterLevelNetCdf4(PathFor("zos.nc")));

        var dataset = NetCdfWaterLevelConverter.Convert(grid, new S104ConversionOptions { VerticalDatum = 23, DatumOffset = offset }, Ct).Dataset;

        Assert.Equal(WaterLevel(0, 0, 0) + offset, dataset.Coverages[0].Values[0].Height, 4);
    }

    [Theory]
    [InlineData(float.NaN, 1.0)]
    [InlineData(float.PositiveInfinity, 1.0)]
    public void Shift_leaves_a_missing_height_missing(float height, double offset)
    {
        Assert.Equal(height, NetCdfWaterLevelConverter.Shift(height, offset));
    }

    private static S104Dataset S104DatasetReaderRoundTrip(S104Dataset dataset)
    {
        var path = Path.Combine(Path.GetTempPath(), $"s104-convert-{Guid.NewGuid():N}.h5");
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

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
