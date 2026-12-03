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
/// <see cref="GeoTiffReader"/> reads synthetic GeoTIFFs from
/// <see cref="TiffFixtures"/> in every supported layout, places the S-102
/// origin on the south-west pixel's centre for both raster types, and refuses
/// what it doesn't support (#1846).
/// </summary>
public sealed class GeoTiffReaderTests : IDisposable
{
    private const float Fill = S102DatasetWriter.FillValue;

    // Elevations() negated, south row first.
    private static readonly float[] BaseDepths = [5, 4, 3, 2, 9, float.NaN, 8, 7, 10, 11, 12, 13];

    private readonly string _directory = Directory.CreateTempSubdirectory("geotiff-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void PixelIsArea_OriginIsHalfAPixelInFromTheTiePointCorner()
    {
        // Tie point (0, 0) → (500000, 4500000) is the north-west pixel's outer
        // corner; 2 m pixels, 3 rows. The south-west pixel's centre is 1 m east
        // and 2.5 pixels (5 m) south of it.
        var tiff = Read(Elevations());

        Assert.Equal(GeoTiffRasterType.PixelIsArea, tiff.RasterType);
        Assert.Equal(500_001, tiff.Grid.OriginX);
        Assert.Equal(4_499_995, tiff.Grid.OriginY);
        Assert.Equal(2, tiff.Grid.SpacingX);
        Assert.Equal(2, tiff.Grid.SpacingY);
        Assert.Equal(3, tiff.Grid.Rows);
        Assert.Equal(4, tiff.Grid.Columns);
        Assert.Equal(BaseDepths, tiff.Grid.Depth);
        Assert.Equal(32618, tiff.Grid.HorizontalCrs);
        Assert.Null(tiff.Grid.Uncertainty);
    }

    [Fact]
    public void PixelIsPoint_OriginIsTheTiePoint_MovedToTheSouthRow()
    {
        // The tie point is the north-west pixel's centre; the south-west
        // centre is 2 pixels (4 m) south of it.
        var tiff = Read(Elevations() with { RasterType = 2 });

        Assert.Equal(GeoTiffRasterType.PixelIsPoint, tiff.RasterType);
        Assert.Equal(500_000, tiff.Grid.OriginX);
        Assert.Equal(4_499_996, tiff.Grid.OriginY);
        Assert.Equal(BaseDepths, tiff.Grid.Depth);
    }

    [Fact]
    public void NoRasterTypeKey_IsPixelIsArea()
    {
        var tiff = Read(Elevations() with { RasterType = null });

        Assert.Equal(GeoTiffRasterType.PixelIsArea, tiff.RasterType);
        Assert.Equal(4_499_995, tiff.Grid.OriginY);
    }

    [Theory]
    [InlineData(1, 500_001, 4_499_995)]
    [InlineData(2, 500_000, 4_499_996)]
    public void TiePointAwayFromTheFirstPixel_GivesTheSameOrigin(int rasterType, double originX, double originY)
    {
        // Raster (2, 1) is 4 m east and 2 m south of raster (0, 0).
        var tiff = Read(Elevations() with { RasterType = rasterType, Tiepoint = [2, 1, 0, 500_004, 4_499_998, 0] });

        Assert.Equal(originX, tiff.Grid.OriginX);
        Assert.Equal(originY, tiff.Grid.OriginY);
    }

    [Theory]
    [InlineData(1, 500_001, 4_499_995)]
    [InlineData(2, 500_000, 4_499_996)]
    public void ModelTransformation_MatchesPixelScaleAndTiePoint(int rasterType, double originX, double originY)
    {
        var tiff = Read(Elevations() with
        {
            RasterType = rasterType,
            PixelScale = null,
            Tiepoint = null,
            Transformation = [2, 0, 0, 500_000, 0, -2, 0, 4_500_000, 0, 0, 0, 0, 0, 0, 0, 1],
        });

        Assert.Equal(originX, tiff.Grid.OriginX);
        Assert.Equal(originY, tiff.Grid.OriginY);
        Assert.Equal(BaseDepths, tiff.Grid.Depth);
    }

    [Fact]
    public void SouthFirstRows_AreNotFlipped()
    {
        // y grows with the row: row 0 is the south row, its outer edge at 4500000.
        var tiff = Read(Elevations() with
        {
            PixelScale = null,
            Tiepoint = null,
            Transformation = [2, 0, 0, 500_000, 0, 2, 0, 4_500_000, 0, 0, 0, 0, 0, 0, 0, 1],
        });

        Assert.Equal(4_500_001, tiff.Grid.OriginY);
        Assert.Equal(2, tiff.Grid.SpacingY);
        Assert.Equal([10, 11, 12, 13, 9, float.NaN, 8, 7, 5, 4, 3, 2], tiff.Grid.Depth);
    }

    [Fact]
    public void Geographic_PixelIsArea_CellCentreInDegrees()
    {
        // 0.001° pixels from a corner at (-70, 41.003).
        var tiff = Read(Elevations() with
        {
            ModelType = 2,
            ProjectedCrs = null,
            GeographicCrs = 4326,
            PixelScale = [0.001, 0.001, 0],
            Tiepoint = [0, 0, 0, -70, 41.003, 0],
        });

        Assert.Equal(4326, tiff.Grid.HorizontalCrs);
        Assert.Equal(-69.9995, tiff.Grid.OriginX, 9);
        Assert.Equal(41.0005, tiff.Grid.OriginY, 9);
    }

    [Fact]
    public void PositiveDown_KeepsTheValues()
    {
        var tiff = Read(Elevations(), ZPositive.Down);

        Assert.Equal(-5f, tiff.Grid.Depth[0]);
    }

    public static TheoryData<bool, bool, int, int, int?, int> Layouts => new()
    {
        // bigEndian, bigTiff, compression, predictor, tile, rowsPerStrip
        { false, false, 1, 1, null, 1 },
        { true, false, 1, 1, null, 7 },
        { false, true, 1, 1, null, 64 },
        { true, true, 5, 3, 16, 1 },
        { false, false, 5, 1, null, 5 },
        { true, false, 5, 2, null, 5 },
        { false, false, 8, 1, 32, 1 },
        { false, false, 8, 2, null, 3 },
        { true, false, 8, 3, null, 3 },
        { false, false, 32946, 3, 16, 1 },
        { false, false, 32773, 1, null, 4 },
        { true, true, 32773, 2, 48, 1 },
    };

    [Theory]
    [MemberData(nameof(Layouts))]
    public void EveryLayout_ReadsTheSameGrid(bool bigEndian, bool bigTiff, int compression, int predictor, int? tile, int rowsPerStrip)
    {
        // 70 x 45: partial strips and tiles at the edges; enough data for the
        // LZW code width to grow and its table to be cleared.
        const int width = 70;
        const int height = 45;
        var values = new double[width * height];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = i % 97 == 0 ? double.NaN : -((i * 7919 % 4001) / 100.0);
        }

        var tiff = Read(new GeoTiff
        {
            Width = width,
            Height = height,
            Values = values,
            BigEndian = bigEndian,
            BigTiff = bigTiff,
            Compression = compression,
            Predictor = predictor,
            TileWidth = tile,
            RowsPerStrip = rowsPerStrip,
        });

        Assert.Equal(bigTiff, tiff.IsBigTiff);
        Assert.Equal(tile is not null, tiff.IsTiled);
        for (int row = 0; row < height; row++)
        {
            for (int column = 0; column < width; column++)
            {
                double expected = -values[((height - 1 - row) * width) + column];
                Assert.Equal((float)expected, tiff.Grid.Depth[(row * width) + column]);
            }
        }
    }

