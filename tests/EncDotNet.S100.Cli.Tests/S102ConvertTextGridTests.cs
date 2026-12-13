using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.S102;
using EncDotNet.S100.Datasets.S102.Validation;
using EncDotNet.S100.Hdf5.PureHdf;
using EncDotNet.S100.Validation;
using Spectre.Console;

namespace EncDotNet.S100.Cli.Tests;

/// <summary>
/// Tests for <c>s100 s102 convert</c> with ESRI ASCII grid and XYZ input
/// (#1846): converting synthetic files, reading the output back with
/// <see cref="S102DatasetReader"/> and checking it with the S-102 rules, and
/// the refusals.
/// </summary>
[Collection(ConsoleCollection.Name)]
public sealed class S102ConvertTextGridTests : IDisposable
{
    private const float Fill = 1_000_000f;

    // A 4 x 3 UTM grid of elevations, north row first, one NODATA cell.
    private const string UtmAsciiGrid = """
        ncols 4
        nrows 3
        xllcorner 320000
        yllcorner 4500000
        cellsize 4
        NODATA_value -9999
        -10 -11 -12 -13
        -9 -9999 -8 -7
        -5 -4 -3 -2
        """;

    private const string EsriUtm18NWkt =
        "PROJCS[\"WGS_1984_UTM_Zone_18N\",GEOGCS[\"GCS_WGS_1984\",DATUM[\"D_WGS_1984\",SPHEROID[\"WGS_1984\",6378137.0,298.257223563]]," +
        "PRIMEM[\"Greenwich\",0.0],UNIT[\"Degree\",0.0174532925199433]],PROJECTION[\"Transverse_Mercator\"],PARAMETER[\"False_Easting\",500000.0]," +
        "PARAMETER[\"False_Northing\",0.0],PARAMETER[\"Central_Meridian\",-75.0],PARAMETER[\"Scale_Factor\",0.9996],PARAMETER[\"Latitude_Of_Origin\",0.0]," +
        "UNIT[\"Meter\",1.0]]";

    private readonly string _directory = Directory.CreateTempSubdirectory("s102-convert-text-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public void AsciiGrid_ConvertsToS102_ThatPassesTheRules()
    {
        var source = Write("grid.asc", UtmAsciiGrid);
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--horizontal-crs", "32618", "--vertical-datum", "MLLW", "--issue-date", "20240615", "-o", output, source]);

        Assert.True(exit == 0, stdout);
        Assert.Contains("as S-102 3.0.0 (3 rows x 4 columns, 11 cells with a depth)", stdout);
        Assert.Contains("Source: ESRI ASCII grid, 3 rows x 4 columns.", stdout);
        Assert.Contains("Sign: z is an elevation, positive up; depth is -z (from --positive)", stdout);
        Assert.Contains("Horizontal CRS: EPSG:32618 (from the option)", stdout);
        Assert.Contains("Vertical datum: 12 Mean Lower Low Water (from --vertical-datum)", stdout);
        Assert.Contains("Uncertainty: none in the source", stdout);

        var dataset = ReadS102(output);
        Assert.Equal(32618, dataset.HorizontalCRS);
        Assert.Equal(12, dataset.VerticalDatum);
        Assert.Equal("20240615", dataset.IssueDate);
        var coverage = Assert.Single(dataset.Coverages);
        Assert.Equal(4_500_002, coverage.OriginLatitude);
        Assert.Equal(320_002, coverage.OriginLongitude);
        // Row 0 is the file's last line.
        Assert.Equal(new BathymetryValue(5f, Fill), coverage.Values[0]);
        Assert.Equal(new BathymetryValue(Fill, Fill), coverage.Values[5]);
        Assert.Equal(new BathymetryValue(13f, Fill), coverage.Values[11]);
        var report = S102DatasetRules.Validate(dataset, new ValidationContext { CrsTransformFactory = new ProjNetCrsTransformFactory() });
        Assert.Empty(report.Findings);
    }

    [Fact]
    public void AsciiGrid_TakesTheCrsFromThePrjFile()
    {
        var source = Write("grid.asc", UtmAsciiGrid);
        Write("grid.prj", EsriUtm18NWkt);
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--vertical-datum", "12", "-o", output, source]);

        Assert.True(exit == 0, stdout);
        Assert.Contains("Horizontal CRS: EPSG:32618 (from the .prj file)", stdout);
        Assert.Contains("(from today (UTC); an ESRI ASCII grid has no date)", stdout);
        Assert.Equal(32618, ReadS102(output).HorizontalCRS);
    }

    [Fact]
    public void AsciiGrid_OptionOverridesThePrjFile()
    {
        var source = Write("grid.asc", UtmAsciiGrid);
        Write("grid.prj", EsriUtm18NWkt);

        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--vertical-datum", "12", "--horizontal-crs", "32619", "-o", Output(), source]);

        Assert.True(exit == 0, stdout);
        Assert.Contains("EPSG:32619 (from the option; the .prj file gives 32618)", stdout);
    }

    [Fact]
    public void AsciiGrid_WithoutPositive_ExitsTwo()
    {
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "--horizontal-crs", "32618", "--vertical-datum", "12", "-o", output, Write("grid.asc", UtmAsciiGrid)]);

