using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.S102.Validation;
using EncDotNet.S100.Datasets.S102.Writing;
using EncDotNet.S100.Hdf5.PureHdf;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.S102.Tests.Writing;

/// <summary>
/// <see cref="S102DatasetWriter"/> writes S-102 Edition 3.0.0 that
/// <see cref="S102DatasetReader"/> reads back and the S-102 rules accept,
/// and refuses what S-102 can't carry.
/// </summary>
public sealed class S102DatasetWriterTests : IDisposable
{
    private const float Fill = S102DatasetWriter.FillValue;

    private readonly string _directory = Directory.CreateTempSubdirectory("s102-writer-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void GeographicGrid_RoundTrips()
    {
        var dataset = Dataset(4326, Coverage(50.0, -1.5, 0.001, 0.002, rows: 3, columns: 4));

        var read = WriteAndRead(dataset);

        Assert.Equal(4326, read.HorizontalCRS);
        Assert.Equal(12, read.VerticalDatum);
        Assert.Equal("20260301", read.IssueDate);
        Assert.Equal("120000Z", read.IssueTime);
        Assert.Equal("G1762", read.Epoch);
        Assert.Equal("MD_102ZZ0001.xml", read.Metadata);
        Assert.Equal(S102DatasetWriter.ProductSpecification, read.DeclaredProductSpecification);
        AssertSameGrid(dataset.Coverages[0], Assert.Single(read.Coverages));
        Assert.Equal("/BathymetryCoverage/BathymetryCoverage.01", read.Coverages[0].GroupPath);
        Assert.Equal("0,0", read.Coverages[0].StartSequence);
        Assert.Equal(AxisOrderOutcome.AsEncoded, Assert.IsType<AxisOrderAssessment>(read.AxisOrder).Outcome);
    }

    [Theory]
    [InlineData(32619, 300_000.0, 4_700_000.0)]
    [InlineData(32756, 330_000.0, 6_250_000.0)]
    [InlineData(5041, 1_990_000.0, 2_010_000.0)]
    [InlineData(5042, 2_300_000.0, 1_700_000.0)]
    public void ProjectedGrid_RoundTrips(int epsg, double easting, double northing)
    {
        var dataset = Dataset(epsg, Coverage(northing, easting, 16, 8, rows: 5, columns: 3));

        var read = WriteAndRead(dataset);

        Assert.Equal(epsg, read.HorizontalCRS);
        Assert.Equal(12, read.VerticalDatum);
        Assert.Null(read.AxisOrder);
        AssertSameGrid(dataset.Coverages[0], Assert.Single(read.Coverages));
    }

    [Theory]
    [InlineData(4326, 50.0, -1.5, 0.001)]
    [InlineData(32619, 4_700_000.0, 300_000.0, 16)]
    [InlineData(32756, 6_250_000.0, 330_000.0, 16)]
    [InlineData(5041, 1_990_000.0, 1_990_000.0, 100)]
    [InlineData(5042, 2_100_000.0, 1_800_000.0, 100)]
    public void WrittenFile_PassesTheS102Rules(int epsg, double originLatitude, double originLongitude, double spacing)
    {
        var read = WriteAndRead(Dataset(epsg, Coverage(originLatitude, originLongitude, spacing, spacing, rows: 4, columns: 4)));

        var report = S102DatasetRules.Validate(read, new ValidationContext { CrsTransformFactory = new ProjNetCrsTransformFactory() });

        Assert.Empty(report.Findings);
    }

    [Fact]
    public void Encode_GeographicBoundsAreTheOuterCellBoundaries()
    {
        var root = S102DatasetWriter.Encode(Dataset(4326, Coverage(50.0, -1.5, 0.001, 0.002, rows: 3, columns: 4)));

        // Grid points are cell centres: the box is half a cell outside them.
        AssertBounds(root.Attributes, south: 49.9995, west: -1.501, north: 50.0025, east: -1.493);
        AssertBounds(root.Groups["BathymetryCoverage"].Groups["BathymetryCoverage.01"].Attributes, south: 49.9995, west: -1.501, north: 50.0025, east: -1.493);
    }

    [Theory]
    [InlineData(32619)]
    [InlineData(32756)]
    public void Encode_ProjectedRootBoundsContainTheGridInDegrees(int epsg)
    {
        double easting = 300_000;
        double northing = epsg == 32619 ? 4_700_000 : 6_250_000;
        var coverage = Coverage(northing, easting, 100, 100, rows: 30, columns: 40);
        var root = S102DatasetWriter.Encode(Dataset(epsg, coverage));

        // The instance box is in metres, the root box in degrees.
        AssertBounds(root.Groups["BathymetryCoverage"].Groups["BathymetryCoverage.01"].Attributes,
            south: northing - 50, west: easting - 50, north: northing + 2950, east: easting + 3950);
        var toWgs84 = new ProjNetCrsTransformFactory().Create($"EPSG:{epsg}", "EPSG:4326");
        float south = (float)root.Attributes["southBoundLatitude"];
        float west = (float)root.Attributes["westBoundLongitude"];
        float north = (float)root.Attributes["northBoundLatitude"];
        float east = (float)root.Attributes["eastBoundLongitude"];
        var corners = new[] { (easting - 50, northing - 50), (easting + 3950, northing - 50), (easting - 50, northing + 2950), (easting + 3950, northing + 2950) }
            .Select(corner => toWgs84.Transform(corner.Item1, corner.Item2))
            .ToList();

        // The box holds the corners, and is no more than about ten metres
        // outside them (a small UTM rectangle's extremes are its corners).
        const double tolerance = 1e-4;
        Assert.InRange(south, corners.Min(c => c.Y) - tolerance, corners.Min(c => c.Y));
        Assert.InRange(north, corners.Max(c => c.Y), corners.Max(c => c.Y) + tolerance);
        Assert.InRange(west, corners.Min(c => c.X) - tolerance, corners.Min(c => c.X));
        Assert.InRange(east, corners.Max(c => c.X), corners.Max(c => c.X) + tolerance);
    }

    [Fact]
    public void Encode_DeclaresTheEdition300Layout()
    {
        var root = S102DatasetWriter.Encode(Dataset(32619, Coverage(4_700_000, 300_000, 16, 16, rows: 3, columns: 4)));

        Assert.Equal("INT.IHO.S-102.3.0.0", root.Attributes["productSpecification"]);
        Assert.Equal(32619, root.Attributes["horizontalCRS"]);
        Assert.Equal(6498, root.Attributes["verticalCS"]);
        Assert.Equal(2, Convert.ToInt32(root.Attributes["verticalCoordinateBase"]));
        Assert.Equal(1, Convert.ToInt32(root.Attributes["verticalDatumReference"]));
        Assert.Equal((ushort)12, root.Attributes["verticalDatum"]);
        Assert.False(root.Attributes.ContainsKey("geographicIdentifier"));

        var groupF = root.Groups["Group_F"];
        Assert.Equal(["featureCode", "BathymetryCoverage"], groupF.Datasets.Keys);
        Assert.Equal(["BathymetryCoverage"], Assert.IsType<string[]>(groupF.Datasets["featureCode"].Values));

        var container = root.Groups["BathymetryCoverage"];
        Assert.Equal(2, Convert.ToInt32(container.Attributes["dataCodingFormat"]));
        Assert.Equal((byte)2, container.Attributes["dimension"]);
        Assert.Equal(2, Convert.ToInt32(container.Attributes["commonPointRule"]));
        Assert.Equal((byte)1, container.Attributes["numInstances"]);
        Assert.Equal(1, Convert.ToInt32(container.Attributes["sequencingRule.type"]));
        Assert.Equal("Easting, Northing", container.Attributes["sequencingRule.scanDirection"]);
        Assert.Equal(1, Convert.ToInt32(container.Attributes["interpolationType"]));
        Assert.Equal(5, Convert.ToInt32(container.Attributes["dataOffsetCode"]));
        Assert.Equal(["Easting", "Northing"], Assert.IsType<string[]>(container.Datasets["axisNames"].Values));

        var instance = container.Groups["BathymetryCoverage.01"];
        Assert.Equal((byte)1, instance.Attributes["numGRP"]);
        Assert.Equal(3u, instance.Attributes["numPointsLatitudinal"]);
        Assert.Equal(4u, instance.Attributes["numPointsLongitudinal"]);
        Assert.Equal("0,0", instance.Attributes["startSequence"]);

        var group = instance.Groups["Group_001"];
        Assert.Equal(2.0f, group.Attributes["minimumDepth"]);
        Assert.Equal(13.0f, group.Attributes["maximumDepth"]);
        Assert.Equal(0.25f, group.Attributes["minimumUncertainty"]);
        Assert.Equal(0.8f, group.Attributes["maximumUncertainty"]);
        Assert.Equal("00010101T000000Z", group.Attributes["timePoint"]);
        Assert.Equal([3ul, 4ul], group.Datasets["values"].Dimensions);
    }

    [Fact]
    public void Encode_AllFillGroupDeclaresTheFillValueAsItsRange()
    {
        var coverage = Coverage(50, -1.5, 0.001, 0.001, rows: 2, columns: 2, values: Enumerable.Repeat(new BathymetryValue(Fill, Fill), 4).ToArray());

        var group = S102DatasetWriter.Encode(Dataset(4326, coverage)).Groups["BathymetryCoverage"].Groups["BathymetryCoverage.01"].Groups["Group_001"];

        Assert.All(["minimumDepth", "maximumDepth", "minimumUncertainty", "maximumUncertainty"], name => Assert.Equal(Fill, group.Attributes[name]));
    }

    [Fact]
    public void RealDataset_RoundTrips()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "TestData", "102US004MI1CI262227.h5");
        S102Dataset original;
        using (var file = PureHdfFile.Open(path))
        {
            original = S102DatasetReader.Read(file);
        }

