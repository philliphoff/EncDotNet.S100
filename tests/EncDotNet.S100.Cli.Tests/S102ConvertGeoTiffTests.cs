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
/// Tests for <c>s100 s102 convert</c> with GeoTIFF input (#1846):
/// converting synthetic GeoTIFFs from <see cref="TiffFixtures"/>, reading the
/// output back with <see cref="S102DatasetReader"/> and checking it with the
/// S-102 rules, and each refusal and its exit code.
/// </summary>
[Collection(ConsoleCollection.Name)]
public sealed class S102ConvertGeoTiffTests : IDisposable
{
    private const float Fill = 1_000_000f;

    private readonly string _directory = Directory.CreateTempSubdirectory("s102-convert-tiff-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public void PixelIsArea_ConvertsToS102_ThatPassesTheRules()
    {
        // MSL height: datum 3, axis up, matching --positive up.
        var source = Write(TiffFixtures.Elevations() with { VerticalCrs = 5714, Compression = 8, Predictor = 3 });
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--issue-date", "20240615", "-o", output, source]);

        Assert.True(exit == 0, stdout);
        Assert.Contains("as S-102 3.0.0 (3 rows x 4 columns, 11 cells with a depth)", stdout);
        Assert.Contains("Source: GeoTIFF, 3 rows x 4 columns, float32, compression Deflate, strips.", stdout);
        Assert.Contains("Raster type: PixelIsArea; the origin is half a pixel in from the tie point's corner, so the south-west cell centre is (500001, 4499995).", stdout);
        Assert.Contains("Sign: values are elevations, positive up; depth is -z (from --positive)", stdout);
        Assert.Contains("Horizontal CRS: EPSG:32618 (from the GeoKeys)", stdout);
        Assert.Contains("Vertical datum: 3 Mean Sea Level (from VerticalCSTypeGeoKey 5714)", stdout);
        Assert.Contains("Uncertainty: none in the source", stdout);

        var dataset = ReadS102(output);
        Assert.Equal(32618, dataset.HorizontalCRS);
        Assert.Equal(3, dataset.VerticalDatum);
        Assert.Equal("20240615", dataset.IssueDate);
        var coverage = Assert.Single(dataset.Coverages);
        Assert.Equal(4_499_995, coverage.OriginLatitude);
        Assert.Equal(500_001, coverage.OriginLongitude);
        Assert.Equal(new BathymetryValue(5f, Fill), coverage.Values[0]);
        Assert.Equal(new BathymetryValue(Fill, Fill), coverage.Values[5]);
        Assert.Equal(new BathymetryValue(13f, Fill), coverage.Values[11]);
        var report = S102DatasetRules.Validate(dataset, new ValidationContext { CrsTransformFactory = new ProjNetCrsTransformFactory() });
        Assert.Empty(report.Findings);
    }

    [Fact]
    public void PixelIsPoint_OriginIsTheTiePoint()
    {
        var source = Write(TiffFixtures.Elevations() with { RasterType = 2 });
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--vertical-datum", "MLLW", "-o", output, source]);

        Assert.True(exit == 0, stdout);
        Assert.Contains("Raster type: PixelIsPoint; the tie point is a pixel centre, so the south-west cell centre is (500000, 4499996).", stdout);
        Assert.Contains("Vertical datum: 12 Mean Lower Low Water (from --vertical-datum)", stdout);
        var coverage = Assert.Single(ReadS102(output).Coverages);
        Assert.Equal(4_499_996, coverage.OriginLatitude);
        Assert.Equal(500_000, coverage.OriginLongitude);
    }

    [Fact]
    public void GeographicBigTiff_OfDepths_ConvertsAndCrops()
    {
        var values = new double[20 * 10];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = 5 + (i % 20);
        }

        var source = Write(new TiffFixtures.GeoTiff
        {
            Width = 20,
            Height = 10,
            Values = values,
            BigTiff = true,
            BigEndian = true,
            Compression = 5,
            Predictor = 3,
            TileWidth = 16,
            ModelType = 2,
            ProjectedCrs = null,
            GeographicCrs = 4326,
            VerticalCrs = 5861,
            PixelScale = [0.001, 0.001, 0],
            Tiepoint = [0, 0, 0, -70, 41.01, 0],
        });
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "--positive", "down", "--bbox", "-69.995,41.0,-69.985,41.01", "-o", output, source]);

        Assert.True(exit == 0, stdout);
        Assert.Contains("Source: BigTIFF, 10 rows x 20 columns, float32, compression LZW, tiled.", stdout);
        Assert.Contains("Vertical datum: 23 Lowest Astronomical Tide (from VerticalCSTypeGeoKey 5861)", stdout);
        var dataset = ReadS102(output);
        Assert.Equal(4326, dataset.HorizontalCRS);
        var coverage = Assert.Single(dataset.Coverages);
        Assert.True(coverage.NumPointsLongitudinal < 20, stdout);
        var report = S102DatasetRules.Validate(dataset, new ValidationContext { CrsTransformFactory = new ProjNetCrsTransformFactory() });
        Assert.Empty(report.Findings);
    }

    [Fact]
    public void VerticalDatumOption_OverridesTheFile()
    {
        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--vertical-datum", "LAT", "-o", Output(), Write(TiffFixtures.Elevations() with { VerticalCrs = 5714 })]);

        Assert.True(exit == 0, stdout);
        Assert.Contains("Vertical datum: 23 Lowest Astronomical Tide (from --vertical-datum; VerticalCSTypeGeoKey 5714 gives 3)", stdout);
    }

    [Fact]
    public void FeetAreConvertedToMetres()
    {
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--vertical-datum", "12", "-o", output, Write(TiffFixtures.Elevations() with { VerticalUnits = 9002 })]);

        Assert.True(exit == 0, stdout);
        Assert.Contains("Units: values converted to metres (x 0.3048)", stdout);
        Assert.Equal(5 * 0.3048f, Assert.Single(ReadS102(output).Coverages).Values[0].Depth, 5);
    }

    [Fact]
    public void WithoutPositive_ExitsTwo()
    {
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "--vertical-datum", "12", "-o", output, Write(TiffFixtures.Elevations())]);

        Assert.Equal(2, exit);
        Assert.Contains("--positive up", stdout);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void PositiveContradictingTheVerticalCrs_ExitsTwo()
    {
        // 5866 is MLLW depth: its axis points down.
        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "-o", Output(), Write(TiffFixtures.Elevations() with { VerticalCrs = 5866 })]);

        Assert.Equal(2, exit);
        Assert.Contains("contradicts the file's vertical CRS (VerticalCSTypeGeoKey 5866)", stdout);
        Assert.Contains("give --positive down if the file is right", stdout);
    }

    [Theory]
    [InlineData(null, "it has no vertical GeoKeys")]
    [InlineData(5703, "its vertical GeoKeys (VerticalCSTypeGeoKey 5703) don't name one S-102 vertical datum")]
    public void WithoutAnS102VerticalDatum_ExitsTwo(int? verticalCrs, string message)
    {
        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "-o", Output(), Write(TiffFixtures.Elevations() with { VerticalCrs = verticalCrs })]);

        Assert.Equal(2, exit);
        Assert.Contains(message, stdout);
        Assert.Contains("--vertical-datum <CODE>", stdout);
    }

    [Fact]
    public void WithoutGeoKeys_NeedsHorizontalCrs()
    {
        var source = Write(TiffFixtures.Elevations() with { NoGeoKeys = true });

        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--vertical-datum", "12", "-o", Output(), source]);
        Assert.Equal(2, exit);
        Assert.Contains("The GeoTIFF has no GeoKeys stating its horizontal CRS. Give it with --horizontal-crs <EPSG>", stdout);

        (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--vertical-datum", "12", "--horizontal-crs", "32618", "-o", Output(), source]);
        Assert.True(exit == 0, stdout);
        Assert.Contains("Horizontal CRS: EPSG:32618 (from the option)", stdout);
    }

    [Fact]
    public void UserDefinedCrs_ExitsTwo_NamingTheKeys()
    {
        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--vertical-datum", "12", "-o", Output(), Write(TiffFixtures.Elevations() with { ProjectedCrs = 32767 })]);

        Assert.Equal(2, exit);
        Assert.Contains("from its GeoKeys (GTModelTypeGeoKey 1, ProjectedCSTypeGeoKey 32767)", stdout);
    }

    [Fact]
    public void Nad83Utm_ExitsTwo_ThenRelabelsWithTheOption()
    {
        var source = Write(TiffFixtures.Elevations() with { ProjectedCrs = 26918 });

        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--vertical-datum", "12", "-o", Output(), source]);
        Assert.Equal(2, exit);
        Assert.Contains("The GeoTIFF's horizontal CRS is EPSG:26918", stdout);
        Assert.Contains("--horizontal-crs 32618", stdout);

        (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--vertical-datum", "12", "--horizontal-crs", "32618", "-o", Output(), source]);
        Assert.True(exit == 0, stdout);
        Assert.Contains("EPSG:32618 (from the option; the GeoKeys give 26918)", stdout);
        Assert.Contains("Relabelled: the GeoTIFF states EPSG:26918", stdout);
    }

    [Theory]
    [InlineData("--cell-size 4")]
    [InlineData("--cell-size 4 --statistic mean")]
    public void BinningOptions_AreRefused(string options)
    {
        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", .. options.Split(' '), "-o", Output(), Write(TiffFixtures.Elevations())]);

        Assert.Equal(2, exit);
        Assert.Contains("--cell-size and --statistic apply only to XYZ points; a GeoTIFF is already a grid.", stdout);
    }

    [Theory]
    [InlineData("jpeg", "compressed with JPEG")]
    [InlineData("bands", "has 3 bands")]
    [InlineData("rotated", "rotates or shears the grid")]
    [InlineData("gcps", "2 tie points")]
    public void Unsupported_ExitsFour(string what, string message)
    {
        var tiff = TiffFixtures.Elevations();
        tiff = what switch
        {
            "jpeg" => tiff with { Compression = 7 },
            "bands" => tiff with { SamplesPerPixel = 3 },
            "rotated" => tiff with { PixelScale = null, Tiepoint = null, Transformation = [2, 0.1, 0, 500_000, 0.1, -2, 0, 4_500_000, 0, 0, 0, 0, 0, 0, 0, 1] },
            _ => tiff with { Tiepoint = [0, 0, 0, 500_000, 4_500_000, 0, 3, 2, 0, 500_006, 4_499_996, 0] },
        };
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--vertical-datum", "12", "-o", output, Write(tiff)]);

        Assert.Equal(4, exit);
        Assert.Contains("Not supported:", stdout);
        Assert.Contains(message, stdout);
        Assert.False(File.Exists(output));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Band2Of3_IsConverted(int planar)
    {
        // Band 2 holds depths (positive down); bands 1 and 3 hold other values.
        double[] depths = [5, 4, 3, 2, 9, double.NaN, 8, 7, 10, 11, 12, 13];
        double[] other = [.. Enumerable.Repeat(-99d, 12)];
        const string metadata = "<GDALMetadata><Item name=\"DESCRIPTION\" sample=\"1\" role=\"description\">depth</Item></GDALMetadata>";
        var source = Write(TiffFixtures.Elevations() with
        {
            SamplesPerPixel = 3,
            Bands = [other, depths, other],
            PlanarConfiguration = planar,
            Predictor = 3,
            Compression = 8,
            GdalMetadata = metadata,
        });
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "--positive", "down", "--vertical-datum", "12", "--band", "2", "--issue-date", "20240615", "-o", output, source]);

        Assert.True(exit == 0, stdout);
        Assert.Contains("Source: GeoTIFF, 3 rows x 4 columns, band 2 of 3 (depth), float32, compression Deflate, strips.", stdout);
        var coverage = Assert.Single(ReadS102(output).Coverages);

        // South row first.
        Assert.Equal([10f, 11f, 12f, 13f, 9f, Fill, 8f, 7f, 5f, 4f, 3f, 2f], coverage.Values.Select(v => v.Depth));
    }

    [Fact]
    public void MultiBand_WithoutBand_ExitsFour_AndSuggestsBand()
    {
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--vertical-datum", "12", "-o", output, Write(TiffFixtures.Elevations() with { SamplesPerPixel = 3 })]);

        Assert.Equal(4, exit);
        Assert.Contains("Not supported: The GeoTIFF has 3 bands (samples per pixel), and s102 convert reads one band of depths or elevations. Choose it with --band <N>, numbered from 1 to 3", stdout);
        Assert.False(File.Exists(output));
    }

    [Theory]
    [InlineData(3, 4, "the GeoTIFF has 3 bands")]
    [InlineData(1, 2, "the GeoTIFF has 1 band,")]
    public void BandOutOfRange_ExitsTwo(int bands, int band, string message)
    {
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--vertical-datum", "12", "--band", $"{band}", "-o", output, Write(TiffFixtures.Elevations() with { SamplesPerPixel = bands })]);

        Assert.Equal(2, exit);
        Assert.Contains($"Error: --band {band} is out of range: {message}", stdout);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void SingleBand_Band1_IsConverted()
    {
        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--vertical-datum", "12", "--band", "1", "-o", Output(), Write(TiffFixtures.Elevations())]);

        Assert.True(exit == 0, stdout);
        Assert.Contains("Source: GeoTIFF, 3 rows x 4 columns, float32,", stdout);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    public void BandBelowOne_IsInvalid(string band)
    {
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--vertical-datum", "12", "--band", band, "-o", output, Write(TiffFixtures.Elevations())]);

        Assert.NotEqual(0, exit);
        Assert.Contains($"Invalid --band '{band}'. Bands are numbered from 1, as in GDAL.", stdout);
        Assert.False(File.Exists(output));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void UncertaintyBand_FillsTheUncertainty(int planar)
    {
        // Band 1: elevations; band 2: uncertainty in feet, with a GDAL scale; band 3: other values.
        double[] uncertainties = [10, 20, 30, 40, 50, 60, 70, 80, -9999, double.NaN, 110, 120];
        const string metadata =
            "<GDALMetadata>" +
            "<Item name=\"DESCRIPTION\" sample=\"1\" role=\"description\">uncertainty</Item>" +
            "<Item name=\"SCALE\" sample=\"1\" role=\"scale\">0.1</Item>" +
            "<Item name=\"UNITTYPE\" sample=\"1\" role=\"unittype\">ft</Item>" +
            "</GDALMetadata>";
        var source = Write(TiffFixtures.Elevations() with
        {
            SamplesPerPixel = 3,
            Bands = [TiffFixtures.Elevations().Values, uncertainties, [.. Enumerable.Repeat(-99d, 12)]],
            PlanarConfiguration = planar,
            Compression = 5,
            NoData = "-9999",
            GdalMetadata = metadata,
        });
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--vertical-datum", "12", "--band", "1", "--uncertainty-band", "2", "--issue-date", "20261203", "-o", output, source]);

        Assert.True(exit == 0, stdout);
        Assert.Contains("Uncertainty: band 2 of 3 (uncertainty), float32, converted to metres (x 0.3048), not negated by --positive; 9 cells with an uncertainty, the rest written as the fill value.", stdout);
        Assert.DoesNotContain("none in the source", stdout);
        var dataset = ReadS102(output);
        var coverage = Assert.Single(dataset.Coverages);

        // South row first: file row 2, then 1, then 0. Cell 5 has no depth; file cells 8 and 9 are no-data.
        float Feet(double value) => (float)(value * 0.1 * 0.3048);
        float[] expected = [Fill, Fill, Feet(110), Feet(120), Feet(50), Fill, Feet(70), Feet(80), Feet(10), Feet(20), Feet(30), Feet(40)];
        Assert.Equal(expected, coverage.Values.Select(v => v.Uncertainty));
        Assert.Equal([5f, 4f, 3f, 2f], coverage.Values.Take(4).Select(v => v.Depth));
        var report = S102DatasetRules.Validate(dataset, new ValidationContext { CrsTransformFactory = new ProjNetCrsTransformFactory() });
        Assert.Empty(report.Findings);
    }

    [Theory]
    [InlineData("up")]
    [InlineData("down")]
    public void UncertaintyBand_IsNotNegatedByPositive(string positive)
    {
        var source = Write(TiffFixtures.Elevations() with { SamplesPerPixel = 2, Bands = [TiffFixtures.Elevations().Values, [.. Enumerable.Repeat(0.5, 12)]] });
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "--positive", positive, "--vertical-datum", "12", "--band", "1", "--uncertainty-band", "2", "-o", output, source]);

        Assert.True(exit == 0, stdout);
        Assert.Contains("Uncertainty: band 2 of 2, float32, in metres, not negated by --positive; 11 cells with an uncertainty", stdout);
        var values = Assert.Single(ReadS102(output).Coverages).Values;
        Assert.Equal(positive == "up" ? 5f : -5f, values[0].Depth);
        Assert.All(values.Where(v => v.Depth != Fill), v => Assert.Equal(0.5f, v.Uncertainty));
    }

    [Fact]
    public void NegativeUncertainty_ExitsTwo_AndNamesTheBand()
    {
        double[] uncertainties = [0.5, 0.5, 0.5, 0.5, 0.5, -0.5, 0.5, 0.5, 0.5, 0.5, 0.5, -0.25];
        var source = Write(TiffFixtures.Elevations() with { SamplesPerPixel = 2, Bands = [TiffFixtures.Elevations().Values, uncertainties] });
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--vertical-datum", "12", "--band", "1", "--uncertainty-band", "2", "-o", output, source]);

        // File cell 5 has no depth, so only file cell 11 (S-102 row 0, column 3) is refused.
        Assert.Equal(2, exit);
        Assert.Contains("Error: Band 2, the --uncertainty-band, has 1 cell with a depth and a negative or infinite uncertainty, the first -0.25 m at S-102 row 0, column 3", stdout);
        Assert.Contains("S-102 uncertainties are positive (S-102 Ed 3.0.0 §4.4.2.1, Table 10-3)", stdout);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void NegativeUncertainty_OutsideTheBbox_IsNotWritten_AndNotRefused()
    {
        // The negative uncertainty is in the north-east cell; --bbox keeps
        // the two western columns (eastings 500000 to 500004, about 0.00005°).
        double[] uncertainties = [0.5, 0.5, 0.5, -1, 0.5, 0.5, 0.5, 0.5, 0.5, 0.5, 0.5, 0.5];
        var source = Write(TiffFixtures.Elevations() with { SamplesPerPixel = 2, Bands = [TiffFixtures.Elevations().Values, uncertainties] });
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--vertical-datum", "12", "--band", "1", "--uncertainty-band", "2", "--bbox", "-75.001,40,-74.99996,41", "-o", output, source]);

        Assert.True(exit == 0, stdout);
        var coverage = Assert.Single(ReadS102(output).Coverages);
        Assert.Equal(2, coverage.NumPointsLongitudinal);
        Assert.DoesNotContain(-1f, coverage.Values.Select(v => v.Uncertainty));
    }

    [Theory]
    [InlineData(3, 4, "the GeoTIFF has 3 bands")]
    [InlineData(1, 2, "the GeoTIFF has 1 band,")]
    public void UncertaintyBandOutOfRange_ExitsTwo(int bands, int band, string message)
    {
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--vertical-datum", "12", "--band", "1", "--uncertainty-band", $"{band}", "-o", output, Write(TiffFixtures.Elevations() with { SamplesPerPixel = bands })]);

        Assert.Equal(2, exit);
        Assert.Contains($"Error: --uncertainty-band {band} is out of range: {message}", stdout);
        Assert.False(File.Exists(output));
    }

    [Theory]
    [InlineData(3, "2", "2", "(--band)")]
    [InlineData(1, null, "1", "(band 1, the only one without --band)")]
    public void UncertaintyBand_ThatIsTheDepthBand_ExitsTwo(int bands, string? band, string uncertaintyBand, string which)
    {
        var output = Output();
        string[] bandArgs = band is null ? [] : ["--band", band];

        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--vertical-datum", "12", .. bandArgs, "--uncertainty-band", uncertaintyBand, "-o", output, Write(TiffFixtures.Elevations() with { SamplesPerPixel = bands })]);

        Assert.Equal(2, exit);
        Assert.Contains($"Error: --uncertainty-band {uncertaintyBand} is the band of depths or elevations {which}.", stdout);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void UncertaintyBand_OnAMultiBandFileWithoutBand_ExitsFour()
    {
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--vertical-datum", "12", "--uncertainty-band", "2", "-o", output, Write(TiffFixtures.Elevations() with { SamplesPerPixel = 3 })]);

        Assert.Equal(4, exit);
        Assert.Contains("Choose it with --band <N>, numbered from 1 to 3", stdout);
        Assert.False(File.Exists(output));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    public void UncertaintyBandBelowOne_IsInvalid(string band)
    {
        var output = Output();

        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--vertical-datum", "12", "--uncertainty-band", band, "-o", output, Write(TiffFixtures.Elevations())]);

        Assert.NotEqual(0, exit);
        Assert.Contains($"Invalid --uncertainty-band '{band}'. Bands are numbered from 1, as in GDAL.", stdout);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void Ungeoreferenced_ExitsFive()
    {
        var (exit, stdout) = Run(["s102", "convert", "--positive", "up", "--vertical-datum", "12", "-o", Output(), Write(TiffFixtures.Elevations() with { PixelScale = null, Tiepoint = null })]);

        Assert.Equal(5, exit);
        Assert.Contains("Malformed source: GeoTIFF: The TIFF isn't georeferenced", stdout);
    }

    private string Write(TiffFixtures.GeoTiff tiff)
    {
        var path = Path.Combine(_directory, $"{Guid.NewGuid():N}.tif");
        File.WriteAllBytes(path, TiffFixtures.Write(tiff));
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
