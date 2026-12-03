using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.NetCdf;
using EncDotNet.S100.Datasets.Pipelines.Conversion;
using EncDotNet.S100.Datasets.S111;
using EncDotNet.S100.Datasets.S111.Validation;
using EncDotNet.S100.Datasets.S111.Writing;
using EncDotNet.S100.Hdf5.PureHdf;
using static EncDotNet.S100.TestSupport.NetCdfFixtures;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// <see cref="NetCdfCurrentConverter"/> (#1845): NetCDF current grids to
/// S-111 regular-grid datasets, with the times, area, level, issue time and
/// metadata a host would otherwise work out itself.
/// </summary>
public sealed class NetCdfCurrentConverterTests : IDisposable
{
    private const double MetresPerSecondToKnots = 3600.0 / 1852.0;

    private readonly string _directory = Directory.CreateTempSubdirectory("s111-netcdf-convert-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateTime Start => CurrentGrid.Times[0];

    private string PathFor(string name) => Path.Combine(_directory, name);

    private static double Knots(int row, int column, int step, int depthIndex = 0)
    {
        var (u, v) = CurrentVelocity(row, column, step, depthIndex);
        return Math.Sqrt(u * u + v * v) * MetresPerSecondToKnots;
    }

    [Fact]
    public void Converts_every_time_and_node_with_the_metadata()
    {
        var path = WriteCurrentFileNetCdf4(PathFor("uv.nc"), new CurrentLayout
        {
            Levels = CurrentLevels.DepthDown,
            GlobalAttributes = new() { ["title"] = "Solent model", ["forecast_reference_time"] = "2026-10-24T18:00:00Z" },
        });
        using var grid = NetCdfCurrentGrid.Open(path);

        var result = NetCdfCurrentConverter.Convert(grid, new S111ConversionOptions { SourceName = "uv.nc" }, Ct);

        var dataset = result.Gridded();
        Assert.Equal(2, dataset.DataCodingFormat);
        Assert.Equal(4326, dataset.HorizontalCRS);
        Assert.Equal(S111ConversionOptions.DefaultDataDynamicity, dataset.DataDynamicity);
        Assert.Equal(1, dataset.DepthTypeIndex);
        Assert.Equal(0f, dataset.SurfaceCurrentDepth);
        Assert.Equal((int)VerticalDatum.SeaSurface, dataset.VerticalDatum);
        Assert.Null(dataset.TypeOfCurrentData);
        Assert.Equal(
            $"{NetCdfCurrentConverter.MethodPrefix} (Solent model): uv.nc, variables uo, vo (eastward_sea_water_velocity, northward_sea_water_velocity), " +
            "level 0 m below the sea surface, from eastward and northward velocity to speed in knots and the direction the current flows toward (EncDotNet.S100). " +
            "Not an official product; not for navigation.",
            dataset.MethodCurrentsProduct);

        Assert.Equal(CurrentGrid.Times, result.Times);
        Assert.Equal(TimeSpan.FromHours(1), result.Step);
        Assert.Equal(0.0, result.Depth);
        Assert.Equal((4, 6), (result.Grid?.NumRows ?? 0, result.Grid?.NumColumns ?? 0));
        Assert.Equal(7, dataset.Coverages.Count);
        var value = dataset.Coverages[4].Values[(2 * 6) + 3];
        Assert.Equal(Math.Round(Knots(2, 3, 4), 2), value.Speed, 4);
        Assert.Equal(Current(2, 3).ToDirection, value.Direction, 4);
        Assert.True(float.IsNaN(dataset.Coverages[4].Values[^1].Speed));
        Assert.True(float.IsNaN(dataset.Coverages[4].Values[^1].Direction));

        Assert.Equal(new DateTime(2026, 10, 24, 18, 0, 0, DateTimeKind.Utc), result.IssueTime);
        Assert.Equal(IssueTimeSource.ForecastReferenceTime, result.IssueTimeSource);
        Assert.Equal(("20261024", "180000Z"), (dataset.IssueDate, dataset.IssueTime));

        var read = RoundTrip(dataset);
        Assert.Empty(S111SurfaceCurrentRules.Default.Run(read).Findings);
        Assert.Equal(value.Speed, read.Coverages[4].Values[(2 * 6) + 3].Speed);
        Assert.Equal(S111GriddedWriter.FillValue, read.Coverages[4].Values[^1].Speed);
    }

    [Fact]
    public void A_deeper_level_is_written_as_a_negative_height_from_the_sea_surface()
    {
        using var grid = NetCdfCurrentGrid.Open(
            WriteCurrentFileNetCdf4(PathFor("z.nc"), new CurrentLayout { Levels = CurrentLevels.DepthDown }),
            new NetCdfCurrentGridOptions { Depth = 10 });

        var result = NetCdfCurrentConverter.Convert(grid, new S111ConversionOptions { ConvertedBy = "SoundCharts for ArcGIS" }, Ct);

        Assert.Equal(10.0, result.Depth);
        Assert.Equal(-10f, result.Gridded().SurfaceCurrentDepth);
        Assert.Equal(Knots(0, 0, 0, depthIndex: 2), result.Gridded().Coverages[0].Values[0].Speed, 0.0051);
        Assert.Contains("level 10 m below the sea surface", result.Gridded().MethodCurrentsProduct);
        Assert.EndsWith("(SoundCharts for ArcGIS). Not an official product; not for navigation.", result.Gridded().MethodCurrentsProduct);
        Assert.Empty(S111SurfaceCurrentRules.Default.Run(RoundTrip(result.Gridded())).Findings);
    }

    [Fact]
    public void Speeds_round_to_hundredths_of_a_knot_and_directions_to_tenths_of_a_degree()
    {
        // 0.5 m/s at 359.97° toward: 0.971922… kn, and a direction that
        // rounds to 360.0, written as 0.0.
        double radians = 359.97 * Math.PI / 180;
        var path = WriteCurrentFileNetCdf4(PathFor("round.nc"), new CurrentLayout
        {
            Velocity = (_, _, _, _) => (0.5 * Math.Sin(radians), 0.5 * Math.Cos(radians)),
        });
        using var grid = NetCdfCurrentGrid.Open(path, new NetCdfCurrentGridOptions { Depth = 0 });

        var value = NetCdfCurrentConverter.Convert(grid, new S111ConversionOptions(), Ct).Gridded().Coverages[0].Values[0];

        Assert.Equal(0.97f, value.Speed);
        Assert.Equal(0f, value.Direction);
    }

    [Fact]
    public void Speed_and_direction_from_convert_to_toward()
    {
        var path = WriteCurrentFileNetCdf4(PathFor("from.nc"), new CurrentLayout
        {
            SpeedAndDirection = true,
            FirstName = "speed",
            SecondName = "dir",
            FirstStandardName = "sea_water_speed",
            SecondStandardName = "sea_water_velocity_from_direction",
            Units = "cm s-1",
            PerMetreSecond = 100,
        });
        using var grid = NetCdfCurrentGrid.Open(path, new NetCdfCurrentGridOptions { SpeedVariable = "speed", DirectionVariable = "dir", Depth = 0 });

        var result = NetCdfCurrentConverter.Convert(grid, new S111ConversionOptions(), Ct);

        var value = result.Gridded().Coverages[0].Values[(1 * 6) + 1];
        Assert.Equal(Math.Round(Knots(1, 1, 0), 2), value.Speed, 4);
        Assert.Equal((Current(1, 1).ToDirection + 180) % 360, value.Direction, 4);
        Assert.Contains("from speed and direction to speed in knots", result.Gridded().MethodCurrentsProduct);
    }

    [Fact]
    public void Bounds_from_to_and_step_cut_the_grid_and_times()
    {
        using var grid = NetCdfCurrentGrid.Open(WriteCurrentFileNetCdf4(PathFor("uv.nc")), new NetCdfCurrentGridOptions { Depth = 0 });

        var result = NetCdfCurrentConverter.Convert(grid, new S111ConversionOptions
        {
            Bounds = new BoundingBox(50.05, -1.35, 50.25, -1.05),
            From = Start.AddHours(1),
            To = Start.AddHours(5),
            Step = TimeSpan.FromHours(2),
            DataDynamicity = 4,
        }, Ct);

        Assert.Equal([Start.AddHours(1), Start.AddHours(3), Start.AddHours(5)], result.Times);
        Assert.Equal(TimeSpan.FromHours(2), result.Step);
        Assert.Equal((2, 3), (result.Grid?.NumRows ?? 0, result.Grid?.NumColumns ?? 0));
        Assert.Equal(50.1, result.Grid?.OriginLatitude ?? double.NaN, 5);
        Assert.Equal(-1.3, result.Grid?.OriginLongitude ?? double.NaN, 5);
        var dataset = result.Gridded();
        Assert.Equal(4, dataset.DataDynamicity);
        Assert.All(dataset.Coverages, c => Assert.Equal((50.1, -1.3, 2, 3), (Math.Round(c.OriginLatitude, 5), Math.Round(c.OriginLongitude, 5), c.NumPointsLatitudinal, c.NumPointsLongitudinal)));
        Assert.Equal(Math.Round(Knots(1, 2, 3), 2), dataset.Coverages[1].Values[0].Speed, 4);
        Assert.Equal(Math.Round(Knots(2, 4, 3), 2), dataset.Coverages[1].Values[(1 * 3) + 2].Speed, 4);
        Assert.Empty(S111SurfaceCurrentRules.Default.Run(RoundTrip(dataset)).Findings);
    }

    [Fact]
    public void An_unknown_depth_is_refused()
    {
        using var grid = NetCdfCurrentGrid.Open(WriteCurrentFileNetCdf4(PathFor("uv.nc")));

        var error = Assert.Throws<GridConversionException>(() => NetCdfCurrentConverter.Convert(grid, new S111ConversionOptions(), Ct));

        Assert.Equal(GridConversionError.UnknownDepth, error.Error);
        Assert.Contains("'uo' and 'vo'", error.Message);
        Assert.EndsWith("give the depth in metres below the sea surface.", error.Detail);
        Assert.DoesNotContain("--", error.Message);
    }

    [Fact]
    public void Uneven_steps_are_refused_with_a_suggested_step()
    {
        using var grid = NetCdfCurrentGrid.Open(
            WriteCurrentFileNetCdf4(PathFor("uneven.nc"), new CurrentLayout { Hours = [0, 1, 2, 4, 6] }),
            new NetCdfCurrentGridOptions { Depth = 0 });

        var error = Assert.Throws<GridConversionException>(() => NetCdfCurrentConverter.Convert(grid, new S111ConversionOptions(), Ct));

        Assert.Equal(GridConversionError.UnevenSteps, error.Error);
        Assert.Equal(TimeSpan.FromHours(2), error.SuggestedStep);
        Assert.EndsWith("S-111 needs a uniform step", error.Detail);
    }

    [Fact]
    public void A_box_of_missing_currents_is_refused()
    {
        // The north-east node (50.3°N 1.0°W) is a fill value at every time.
        using var grid = NetCdfCurrentGrid.Open(WriteCurrentFileNetCdf4(PathFor("uv.nc")), new NetCdfCurrentGridOptions { Depth = 0 });

        var error = Assert.Throws<GridConversionException>(() => NetCdfCurrentConverter.Convert(
            grid, new S111ConversionOptions { Bounds = new BoundingBox(50.25, -1.05, 50.35, -0.95) }, Ct));

        Assert.Equal(GridConversionError.NoValues, error.Error);
        Assert.Contains("every value is missing", error.Message);
    }

    [Theory]
    [InlineData("options")]
    [InlineData("reference")]
    [InlineData("created")]
    [InlineData("now")]
    public void The_issue_time_comes_from_the_options_then_the_files_attributes_then_now(string expected)
    {
        var attributes = new Dictionary<string, object>();
        if (expected is "reference" or "options")
            attributes["forecast_reference_time"] = "2026-10-24T18:00:00Z";
        if (expected is not "now")
            attributes["date_created"] = "2026-10-24T20:00:00Z";
        using var grid = NetCdfCurrentGrid.Open(
            WriteCurrentFileNetCdf4(PathFor("uv.nc"), new CurrentLayout { GlobalAttributes = attributes }),
            new NetCdfCurrentGridOptions { Depth = 0 });
        var options = new S111ConversionOptions
        {
            IssueTime = expected == "options" ? new DateTime(2026, 10, 25, 0, 30, 0, DateTimeKind.Utc) : null,
            TimeProvider = new FixedClock(new DateTimeOffset(2026, 12, 2, 8, 15, 30, 750, TimeSpan.Zero)),
        };

        var result = NetCdfCurrentConverter.Convert(grid, options, Ct);

        var (source, time) = expected switch
        {
            "options" => (IssueTimeSource.Options, new DateTime(2026, 10, 25, 0, 30, 0)),
            "reference" => (IssueTimeSource.ForecastReferenceTime, new DateTime(2026, 10, 24, 18, 0, 0)),
            "created" => (IssueTimeSource.DateCreated, new DateTime(2026, 10, 24, 20, 0, 0)),
            _ => (IssueTimeSource.Now, new DateTime(2026, 12, 2, 8, 15, 30)),
        };
        Assert.Equal(source, result.IssueTimeSource);
        Assert.Equal(time, result.IssueTime);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(11)]
    public void An_out_of_range_data_dynamicity_is_refused(int dynamicity)
    {
        using var grid = NetCdfCurrentGrid.Open(WriteCurrentFileNetCdf4(PathFor("uv.nc")), new NetCdfCurrentGridOptions { Depth = 0 });

        Assert.Throws<ArgumentOutOfRangeException>(() => NetCdfCurrentConverter.Convert(grid, new S111ConversionOptions { DataDynamicity = dynamicity }, Ct));
    }

    [Fact]
    public void A_reversed_time_range_or_box_is_refused()
    {
        using var grid = NetCdfCurrentGrid.Open(WriteCurrentFileNetCdf4(PathFor("uv.nc")), new NetCdfCurrentGridOptions { Depth = 0 });

        Assert.Throws<ArgumentException>(() => NetCdfCurrentConverter.Convert(grid, new S111ConversionOptions { From = Start.AddHours(2), To = Start }, Ct));
        Assert.Throws<ArgumentException>(() => NetCdfCurrentConverter.Convert(grid, new S111ConversionOptions { Bounds = new BoundingBox(51, -1, 50, 0) }, Ct));
    }

    private static S111Dataset RoundTrip(S111Dataset dataset)
    {
        var path = Path.Combine(Path.GetTempPath(), $"s111-convert-{Guid.NewGuid():N}.h5");
        try
        {
            PureHdfWriter.Write(S111GriddedWriter.Encode(dataset), path);
            using var file = PureHdfFile.Open(path);
            var read = S111DatasetReader.Read(file);
            _ = read.Coverages.Select(coverage => coverage.Values).ToList();
            return read;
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

/// <summary>The regular-grid dataset of an <see cref="S111ConversionResult"/>.</summary>
internal static class S111ConversionResultExtensions
{
    public static S111Dataset Gridded(this S111ConversionResult result) =>
        Assert.IsType<S111DatasetData.GriddedCoverage>(result.Dataset).Dataset;
}
