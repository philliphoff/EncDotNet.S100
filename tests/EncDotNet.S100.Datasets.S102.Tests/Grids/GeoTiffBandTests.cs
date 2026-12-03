using EncDotNet.S100.Datasets.S102.Grids;
using EncDotNet.S100.TestSupport;
using static EncDotNet.S100.TestSupport.TiffFixtures;

namespace EncDotNet.S100.Datasets.S102.Tests.Grids;

/// <summary>
/// <see cref="GeoTiffReader"/> reads one band of a multi-band GeoTIFF from
/// <see cref="TiffFixtures"/>: interleaved (chunky) and planar, strips and
/// tiles, every compression, and predictors 2 and 3 across a pixel's samples;
/// per-sample types and per-band GDAL metadata; and refuses a band that
/// doesn't exist or a multi-band file without a band (#1846).
/// </summary>
public sealed class GeoTiffBandTests
{
    private const int Width = 37;
    private const int Height = 11;

    public static TheoryData<int, bool, int, int, int?, int, SampleType> Layouts => new()
    {
        // planar, bigEndian, compression, predictor, tile, rowsPerStrip, type
        { 1, false, 1, 1, null, 1, SampleType.Float32 },
        { 2, false, 1, 1, null, 4, SampleType.Float32 },
        { 1, true, 5, 1, 16, 1, SampleType.Float64 },
        { 2, true, 5, 1, 16, 1, SampleType.Float64 },
        { 1, false, 8, 2, null, 3, SampleType.Float32 },
        { 2, false, 8, 2, null, 3, SampleType.Float32 },
        { 1, true, 32773, 2, 16, 1, SampleType.Int16 },
        { 2, true, 32773, 2, 16, 1, SampleType.Int16 },
        { 1, false, 5, 2, null, 2, SampleType.UInt8 },
        { 1, false, 1, 2, 32, 1, SampleType.Int32 },
        { 1, false, 8, 3, null, 5, SampleType.Float32 },
        { 2, false, 8, 3, null, 5, SampleType.Float32 },
        { 1, true, 32946, 3, 16, 1, SampleType.Float64 },
        { 2, true, 5, 3, 16, 1, SampleType.Float64 },
        { 1, false, 5, 3, null, 11, SampleType.Float16 },
        { 1, true, 1, 3, 48, 1, SampleType.Float16 },
    };

    [Theory]
    [MemberData(nameof(Layouts))]
    public void EveryLayout_ReadsEachOfThreeBands(int planar, bool bigEndian, int compression, int predictor, int? tile, int rowsPerStrip, SampleType type)
    {
        var bands = ThreeBands(type);
        var bytes = TiffFixtures.Write(new GeoTiff
        {
            Width = Width,
            Height = Height,
            SamplesPerPixel = 3,
            Bands = bands,
            Type = type,
            PlanarConfiguration = planar,
            BigEndian = bigEndian,
            Compression = compression,
            Predictor = predictor,
            TileWidth = tile,
            RowsPerStrip = rowsPerStrip,
        });

        for (int band = 1; band <= 3; band++)
        {
            var tiff = Read(bytes, band);

            Assert.Equal(band, tiff.Band);
            Assert.Equal(3, tiff.BandCount);
            Assert.Equal(tile is not null, tiff.IsTiled);
            Assert.Equal(Width, tiff.Grid.Columns);
            Assert.Equal(Height, tiff.Grid.Rows);
            Assert.Equal(Depths(bands[band - 1], Width, Height), tiff.Grid.Depth);
        }
    }

    [Fact]
    public void Band2Of3_ChunkyFloatingPointPredictor_HasItsOwnValues()
    {
        // 4 x 3 floats whose bytes differ between bands, so a predictor that
        // ran with the wrong stride would mix them.
        double[][] bands =
        [
            [-1.5, -2.25, -3.125, -4, -5.5, -6.75, -7, -8.25, -9.5, -10.75, -11, -12.125],
            [-101.5, -0.001, -4096.25, -7.75, -0.5, -65000, -3.3, -2.2, -1.1, -12345.678, -0.25, -42],
            [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12],
        ];
        var bytes = TiffFixtures.Write(Elevations() with { SamplesPerPixel = 3, Bands = bands, Predictor = 3, Compression = 8, RowsPerStrip = 3 });

        var tiff = Read(bytes, 2);

        // South row first, negated: the last file row comes first.
        float[] expected = [1.1f, 12345.678f, 0.25f, 42, 0.5f, 65000, 3.3f, 2.2f, 101.5f, 0.001f, 4096.25f, 7.75f];
        Assert.Equal(expected, tiff.Grid.Depth);
        Assert.Equal("float32", tiff.SampleType);
    }