        Assert.Equal(2, exit);
        Assert.Contains("--positive up", stdout);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void AsciiGrid_WithoutVerticalDatum_ExitsTwo()
    {
        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--horizontal-crs", "32618", "-o", Output(), Write("grid.asc", UtmAsciiGrid)]);

        Assert.Equal(2, exit);
        Assert.Contains("--vertical-datum", stdout);
    }

    // The same grid's points as XYZ elevations, 4 m apart.
    private const string UtmXyz = """
        320002 4500002 -5
        320006 4500002 -4
        320010 4500002 -3
        320002 4500006 -9
        320006 4500006 -8
        320010 4500006 -7
        """;

    // A .prj naming NAD83 / UTM zone 18N (EPSG:26918), which S-102 Ed 3.0.0
    // Table 5-1 doesn't list.
    private const string EsriNad83Utm18NWkt =
        "PROJCS[\"NAD_1983_UTM_Zone_18N\",GEOGCS[\"GCS_North_American_1983\",DATUM[\"D_North_American_1983\",SPHEROID[\"GRS_1980\",6378137.0,298.257222101]]," +
        "PRIMEM[\"Greenwich\",0.0],UNIT[\"Degree\",0.0174532925199433]],PROJECTION[\"Transverse_Mercator\"],PARAMETER[\"False_Easting\",500000.0]," +
        "PARAMETER[\"False_Northing\",0.0],PARAMETER[\"Central_Meridian\",-75.0],PARAMETER[\"Scale_Factor\",0.9996],PARAMETER[\"Latitude_Of_Origin\",0.0]," +
        "UNIT[\"Meter\",1.0]]";

    [Theory]
    [InlineData("grid.asc", "grid.prj", UtmAsciiGrid)]
    [InlineData("soundings.xyz", "soundings.prj", UtmXyz)]
    public void TextSource_WithANad83Prj_ExitsTwo_WithTheTable51Hint_AndWritesNothing(string fileName, string prjName, string text)
    {
        var source = Write(fileName, text);
        Write(prjName, EsriNad83Utm18NWkt);
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--vertical-datum", "12", "-o", output, source]);

        Assert.Equal(2, exit);
        Assert.Contains("The .prj file's horizontal CRS is EPSG:26918 (NAD83 / UTM zone 18N), which S-102 Edition 3.0.0 doesn't allow; Table 5-1 lists only", stdout);
        Assert.Contains("pass --horizontal-crs 32618 (WGS 84 / UTM zone 18N)", stdout);
        Assert.False(File.Exists(output));
    }