    [Theory]
    [InlineData(SampleType.Int16, "-32768", -32768, "int16")]
    [InlineData(SampleType.UInt16, "65535", 65535, "uint16")]
    [InlineData(SampleType.Int32, "-9999", -9999, "int32")]
    [InlineData(SampleType.UInt32, "4000000000", 4_000_000_000d, "uint32")]
    [InlineData(SampleType.Int8, "-128", -128, "int8")]
    [InlineData(SampleType.UInt8, "255", 255, "uint8")]
    [InlineData(SampleType.Float64, "-3.4028234663852886e+38", -3.4028234663852886e+38, "float64")]
    [InlineData(SampleType.Float32, "-3.4028234663852886e+38", -3.4028234663852886e+38, "float32")]
    [InlineData(SampleType.Float16, "-65504", -65504, "float16")]
    public void SampleTypes_HonourGdalNoData(SampleType type, string noDataText, double noData, string name)
    {
        var tiff = Read(Elevations() with
        {
            Type = type,
            NoData = noDataText,
            Values = [-10, -11, -12, -13, -9, noData, -8, -7, -5, -4, -3, -2],
            Predictor = type is SampleType.Float32 or SampleType.Float64 or SampleType.Float16 ? 3 : 2,
            Compression = 8,
        }, type is SampleType.UInt8 or SampleType.UInt16 or SampleType.UInt32 ? ZPositive.Down : ZPositive.Up);

        Assert.Equal(name, tiff.SampleType);
        Assert.Equal(noData, tiff.NoDataValue);
        Assert.True(float.IsNaN(tiff.Grid.Depth[5]));
        Assert.Equal(11, tiff.Grid.CellsWithDepth);
        if (type is SampleType.UInt8 or SampleType.UInt16 or SampleType.UInt32)
        {
            // Unsigned samples can't hold the negative elevations; they wrap.
            Assert.False(float.IsNaN(tiff.Grid.Depth[0]));
        }
        else
        {
            Assert.Equal(BaseDepths, tiff.Grid.Depth);
        }
    }