    [Fact]
    public void ExtraSampleAlpha_IsJustAnotherBand_WithItsOwnType()
    {
        // Band 1 is float32 elevations, band 2 an 8-bit alpha (ExtraSamples 2).
        var alpha = Enumerable.Range(0, 12).Select(i => i % 2 == 0 ? 255d : 0d).ToArray();
        var bytes = TiffFixtures.Write(Elevations() with
        {
            SamplesPerPixel = 2,
            Bands = [Elevations().Values, alpha],
            BandTypes = [SampleType.Float32, SampleType.UInt8],
            ExtraSamples = [2],
            TileWidth = 16,
        });

        var elevations = Read(bytes, 1);
        var mask = Read(bytes, 2);

        Assert.Equal("float32", elevations.SampleType);
        Assert.Equal(Depths(Elevations().Values, 4, 3), elevations.Grid.Depth);
        Assert.Equal("uint8", mask.SampleType);
        Assert.Equal(Depths(alpha, 4, 3), mask.Grid.Depth);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void UnsupportedTypeInTheChosenBand_IsRefused_ButOtherBandsRead(int planar)
    {
        // Band 2 claims complex floating-point samples.
        var bytes = TiffFixtures.Write(Elevations() with { SamplesPerPixel = 2, SampleFormats = [3, 6], PlanarConfiguration = planar });

        var ex = Assert.Throws<NotSupportedException>(() => Read(bytes, 2));
        Assert.Contains("Band 2 of the GeoTIFF has 32-bit complex floating-point samples", ex.Message);
        Assert.Equal(Depths(Elevations().Values, 4, 3), Read(bytes, 1).Grid.Depth);
    }

    [Fact]
    public void PredictorOnChunkySamplesOfDifferentSizes_IsRefused()
    {
        var bytes = TiffFixtures.Write(Elevations() with
        {
            SamplesPerPixel = 2,
            Bands = [Elevations().Values, new double[12]],
            BandTypes = [SampleType.Float32, SampleType.UInt8],
            Predictor = 2,
        });

        var ex = Assert.Throws<NotSupportedException>(() => Read(bytes, 1));
        Assert.Contains("different sizes (32, 8 bits)", ex.Message);
    }

    [Fact]
    public void PredictorOnPlanarSamplesOfDifferentSizes_Reads()
    {
        // Planar bands are differenced each in its own plane, so sizes may differ.
        var mask = Enumerable.Range(0, 12).Select(i => (double)(i * 20)).ToArray();
        var bytes = TiffFixtures.Write(Elevations() with
        {
            SamplesPerPixel = 2,
            Bands = [Elevations().Values, mask],
            BandTypes = [SampleType.Float32, SampleType.UInt8],
            PlanarConfiguration = 2,
            Predictor = 2,
            Compression = 5,
        });

        Assert.Equal(Depths(Elevations().Values, 4, 3), Read(bytes, 1).Grid.Depth);
        Assert.Equal(Depths(mask, 4, 3), Read(bytes, 2).Grid.Depth);
    }

    [Fact]
    public void MultiBand_WithoutABand_IsRefused()
    {
        var bytes = TiffFixtures.Write(Elevations() with { SamplesPerPixel = 3 });

        var ex = Assert.Throws<NotSupportedException>(() =>
            GeoTiffReader.Read(new MemoryStream(bytes), ZPositive.Up, TestContext.Current.CancellationToken));
        Assert.Contains("The GeoTIFF has 3 bands", ex.Message);
        Assert.Contains("numbered from 1 as GDAL numbers them", ex.Message);
    }

    [Theory]
    [InlineData(3, 4)]
    [InlineData(1, 2)]
    [InlineData(3, 0)]
    [InlineData(1, -1)]
    public void BandOutOfRange_Throws(int bands, int band)
    {
        var bytes = TiffFixtures.Write(Elevations() with { SamplesPerPixel = bands });

        var ex = Assert.Throws<ArgumentOutOfRangeException>(() => Read(bytes, band));
        Assert.Equal("band", ex.ParamName);
        if (band > 0)
        {
            Assert.Contains($"The GeoTIFF has {bands} band", ex.Message);
            Assert.Contains($"there's no band {band}", ex.Message);
        }
    }

    [Fact]
    public void SingleBand_Band1_ReadsTheGrid()
    {
        var tiff = Read(TiffFixtures.Write(Elevations()), 1);

        Assert.Equal(1, tiff.Band);
        Assert.Equal(1, tiff.BandCount);
        Assert.Equal(Depths(Elevations().Values, 4, 3), tiff.Grid.Depth);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 3)]
    public void CountBands_ReadsSamplesPerPixel(int samplesPerPixel, int expected)
    {
        var bytes = TiffFixtures.Write(Elevations() with { SamplesPerPixel = samplesPerPixel });

        Assert.Equal(expected, GeoTiffReader.CountBands(new MemoryStream(bytes)));
    }

