using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.S102.Grids;
using EncDotNet.S100.Datasets.S102.Validation;
using EncDotNet.S100.Datasets.S102.Writing;
using EncDotNet.S100.Hdf5.PureHdf;
using EncDotNet.S100.TestSupport;
using EncDotNet.S100.Validation;
using static EncDotNet.S100.TestSupport.TiffFixtures;

namespace EncDotNet.S100.Datasets.S102.Tests.Grids;

/// <summary>
/// <see cref="GeoTiffReader"/> reads a band of uncertainties alongside the
/// band of depths or elevations, and <see cref="GeoTiffGrid.ToS102Dataset"/>
/// carries it into S-102's <c>uncertainty</c> (S-102 Ed 3.0.0 §4.4.2.1,
/// Table 10-3): its own scale, offset and units, no sign flip, no-data as the
/// fill value, and negative values kept for the writer to refuse (#1846).
/// </summary>
public sealed class GeoTiffUncertaintyTests : IDisposable
{
    private const float Fill = S102DatasetWriter.FillValue;
    private const int Width = 37;
    private const int Height = 11;

    private readonly string _directory = Directory.CreateTempSubdirectory("geotiff-uncertainty-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Theory]
    [MemberData(nameof(GeoTiffBandTests.Layouts), MemberType = typeof(GeoTiffBandTests))]
    public void EveryLayout_ReadsDepthAndUncertaintyBands(int planar, bool bigEndian, int compression, int predictor, int? tile, int rowsPerStrip, SampleType type)
    {
        bool unsigned = type is SampleType.UInt8;
        var elevations = Values(i => unsigned ? i % 97 : -(i % 97) - 1);
        var other = Values(i => (i * 7) % 89);
        var uncertainties = Values(i => (i * 3 % 23) + 1);
        var bytes = TiffFixtures.Write(new GeoTiff
        {
            Width = Width,
            Height = Height,
            SamplesPerPixel = 3,
            Bands = [elevations, other, uncertainties],
            Type = type,
            PlanarConfiguration = planar,
            BigEndian = bigEndian,
            Compression = compression,
            Predictor = predictor,
            TileWidth = tile,
            RowsPerStrip = rowsPerStrip,
        });

        var tiff = GeoTiffReader.Read(new MemoryStream(bytes), ZPositive.Up, 1, 3, TestContext.Current.CancellationToken);

        Assert.Equal(1, tiff.Band);
        Assert.Equal(3, tiff.UncertaintyBand);
        Assert.Equal(tiff.SampleType, tiff.UncertaintySampleType);
        Assert.Equal(SouthFirst(elevations, v => -v), tiff.Grid.Depth);
        Assert.Equal(SouthFirst(uncertainties, v => v), tiff.Grid.Uncertainty);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void BandsOfDifferentTypes_EachReadWithItsOwnType(int planar)
    {
        // float32 elevations in band 2, uint16 centimetres in band 1.
        var elevations = Values(i => -(i % 50) - 0.5);
        var centimetres = Values(i => (i * 13) % 400);
        var bytes = TiffFixtures.Write(new GeoTiff
        {
            Width = Width,
            Height = Height,
            SamplesPerPixel = 2,
            Bands = [centimetres, elevations],
            BandTypes = [SampleType.UInt16, SampleType.Float32],
            PlanarConfiguration = planar,
            Compression = 8,
            TileWidth = 16,
            GdalMetadata = "<GDALMetadata><Item name=\"SCALE\" sample=\"0\" role=\"scale\">0.01</Item></GDALMetadata>",
        });

        var tiff = GeoTiffReader.Read(new MemoryStream(bytes), ZPositive.Up, 2, 1, TestContext.Current.CancellationToken);

        Assert.Equal("float32", tiff.SampleType);
        Assert.Equal("uint16", tiff.UncertaintySampleType);
        Assert.Equal(SouthFirst(elevations, v => -v), tiff.Grid.Depth);
        Assert.Equal(SouthFirst(centimetres, v => v * 0.01), tiff.Grid.Uncertainty);
    }

    [Fact]
    public void ScaleOffsetAndUnits_AreTheUncertaintyBandsOwn()
    {
        // GDAL numbers metadata samples from 0: sample 1 is band 2.
        const string metadata =
            "<GDALMetadata>" +
            "<Item name=\"DESCRIPTION\" sample=\"0\" role=\"description\">elevation</Item>" +
            "<Item name=\"SCALE\" sample=\"0\" role=\"scale\">0.01</Item>" +
            "<Item name=\"DESCRIPTION\" sample=\"1\" role=\"description\">uncertainty</Item>" +
            "<Item name=\"SCALE\" sample=\"1\" role=\"scale\">2</Item>" +
            "<Item name=\"OFFSET\" sample=\"1\" role=\"offset\">1</Item>" +
            "<Item name=\"UNITTYPE\" sample=\"1\" role=\"unittype\">ft</Item>" +
            "</GDALMetadata>";
        var elevations = Enumerable.Range(0, 12).Select(i => (double)-(i * 100)).ToArray();
        var uncertainties = Enumerable.Range(0, 12).Select(i => (double)i).ToArray();
        var tiff = Read(Elevations() with { SamplesPerPixel = 2, Bands = [elevations, uncertainties], GdalMetadata = metadata });

        Assert.Equal("elevation", tiff.BandDescription);
        Assert.Equal(1, tiff.MetresPerUnit);
        Assert.Equal("uncertainty", tiff.UncertaintyBandDescription);
        Assert.Equal(0.3048, tiff.UncertaintyMetresPerUnit);
        Assert.Equal(SouthFirst(elevations, v => -v * 0.01, 4, 3), tiff.Grid.Depth);
        Assert.Equal(SouthFirst(uncertainties, v => ((v * 2) + 1) * 0.3048, 4, 3), tiff.Grid.Uncertainty);
    }

    [Fact]
    public void VerticalUnitsGeoKey_ConvertsBothBandsFromFeet()
    {
        var tiff = Read(Elevations() with { SamplesPerPixel = 2, Bands = [Elevations().Values, [.. Enumerable.Repeat(10d, 12)]], VerticalUnits = 9002 });

        Assert.Equal(0.3048, tiff.MetresPerUnit);
        Assert.Equal(0.3048, tiff.UncertaintyMetresPerUnit);
        Assert.All(tiff.Grid.Uncertainty ?? [], u => Assert.Equal((float)(10 * 0.3048), u));
    }

    [Theory]
    [InlineData(ZPositive.Up)]
    [InlineData(ZPositive.Down)]
    public void Positive_DoesNotFlipTheUncertainty(ZPositive positive)
    {
        var uncertainties = Enumerable.Range(0, 12).Select(i => 0.25 * (i + 1)).ToArray();
        var bytes = TiffFixtures.Write(Elevations() with { SamplesPerPixel = 2, Bands = [Elevations().Values, uncertainties] });

        var tiff = GeoTiffReader.Read(new MemoryStream(bytes), positive, 1, 2, TestContext.Current.CancellationToken);

        Assert.Equal(SouthFirst(uncertainties, v => v, 4, 3), tiff.Grid.Uncertainty);
        Assert.Equal(positive == ZPositive.Up ? 3f : -3f, tiff.Grid.Depth[2]);
    }

    [Fact]
    public void NoDataAndNaN_HaveNoUncertainty_AndBecomeTheFillValue()
    {
        // File rows run north to south; file index 0 is S-102 index 8.
        double[] uncertainties = [-9999, 0.5, double.NaN, 0.5, 0.5, 0.5, 0.5, 0.5, 0.5, 0.5, 0.5, 0.5];
        var tiff = Read(Elevations() with { SamplesPerPixel = 2, Bands = [Elevations().Values, uncertainties], NoData = "-9999" });

        var uncertainty = tiff.Grid.Uncertainty ?? throw new InvalidOperationException("No uncertainty read.");
        Assert.True(float.IsNaN(uncertainty[8]));
        Assert.True(float.IsNaN(uncertainty[10]));
        Assert.Equal(0.5f, uncertainty[9]);

        var values = ToDataset(tiff).Coverages[0].Values;
        Assert.Equal(new BathymetryValue(10f, Fill), values[8]);
        Assert.Equal(new BathymetryValue(11f, 0.5f), values[9]);
        Assert.Equal(new BathymetryValue(12f, Fill), values[10]);

        // The depth's NaN (file index 5, S-102 index 5) is fill for both.
        Assert.Equal(new BathymetryValue(Fill, Fill), values[5]);
    }

    [Fact]
    public void NegativeUncertainty_IsKeptAsRead_AndTheWriterRefusesIt()
    {
        double[] uncertainties = [0.5, 0.5, 0.5, 0.5, 0.5, 0.5, 0.5, 0.5, 0.5, 0.5, 0.5, -0.25];
        var tiff = Read(Elevations() with { SamplesPerPixel = 2, Bands = [Elevations().Values, uncertainties] });

        Assert.Equal(-0.25f, tiff.Grid.Uncertainty?[3]);
        var dataset = ToDataset(tiff);
        Assert.Equal(-0.25f, dataset.Coverages[0].Values[3].Uncertainty);

        var ex = Assert.Throws<ArgumentException>(() => S102DatasetWriter.Encode(dataset));
        Assert.Contains("uncertainty not negative", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Uncertainty_IsWrittenToS102_AndReadBack()
    {
        var uncertainties = Enumerable.Range(0, 12).Select(i => 0.1 * (i + 1)).ToArray();
        var tiff = Read(Elevations() with
        {
            SamplesPerPixel = 2,
            Bands = [Elevations().Values, uncertainties],
            PlanarConfiguration = 2,
            Compression = 5,
            Predictor = 3,
            VerticalCrs = 5866,
        });

        var dataset = tiff.ToS102Dataset(new SurveyGridConversionOptions { IssueDate = "20261203" });
        var path = Path.Combine(_directory, "uncertainty.h5");
        PureHdfWriter.Write(S102DatasetWriter.Encode(dataset), path);
        S102Dataset read;
        using (var file = PureHdfFile.Open(path))
        {
            read = S102DatasetReader.Read(file);
        }

        var coverage = Assert.Single(read.Coverages);
        var expected = SouthFirst(uncertainties, v => v, 4, 3);
        for (int index = 0; index < 12; index++)
        {
            float want = index == 5 ? Fill : expected[index];
            Assert.Equal(want, coverage.Values[index].Uncertainty);
        }

        Assert.Equal(5f, coverage.Values[0].Depth);
        var report = S102DatasetRules.Validate(read, new ValidationContext { CrsTransformFactory = new ProjNetCrsTransformFactory() });
        Assert.Empty(report.Findings);
    }

    [Fact]
    public void ReadsFromAPath()
    {
        var path = Path.Combine(_directory, "two-bands.tif");
        File.WriteAllBytes(path, TiffFixtures.Write(Elevations() with { SamplesPerPixel = 2, Bands = [Elevations().Values, [.. Enumerable.Repeat(1.5, 12)]] }));

        var tiff = GeoTiffReader.Read(path, ZPositive.Up, 1, 2, TestContext.Current.CancellationToken);

        Assert.Equal(2, tiff.UncertaintyBand);
        Assert.All(tiff.Grid.Uncertainty ?? [], u => Assert.Equal(1.5f, u));
    }

    [Fact]
    public void WithoutAnUncertaintyBand_ThereIsNoUncertainty()
    {
        var bytes = TiffFixtures.Write(Elevations() with { SamplesPerPixel = 2 });

        var tiff = GeoTiffReader.Read(new MemoryStream(bytes), ZPositive.Up, 1, TestContext.Current.CancellationToken);

        Assert.Null(tiff.UncertaintyBand);
        Assert.Null(tiff.UncertaintySampleType);
        Assert.Null(tiff.Grid.Uncertainty);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    public void UncertaintyBand_ThatIsTheDepthBand_IsRefused(int band, int uncertaintyBand)
    {
        var bytes = TiffFixtures.Write(Elevations() with { SamplesPerPixel = 2 });

        var ex = Assert.Throws<ArgumentException>(() =>
            GeoTiffReader.Read(new MemoryStream(bytes), ZPositive.Up, band, uncertaintyBand, TestContext.Current.CancellationToken));
        Assert.Equal("uncertaintyBand", ex.ParamName);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void UncertaintyBand_OutOfRange_IsRefused(int uncertaintyBand)
    {
        var bytes = TiffFixtures.Write(Elevations() with { SamplesPerPixel = 2 });

        var ex = Assert.Throws<ArgumentOutOfRangeException>(() =>
            GeoTiffReader.Read(new MemoryStream(bytes), ZPositive.Up, 1, uncertaintyBand, TestContext.Current.CancellationToken));
        Assert.Equal("uncertaintyBand", ex.ParamName);
    }

    private static GeoTiffGrid Read(GeoTiff fixture) =>
        GeoTiffReader.Read(new MemoryStream(TiffFixtures.Write(fixture)), ZPositive.Up, 1, 2, TestContext.Current.CancellationToken);

    private static S102Dataset ToDataset(GeoTiffGrid tiff) =>
        tiff.ToS102Dataset(new SurveyGridConversionOptions { VerticalDatum = 12, IssueDate = "20261203" });

    private static double[] Values(Func<int, double> value) =>
        Enumerable.Range(0, Width * Height).Select(value).ToArray();

    // File values (north row first) in S-102 order (south row first), mapped.
    private static float[] SouthFirst(double[] values, Func<double, double> map, int width = Width, int height = Height)
    {
        var result = new float[width * height];
        for (int row = 0; row < height; row++)
        {
            for (int column = 0; column < width; column++)
            {
                double value = values[((height - 1 - row) * width) + column];
                result[(row * width) + column] = double.IsNaN(value) ? float.NaN : (float)map(value);
            }
        }

        return result;
    }
}
