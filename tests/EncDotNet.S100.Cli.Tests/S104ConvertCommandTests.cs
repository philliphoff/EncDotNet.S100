using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.Datasets.Pipelines.Conversion;
using EncDotNet.S100.Datasets.S104;
using EncDotNet.S100.Datasets.S104.Validation;
using EncDotNet.S100.Datasets.S104.Writing;
using EncDotNet.S100.Hdf5.PureHdf;
using static EncDotNet.S100.TestSupport.NetCdfFixtures;

namespace EncDotNet.S100.Cli.Tests;

/// <summary>
/// <c>s100 s104 convert</c> (#1845): NetCDF water level grids written as
/// S-104 regular-grid datasets and read back.
/// </summary>
[Collection(ConsoleCollection.Name)]
public sealed class S104ConvertCommandTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("s100-s104-convert-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private string PathFor(string name) => Path.Combine(_directory, name);

    private static DateTime Start => WaterLevelGrid.Times[0];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Converts_a_NetCdf_grid_that_reads_back_and_passes_the_S104_rules(bool netCdf3)
    {
        var input = netCdf3
            ? WriteWaterLevelNetCdf3(PathFor("zos3.nc"))
            : WriteWaterLevelNetCdf4(PathFor("zos.nc"), new WaterLevelLayout
            {
                GlobalAttributes = new() { ["forecast_reference_time"] = "2026-10-24T18:00:00Z" },
            });
        var output = PathFor("out/104ZZ00ZOS.h5");

        var (exit, stdout, stderr) = Run(["s104", "convert", input, "-o", output, "--vertical-datum", "MSL"]);

        Assert.Equal(0, exit);
        Assert.Equal(string.Empty, stdout);
        Assert.Contains("7 time step(s) of 'zos' on a 4 × 6 grid", stderr);
        Assert.Contains("vertical datum 3 (Mean Sea Level)", stderr);
        Assert.Contains("Not for navigation", stderr);
        Assert.Contains(netCdf3 ? "(now: the file has no" : "(the file's forecast_reference_time)", stderr);

        var dataset = Read(output);
        Assert.Equal(2, dataset.DataCodingFormat);
        Assert.Equal(3, dataset.VerticalDatum);
        Assert.Equal(5, dataset.DataDynamicity);
        Assert.Equal(0.2, dataset.WaterLevelTrendThreshold!.Value, 6);
        Assert.Equal(60, dataset.TrendInterval);
        Assert.StartsWith(NetCdfWaterLevelConverter.MethodPrefix, dataset.MethodWaterLevelProduct);
        Assert.Contains("not for navigation", dataset.MethodWaterLevelProduct);
        Assert.Contains("(EncDotNet.S100 s100 s104 convert)", dataset.MethodWaterLevelProduct);
        if (!netCdf3)
        {
            Assert.Equal("20261024", dataset.IssueDate);
            Assert.Equal("180000Z", dataset.IssueTime);
        }

        Assert.Equal(7, dataset.Coverages.Count);
        Assert.Equal(WaterLevelGrid.Times, dataset.Coverages.Select(c => c.TimePoint));
        var first = dataset.Coverages[0];
        Assert.Equal(50.0, first.OriginLatitude, 5);
        Assert.Equal(-1.5, first.OriginLongitude, 5);
        Assert.Equal(4, first.NumPointsLatitudinal);
        Assert.Equal(6, first.NumPointsLongitudinal);
        Assert.Equal(WaterLevel(2, 3, 4), dataset.Coverages[4].Values[2 * 6 + 3].Height, 4);
        Assert.Equal(S104GriddedWriter.HeightFillValue, dataset.Coverages[4].Values[^1].Height);
        Assert.Equal(S104WaterLevelTrends.Unknown, dataset.Coverages[4].Values[^1].Trend);

        // The tide rises 0.25 m/h at the start and falls near 6 h.
        Assert.Equal(S104WaterLevelTrends.Increasing, dataset.Coverages[0].Values[0].Trend);
        Assert.Equal(S104WaterLevelTrends.Steady, dataset.Coverages[3].Values[0].Trend);
        Assert.Equal(S104WaterLevelTrends.Decreasing, dataset.Coverages[6].Values[0].Trend);

        var report = S104DatasetRules.Default.Run(dataset);
        Assert.True(report.IsValid);
        Assert.Empty(report.Findings);
    }

    [Fact]
    public void Bbox_from_to_and_step_cut_the_grid_and_times()
    {
        var input = WriteWaterLevelNetCdf4(PathFor("zos.nc"));
        var output = PathFor("cut.h5");

        var (exit, _, stderr) = Run([
            "s104", "convert", input, "-o", output, "--vertical-datum", "3",
            "--bbox", "-1.35,50.05,-1.05,50.25",
            "--from", "2026-10-25T01:00", "--to", "2026-10-25T05:00Z", "--step", "2h",
            "--data-dynamicity", "3", "--trend-threshold", "0.1", "--issue", "2026-10-25T00:30Z"]);

        Assert.Equal(0, exit);
        Assert.Contains("(--issue)", stderr);
        var dataset = Read(output);
        Assert.Equal(3, dataset.DataDynamicity);
        Assert.Equal(0.1, dataset.WaterLevelTrendThreshold!.Value, 6);
        Assert.Equal("003000Z", dataset.IssueTime);
        Assert.Equal([Start.AddHours(1), Start.AddHours(3), Start.AddHours(5)], dataset.Coverages.Select(c => c.TimePoint));
        var first = dataset.Coverages[0];
        Assert.Equal(50.1, first.OriginLatitude, 5);
        Assert.Equal(-1.3, first.OriginLongitude, 5);
        Assert.Equal(2, first.NumPointsLatitudinal);
        Assert.Equal(3, first.NumPointsLongitudinal);
        Assert.Equal(WaterLevel(1, 2, 3), dataset.Coverages[1].Values[0].Height, 4);
        Assert.Equal(WaterLevel(2, 4, 3), dataset.Coverages[1].Values[1 * 3 + 2].Height, 4);
        Assert.Empty(S104DatasetRules.Default.Run(dataset).Findings);
    }

    [Fact]
    public void Trends_use_the_files_own_neighbours_when_steps_are_skipped()
    {
        // At 0 h the tide rises 0.24 m in the first hour: increasing. With
        // --step 3h a difference over 0 h to 3 h (0.16 m/h) would call it
        // steady; the file's own next step (1 h) gives the closer rate.
        var input = WriteWaterLevelNetCdf4(PathFor("zos.nc"));
        var output = PathFor("step.h5");

        var (exit, _, _) = Run(["s104", "convert", input, "-o", output, "--vertical-datum", "MSL", "--step", "3h"]);

        Assert.Equal(0, exit);
        var dataset = Read(output);
        Assert.Equal(3, dataset.Coverages.Count);
        Assert.Equal(S104WaterLevelTrends.Increasing, dataset.Coverages[0].Values[0].Trend);
        Assert.Equal(S104WaterLevelTrends.Steady, dataset.Coverages[1].Values[0].Trend);
    }

    [Fact]
    public void Uneven_steps_are_refused_with_a_hint_to_use_step()
    {
        var input = WriteWaterLevelNetCdf4(PathFor("uneven.nc"), new WaterLevelLayout { Hours = [0, 1, 2, 4, 6] });

        var (exit, _, stderr) = Run(["s104", "convert", input, "-o", PathFor("x.h5"), "--vertical-datum", "MSL"]);
        var (stepExit, _, _) = Run(["s104", "convert", input, "-o", PathFor("y.h5"), "--vertical-datum", "MSL", "--from", "2026-10-25T02:00Z", "--step", "2h"]);

        Assert.Equal(2, exit);
        Assert.Contains("uneven", stderr);
        Assert.Contains("--step", stderr);
        Assert.False(File.Exists(PathFor("x.h5")));
        Assert.Equal(0, stepExit);
        Assert.Equal(3, Read(PathFor("y.h5")).Coverages.Count);
    }

    [Fact]
    public void A_step_the_file_cant_give_is_refused()
    {
        var input = WriteWaterLevelNetCdf4(PathFor("zos.nc"));

        var (exit, _, stderr) = Run(["s104", "convert", input, "-o", PathFor("x.h5"), "--vertical-datum", "MSL", "--step", "90m"]);

        Assert.Equal(2, exit);
        Assert.Contains("multiple of the file's time step", stderr);
    }

    [Fact]
    public void A_variable_is_read_by_name()
    {
        var input = WriteWaterLevelNetCdf3(PathFor("zeta.nc"), new WaterLevelLayout { Name = "zeta", StandardName = null, Units = "cm", PerMetre = 100 });

        var noName = Run(["s104", "convert", input, "-o", PathFor("x.h5"), "--vertical-datum", "MSL"]);
        var named = Run(["s104", "convert", input, "-o", PathFor("zeta.h5"), "--vertical-datum", "MSL", "--variable", "zeta"]);

        Assert.Equal(2, noName.Exit);
        Assert.Contains("name the variable", noName.Stderr);
        Assert.Equal(0, named.Exit);
        Assert.Equal(WaterLevel(1, 1, 2), Read(PathFor("zeta.h5")).Coverages[2].Values[1 * 6 + 1].Height, 4);
    }

    [Theory]
    [InlineData("curvilinear")]
    [InlineData("unstructured")]
    [InlineData("levels")]
    public void Unsupported_grids_exit_4(string kind)
    {
        var input = kind switch
        {
            "curvilinear" => WriteCurvilinearWaterLevelNetCdf4(PathFor("roms.nc")),
            "unstructured" => WriteUnstructuredWaterLevelNetCdf4(PathFor("fvcom.nc")),
            _ => WriteWaterLevelNetCdf4(PathFor("levels.nc"), new WaterLevelLayout { Levels = 2 }),
        };

        var (exit, _, stderr) = Run(["s104", "convert", input, "-o", PathFor("x.h5"), "--vertical-datum", "MSL"]);

        Assert.Equal(4, exit);
        Assert.StartsWith("Not supported:", stderr);
        if (kind != "levels")
        {
            Assert.Contains("S-104 Edition 2.0.0 allows only data coding format 2", stderr);
            Assert.Contains("Give --regrid --cell-size <DEGREES>", stderr);
            Assert.DoesNotContain("RegridCellSize", stderr);
        }
    }

    [Theory]
    [InlineData("curvilinear")]
    [InlineData("fvcom")]
    [InlineData("adcirc")]
    public void Regrid_with_a_cell_size_converts_a_curvilinear_grid_or_mesh_to_an_S104_grid_that_reads_back(string kind)
    {
        var input = kind switch
        {
            "curvilinear" => WriteRegridCurvilinearNetCdf4(PathFor("roms.nc")),
            "fvcom" => WriteRegridMesh(PathFor("fvcom.nc"), MeshConnectivity.Fvcom, netCdf3: true),
            _ => WriteRegridMesh(PathFor("adcirc.nc"), MeshConnectivity.Adcirc),
        };
        var output = PathFor("out/104ZZ00REGRID.h5");

        var (exit, _, stderr) = Run(["s104", "convert", input, "-o", output, "--vertical-datum", "MSL", "--regrid", "--cell-size", "0.01", "--issue", "2026-10-25T00:00Z"]);

        Assert.Equal(0, exit);
        Assert.Contains("Regridded linearly from the model's", stderr);
        Assert.Contains(kind == "curvilinear" ? "curvilinear grid (bilinear within its cells)" : "mesh (barycentric within its triangles)", stderr);
        Assert.Contains("to 0.01° cells", stderr);

        var dataset = Read(output);
        Assert.Equal(2, dataset.DataCodingFormat);
        Assert.Equal(3, dataset.Coverages.Count);
        Assert.Contains("interpolated linearly", dataset.MethodWaterLevelProduct);
        var coverage = dataset.Coverages[1];
        Assert.Equal(0.01, coverage.SpacingLatitudinal, 9);
        Assert.Equal(0.01, coverage.SpacingLongitudinal, 9);
        Assert.Equal(0, Math.IEEERemainder(coverage.OriginLatitude, 0.01), 6);
        Assert.Equal(0, Math.IEEERemainder(coverage.OriginLongitude, 0.01), 6);
        if (kind != "curvilinear")
        {
            Assert.Equal((21, 21), (coverage.NumPointsLatitudinal, coverage.NumPointsLongitudinal));
            Assert.Equal(50.0, coverage.OriginLatitude, 6);
            Assert.Equal(-1.5, coverage.OriginLongitude, 6);
        }

        int filled = 0, valued = 0;
        for (int node = 0; node < coverage.Values.Length; node++)
        {
            double latitude = coverage.OriginLatitude + (node / coverage.NumPointsLongitudinal * coverage.SpacingLatitudinal);
            double longitude = coverage.OriginLongitude + (node % coverage.NumPointsLongitudinal * coverage.SpacingLongitudinal);
            float height = coverage.Values[node].Height;
            if (height == S104GriddedWriter.HeightFillValue)
            {
                filled++;
            }
            else
            {
                valued++;
                Assert.Equal(LinearLevel(latitude, longitude, 1), height, 3);
            }
        }

        Assert.True(filled > 0 && valued > 100, $"{filled} filled, {valued} with values");
        Assert.True(S104DatasetRules.Default.Run(dataset).IsValid);
    }

    [Theory]
    [InlineData("1.2", 1.2, "moved to vertical datum 23 (Lowest Astronomical Tide) by --datum-offset +1.2 m: written height = file height + 1.2 m (the file's datum lies 1.2 m above it).")]
    [InlineData("-0.35", -0.35, "moved to vertical datum 23 (Lowest Astronomical Tide) by --datum-offset -0.35 m: written height = file height - 0.35 m (the file's datum lies 0.35 m below it).")]
    [InlineData("0", 0.0, "written as relative to vertical datum 23 (Lowest Astronomical Tide) as given; not shifted.")]
    public void A_datum_offset_moves_the_heights_and_is_reported_and_recorded(string text, double offset, string summary)
    {
        var input = WriteWaterLevelNetCdf4(PathFor("zos.nc"));
        var plainOutput = PathFor("plain.h5");
        var output = PathFor("lat.h5");

        Assert.Equal(0, Run(["s104", "convert", input, "-o", plainOutput, "--vertical-datum", "MSL"]).Exit);
        var (exit, _, stderr) = Run(["s104", "convert", input, "-o", output, "--vertical-datum", "LAT", $"--datum-offset={text}"]);

        Assert.Equal(0, exit);
        Assert.Contains(summary, stderr);
        var plain = Read(plainOutput);
        var dataset = Read(output);
        Assert.Equal(23, dataset.VerticalDatum);
        Assert.Contains(offset == 0 ? "not moved to another datum" : $"constant datum offset of {(offset > 0 ? "+" : string.Empty)}{text} m", dataset.MethodWaterLevelProduct);
        for (int step = 0; step < plain.Coverages.Count; step++)
        {
            for (int node = 0; node < plain.Coverages[step].Values.Length; node++)
            {
                var before = plain.Coverages[step].Values[node];
                var after = dataset.Coverages[step].Values[node];
                Assert.Equal(before.Trend, after.Trend);
                if (before.Height == S104GriddedWriter.HeightFillValue)
                {
                    Assert.Equal(S104GriddedWriter.HeightFillValue, after.Height);
                }
                else
                {
                    Assert.Equal(before.Height + offset, after.Height, 4);
                }
            }
        }

        Assert.Equal(S104GriddedWriter.HeightFillValue, dataset.Coverages[4].Values[^1].Height);
        Assert.Empty(S104DatasetRules.Default.Run(dataset).Findings);
    }

    [Fact]
    public void A_datum_offset_moves_regridded_heights()
    {
        var input = WriteRegridMesh(PathFor("fvcom.nc"), MeshConnectivity.Fvcom, netCdf3: true);
        var output = PathFor("regrid.h5");

        var (exit, _, stderr) = Run(["s104", "convert", input, "-o", output, "--vertical-datum", "LAT", "--datum-offset", "2.5", "--regrid", "--cell-size", "0.01", "--issue", "2026-10-25T00:00Z"]);

        Assert.Equal(0, exit);
        Assert.Contains("by --datum-offset +2.5 m", stderr);
        var dataset = Read(output);
        Assert.Contains("interpolated linearly", dataset.MethodWaterLevelProduct);
        Assert.Contains("constant datum offset of +2.5 m", dataset.MethodWaterLevelProduct);
        var coverage = dataset.Coverages[1];
        int filled = 0, valued = 0;
        for (int node = 0; node < coverage.Values.Length; node++)
        {
            double latitude = coverage.OriginLatitude + (node / coverage.NumPointsLongitudinal * coverage.SpacingLatitudinal);
            double longitude = coverage.OriginLongitude + (node % coverage.NumPointsLongitudinal * coverage.SpacingLongitudinal);
            float height = coverage.Values[node].Height;
            if (height == S104GriddedWriter.HeightFillValue)
            {
                filled++;
            }
            else
            {
                valued++;
                Assert.Equal(LinearLevel(latitude, longitude, 1) + 2.5, height, 3);
            }
        }

        Assert.True(filled > 0 && valued > 100, $"{filled} filled, {valued} with values");
        Assert.Empty(S104DatasetRules.Default.Run(dataset).Findings);
    }

    [Fact]
    public void A_negative_datum_offset_parses_as_a_separate_argument()
    {
        var input = WriteWaterLevelNetCdf4(PathFor("zos.nc"));

        var (exit, _, stderr) = Run(["s104", "convert", input, "-o", PathFor("neg.h5"), "--vertical-datum", "LAT", "--datum-offset", "-0.35"]);

        Assert.Equal(0, exit);
        Assert.Contains("by --datum-offset -0.35 m", stderr);
    }

    [Theory]
    [InlineData("NaN", "isn't a finite number of metres")]
    [InlineData("Infinity", "isn't a finite number of metres")]
    [InlineData("-Infinity", "isn't a finite number of metres")]
    [InlineData("1.2m", "isn't a finite number of metres")]
    [InlineData("120", "is over 20 m either way")]
    [InlineData("-20.5", "is over 20 m either way")]
    public void A_datum_offset_that_isnt_finite_or_is_too_large_exits_2(string text, string message)
    {
        var input = WriteWaterLevelNetCdf4(PathFor("zos.nc"));
        var output = PathFor("x.h5");

        var (exit, _, stderr) = Run(["s104", "convert", input, "-o", output, "--vertical-datum", "LAT", $"--datum-offset={text}"]);

        Assert.Equal(2, exit);
        Assert.StartsWith("Error: --datum-offset", stderr);
        Assert.Contains(message, stderr);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void A_datum_offset_grid_moves_each_height_by_its_interpolated_offset_and_is_reported_and_recorded()
    {
        var input = WriteWaterLevelNetCdf4(PathFor("zos.nc"));
        Directory.CreateDirectory(PathFor("grids"));
        var offsets = WriteDatumOffsetNetCdf(PathFor("grids/msl_above_lat.nc"));
        var plainOutput = PathFor("plain.h5");
        var output = PathFor("lat.h5");

        Assert.Equal(0, Run(["s104", "convert", input, "-o", plainOutput, "--vertical-datum", "MSL"]).Exit);
        var (exit, _, stderr) = Run(["s104", "convert", input, "-o", output, "--vertical-datum", "LAT", "--datum-offset-grid", offsets]);

        Assert.Equal(0, exit);
        Assert.Contains("moved to vertical datum 23 (Lowest Astronomical Tide) by --datum-offset-grid msl_above_lat.nc (variable msl_above_lat, interpolated bilinearly at each node; offsets applied +", stderr);
        Assert.Contains("written height = file height + offset (each offset is the height of the file's datum above it).", stderr);
        var plain = Read(plainOutput);
        var dataset = Read(output);
        Assert.Equal(23, dataset.VerticalDatum);
        Assert.Contains("by a gridded datum offset from file msl_above_lat.nc, variable msl_above_lat, interpolated bilinearly at each node", dataset.MethodWaterLevelProduct);
        Assert.DoesNotContain("grids/", dataset.MethodWaterLevelProduct);
        for (int step = 0; step < plain.Coverages.Count; step++)
        {
            var coverage = dataset.Coverages[step];
            for (int node = 0; node < coverage.Values.Length; node++)
            {
                var before = plain.Coverages[step].Values[node];
                var after = coverage.Values[node];
                Assert.Equal(before.Trend, after.Trend);
                if (before.Height == S104GriddedWriter.HeightFillValue)
                {
                    Assert.Equal(S104GriddedWriter.HeightFillValue, after.Height);
                    continue;
                }

                double latitude = coverage.OriginLatitude + (node / coverage.NumPointsLongitudinal * coverage.SpacingLatitudinal);
                double longitude = coverage.OriginLongitude + (node % coverage.NumPointsLongitudinal * coverage.SpacingLongitudinal);
                Assert.Equal(before.Height + SlopedOffset(latitude, longitude), after.Height, 4);
            }
        }

        Assert.Empty(S104DatasetRules.Default.Run(dataset).Findings);
    }

    [Fact]
    public void A_constant_datum_offset_grid_writes_what_datum_offset_writes()
    {
        var input = WriteWaterLevelNetCdf4(PathFor("zos.nc"));
        var offsets = WriteDatumOffsetNetCdf(PathFor("flat.nc"), new DatumOffsetLayout { Offset = (_, _) => -0.35 });

        Assert.Equal(0, Run(["s104", "convert", input, "-o", PathFor("constant.h5"), "--vertical-datum", "LAT", "--datum-offset", "-0.35"]).Exit);
        Assert.Equal(0, Run(["s104", "convert", input, "-o", PathFor("grid.h5"), "--vertical-datum", "LAT", "--datum-offset-grid", offsets]).Exit);

        var constant = Read(PathFor("constant.h5"));
        var gridded = Read(PathFor("grid.h5"));
        for (int step = 0; step < constant.Coverages.Count; step++)
        {
            for (int node = 0; node < constant.Coverages[step].Values.Length; node++)
            {
                Assert.Equal(constant.Coverages[step].Values[node].Height, gridded.Coverages[step].Values[node].Height, 5);
                Assert.Equal(constant.Coverages[step].Values[node].Trend, gridded.Coverages[step].Values[node].Trend);
            }
        }
    }

    [Fact]
    public void A_datum_offset_grid_moves_regridded_heights()
    {
        var input = WriteRegridMesh(PathFor("fvcom.nc"), MeshConnectivity.Fvcom, netCdf3: true);
        var offsets = WriteDatumOffsetNetCdf(PathFor("offset.nc"), netCdf3: true);
        var output = PathFor("regrid.h5");

        var (exit, _, stderr) = Run(["s104", "convert", input, "-o", output, "--vertical-datum", "LAT", "--datum-offset-grid", offsets, "--regrid", "--cell-size", "0.01", "--issue", "2026-10-25T00:00Z"]);

        Assert.Equal(0, exit);
        Assert.Contains("by --datum-offset-grid offset.nc", stderr);
        var dataset = Read(output);
        Assert.Contains("interpolated linearly", dataset.MethodWaterLevelProduct);
        Assert.Contains("gridded datum offset", dataset.MethodWaterLevelProduct);
        var coverage = dataset.Coverages[1];
        int valued = 0;
        for (int node = 0; node < coverage.Values.Length; node++)
        {
            double latitude = coverage.OriginLatitude + (node / coverage.NumPointsLongitudinal * coverage.SpacingLatitudinal);
            double longitude = coverage.OriginLongitude + (node % coverage.NumPointsLongitudinal * coverage.SpacingLongitudinal);
            float height = coverage.Values[node].Height;
            if (height != S104GriddedWriter.HeightFillValue)
            {
                valued++;
                Assert.Equal(LinearLevel(latitude, longitude, 1) + SlopedOffset(latitude, longitude), height, 3);
            }
        }

        Assert.True(valued > 100, $"{valued} with values");
        Assert.Empty(S104DatasetRules.Default.Run(dataset).Findings);
    }

    [Theory]
    [InlineData(new[] { "--datum-offset", "1.2", "--datum-offset-grid", "{grid}" }, "Give --datum-offset or --datum-offset-grid, not both")]
    [InlineData(new[] { "--datum-offset-variable", "msl_above_lat" }, "--datum-offset-variable names the variable of --datum-offset-grid, which wasn't given.")]
    [InlineData(new[] { "--datum-offset-grid", "{missing}" }, "--datum-offset-grid file not found")]
    [InlineData(new[] { "--datum-offset-grid", "{input}", "--datum-offset-variable", "nope" }, "--datum-offset-grid zos.nc: The file has no variable 'nope'.")]
    public void Datum_offset_grid_options_that_dont_fit_exit_2(string[] options, string message)
    {
        var input = WriteWaterLevelNetCdf4(PathFor("zos.nc"));
        var grid = WriteDatumOffsetNetCdf(PathFor("offset.nc"));
        var output = PathFor("x.h5");
        string[] arguments =
        [
            "s104", "convert", input, "-o", output, "--vertical-datum", "LAT",
            .. options.Select(o => o.Replace("{grid}", grid).Replace("{missing}", PathFor("missing.nc")).Replace("{input}", input)),
        ];

        var (exit, _, stderr) = Run(arguments);

        Assert.Equal(2, exit);
        Assert.Contains(message, stderr);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void A_datum_offset_grid_that_isnt_NetCdf_exits_2()
    {
        var input = WriteWaterLevelNetCdf4(PathFor("zos.nc"));
        var grid = PathFor("offset.gtx");
        File.WriteAllBytes(grid, new byte[64]);

        var (exit, _, stderr) = Run(["s104", "convert", input, "-o", PathFor("x.h5"), "--vertical-datum", "LAT", "--datum-offset-grid", grid]);

        Assert.Equal(2, exit);
        Assert.StartsWith("Error: --datum-offset-grid offset.gtx:", stderr);
    }

    [Theory]
    [InlineData("degC", false, "No variable on the latitude × longitude grid has length units")]
    [InlineData("degC", true, "Variable 'msl_above_lat' has units 'degC', which aren't a length")]
    [InlineData(null, true, "Variable 'msl_above_lat' has no units")]
    public void A_datum_offset_grid_without_length_units_exits_2(string? units, bool named, string message)
    {
        var input = WriteWaterLevelNetCdf4(PathFor("zos.nc"));
        var grid = WriteDatumOffsetNetCdf(PathFor("offset.nc"), new DatumOffsetLayout { Units = units });
        string[] variable = named ? ["--datum-offset-variable", "msl_above_lat"] : [];

        var (exit, _, stderr) = Run(["s104", "convert", input, "-o", PathFor("x.h5"), "--vertical-datum", "LAT", "--datum-offset-grid", grid, .. variable]);

        Assert.Equal(2, exit);
        Assert.StartsWith("Error: --datum-offset-grid offset.nc:", stderr);
        Assert.Contains(message, stderr);
    }

    [Fact]
    public void Several_offset_variables_need_datum_offset_variable()
    {
        var input = WriteWaterLevelNetCdf4(PathFor("zos.nc"));
        var grid = WriteDatumOffsetNetCdf(PathFor("offset.nc"), new DatumOffsetLayout { SecondVariable = "mllw_above_lat" });

        var (exit, _, stderr) = Run(["s104", "convert", input, "-o", PathFor("x.h5"), "--vertical-datum", "LAT", "--datum-offset-grid", grid]);
        var (namedExit, _, namedStderr) = Run(["s104", "convert", input, "-o", PathFor("y.h5"), "--vertical-datum", "MLLW", "--datum-offset-grid", grid, "--datum-offset-variable", "mllw_above_lat"]);

        Assert.Equal(2, exit);
        Assert.Contains("(msl_above_lat, mllw_above_lat); name the offset variable to read. Name it with --datum-offset-variable.", stderr);
        Assert.Equal(0, namedExit);
        Assert.Contains("(variable mllw_above_lat,", namedStderr);
    }

    [Fact]
    public void A_datum_offset_grid_with_several_times_exits_4()
    {
        var input = WriteWaterLevelNetCdf4(PathFor("zos.nc"));
        var grid = WriteDatumOffsetNetCdf(PathFor("offset.nc"), new DatumOffsetLayout { Times = 2 });

        var (exit, _, stderr) = Run(["s104", "convert", input, "-o", PathFor("x.h5"), "--vertical-datum", "LAT", "--datum-offset-grid", grid]);

        Assert.Equal(4, exit);
        Assert.StartsWith("Not supported: --datum-offset-grid offset.nc:", stderr);
    }

    [Fact]
    public void A_datum_offset_grid_that_misses_nodes_exits_2_and_a_bbox_inside_it_converts()
    {
        var input = WriteWaterLevelNetCdf4(PathFor("zos.nc"));
        var grid = WriteDatumOffsetNetCdf(PathFor("offset.nc"), new DatumOffsetLayout { Grid = new Grid(50.0, -1.5, 0.1, 3, 6, Steps: 1) });
        var output = PathFor("x.h5");

        var (exit, _, stderr) = Run(["s104", "convert", input, "-o", output, "--vertical-datum", "LAT", "--datum-offset-grid", grid]);
        var (boxed, _, _) = Run(["s104", "convert", input, "-o", PathFor("box.h5"), "--vertical-datum", "LAT", "--datum-offset-grid", grid, "--bbox", "-1.55,49.95,-0.95,50.25"]);

        Assert.Equal(2, exit);
        Assert.Contains("5 of the 23 grid nodes written with a water level have no datum offset: 5 lie outside the datum offset grid", stderr);
        Assert.Contains("Give a --datum-offset-grid that covers every node written, or a smaller --bbox.", stderr);
        Assert.False(File.Exists(output));
        Assert.Equal(0, boxed);
    }

    [Fact]
    public void A_missing_offset_next_to_a_node_written_exits_2()
    {
        var input = WriteWaterLevelNetCdf4(PathFor("zos.nc"));
        var grid = WriteDatumOffsetNetCdf(PathFor("offset.nc"), new DatumOffsetLayout { Missing = [(1, 1)] });

        var (exit, _, stderr) = Run(["s104", "convert", input, "-o", PathFor("x.h5"), "--vertical-datum", "LAT", "--datum-offset-grid", grid]);

        Assert.Equal(2, exit);
        Assert.Contains("1 interpolate from a missing offset", stderr);
        Assert.Contains("latitude 50, longitude -1.5 (next to a missing offset)", stderr);
    }

    [Fact]
    public void A_datum_offset_grid_over_20_m_exits_2()
    {
        var input = WriteWaterLevelNetCdf4(PathFor("zos.nc"));
        var grid = WriteDatumOffsetNetCdf(PathFor("offset.nc"), new DatumOffsetLayout { Units = "m", Offset = (_, _) => 120 });

        var (exit, _, stderr) = Run(["s104", "convert", input, "-o", PathFor("x.h5"), "--vertical-datum", "LAT", "--datum-offset-grid", grid]);

        Assert.Equal(2, exit);
        Assert.Contains("an offset over 20 m either way, the first +120 m", stderr);
    }

    [Fact]
    public void Regrid_and_cell_size_are_refused_for_a_regular_grid_and_the_size_must_be_positive()
    {
        var input = WriteWaterLevelNetCdf4(PathFor("zos.nc"));

        var regrid = Run(["s104", "convert", input, "-o", PathFor("x.h5"), "--vertical-datum", "MSL", "--regrid", "--cell-size", "0.01"]);
        var cellSize = Run(["s104", "convert", input, "-o", PathFor("x.h5"), "--vertical-datum", "MSL", "--cell-size", "0.01"]);
        var negative = Run(["s104", "convert", input, "-o", PathFor("x.h5"), "--vertical-datum", "MSL", "--regrid", "--cell-size", "-1"]);

        Assert.Equal(2, regrid.Exit);
        Assert.Contains("already on a regular latitude/longitude grid", regrid.Stderr);
        Assert.DoesNotContain("(Parameter", regrid.Stderr);
        Assert.Equal(2, cellSize.Exit);
        Assert.Contains("--cell-size applies only with --regrid", cellSize.Stderr);
        Assert.NotEqual(0, negative.Exit);
        Assert.False(File.Exists(PathFor("x.h5")));
    }

    [Fact]
    public void Regrid_needs_a_cell_size_and_a_cell_size_alone_does_not_regrid()
    {
        var input = WriteRegridCurvilinearNetCdf4(PathFor("roms.nc"));

        var noSize = Run(["s104", "convert", input, "-o", PathFor("x.h5"), "--vertical-datum", "MSL", "--regrid"]);
        var noRegrid = Run(["s104", "convert", input, "-o", PathFor("x.h5"), "--vertical-datum", "MSL", "--cell-size", "0.01"]);

        Assert.Equal(2, noSize.Exit);
        Assert.Contains("--regrid needs --cell-size <DEGREES>", noSize.Stderr);
        Assert.Equal(2, noRegrid.Exit);
        Assert.Contains("curvilinear", noRegrid.Stderr);
        Assert.Contains("Add --regrid", noRegrid.Stderr);
        Assert.False(File.Exists(PathFor("x.h5")));
    }

    [Fact]
    public void A_mesh_without_connectivity_exits_4_even_with_regrid()
    {
        var input = WriteRegridMesh(PathFor("nodes.nc"), MeshConnectivity.None);

        var (exit, _, stderr) = Run(["s104", "convert", input, "-o", PathFor("x.h5"), "--vertical-datum", "MSL", "--regrid", "--cell-size", "0.01"]);

        Assert.Equal(4, exit);
        Assert.Contains("no triangles joining its nodes", stderr);
    }

    [Fact]
    public void A_bbox_outside_the_grid_and_an_empty_time_range_are_refused()
    {
        var input = WriteWaterLevelNetCdf4(PathFor("zos.nc"));

        var bbox = Run(["s104", "convert", input, "-o", PathFor("x.h5"), "--vertical-datum", "MSL", "--bbox", "10,10,11,11"]);
        var times = Run(["s104", "convert", input, "-o", PathFor("x.h5"), "--vertical-datum", "MSL", "--from", "2027-01-01"]);

        Assert.Equal(2, bbox.Exit);
        Assert.Contains("holds no grid node", bbox.Stderr);
        Assert.Equal(2, times.Exit);
        Assert.Contains("the file runs from 2026-10-25T00:00:00Z", times.Stderr);
    }

    [Fact]
    public void Conversion_errors_name_the_commands_options()
    {
        // The library's errors name no option; the command words them with its own.
        var input = WriteWaterLevelNetCdf4(PathFor("zos.nc"));
        var uneven = WriteWaterLevelNetCdf4(PathFor("uneven.nc"), new WaterLevelLayout { Hours = [0, 1, 2, 4, 6] });

        var step = Run(["s104", "convert", input, "-o", PathFor("x.h5"), "--vertical-datum", "MSL", "--step", "90m"]);
        var steps = Run(["s104", "convert", uneven, "-o", PathFor("x.h5"), "--vertical-datum", "MSL"]);
        var bbox = Run(["s104", "convert", input, "-o", PathFor("x.h5"), "--vertical-datum", "MSL", "--bbox", "10,10,11,11"]);

        Assert.Equal(
            "Error: The file has no time 90 min after 2026-10-25T00:00:00Z (the next is 2026-10-25T03:00:00Z); --step must be a multiple of the file's time step, and the file can't skip a step it picks.\n",
            step.Stderr);
        Assert.Equal(
            "Error: The time steps are uneven: 60 min from 2026-10-25T00:00:00Z but 120 min from 2026-10-25T02:00:00Z. S-104 needs a uniform step; pick an even subset with --step (for example --step 120m) or a shorter --from/--to range.\n",
            steps.Stderr);
        Assert.Equal(
            "Error: --bbox 10,10,11,11 holds no grid node; the grid's nodes span -1.5,50,-1,50.299999 (west,south,east,north).\n",
            bbox.Stderr);
    }

    [Fact]
    public void A_file_that_isnt_NetCdf_is_refused()
    {
        var input = PathFor("not.nc");
        File.WriteAllText(input, "not netcdf");

        var (exit, _, stderr) = Run(["s104", "convert", input, "-o", PathFor("x.h5"), "--vertical-datum", "MSL"]);

        Assert.Equal(2, exit);
        Assert.Contains("isn't a NetCDF file", stderr);
    }

    [Theory]
    [InlineData]
    [InlineData("--vertical-datum", "geoid")]
    [InlineData("--vertical-datum", "42")]
    [InlineData("--vertical-datum", "MSL", "--data-dynamicity", "4")]
    [InlineData("--vertical-datum", "MSL", "--data-dynamicity", "6")]
    [InlineData("--vertical-datum", "MSL", "--bbox", "1,2,3")]
    [InlineData("--vertical-datum", "MSL", "--bbox", "3,2,1,4")]
    [InlineData("--vertical-datum", "MSL", "--from", "tomorrow")]
    [InlineData("--vertical-datum", "MSL", "--from", "2026-10-26", "--to", "2026-10-25")]
    [InlineData("--vertical-datum", "MSL", "--step", "soon")]
    [InlineData("--vertical-datum", "MSL", "--step", "19h")]
    [InlineData("--vertical-datum", "MSL", "--trend-threshold", "-1")]
    public void Bad_options_are_refused(params string[] options)
    {
        var input = WriteWaterLevelNetCdf4(PathFor("zos.nc"));
        var output = PathFor("x.h5");

        var (exit, _, _) = Run(["s104", "convert", input, "-o", output, .. options]);

        Assert.NotEqual(0, exit);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void Output_and_input_are_required()
    {
        var input = WriteWaterLevelNetCdf4(PathFor("zos.nc"));

        Assert.NotEqual(0, Run(["s104", "convert", input, "--vertical-datum", "MSL"]).Exit);
        Assert.NotEqual(0, Run(["s104", "convert", PathFor("missing.nc"), "-o", PathFor("x.h5"), "--vertical-datum", "MSL"]).Exit);
    }

    [Theory]
    [InlineData("3", 3)]
    [InlineData("MSL", 3)]
    [InlineData("mllw", 12)]
    [InlineData("LAT", 23)]
    [InlineData("MeanSeaLevel", 3)]
    public void Vertical_datums_parse_as_codes_or_abbreviations(string text, int code)
    {
        Assert.True(Commands.S104ConvertCommandSettings.TryParseVerticalDatum(text, out var parsed));
        Assert.Equal(code, parsed);
    }

    private static S104Dataset Read(string path)
    {
        using var file = PureHdfFile.Open(path);
        return Assert.IsType<S104DatasetData.GriddedCoverage>(S104DatasetReader.ReadAny(file)).Dataset;
    }

    private static (int Exit, string Stdout, string Stderr) Run(string[] args)
    {
        var originalOut = Console.Out;
        var originalError = Console.Error;
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        Console.SetOut(stdout);
        Console.SetError(stderr);
        try
        {
            var exit = CliApp.Build().Run(args);
            return (exit, stdout.ToString().ReplaceLineEndings("\n"), stderr.ToString().ReplaceLineEndings("\n"));
        }
        finally
        {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }
    }
}