    [Theory]
    [InlineData("grid.asc", "grid.prj", UtmAsciiGrid)]
    [InlineData("soundings.xyz", "soundings.prj", UtmXyz)]
    public void TextSource_WithANad83Prj_ConvertsWithTheSuggestedCrs(string fileName, string prjName, string text)
    {
        var source = Write(fileName, text);
        Write(prjName, EsriNad83Utm18NWkt);
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--vertical-datum", "12", "--horizontal-crs", "32618", "-o", output, source]);

        Assert.True(exit == 0, stdout);
        Assert.Contains("Horizontal CRS: EPSG:32618 (from the option; the .prj file gives 26918)", stdout);
        Assert.Equal(32618, ReadS102(output).HorizontalCRS);
    }

    [Fact]
    public void AsciiGrid_WithoutCrs_ExitsTwo()
    {
        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--vertical-datum", "12", "-o", Output(), Write("grid.asc", UtmAsciiGrid)]);

        Assert.Equal(2, exit);
        Assert.Contains("there's no .prj file", stdout);
        Assert.Contains("--horizontal-crs", stdout);
    }

    [Fact]
    public void AsciiGrid_WithAnUnidentifiedPrj_ExitsTwo()
    {
        var source = Write("grid.asc", UtmAsciiGrid);
        Write("grid.prj", "PROJCS[\"Lambert\",GEOGCS[\"WGS 84\",DATUM[\"WGS_1984\",SPHEROID[\"WGS 84\",6378137,298.257223563]]],PROJECTION[\"Lambert_Conformal_Conic_2SP\"],UNIT[\"metre\",1]]");

        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--vertical-datum", "12", "-o", Output(), source]);

        Assert.Equal(2, exit);
        Assert.Contains("Couldn't identify the CRS in the .prj file", stdout);
    }

    [Fact]
    public void AsciiGrid_RefusesCellSize()
    {
        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--vertical-datum", "12", "--horizontal-crs", "32618", "--cell-size", "4", "-o", Output(), Write("grid.asc", UtmAsciiGrid)]);

        Assert.Equal(2, exit);
        Assert.Contains("already a grid", stdout);
    }

    [Theory]
    [InlineData("grid.asc", "an ESRI ASCII grid")]
    [InlineData("points.xyz", "an XYZ file")]
    public void TextGrid_RefusesBand(string fileName, string source)
    {
        var text = fileName.EndsWith(".asc", StringComparison.Ordinal) ? UtmAsciiGrid : UtmXyz;
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--vertical-datum", "12", "--horizontal-crs", "32618", "--band", "1", "-o", output, Write(fileName, text)]);

        Assert.Equal(2, exit);
        Assert.Contains($"--band applies only to a GeoTIFF; the source is {source}.", stdout);
        Assert.False(File.Exists(output));
    }

    [Theory]
    [InlineData("grid.asc", "an ESRI ASCII grid")]
    [InlineData("points.xyz", "an XYZ file")]
    public void TextGrid_RefusesUncertaintyBand(string fileName, string source)
    {
        var text = fileName.EndsWith(".asc", StringComparison.Ordinal) ? UtmAsciiGrid : UtmXyz;
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--vertical-datum", "12", "--horizontal-crs", "32618", "--uncertainty-band", "2", "-o", output, Write(fileName, text)]);

        Assert.Equal(2, exit);
        Assert.Contains($"--uncertainty-band applies only to a GeoTIFF; the source is {source}.", stdout);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void MalformedAsciiGrid_ExitsFive()
    {
        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--vertical-datum", "12", "--horizontal-crs", "32618", "-o", Output(), Write("grid.asc", "ncols 2\nnrows 1\nxllcorner 0\nyllcorner 0\ncellsize 1\n1\n")]);

        Assert.Equal(5, exit);
        Assert.Contains("Malformed source: ESRI ASCII grid", stdout);
    }

    [Fact]
    public void GriddedXyz_ConvertsToS102_ThatPassesTheRules()
    {
        // Geographic, 0.001° apart, one node missing; depths positive down.
        var source = Write("grid.xyz", """
            lon,lat,depth
            -70.000,41.000,10
            -69.999,41.000,11
            -69.998,41.000,12
            -70.000,41.001,9
            -69.998,41.001,8
            """);
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "--positive", "down", "--horizontal-crs", "4326", "--vertical-datum", "LAT", "-o", output, source]);

