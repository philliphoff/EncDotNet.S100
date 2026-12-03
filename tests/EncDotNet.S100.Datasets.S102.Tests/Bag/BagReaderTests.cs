using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.S102.Bag;
using EncDotNet.S100.Datasets.S102.Validation;
using EncDotNet.S100.Datasets.S102.Writing;
using EncDotNet.S100.Hdf5;
using EncDotNet.S100.Hdf5.PureHdf;
using EncDotNet.S100.TestSupport;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.S102.Tests.Bag;

/// <summary>
/// <see cref="BagReader"/> reads synthetic single-resolution BAGs, and
/// <see cref="BagSurface.ToS102Dataset"/> maps them to S-102 that the writer
/// writes and the S-102 rules accept (#1846).
/// </summary>
public sealed class BagReaderTests : IDisposable
{
    private const float Fill = S102DatasetWriter.FillValue;

    private readonly string _directory = Directory.CreateTempSubdirectory("bag-reader-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void UtmBag_ReadsGridAndMetadata()
    {
        var surface = Read(new BagFixtures.Bag());

        Assert.Equal("1.6.2", surface.Version);
        Assert.Equal(3, surface.Rows);
        Assert.Equal(4, surface.Columns);
        Assert.Equal(320_000, surface.OriginX);
        Assert.Equal(4_500_000, surface.OriginY);
        Assert.Equal(2, surface.SpacingX, 9);
        Assert.Equal(2, surface.SpacingY, 9);
        Assert.Equal(26918, surface.HorizontalCrs);
        Assert.Equal(12, surface.VerticalDatum);
        Assert.Equal("20240615", surface.Date);
        Assert.Equal(new BagReferenceSystem("WKT", BagFixtures.MllwWkt), surface.VerticalReferenceSystem);
        Assert.StartsWith("<?xml", surface.MetadataXml, StringComparison.Ordinal);
        Assert.Equal(-10f, surface.Elevation[0]);
        Assert.Equal(BagReader.NullValue, surface.Elevation[6]);
    }

    [Fact]
    public void ToS102Dataset_NegatesElevationAndKeepsTheSouthWestCellCentreAsOrigin()
    {
        var dataset = Read(new BagFixtures.Bag()).ToS102Dataset();

        Assert.Equal(26918, dataset.HorizontalCRS);
        Assert.Equal(12, dataset.VerticalDatum);
        Assert.Equal("20240615", dataset.IssueDate);
        var coverage = Assert.Single(dataset.Coverages);
        Assert.Equal(4_500_000, coverage.OriginLatitude);
        Assert.Equal(320_000, coverage.OriginLongitude);
        Assert.Equal(3, coverage.NumPointsLatitudinal);
        Assert.Equal(4, coverage.NumPointsLongitudinal);
        Assert.Equal("0,0", coverage.StartSequence);

        // Row 0 is south in both: elevation −(10 + row + column / 10).
        Assert.Equal(new BathymetryValue(10f, 0.5f), coverage.Values[0]);
        Assert.Equal(new BathymetryValue(10.3f, 0.5f), coverage.Values[3]);
        Assert.Equal(new BathymetryValue(12f, 0.5f), coverage.Values[8]);
        Assert.Equal(new BathymetryValue(Fill, Fill), coverage.Values[6]);
    }

    [Fact]
    public void NullUncertaintyBecomesFill_AndANullElevationHidesItsUncertainty()
    {
        float[] elevation = [-5f, BagReader.NullValue, -6f, float.NaN];
        float[] uncertainty = [BagReader.NullValue, 0.4f, float.NaN, 0.4f];

        var coverage = Read(new BagFixtures.Bag { Rows = 2, Columns = 2, Elevation = elevation, Uncertainty = uncertainty })
            .ToS102Dataset().Coverages[0];

        Assert.Equal(
            [new(5f, Fill), new(Fill, Fill), new(6f, Fill), new(Fill, Fill)],
            coverage.Values);
    }

    [Fact]
    public void ZeroElevation_IsPositiveZeroDepth()
    {
        var coverage = Read(new BagFixtures.Bag { Rows = 1, Columns = 2, Elevation = [0f, 1.5f], Uncertainty = [0.1f, 0.1f] })
            .ToS102Dataset().Coverages[0];

        Assert.False(float.IsNegative(coverage.Values[0].Depth));
        Assert.Equal(-1.5f, coverage.Values[1].Depth);
    }

    [Theory]
    [InlineData(4326, 50.0, -1.5, 0.001)]
    [InlineData(32618, 4_500_000.0, 320_000.0, 2.0)]
    public void ConvertedBag_WritesS102ThatReadsBackAndPassesTheRules(int epsg, double originY, double originX, double spacing)
    {
        var bag = new BagFixtures.Bag
        {
            OriginX = originX,
            OriginY = originY,
            SpacingX = spacing,
            SpacingY = spacing,
            HorizontalCode = epsg == 4326 ? BagFixtures.Wgs84Wkt : BagFixtures.Wgs84Utm18Wkt,
        };
        var dataset = Read(bag).ToS102Dataset();

        var read = WriteAndRead(dataset);

        Assert.Equal(epsg, read.HorizontalCRS);
        var coverage = Assert.Single(read.Coverages);
        Assert.Equal(originY, coverage.OriginLatitude, 9);
        Assert.Equal(originX, coverage.OriginLongitude, 9);
        Assert.Equal(dataset.Coverages[0].Values, coverage.Values);
        var report = S102DatasetRules.Validate(read, new ValidationContext { CrsTransformFactory = new ProjNetCrsTransformFactory() });
        Assert.Empty(report.Findings);
    }

    [Fact]
    public void Nad83UtmBag_IsRefusedByTheWriter_AndRelabelledAsWgs84PassesTheRules()
    {
        var surface = Read(new BagFixtures.Bag());
        Assert.Equal(26918, surface.HorizontalCrs);

        var error = Assert.Throws<ArgumentException>(() => S102DatasetWriter.Encode(surface.ToS102Dataset()));
        Assert.Contains("Table 5-1", error.Message, StringComparison.Ordinal);
        Assert.Contains("EPSG:32618", error.Message, StringComparison.Ordinal);

        // Relabelled, the coordinates are kept and only the CRS changes.
        var read = WriteAndRead(surface.ToS102Dataset(new BagConversionOptions { HorizontalCrs = S102HorizontalCrs.Wgs84Equivalent(26918) }));

        Assert.Equal(32618, read.HorizontalCRS);
        Assert.Equal(surface.OriginX, read.Coverages[0].OriginLongitude);
        Assert.Equal(surface.OriginY, read.Coverages[0].OriginLatitude);
        var report = S102DatasetRules.Validate(read, new ValidationContext { CrsTransformFactory = new ProjNetCrsTransformFactory() });
        Assert.Empty(report.Findings);
    }

    [Fact]
    public void GeographicBag_UsesDegrees()
    {
        var surface = Read(new BagFixtures.Bag
        {
            OriginX = -70.25,
            OriginY = 41.5,
            SpacingX = 0.0005,
            SpacingY = 0.00025,
            HorizontalCode = BagFixtures.Wgs84Wkt,
        });

        Assert.Equal(4326, surface.HorizontalCrs);
        Assert.Equal(-70.25, surface.OriginX);
        Assert.Equal(41.5, surface.OriginY);
        Assert.Equal(0.0005, surface.SpacingX, 12);
        Assert.Equal(0.00025, surface.SpacingY, 12);
    }

    [Theory]
    [InlineData("EPSG", "26918", 26918)]
    [InlineData("EPSG", "EPSG:32619", 32619)]
    [InlineData("", "urn:ogc:def:crs:EPSG::32756", 32756)]
    [InlineData("WKT", BagFixtures.Nad83Utm18Wkt, 26918)]
    [InlineData("WKT", BagFixtures.Wgs84Wkt, 4326)]
    [InlineData("WKT", BagFixtures.Wgs84Utm18Wkt, 32618)]
    [InlineData("WKT", "PROJCS[\"UTM 19N\",GEOGCS[\"WGS 84\",DATUM[\"WGS_1984\",SPHEROID[\"WGS 84\",6378137,298.257223563]]],PROJECTION[\"Transverse_Mercator\"],PARAMETER[\"latitude_of_origin\",0],PARAMETER[\"central_meridian\",-69],PARAMETER[\"scale_factor\",0.9996],PARAMETER[\"false_easting\",500000],PARAMETER[\"false_northing\",10000000],UNIT[\"metre\",1]]", 32719)]
    [InlineData("WKT", "PROJCS[\"ETRS89 / UTM zone 32N\",GEOGCS[\"ETRS89\",DATUM[\"European_Terrestrial_Reference_System_1989\",SPHEROID[\"GRS 1980\",6378137,298.257222101]]],PROJECTION[\"Transverse_Mercator\"],PARAMETER[\"latitude_of_origin\",0],PARAMETER[\"central_meridian\",9],PARAMETER[\"scale_factor\",0.9996],PARAMETER[\"false_easting\",500000],PARAMETER[\"false_northing\",0],UNIT[\"metre\",1]]", 25832)]
    [InlineData("WKT", "GEOGCS[\"NAD83\",DATUM[\"North_American_Datum_1983\",SPHEROID[\"GRS 1980\",6378137,298.257222101]],PRIMEM[\"Greenwich\",0],UNIT[\"degree\",0.0174532925199433]]", 4269)]
    [InlineData("WKT", "PROJCRS[\"WGS 84 / UTM zone 19N\",BASEGEOGCRS[\"WGS 84\",DATUM[\"World Geodetic System 1984\",ELLIPSOID[\"WGS 84\",6378137,298.257223563]]],CONVERSION[\"UTM zone 19N\",METHOD[\"Transverse Mercator\"]],ID[\"EPSG\",32619]]", 32619)]
    [InlineData("Proj4", "+proj=utm +zone=19 +south +datum=WGS84 +units=m +no_defs", 32719)]
    [InlineData("Proj4", "+proj=longlat +datum=NAD83 +no_defs", 4269)]
    public void HorizontalCrs_IsIdentified(string codeSpace, string code, int expected)
    {
        var surface = Read(new BagFixtures.Bag { HorizontalCode = code, HorizontalCodeSpace = codeSpace, OriginX = 400_000, OriginY = 4_500_000 });

        Assert.Equal(expected, surface.HorizontalCrs);
    }

    [Theory]
    [InlineData("WKT", "PROJCS[\"NAD83(2011) / UTM zone 18N\",GEOGCS[\"NAD83(2011)\",DATUM[\"NAD83_National_Spatial_Reference_System_2011\",SPHEROID[\"GRS 1980\",6378137,298.257222101]]],PROJECTION[\"Transverse_Mercator\"],PARAMETER[\"latitude_of_origin\",0],PARAMETER[\"central_meridian\",-75],PARAMETER[\"scale_factor\",0.9996],PARAMETER[\"false_easting\",500000],PARAMETER[\"false_northing\",0],UNIT[\"metre\",1]]")]
    [InlineData("WKT", "PROJCS[\"Local TM\",GEOGCS[\"WGS 84\",DATUM[\"WGS_1984\",SPHEROID[\"WGS 84\",6378137,298.257223563]]],PROJECTION[\"Transverse_Mercator\"],PARAMETER[\"latitude_of_origin\",0],PARAMETER[\"central_meridian\",-75],PARAMETER[\"scale_factor\",1],PARAMETER[\"false_easting\",200000],PARAMETER[\"false_northing\",0],UNIT[\"metre\",1]]")]
    [InlineData("WKT", "PROJCS[\"Lambert\",GEOGCS[\"WGS 84\",DATUM[\"WGS_1984\",SPHEROID[\"WGS 84\",6378137,298.257223563]]],PROJECTION[\"Lambert_Conformal_Conic_2SP\"],UNIT[\"metre\",1]]")]
    [InlineData("WKT", "not a definition")]
    [InlineData("Proj4", "+proj=utm +zone=18 +ellps=GRS80 +units=m")]
    public void UnidentifiedHorizontalCrs_IsNull_AndConversionNeedsTheOption(string codeSpace, string code)
    {
        var surface = Read(new BagFixtures.Bag { HorizontalCode = code, HorizontalCodeSpace = codeSpace });

        Assert.Null(surface.HorizontalCrs);
        var error = Assert.Throws<InvalidOperationException>(() => surface.ToS102Dataset());
        Assert.Contains(nameof(BagConversionOptions.HorizontalCrs), error.Message);
        Assert.Equal(26918, surface.ToS102Dataset(new BagConversionOptions { HorizontalCrs = 26918 }).HorizontalCRS);
    }

    [Theory]
    [InlineData("WKT", "VERT_CS[\"MLLW\",VERT_DATUM[\"MLLW\",2000]]", 12)]
    [InlineData("WKT", "VERTCRS[\"LAT depth\",VDATUM[\"Lowest Astronomical Tide\"],CS[vertical,1],AXIS[\"depth (D)\",down],LENGTHUNIT[\"metre\",1]]", 23)]
    [InlineData("WKT", "VERT_CS[\"Mean Lower Low Water\",VERT_DATUM[\"unnamed\",2005]]", 12)]
    [InlineData("", "Mean Lower Low Water", 12)]
    [InlineData("", "MLW", 5)]
    public void VerticalDatum_IsMappedFromItsName(string codeSpace, string code, int expected)
    {
        Assert.Equal(expected, Read(new BagFixtures.Bag { VerticalCode = code, VerticalCodeSpace = codeSpace }).VerticalDatum);
    }

    [Theory]
    [InlineData("WKT", "VERT_CS[\"NAVD88\",VERT_DATUM[\"North American Vertical Datum 1988\",2005]]")]
    [InlineData("WKT", "VERT_CS[\"Chart Datum\",VERT_DATUM[\"Chart Datum\",2005]]")]
    [InlineData("WKT", "VERT_CS[\"MLLW\",VERT_DATUM[\"MLW\",2005]]")]
    [InlineData("EPSG", "5866")]
    [InlineData("", "12")]
    [InlineData("", "Local Datum")]
    public void UnknownOrAmbiguousVerticalDatum_IsNull_AndConversionNeedsTheOption(string codeSpace, string code)
    {
        var surface = Read(new BagFixtures.Bag { VerticalCode = code, VerticalCodeSpace = codeSpace });

        Assert.Null(surface.VerticalDatum);
        var error = Assert.Throws<InvalidOperationException>(() => surface.ToS102Dataset());
        Assert.Contains(nameof(BagConversionOptions.VerticalDatum), error.Message);
        Assert.Equal(23, surface.ToS102Dataset(new BagConversionOptions { VerticalDatum = 23 }).VerticalDatum);
    }

    [Fact]
    public void MissingVerticalReferenceSystem_IsNull()
    {
        var surface = Read(new BagFixtures.Bag { VerticalCode = null });

        Assert.Null(surface.VerticalReferenceSystem);
        Assert.Null(surface.VerticalDatum);
    }

    [Fact]
    public void Options_OverrideTheMetadata()
    {
        var dataset = Read(new BagFixtures.Bag()).ToS102Dataset(
            new BagConversionOptions { HorizontalCrs = 32618, VerticalDatum = 3, IssueDate = "20250101" });

        Assert.Equal(32618, dataset.HorizontalCRS);
        Assert.Equal(3, dataset.VerticalDatum);
        Assert.Equal("20250101", dataset.IssueDate);
    }

    [Fact]
    public void Date_FallsBackToTheDateStamp_ThenToNone()
    {
        Assert.Equal("20240701", Read(new BagFixtures.Bag { CitationDate = null }).Date);

        var undated = Read(new BagFixtures.Bag { CitationDate = null, DateStamp = null });
        Assert.Null(undated.Date);
        Assert.Throws<InvalidOperationException>(() => undated.ToS102Dataset());
    }

    [Fact]
    public void CharacterArrayMetadata_AsLibbagWritesIt_IsRead()
    {
        var path = BagFixtures.WriteWithCharacterMetadata(Path.Combine(_directory, "cs1.bag"), new BagFixtures.Bag());
        using var file = PureHdfFile.Open(path);

        var surface = BagReader.Read(file);

        Assert.Null(surface.Version);
        Assert.Equal(26918, surface.HorizontalCrs);
        Assert.Equal(12, surface.VerticalDatum);
        Assert.Equal(12, surface.Elevation.Length);
    }

    [Fact]
    public void VariableLengthStringMetadata_IsRead()
    {
        var bag = new BagFixtures.Bag();
        var root = new Hdf5WriteGroup();
        root.Group("BAG_root")
            .SetDataset("metadata", [BagFixtures.MetadataXml(bag)])
            .SetDataset("elevation", BagFixtures.DefaultElevation(3, 4), 3, 4)
            .SetDataset("uncertainty", new float[12], 3, 4);
        var path = Path.Combine(_directory, "vlen.bag");
        PureHdfWriter.Write(root, path);
        using var file = PureHdfFile.Open(path);

        Assert.Equal(BagFixtures.MetadataXml(bag), BagReader.Read(file).MetadataXml);
    }

    [Fact]
    public void VariableResolutionBag_IsRefused()
    {
        var error = Assert.Throws<S100DatasetNotSupportedException>(() => Read(new BagFixtures.Bag { VariableResolution = true }));

        Assert.Contains("variable-resolution", error.Message);
    }

    [Fact]
    public void FileWithoutBagRoot_IsRefused()
    {
        var path = Path.Combine(_directory, "notbag.h5");
        PureHdfWriter.Write(new Hdf5WriteGroup().SetAttribute("productSpecification", "INT.IHO.S-102.3.0.0"), path);
        using var file = PureHdfFile.Open(path);

        var error = Assert.Throws<S100DatasetSchemaException>(() => BagReader.Read(file));

        Assert.Contains("BAG_root", error.Message);
    }

    [Fact]
    public void ResolutionThatContradictsTheCornerPoints_IsRefused()
    {
        var error = Assert.Throws<S100DatasetSchemaException>(() => Read(new BagFixtures.Bag { StatedRowResolution = 4 }));

        Assert.Contains("row resolution", error.Message);
    }

    [Fact]
    public void LayerThatDoesntMatchTheMetadata_IsRefused()
    {
        var error = Assert.Throws<S100DatasetSchemaException>(() => Read(new BagFixtures.Bag { Elevation = new float[5], Uncertainty = new float[5], Rows = 3, Columns = 4 }, layerShape: (1, 5)));

        Assert.Contains("elevation", error.Message);
    }

    [Fact]
    public void ReadmeExample_Works()
    {
        var path = BagFixtures.Write(Path.Combine(_directory, "survey.bag"), new BagFixtures.Bag { VerticalCode = null });
        var output = Path.Combine(_directory, "102US00SURVEY.h5");

        using (var file = PureHdfFile.Open(path))
        {
            BagSurface surface = BagReader.Read(file);
            int? crs = surface.HorizontalCrs;
            S102Dataset dataset = surface.ToS102Dataset(new BagConversionOptions
            {
                HorizontalCrs = crs is { } code && !S102HorizontalCrs.IsAllowed(code) ? S102HorizontalCrs.Wgs84Equivalent(code) : null,
                VerticalDatum = surface.VerticalDatum is null ? 12 : null,
            });
            PureHdfWriter.Write(S102DatasetWriter.Encode(dataset), output);
        }

        using var written = PureHdfFile.Open(output);
        var read = S102DatasetReader.Read(written);
        Assert.Equal(12, read.VerticalDatum);
        Assert.Equal(32618, read.HorizontalCRS);
    }

    private S102Dataset WriteAndRead(S102Dataset dataset)
    {
        var path = Path.Combine(_directory, $"{Guid.NewGuid():N}.h5");
        PureHdfWriter.Write(S102DatasetWriter.Encode(dataset), path);
        using var file = PureHdfFile.Open(path);
        return S102DatasetReader.Read(file);
    }

    private BagSurface Read(BagFixtures.Bag bag, (int Rows, int Columns)? layerShape = null)
    {
        var path = Path.Combine(_directory, $"{Guid.NewGuid():N}.bag");
        BagFixtures.Write(path, bag, layerShape);
        using var file = PureHdfFile.Open(path);
        return BagReader.Read(file);
    }
}