    [Fact]
    public void GdalScaleAndOffset_AreApplied()
    {
        // Stored centimetres above a -1 m offset: value = raw × 0.01 − 1.
        var tiff = Read(Elevations() with
        {
            Type = SampleType.Int16,
            Values = [-900, -1000, -1100, -1200, -800, -32768, -700, -600, -400, -300, -200, -100],
            NoData = "-32768",
            GdalMetadata = "<GDALMetadata><Item name=\"SCALE\" sample=\"0\" role=\"scale\">0.01</Item><Item name=\"OFFSET\" sample=\"0\" role=\"offset\">-1</Item></GDALMetadata>",
        });

        Assert.Equal(BaseDepths, tiff.Grid.Depth);
    }

    [Theory]
    [InlineData(9002, 0.3048)]
    [InlineData(9003, 1200d / 3937)]
    public void VerticalUnitsInFeet_AreConvertedToMetres(int units, double metres)
    {
        var tiff = Read(Elevations() with { VerticalUnits = units });

        Assert.Equal(metres, tiff.MetresPerUnit);
        Assert.Equal((float)(10 * metres), tiff.Grid.Depth[8], 5);
    }

    [Fact]
    public void UnknownVerticalUnits_AreRefused()
    {
        var ex = Assert.Throws<NotSupportedException>(() => Read(Elevations() with { VerticalUnits = 9036 }));
        Assert.Contains("VerticalUnitsGeoKey", ex.Message);
    }

    [Theory]
    [InlineData(5866, 12, ZPositive.Down)]
    [InlineData(5861, 23, ZPositive.Down)]
    [InlineData(5714, 3, ZPositive.Up)]
    [InlineData(5872, 30, ZPositive.Up)]
    public void TidalVerticalCrs_GivesTheS102Datum(int verticalCrs, int datum, ZPositive axis)
    {
        var tiff = Read(Elevations() with { VerticalCrs = verticalCrs });

        Assert.Equal(verticalCrs, tiff.VerticalCrs);
        Assert.Equal(datum, tiff.VerticalDatum);
        Assert.Equal(axis, tiff.VerticalAxis);
        Assert.Contains($"VerticalCSTypeGeoKey {verticalCrs}", tiff.VerticalReferenceSystem);
    }

    [Theory]
    [InlineData(5703)]
    [InlineData(32767)]
    [InlineData(null)]
    public void OtherVerticalCrs_GivesNoDatum(int? verticalCrs)
    {
        var tiff = Read(Elevations() with { VerticalCrs = verticalCrs });

        Assert.Null(tiff.VerticalDatum);
        Assert.Equal(verticalCrs == 5703 ? ZPositive.Up : null, tiff.VerticalAxis);
    }