    [Fact]
    public void GdalMetadata_IsReadForTheChosenBand()
    {
        // GDAL numbers metadata samples from 0: sample 1 is band 2.
        const string metadata =
            "<GDALMetadata>" +
            "<Item name=\"AREA_OR_POINT\">Area</Item>" +
            "<Item name=\"DESCRIPTION\" sample=\"0\" role=\"description\">elevation</Item>" +
            "<Item name=\"SCALE\" sample=\"0\" role=\"scale\">0.01</Item>" +
            "<Item name=\"DESCRIPTION\" sample=\"1\" role=\"description\">uncertainty</Item>" +
            "<Item name=\"SCALE\" sample=\"1\" role=\"scale\">2</Item>" +
            "<Item name=\"OFFSET\" sample=\"1\" role=\"offset\">-1</Item>" +
            "<Item name=\"UNITTYPE\" sample=\"1\" role=\"unittype\">ft</Item>" +
            "</GDALMetadata>";
        var values = Enumerable.Range(0, 12).Select(i => (double)-i).ToArray();
        var bytes = TiffFixtures.Write(Elevations() with { SamplesPerPixel = 3, Bands = [values, values, values], GdalMetadata = metadata });

        var first = Read(bytes, 1);
        var second = Read(bytes, 2);
        var third = Read(bytes, 3);

        Assert.Equal("elevation", first.BandDescription);
        Assert.Equal(1, first.MetresPerUnit);
        Assert.Equal(Depths(values.Select(v => v * 0.01).ToArray(), 4, 3), first.Grid.Depth);

        Assert.Equal("uncertainty", second.BandDescription);
        Assert.Equal(0.3048, second.MetresPerUnit);
        Assert.Equal(Depths(values.Select(v => ((v * 2) - 1) * 0.3048).ToArray(), 4, 3), second.Grid.Depth);

        Assert.Null(third.BandDescription);
        Assert.Equal(Depths(values, 4, 3), third.Grid.Depth);
    }

    [Fact]
    public void GdalNoData_AppliesToTheChosenBand()
    {
        var bytes = TiffFixtures.Write(Elevations() with
        {
            SamplesPerPixel = 2,
            Bands = [[.. Enumerable.Repeat(-1d, 12)], [-9999, -2, -3, -4, -5, -6, -7, -8, -9, -10, -11, -9999]],
            NoData = "-9999",
            PlanarConfiguration = 2,
        });

        var depth = Read(bytes, 2).Grid.Depth;

        Assert.True(float.IsNaN(depth[3]));
        Assert.True(float.IsNaN(depth[8]));
        Assert.Equal(9f, depth[0]);
    }

    // Three bands with different values; integers for integer types.
    private static double[][] ThreeBands(SampleType type)
    {
        bool integer = type is not (SampleType.Float16 or SampleType.Float32 or SampleType.Float64);
        bool unsigned = type is SampleType.UInt8 or SampleType.UInt16 or SampleType.UInt32;
        var bands = new double[3][];
        for (int b = 0; b < 3; b++)
        {
            bands[b] = new double[Width * Height];
            for (int i = 0; i < bands[b].Length; i++)
            {
                double value = integer ? (i * (b + 3) % 101) + (b * 50) : ((i * (b + 7) % 211) / 4.0) + (b * 100);
                bands[b][i] = unsigned ? value : -value;
            }
        }

        return bands;
    }

    // What the reader gives for elevations in file order: south row first, negated.
    private static float[] Depths(double[] elevations, int width, int height)
    {
        var depths = new float[width * height];
        for (int row = 0; row < height; row++)
        {
            for (int column = 0; column < width; column++)
            {
                double value = elevations[((height - 1 - row) * width) + column];
                depths[(row * width) + column] = double.IsNaN(value) ? float.NaN : (float)(0d - value);
            }
        }

        return depths;
    }

    private static GeoTiffGrid Read(byte[] bytes, int band) =>
        GeoTiffReader.Read(new MemoryStream(bytes), ZPositive.Up, band, TestContext.Current.CancellationToken);
}