        var root = S102DatasetWriter.Encode(original);
        var read = WriteAndRead(original);

        Assert.Equal(original.HorizontalCRS, read.HorizontalCRS);
        Assert.Equal(original.VerticalDatum, read.VerticalDatum);
        Assert.Equal(original.IssueDate, read.IssueDate);
        Assert.Equal(original.IssueTime, read.IssueTime);
        AssertSameGrid(Assert.Single(original.Coverages), Assert.Single(read.Coverages));

        // NOAA's own root box (from two corners of the UTM grid) lies inside
        // the writer's, which follows all four edges; they differ by metres.
        Assert.InRange((float)root.Attributes["westBoundLongitude"], -83.1604, -83.16010);
        Assert.InRange((float)root.Attributes["eastBoundLongitude"], -83.15618, -83.1558);
        Assert.InRange((float)root.Attributes["southBoundLatitude"], 42.2997, 42.29993);
        Assert.InRange((float)root.Attributes["northBoundLatitude"], 42.30446, 42.3047);
    }

    // The README's "Write a dataset" example.
    [Fact]
    public void ReadmeExample_WritesAValidFile()
    {
        var dataset = new S102Dataset
        {
            HorizontalCRS = 32619,
            VerticalDatum = 12,
            IssueDate = "20260301",
            IssueTime = "120000Z",
            Coverages =
            [
                new BathymetryCoverage
                {
                    OriginLatitude = 4_700_000,
                    OriginLongitude = 300_000,
                    SpacingLatitudinal = 4,
                    SpacingLongitudinal = 4,
                    NumPointsLatitudinal = 2,
                    NumPointsLongitudinal = 3,
                    Values =
                    [
                        new(12.5f, 0.3f), new(12.1f, 0.3f), new(S102DatasetWriter.FillValue, S102DatasetWriter.FillValue),
                        new(11.8f, 0.3f), new(11.2f, 0.3f), new(10.9f, 0.3f),
                    ],
                },
            ],
        };

        var read = WriteAndRead(dataset);

        Assert.Empty(S102DatasetRules.Validate(read).Findings);
        Assert.Equal(S102DatasetWriter.FillValue, read.Coverages[0].Values[2].Depth);
    }

    [Fact]
    public void Encode_RefusesAMissingOrUnknownVerticalDatum()
    {
        var coverage = Coverage(50, -1.5, 0.001, 0.001, rows: 2, columns: 2);

        Assert.Contains("vertical datum", Refuse(Dataset(4326, coverage), verticalDatum: null).Message, StringComparison.Ordinal);
        Refuse(Dataset(4326, coverage), verticalDatum: 31);
        Refuse(Dataset(4326, coverage), verticalDatum: 0);
    }

    [Fact]
    public void Encode_RefusesAMissingOrUnsupportedHorizontalCrs()
    {
        var coverage = Coverage(50, -1.5, 0.001, 0.001, rows: 2, columns: 2);

        Assert.Throws<ArgumentException>(() => S102DatasetWriter.Encode(Dataset(null, coverage)));
        var error = Assert.Throws<ArgumentException>(() => S102DatasetWriter.Encode(Dataset(3857, coverage)));
        Assert.Contains("EPSG:3857 can't be written", error.Message, StringComparison.Ordinal);
        Assert.Contains("(Table 5-1)", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("matching", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(26917, 32617, "NAD83 / UTM zone 17N")]
    [InlineData(26918, 32618, "NAD83 / UTM zone 18N")]
    [InlineData(25832, 32632, "ETRS89 / UTM zone 32N")]
    [InlineData(4269, 4326, "NAD83")]
    [InlineData(4258, 4326, "ETRS89")]
    public void Encode_RefusesNad83AndEtrs89_AndNamesTheWgs84Crs(int epsg, int suggestion, string name)
    {
        // A grid that would be valid in the suggested CRS: only the CRS is wrong.
        var coverage = suggestion == 4326
            ? Coverage(50, -1.5, 0.001, 0.001, rows: 2, columns: 2)
            : Coverage(4_685_344.5, 321_951.5, 16, 8, rows: 5, columns: 3);

        var error = Assert.Throws<ArgumentException>(() => S102DatasetWriter.Encode(Dataset(epsg, coverage)));

        Assert.Contains($"EPSG:{epsg} ({name}) can't be written", error.Message, StringComparison.Ordinal);
        Assert.Contains("(Table 5-1)", error.Message, StringComparison.Ordinal);
        Assert.Contains($"The matching Table 5-1 CRS is EPSG:{suggestion}", error.Message, StringComparison.Ordinal);
        Assert.Contains("about a metre", error.Message, StringComparison.Ordinal);
        Assert.Contains("S-102 Edition 3.0.0 §10.2", error.Message, StringComparison.Ordinal);

        // Relabelled with the suggested code, the same grid is written.
        Assert.NotNull(S102DatasetWriter.Encode(Dataset(suggestion, coverage)));
    }

    [Fact]
    public void Encode_RefusesAUpsGridOutsideItsRange()
    {
        var error = Assert.Throws<ArgumentException>(
            () => S102DatasetWriter.Encode(Dataset(5041, Coverage(3_999_990, 2_000_000, 100, 100, rows: 3, columns: 3))));

        Assert.Contains("[0, 4000000]", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Encode_UpsGridAroundThePole_ReachesItInEveryLongitude()
    {
        // 1 km cells from 1 950 km to 2 050 km: the pole (2 000 km, 2 000 km) is inside.
        var root = S102DatasetWriter.Encode(Dataset(5041, Coverage(1_950_000, 1_950_000, 1_000, 1_000, rows: 101, columns: 101)));

        Assert.Equal(90f, root.Attributes["northBoundLatitude"]);
        Assert.Equal(-180f, root.Attributes["westBoundLongitude"]);
        Assert.Equal(180f, root.Attributes["eastBoundLongitude"]);

        // The farthest latitude is a corner's, 50.5 km from the pole in each direction.
        double cornerLatitude = UpsLatitude(north: true, 1_949_500, 1_949_500);
        float south = (float)root.Attributes["southBoundLatitude"];
        Assert.InRange(south, cornerLatitude - 1e-4, cornerLatitude);
    }

    [Fact]
    public void Encode_UpsSouthGridBesideThePole_ReachesTheEdgePointNearestThePole()
    {
        // The grid spans easting 1 949.5 to 2 049.5 km and northing 999.5 to
        // 1 099.5 km: the pole is north of it, so the nearest point to the
        // pole is the middle of its north edge, not a corner.
        var root = S102DatasetWriter.Encode(Dataset(5042, Coverage(1_000_000, 1_950_000, 1_000, 1_000, rows: 100, columns: 100)));

        double nearest = UpsLatitude(north: false, 2_000_000, 1_099_500);
        double corner = UpsLatitude(north: false, 1_949_500, 1_099_500);
        Assert.True(nearest < corner);
        float south = (float)root.Attributes["southBoundLatitude"];
        Assert.InRange(south, nearest - 1e-4, nearest);
        Assert.True((float)root.Attributes["westBoundLongitude"] > -180f);
    }

    [Fact]
    public void Encode_RefusesAGridThatDoesNotMatchItsValues()
    {
        var coverage = Coverage(50, -1.5, 0.001, 0.001, rows: 2, columns: 2);
        var wrongLength = new BathymetryCoverage
        {
            OriginLatitude = coverage.OriginLatitude,
            OriginLongitude = coverage.OriginLongitude,
            SpacingLatitudinal = coverage.SpacingLatitudinal,
            SpacingLongitudinal = coverage.SpacingLongitudinal,
            NumPointsLatitudinal = 3,
            NumPointsLongitudinal = 2,
            Values = coverage.Values,
        };

        var error = Assert.Throws<ArgumentException>(() => S102DatasetWriter.Encode(Dataset(4326, wrongLength)));
        Assert.Contains("4 values, not 6", error.Message, StringComparison.Ordinal);
        Assert.Equal("dataset", error.ParamName);
    }

    [Theory]
    [InlineData(0.0, 0.001)]
    [InlineData(0.001, -0.001)]
    [InlineData(double.NaN, 0.001)]
    [InlineData(0.001, double.PositiveInfinity)]
    public void Encode_RefusesANonPositiveSpacing(double spacingLatitudinal, double spacingLongitudinal)
    {
        Assert.Throws<ArgumentException>(() => S102DatasetWriter.Encode(
            Dataset(4326, Coverage(50, -1.5, spacingLatitudinal, spacingLongitudinal, rows: 2, columns: 2))));
    }

    [Theory]
    [InlineData(4326, 89.9995, 0.0)]
    [InlineData(4326, 0.0, 179.9995)]
    [InlineData(4326, -91.0, 0.0)]
    [InlineData(32619, 4_700_000.0, -10.0)]
    [InlineData(32619, 10_000_000.0, 500_000.0)]
    public void Encode_RefusesAGridOutsideItsCrs(int epsg, double originLatitude, double originLongitude)
    {
        double spacing = epsg == 4326 ? 0.001 : 16;
        Assert.Throws<ArgumentException>(() => S102DatasetWriter.Encode(
            Dataset(epsg, Coverage(originLatitude, originLongitude, spacing, spacing, rows: 2, columns: 2))));
    }

    [Theory]
    [InlineData(float.NaN, 0.5f)]
    [InlineData(float.PositiveInfinity, 0.5f)]
    [InlineData(5f, float.NaN)]
    [InlineData(5f, -1f)]
    public void Encode_RefusesValuesS102CannotCarry(float depth, float uncertainty)
    {
        var values = new[] { new BathymetryValue(1, 0.5f), new BathymetryValue(depth, uncertainty) };

        var error = Assert.Throws<ArgumentException>(() => S102DatasetWriter.Encode(
            Dataset(4326, Coverage(50, -1.5, 0.001, 0.001, rows: 1, columns: 2, values: values))));
        Assert.Contains("row 0, column 1", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Encode_RefusesOtherThanOneCoverage()
    {
        var coverage = Coverage(50, -1.5, 0.001, 0.001, rows: 2, columns: 2);

        Assert.Throws<ArgumentException>(() => S102DatasetWriter.Encode(Dataset(4326)));
        Assert.Throws<ArgumentException>(() => S102DatasetWriter.Encode(Dataset(4326, coverage, coverage)));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("1 March 2026", null)]
    [InlineData("20260301", "noon")]
    public void Encode_RefusesAMissingOrMalformedIssueDate(string? issueDate, string? issueTime)
    {
        var dataset = new S102Dataset
        {
            HorizontalCRS = 4326,
            VerticalDatum = 12,
            IssueDate = issueDate,
            IssueTime = issueTime,
            Coverages = [Coverage(50, -1.5, 0.001, 0.001, rows: 2, columns: 2)],
        };

        Assert.Throws<ArgumentException>(() => S102DatasetWriter.Encode(dataset));
    }

    [Fact]
    public void Encode_RefusesAStartSequenceOtherThanTheLowerLeft()
    {
        var coverage = Coverage(50, -1.5, 0.001, 0.001, rows: 2, columns: 2);
        var fromTopRight = new BathymetryCoverage
        {
            OriginLatitude = coverage.OriginLatitude,
            OriginLongitude = coverage.OriginLongitude,
            SpacingLatitudinal = coverage.SpacingLatitudinal,
            SpacingLongitudinal = coverage.SpacingLongitudinal,
            NumPointsLatitudinal = 2,
            NumPointsLongitudinal = 2,
            StartSequence = "1,1",
            Values = coverage.Values,
        };

        Assert.Throws<ArgumentException>(() => S102DatasetWriter.Encode(Dataset(4326, fromTopRight)));
    }

    private S102Dataset WriteAndRead(S102Dataset dataset)
    {
        var path = Path.Combine(_directory, "bathymetry.h5");
        PureHdfWriter.Write(S102DatasetWriter.Encode(dataset), path);
        using var file = PureHdfFile.Open(path);
        return S102DatasetReader.Read(file);
    }

    private static double UpsLatitude(bool north, double easting, double northing) =>
        GeographicLib.Projections.PolarStereographic.UPS.Reverse(north, easting - 2_000_000, northing - 2_000_000).lat;

    private static ArgumentException Refuse(S102Dataset dataset, int? verticalDatum)
    {
        var changed = new S102Dataset
        {
            HorizontalCRS = dataset.HorizontalCRS,
            VerticalDatum = verticalDatum,
            IssueDate = dataset.IssueDate,
            Coverages = dataset.Coverages,
        };
        return Assert.Throws<ArgumentException>(() => S102DatasetWriter.Encode(changed));
    }

    private static S102Dataset Dataset(int? horizontalCrs, params BathymetryCoverage[] coverages) => new()
    {
        HorizontalCRS = horizontalCrs,
        VerticalDatum = 12,
        Epoch = "G1762",
        IssueDate = "20260301",
        IssueTime = "120000Z",
        Metadata = "MD_102ZZ0001.xml",
        GeographicIdentifier = "Nowhere (synthetic)",
        Coverages = coverages,
    };

    // Depths rise row by row from 2 m; the second cell is a fill (no data) cell.
    private static BathymetryCoverage Coverage(
        double originLatitude,
        double originLongitude,
        double spacingLatitudinal,
        double spacingLongitudinal,
        int rows,
        int columns,
        BathymetryValue[]? values = null)
    {
        if (values is null)
        {
            values = new BathymetryValue[rows * columns];
            for (int index = 0; index < values.Length; index++)
            {
                values[index] = index == 1
                    ? new BathymetryValue(Fill, Fill)
                    : new BathymetryValue(2 + index, index % 2 == 0 ? 0.25f : 0.8f);
            }
        }

        return new BathymetryCoverage
        {
            OriginLatitude = originLatitude,
            OriginLongitude = originLongitude,
            SpacingLatitudinal = spacingLatitudinal,
            SpacingLongitudinal = spacingLongitudinal,
            NumPointsLatitudinal = rows,
            NumPointsLongitudinal = columns,
            Values = values,
        };
    }

    private static void AssertSameGrid(BathymetryCoverage expected, BathymetryCoverage actual)
    {
        Assert.Equal(expected.OriginLatitude, actual.OriginLatitude);
        Assert.Equal(expected.OriginLongitude, actual.OriginLongitude);
        Assert.Equal(expected.SpacingLatitudinal, actual.SpacingLatitudinal);
        Assert.Equal(expected.SpacingLongitudinal, actual.SpacingLongitudinal);
        Assert.Equal(expected.NumPointsLatitudinal, actual.NumPointsLatitudinal);
        Assert.Equal(expected.NumPointsLongitudinal, actual.NumPointsLongitudinal);
        Assert.Equal(expected.Values.Select(v => (v.Depth, v.Uncertainty)), actual.Values.Select(v => (v.Depth, v.Uncertainty)));
    }

    private static void AssertBounds(IReadOnlyDictionary<string, object> attributes, double south, double west, double north, double east)
    {
        float s = Assert.IsType<float>(attributes["southBoundLatitude"]);
        float w = Assert.IsType<float>(attributes["westBoundLongitude"]);
        float n = Assert.IsType<float>(attributes["northBoundLatitude"]);
        float e = Assert.IsType<float>(attributes["eastBoundLongitude"]);

        // Rounded outwards to single precision.
        Assert.True(s <= south && south - s < 1e-5 * Math.Max(1, Math.Abs(south)), $"south {s} vs {south}");
        Assert.True(w <= west && west - w < 1e-5 * Math.Max(1, Math.Abs(west)), $"west {w} vs {west}");
        Assert.True(n >= north && n - north < 1e-5 * Math.Max(1, Math.Abs(north)), $"north {n} vs {north}");
        Assert.True(e >= east && e - east < 1e-5 * Math.Max(1, Math.Abs(east)), $"east {e} vs {east}");
    }
}