    [Fact]
    public void UserDefinedProjection_HasNoEpsgCode_ButKeepsTheKeys()
    {
        var tiff = Read(Elevations() with { ProjectedCrs = 32767, Citation = "Local grid" });

        Assert.Null(tiff.Grid.HorizontalCrs);
        Assert.Equal("GTModelTypeGeoKey 1, ProjectedCSTypeGeoKey 32767, GTCitationGeoKey 'Local grid'", tiff.Grid.HorizontalReferenceSystem);
    }

    [Fact]
    public void NoGeoKeys_HasNoCrs()
    {
        var tiff = Read(Elevations() with { NoGeoKeys = true });

        Assert.Null(tiff.Grid.HorizontalCrs);
        Assert.Null(tiff.Grid.HorizontalReferenceSystem);
        Assert.Equal(GeoTiffRasterType.PixelIsArea, tiff.RasterType);
    }

    [Theory]
    [InlineData("bands")]
    [InlineData("jpeg")]
    [InlineData("rotated")]
    [InlineData("gcps")]
    [InlineData("geocentric")]
    [InlineData("complex")]
    [InlineData("predictor3int")]
    public void Unsupported_Throws(string what)
    {
        byte[] bytes = what switch
        {
            "bands" => Write(Elevations() with { SamplesPerPixel = 3 }),
            "jpeg" => Write(Elevations() with { Compression = 7 }),
            "rotated" => Write(Elevations() with { PixelScale = null, Tiepoint = null, Transformation = [2, 0.5, 0, 500_000, 0.5, -2, 0, 4_500_000, 0, 0, 0, 0, 0, 0, 0, 1] }),
            "gcps" => Write(Elevations() with { Tiepoint = [0, 0, 0, 500_000, 4_500_000, 0, 3, 2, 0, 500_006, 4_499_996, 0] }),
            "geocentric" => Write(Elevations() with { ModelType = 3 }),
            "complex" => Patch(Write(Elevations() with { Type = SampleType.UInt32 }), 339, 5),
            _ => Patch(Write(Elevations() with { Type = SampleType.Int16, Predictor = 2 }), 317, 3),
        };

        var ex = Assert.Throws<NotSupportedException>(() => GeoTiffReader.Read(new MemoryStream(bytes), ZPositive.Up, TestContext.Current.CancellationToken));
        Assert.Contains(what switch
        {
            "bands" => "3 bands",
            "jpeg" => "JPEG",
            "rotated" => "rotates or shears",
            "gcps" => "2 tie points",
            "geocentric" => "geocentric",
            "complex" => "complex integer",
            _ => "predictor 3",
        }, ex.Message);
    }