        Assert.True(exit == 0, stdout);
        Assert.Contains("Source: XYZ, 5 points on a regular grid 0.001 x 0.001 apart, 2 rows x 3 columns.", stdout);
        var dataset = ReadS102(output);
        Assert.Equal(23, dataset.VerticalDatum);
        var coverage = Assert.Single(dataset.Coverages);
        Assert.Equal(41.0, coverage.OriginLatitude, 9);
        Assert.Equal(-70.0, coverage.OriginLongitude, 9);
        Assert.Equal([10f, 11f, 12f, 9f, Fill, 8f], coverage.Values.Select(v => v.Depth));
        Assert.Empty(S102DatasetRules.Validate(dataset).Findings);
    }

    [Fact]
    public void ScatteredXyz_WithoutCellSize_ExitsTwo()
    {
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--horizontal-crs", "32618", "--vertical-datum", "12", "-o", output, Write("soundings.xyz", ScatteredSoundings())]);

        Assert.Equal(2, exit);
        Assert.Contains("don't lie on a regular grid", stdout);
        Assert.Contains("--cell-size", stdout);
        Assert.False(File.Exists(output));
    }

    [Theory]
    [InlineData(null, 12f)]
    [InlineData("shoalest", 12f)]
    [InlineData("mean", 14f)]
    [InlineData("deepest", 16f)]
    public void ScatteredXyz_IsBinned_ThatPassesTheRules(string? statistic, float firstCellDepth)
    {
        // Comma-separated, .txt: recognised by content.
        var source = Write("soundings.txt", ScatteredSoundings());
        var output = Output();
        string[] args = ["s102", "convert", "--positive", "up", "--horizontal-crs", "32618", "--vertical-datum", "12", "--cell-size", "10", "-o", output, source];
        if (statistic is not null)
            args = [.. args, "--statistic", statistic];

        var (exit, stdout) = Run(args);

        Assert.True(exit == 0, stdout);
        Assert.Contains($"7 points binned into 10 x 10 cells ({statistic ?? "shoalest"}), 2 rows x 3 columns", stdout);
        var dataset = ReadS102(output);
        var coverage = Assert.Single(dataset.Coverages);
        Assert.Equal(320_000, coverage.OriginLongitude);
        Assert.Equal(4_500_000, coverage.OriginLatitude);
        // z is an elevation: -12, -14 and -16 m are depths 12, 14 and 16.
        Assert.Equal(firstCellDepth, coverage.Values[0].Depth, 4);
        Assert.Equal(Fill, coverage.Values[3].Depth);
        Assert.Equal(7f, coverage.Values[4].Depth);
        var report = S102DatasetRules.Validate(dataset, new ValidationContext { CrsTransformFactory = new ProjNetCrsTransformFactory() });
        Assert.Empty(report.Findings);
    }

    [Fact]
    public void Xyz_WithUncertainty_WritesIt()
    {
        var source = Write("points.xyz", "0 0 5 0.25\n10 0 6 0.5\n0 10 7 0.75\n10 10 8 1\n");
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "--positive", "down", "--horizontal-crs", "32618", "--vertical-datum", "12", "-o", output, source]);

        Assert.True(exit == 0, stdout);
        Assert.DoesNotContain("Uncertainty: none", stdout);
        Assert.Equal([0.25f, 0.5f, 0.75f, 1f], ReadS102(output).Coverages[0].Values.Select(v => v.Uncertainty));
    }

    [Fact]
    public void Xyz_WithoutPositive_ExitsTwo()
    {
        var (exit, stdout) = Run(["s102", "convert", "--horizontal-crs", "32618", "--vertical-datum", "12", "--cell-size", "10", "-o", Output(), Write("soundings.xyz", ScatteredSoundings())]);

        Assert.Equal(2, exit);
        Assert.Contains("--positive", stdout);
    }

    [Fact]
    public void Xyz_WithoutCrs_ExitsTwo()
    {
        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--vertical-datum", "12", "--cell-size", "10", "-o", Output(), Write("soundings.xyz", ScatteredSoundings())]);

        Assert.Equal(2, exit);
        Assert.Contains("--horizontal-crs", stdout);
    }

    [Fact]
    public void Xyz_CellSizeGivingTooManyCells_ExitsTwo()
    {
        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--horizontal-crs", "32618", "--vertical-datum", "12", "--cell-size", "0.0001", "-o", Output(), Write("soundings.xyz", ScatteredSoundings())]);

        Assert.Equal(2, exit);
        Assert.Contains("use a larger cell size", stdout);
    }

    [Fact]
    public void RaggedXyz_ExitsFive()
    {
        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--horizontal-crs", "32618", "--vertical-datum", "12", "--cell-size", "10", "-o", Output(), Write("soundings.xyz", "0 0 1\n1 1 2 0.5\n")]);

        Assert.Equal(5, exit);
        Assert.Contains("Malformed source: XYZ, line 2", stdout);
    }

    [Fact]
    public void StatisticWithoutCellSize_IsRefused()
    {
        var (exit, stdout) = Run(["s102", "convert", "--statistic", "mean", "-o", Output(), Write("soundings.xyz", ScatteredSoundings())]);

        Assert.NotEqual(0, exit);
        Assert.Contains("give --cell-size with it", stdout);
    }

    [Fact]
    public void Bbox_CutsABinnedGrid()
    {
        var source = Write("soundings.xyz", "-70.0 41.0 5\n-69.99 41.0 6\n-69.98 41.01 7\n");
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "--positive", "down", "--horizontal-crs", "4326", "--vertical-datum", "12", "--cell-size", "0.01", "--bbox", "-69.994,40.99,-69.984,41.004", "-o", output, source]);

        Assert.True(exit == 0, stdout);
        var coverage = ReadS102(output).Coverages[0];
        Assert.Equal(1, coverage.NumPointsLatitudinal);
        Assert.Equal(2, coverage.NumPointsLongitudinal);
        Assert.Equal([6f, Fill], coverage.Values.Select(v => v.Depth));
    }

    // Elevations (positive up) around 320000 E, 4500000 N: three in the cell
    // centred on (320000, 4500000), the rest in other cells of a 10 m grid.
    private static string ScatteredSoundings() => """
        # synthetic soundings
        x,y,z
        320001.5,4500002.25,-12
        319996.1,4499998.7,-14
        320003.9,4500004.9,-16
        320011.2,4500001.0,-9
        320018.4,4500003.3,-8.5
        320013.0,4500012.0,-7
        320024.9,4500001.1,-6
        """;

    private string Write(string fileName, string text)
    {
        var path = Path.Combine(_directory, fileName);
        File.WriteAllText(path, text);
        return path;
    }

    private string Output() => Path.Combine(_directory, $"{Guid.NewGuid():N}.h5");

    private static S102Dataset ReadS102(string path)
    {
        using var file = PureHdfFile.Open(path);
        return S102DatasetReader.Read(file);
    }

    private static (int Exit, string Stdout) Run(string[] args)
    {
        var writer = new StringWriter();
        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors,
            Out = new AnsiConsoleOutput(writer),
        });
        console.Profile.Width = 1000;

        var original = AnsiConsole.Console;
        AnsiConsole.Console = console;
        try
        {
            int exit = CliApp.Build(console: console).Run(args, TestContext.Current.CancellationToken);
            return (exit, writer.ToString());
        }
        finally
        {
            AnsiConsole.Console = original;
        }
    }
}
