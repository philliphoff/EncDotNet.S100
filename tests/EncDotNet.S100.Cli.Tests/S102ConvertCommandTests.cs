using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.S102;
using EncDotNet.S100.Datasets.S102.Validation;
using EncDotNet.S100.Hdf5.PureHdf;
using EncDotNet.S100.TestSupport;
using EncDotNet.S100.Validation;
using Spectre.Console;

namespace EncDotNet.S100.Cli.Tests;

/// <summary>
/// Tests for <c>s100 s102 convert</c> (#1846): converting synthetic BAG files
/// to S-102 Edition 3.0.0, reading the output back with
/// <see cref="S102DatasetReader"/> and checking it with the S-102 rules, and
/// the refusals.
/// </summary>
[Collection(ConsoleCollection.Name)]
public sealed class S102ConvertCommandTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("s102-convert-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public void UtmBag_ConvertsToS102_ThatPassesTheRules()
    {
        var source = WriteBag(new BagFixtures.Bag { HorizontalCode = BagFixtures.Wgs84Utm18Wkt });
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "-o", output, source]);

        Assert.True(exit == 0, stdout);
        Assert.Contains("as S-102 3.0.0 (3 rows x 4 columns, 11 cells with a depth)", stdout);
        Assert.Contains("Horizontal CRS: EPSG:32618 (from BAG metadata)", stdout);
        Assert.Contains("Vertical datum: 12 Mean Lower Low Water (from BAG metadata)", stdout);
        Assert.Contains("Issue date: 20240615 (from BAG metadata)", stdout);
        Assert.DoesNotContain("Warning", stdout);

        var dataset = ReadS102(output);
        Assert.Equal(32618, dataset.HorizontalCRS);
        Assert.Equal(12, dataset.VerticalDatum);
        Assert.Equal("20240615", dataset.IssueDate);
        var coverage = Assert.Single(dataset.Coverages);
        Assert.Equal(4_500_000, coverage.OriginLatitude);
        Assert.Equal(320_000, coverage.OriginLongitude);
        Assert.Equal(new BathymetryValue(10f, 0.5f), coverage.Values[0]);
        Assert.Equal(new BathymetryValue(1_000_000f, 1_000_000f), coverage.Values[6]);
        var report = S102DatasetRules.Validate(dataset, new ValidationContext { CrsTransformFactory = new ProjNetCrsTransformFactory() });
        Assert.Empty(report.Findings);
    }

    [Fact]
    public void GeographicBag_ConvertsToS102_ThatPassesTheRules()
    {
        var source = WriteBag(new BagFixtures.Bag
        {
            OriginX = -70.25,
            OriginY = 41.5,
            SpacingX = 0.0005,
            SpacingY = 0.0005,
            HorizontalCode = BagFixtures.Wgs84Wkt,
        });
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "-o", output, source]);

        Assert.True(exit == 0, stdout);
        var dataset = ReadS102(output);
        Assert.Equal(4326, dataset.HorizontalCRS);
        Assert.Equal(41.5, dataset.Coverages[0].OriginLatitude, 12);
        Assert.Equal(-70.25, dataset.Coverages[0].OriginLongitude, 12);
        Assert.Empty(S102DatasetRules.Validate(dataset).Findings);

        var (validateExit, validate) = Run(["validate", output]);
        Assert.True(validateExit == 0, validate);
    }

    [Theory]
    [InlineData("WKT", BagFixtures.Nad83Utm18Wkt, 26918, "NAD83 / UTM zone 18N", 32618, "WGS 84 / UTM zone 18N")]
    [InlineData("EPSG", "25832", 25832, "ETRS89 / UTM zone 32N", 32632, "WGS 84 / UTM zone 32N")]
    public void Nad83OrEtrs89UtmBag_ExitsTwo_AndNamesTheWgs84Zone(string codeSpace, string code, int epsg, string name, int suggestion, string suggestionName)
    {
        var source = WriteBag(new BagFixtures.Bag { HorizontalCode = code, HorizontalCodeSpace = codeSpace });
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "-o", output, source]);

        Assert.Equal(2, exit);
        Assert.Contains($"The BAG's horizontal CRS is EPSG:{epsg} ({name}), which S-102 Edition 3.0.0 doesn't allow; Table 5-1 lists only", stdout);
        Assert.Contains($"pass --horizontal-crs {suggestion} ({suggestionName})", stdout);
        Assert.Contains("without a datum shift", stdout);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void Nad83UtmBag_WithTheWgs84Zone_IsRelabelled_AndPassesTheRules()
    {
        var source = WriteBag(new BagFixtures.Bag());
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "--horizontal-crs", "32618", "-o", output, source]);

        Assert.True(exit == 0, stdout);
        Assert.Contains("Horizontal CRS: EPSG:32618 (from the option; the BAG metadata gives 26918)", stdout);
        Assert.Contains(
            "Relabelled: the BAG states EPSG:26918 (NAD83 / UTM zone 18N); its coordinates are kept and labelled EPSG:32618, without a datum shift or reprojection.",
            stdout);
        Assert.DoesNotContain("Warning", stdout);

        var dataset = ReadS102(output);
        Assert.Equal(32618, dataset.HorizontalCRS);
        Assert.Equal(4_500_000, dataset.Coverages[0].OriginLatitude);
        Assert.Equal(320_000, dataset.Coverages[0].OriginLongitude);
        var report = S102DatasetRules.Validate(dataset, new ValidationContext { CrsTransformFactory = new ProjNetCrsTransformFactory() });
        Assert.Empty(report.Findings);

        var (validateExit, validate) = Run(["validate", output]);
        Assert.True(validateExit == 0, validate);
        Assert.DoesNotContain("S102-R-3.1", validate);
    }

    [Fact]
    public void Nad83HorizontalCrsOption_ExitsTwo_AndNamesTheWgs84Zone()
    {
        var source = WriteBag(new BagFixtures.Bag { HorizontalCode = BagFixtures.Wgs84Utm18Wkt });
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "--horizontal-crs", "26918", "-o", output, source]);

        Assert.Equal(2, exit);
        Assert.Contains("--horizontal-crs gives EPSG:26918 (NAD83 / UTM zone 18N)", stdout);
        Assert.Contains("pass --horizontal-crs 32618", stdout);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void Options_OverrideTheMetadata_AndTheSummarySaysSo()
    {
        var output = Output();

        var (exit, stdout) = Run(
        [
            "s102", "convert", "--horizontal-crs", "EPSG:32618", "--vertical-datum", "LAT", "--issue-date", "20250102",
            "-o", output, WriteBag(new BagFixtures.Bag()),
        ]);

        Assert.True(exit == 0, stdout);
        Assert.Contains("EPSG:32618 (from the option; the BAG metadata gives 26918)", stdout);
        Assert.Contains("23 Lowest Astronomical Tide (from the option; the BAG metadata gives 12)", stdout);
        Assert.Contains("Issue date: 20250102 (from --issue-date)", stdout);
        var dataset = ReadS102(output);
        Assert.Equal(32618, dataset.HorizontalCRS);
        Assert.Equal(23, dataset.VerticalDatum);
        Assert.Equal("20250102", dataset.IssueDate);
    }

    [Fact]
    public void UndatedBag_UsesToday()
    {
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "-o", output, WriteBag(new BagFixtures.Bag { HorizontalCode = BagFixtures.Wgs84Utm18Wkt, CitationDate = null, DateStamp = null })]);

        Assert.True(exit == 0, stdout);
        Assert.Contains("(from today (UTC); the BAG metadata has no date)", stdout);
        Assert.Matches("^[0-9]{8}$", ReadS102(output).IssueDate);
    }

    [Fact]
    public void Bbox_CutsTheGrid()
    {
        // A WGS 84 grid, 0.001° cells; the box covers columns 1–2 and rows 0–1.
        var source = WriteBag(new BagFixtures.Bag
        {
            OriginX = -70.0,
            OriginY = 41.0,
            SpacingX = 0.001,
            SpacingY = 0.001,
            HorizontalCode = BagFixtures.Wgs84Wkt,
        });
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "--bbox", "-69.9988,40.9990,-69.9978,41.0012", "-o", output, source]);

        Assert.True(exit == 0, stdout);
        var coverage = ReadS102(output).Coverages[0];
        Assert.Equal(2, coverage.NumPointsLatitudinal);
        Assert.Equal(2, coverage.NumPointsLongitudinal);
        Assert.Equal(-69.999, coverage.OriginLongitude, 9);
        Assert.Equal(41.0, coverage.OriginLatitude, 9);
        Assert.Equal([10.1f, 10.2f, 11.1f, 1_000_000f], coverage.Values.Select(v => v.Depth));
    }

    [Fact]
    public void BboxOutsideTheGrid_ExitsTwo()
    {
        var (exit, stdout) = Run(["s102", "convert", "--bbox", "10,10,11,11", "-o", Output(), WriteBag(new BagFixtures.Bag { HorizontalCode = BagFixtures.Wgs84Utm18Wkt })]);

        Assert.Equal(2, exit);
        Assert.Contains("No grid cell overlaps", stdout);
    }

    [Fact]
    public void Bag_RefusesBand()
    {
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "--band", "1", "-o", output, WriteBag(new BagFixtures.Bag { HorizontalCode = BagFixtures.Wgs84Utm18Wkt })]);

        Assert.Equal(2, exit);
        Assert.Contains("--band applies only to a GeoTIFF; the source is a BAG.", stdout);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void Bag_RefusesUncertaintyBand()
    {
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "--uncertainty-band", "2", "-o", output, WriteBag(new BagFixtures.Bag { HorizontalCode = BagFixtures.Wgs84Utm18Wkt })]);

        Assert.Equal(2, exit);
        Assert.Contains("--uncertainty-band applies only to a GeoTIFF; the source is a BAG.", stdout);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void UnknownVerticalDatum_NeedsTheOption()
    {
        var source = WriteBag(new BagFixtures.Bag
        {
            HorizontalCode = BagFixtures.Wgs84Utm18Wkt,
            VerticalCode = "VERT_CS[\"Chart Datum\",VERT_DATUM[\"Chart Datum\",2005]]",
        });
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "-o", output, source]);

        Assert.Equal(2, exit);
        Assert.Contains("--vertical-datum", stdout);
        Assert.Contains("Chart Datum", stdout);
        Assert.False(File.Exists(output));

        var (retryExit, retry) = Run(["s102", "convert", "--vertical-datum", "23", "-o", output, source]);
        Assert.True(retryExit == 0, retry);
        Assert.Equal(23, ReadS102(output).VerticalDatum);
    }

    [Fact]
    public void UnknownHorizontalCrs_NeedsTheOption()
    {
        var source = WriteBag(new BagFixtures.Bag { HorizontalCode = "PROJCS[\"Lambert\",GEOGCS[\"WGS 84\",DATUM[\"WGS_1984\",SPHEROID[\"WGS 84\",6378137,298.257223563]]],PROJECTION[\"Lambert_Conformal_Conic_2SP\"],UNIT[\"metre\",1]]" });
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "-o", output, source]);

        Assert.Equal(2, exit);
        Assert.Contains("--horizontal-crs", stdout);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void CrsOutsideTable51_ExitsTwo()
    {
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "--horizontal-crs", "3857", "-o", output, WriteBag(new BagFixtures.Bag())]);

        Assert.Equal(2, exit);
        Assert.Contains("--horizontal-crs gives EPSG:3857, which S-102 Edition 3.0.0 doesn't allow", stdout);
        Assert.Contains("only if the grid's coordinates are already in it", stdout);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void VariableResolutionBag_IsNotSupported()
    {
        var (exit, stdout) = Run(["s102", "convert", "-o", Output(), WriteBag(new BagFixtures.Bag { VariableResolution = true })]);

        Assert.Equal(4, exit);
        Assert.Contains("variable-resolution", stdout);
    }

    [Fact]
    public void MalformedBag_IsNonConforming()
    {
        var (exit, stdout) = Run(["s102", "convert", "-o", Output(), WriteBag(new BagFixtures.Bag { StatedRowResolution = 7 })]);

        Assert.Equal(5, exit);
        Assert.Contains("row resolution", stdout);
    }

    [Theory]
    [InlineData("survey.tif")]
    [InlineData("survey.dat")]
    public void TiffMagic_IsReadAsGeoTiff_WhateverTheExtension(string fileName)
    {
        // A TIFF header with no image directory: detected by its magic bytes, then malformed.
        var source = Path.Combine(_directory, fileName);
        File.WriteAllBytes(source, [(byte)'I', (byte)'I', 42, 0, 8, 0, 0, 0]);

        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "-o", Output(), source]);

        Assert.Equal(5, exit);
        Assert.Contains("Malformed source: GeoTIFF:", stdout);
    }

    [Fact]
    public void Bag_RefusesPositive()
    {
        var (exit, stdout) = Run(["s102", "convert", "--positive", "down", "-o", Output(), WriteBag(new BagFixtures.Bag())]);

        Assert.Equal(2, exit);
        Assert.Contains("--positive doesn't apply", stdout);
    }

    [Fact]
    public void Bag_RefusesCellSize()
    {
        var (exit, stdout) = Run(["s102", "convert", "--cell-size", "4", "-o", Output(), WriteBag(new BagFixtures.Bag())]);

        Assert.Equal(2, exit);
        Assert.Contains("--cell-size and --statistic apply only to XYZ", stdout);
    }

    [Fact]
    public void UnrecognisedFile_ExitsTwo()
    {
        var source = Path.Combine(_directory, "notes.txt");
        File.WriteAllText(source, "hello");

        var (exit, stdout) = Run(["s102", "convert", "-o", Output(), source]);

        Assert.Equal(2, exit);
        Assert.Contains("isn't a format s102 convert recognises", stdout);
    }

    [Fact]
    public void S102Input_ExitsTwo()
    {
        var bag = WriteBag(new BagFixtures.Bag { HorizontalCode = BagFixtures.Wgs84Utm18Wkt });
        var s102 = Output();
        Assert.Equal(0, Run(["s102", "convert", "-o", s102, bag]).Exit);

        var (exit, stdout) = Run(["s102", "convert", "-o", Output(), s102]);

        Assert.Equal(2, exit);
        Assert.Contains("already an S-102 dataset", stdout);
    }

    [Theory]
    [InlineData("--vertical-datum", "NAVD88")]
    [InlineData("--vertical-datum", "45")]
    [InlineData("--horizontal-crs", "UTM18")]
    [InlineData("--bbox", "1,2,3")]
    [InlineData("--bbox", "3,2,1,4")]
    [InlineData("--issue-date", "2024-06-15")]
    [InlineData("--positive", "sideways")]
    [InlineData("--cell-size", "0")]
    [InlineData("--cell-size", "four")]
    [InlineData("--statistic", "median")]
    public void InvalidOption_IsRefused(string option, string value)
    {
        var (exit, stdout) = Run(["s102", "convert", option, value, "-o", Output(), WriteBag(new BagFixtures.Bag())]);

        Assert.NotEqual(0, exit);
        Assert.Contains(option, stdout);
    }

    [Fact]
    public void MissingOutput_IsRefused()
    {
        var (exit, stdout) = Run(["s102", "convert", WriteBag(new BagFixtures.Bag())]);

        Assert.NotEqual(0, exit);
        Assert.Contains("-o|--output", stdout);
    }

    private string WriteBag(BagFixtures.Bag bag) =>
        BagFixtures.Write(Path.Combine(_directory, $"{Guid.NewGuid():N}.bag"), bag);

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