    [Theory]
    [InlineData("notiff")]
    [InlineData("truncated")]
    [InlineData("nogeoreference")]
    [InlineData("toolarge")]
    [InlineData("corruptdeflate")]
    public void Malformed_Throws(string what)
    {
        byte[] bytes = what switch
        {
            "notiff" => "not a tiff at all"u8.ToArray(),
            "truncated" => Write(Elevations())[..20],
            "nogeoreference" => Write(Elevations() with { PixelScale = null, Tiepoint = null }),
            "toolarge" => Write(Elevations() with { DeclaredWidth = 20_000, DeclaredHeight = 20_000 }),
            _ => CorruptFirstBlock(Write(Elevations() with { Compression = 8 })),
        };

        var ex = Assert.Throws<GridFileFormatException>(() => GeoTiffReader.Read(new MemoryStream(bytes), ZPositive.Up, TestContext.Current.CancellationToken));
        Assert.Equal("GeoTIFF", ex.Format);
        Assert.Contains(what switch
        {
            "notiff" => "byte-order mark",
            "truncated" => "outside the file",
            "nogeoreference" => "isn't georeferenced",
            "toolarge" => "more than 268435456 cells",
            _ => "Deflate data is corrupt",
        }, ex.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Lzw_OneLargeStrip_FillsAndClearsTheCodeTable(bool bigEndian)
    {
        // 250 x 160 float32 in one 160 kB strip: the LZW table fills and is
        // cleared many times, with runs and noise mixed.
        const int width = 250;
        const int height = 160;
        var values = new double[width * height];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = i % 503 < 200 ? -12.5 : -((i * 31 % 2003) / 10.0);
        }

        var tiff = Read(new GeoTiff
        {
            Width = width,
            Height = height,
            Values = values,
            BigEndian = bigEndian,
            Compression = 5,
            RowsPerStrip = height,
        });

        Assert.Equal("LZW", tiff.Compression);
        Assert.Equal((float)-values[(height - 1) * width], tiff.Grid.Depth[0]);
        Assert.Equal((float)-values[width - 1], tiff.Grid.Depth[^1]);
        var expected = Enumerable.Range(0, height).SelectMany(row => Enumerable.Range(0, width).Select(column => (float)-values[((height - 1 - row) * width) + column]));
        Assert.Equal(expected, tiff.Grid.Depth);
    }

    [Fact]
    public void ReadsFromAPath()
    {
        var path = Path.Combine(_directory, "grid.tif");
        File.WriteAllBytes(path, Write(Elevations()));

        var tiff = GeoTiffReader.Read(path, ZPositive.Up, TestContext.Current.CancellationToken);

        Assert.Equal(BaseDepths, tiff.Grid.Depth);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void ToS102Dataset_WritesS102_ThatPassesTheRules(int rasterType)
    {
        var tiff = Read(Elevations() with { RasterType = rasterType, VerticalCrs = 5866, Compression = 5, Predictor = 3, TileWidth = 16 });

        var dataset = tiff.ToS102Dataset(new SurveyGridConversionOptions { IssueDate = "20240615" });
        var path = Path.Combine(_directory, $"{Guid.NewGuid():N}.h5");
        PureHdfWriter.Write(S102DatasetWriter.Encode(dataset), path);
        S102Dataset read;
        using (var file = PureHdfFile.Open(path))
        {
            read = S102DatasetReader.Read(file);
        }

        Assert.Equal(32618, read.HorizontalCRS);
        Assert.Equal(12, read.VerticalDatum);
        var coverage = Assert.Single(read.Coverages);
        Assert.Equal(rasterType == 1 ? 4_499_995 : 4_499_996, coverage.OriginLatitude);
        Assert.Equal(rasterType == 1 ? 500_001 : 500_000, coverage.OriginLongitude);
        Assert.Equal(new BathymetryValue(5f, Fill), coverage.Values[0]);
        Assert.Equal(new BathymetryValue(Fill, Fill), coverage.Values[5]);
        Assert.Equal(new BathymetryValue(13f, Fill), coverage.Values[11]);
        var report = S102DatasetRules.Validate(read, new ValidationContext { CrsTransformFactory = new ProjNetCrsTransformFactory() });
        Assert.Empty(report.Findings);
    }

    [Fact]
    public void ToS102Dataset_OptionOverridesTheFilesDatum()
    {
        var tiff = Read(Elevations() with { VerticalCrs = 5866 });

        var dataset = tiff.ToS102Dataset(new SurveyGridConversionOptions { VerticalDatum = 23, IssueDate = "20240615" });

        Assert.Equal(23, dataset.VerticalDatum);
    }

    private static GeoTiffGrid Read(GeoTiff tiff, ZPositive positive = ZPositive.Up) =>
        GeoTiffReader.Read(new MemoryStream(Write(tiff)), positive, TestContext.Current.CancellationToken);

    // Rewrites the inline SHORT value of a tag in a little-endian classic TIFF.
    private static byte[] Patch(byte[] bytes, ushort tag, ushort value)
    {
        int ifd = BitConverter.ToInt32(bytes, 4);
        int count = BitConverter.ToUInt16(bytes, ifd);
        for (int i = 0; i < count; i++)
        {
            int entry = ifd + 2 + (i * 12);
            if (BitConverter.ToUInt16(bytes, entry) == tag)
            {
                BitConverter.TryWriteBytes(bytes.AsSpan(entry + 8), value);
                return bytes;
            }
        }

        throw new InvalidOperationException($"Tag {tag} isn't in the fixture.");
    }

    private static byte[] CorruptFirstBlock(byte[] bytes)
    {
        // The first strip starts right after the 8-byte header; break its zlib header.
        bytes[8] = 0xFF;
        bytes[9] = 0xFF;
        return bytes;
    }
}
