using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.S102.Writing;
using EncDotNet.S100.Hdf5.PureHdf;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Datasets.S102.Tests;

/// <summary>
/// An S-102 grid's extent is the area its cells cover. Grid points are cell
/// centres (<c>dataOffsetCode</c> 5), so the cells reach half a spacing past
/// the outer grid points (S-102 Ed 3.0.0 §4.2.1.1.6, §4.4.1 Figure 4-5), not
/// from the origin to one spacing past the last point (#1849).
/// </summary>
public sealed class S102GridExtentTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("s102-extent-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Theory]
    [InlineData(4326, 50.0, -1.5, 0.001, 0.002, 3, 4)]
    [InlineData(4326, -33.9, 151.2, 0.0005, 0.0005, 7, 2)]
    [InlineData(32618, 4_500_000.0, 580_000.0, 4.0, 4.0, 5, 6)]
    [InlineData(32756, 6_250_000.0, 330_000.0, 16.0, 8.0, 3, 9)]
    public void Extent_RunsHalfASpacingOutsideTheOuterGridPoints(
        int epsg, double originLatitude, double originLongitude, double spacingLatitudinal, double spacingLongitudinal, int rows, int columns)
    {
        var path = Write(epsg, originLatitude, originLongitude, spacingLatitudinal, spacingLongitudinal, rows, columns);
        double south = originLatitude - (spacingLatitudinal / 2);
        double west = originLongitude - (spacingLongitudinal / 2);
        double north = originLatitude + ((rows - 0.5) * spacingLatitudinal);
        double east = originLongitude + ((columns - 0.5) * spacingLongitudinal);

        using var file = PureHdfFile.Open(path);
        var metadata = S102DatasetReader.ReadMetadata(file);
        var dataset = S102DatasetReader.Read(file);
        var coverage = Assert.Single(dataset.Coverages);

        // The probe, the coverage and the coverage source agree.
        AssertBox(metadata.Extent, south, west, north, east);
        AssertBox(coverage.CellExtent, south, west, north, east);
        AssertBox(new S102CoverageSource(dataset).Metadata.NativeExtent, south, west, north, east);
    }

    [Fact]
    public void ReadMetadata_CoarseGrid_IsNotShiftedHalfACellNorthAndEast()
    {
        // The case #1849 reports: a 0.001° grid, origin 50° N 1.5° W, 3 × 4
        // points. The old extent was 50.000…50.003 N, 1.500…1.496 W.
        var path = Write(4326, 50.0, -1.5, 0.001, 0.001, rows: 3, columns: 4);

        using var file = PureHdfFile.Open(path);
        var extent = S102DatasetReader.ReadMetadata(file).Extent;

        AssertBox(extent, south: 49.9995, west: -1.5005, north: 50.0025, east: -1.4965);
    }

    [Theory]
    [InlineData(4326, 50.0, -1.5, 0.001)]
    [InlineData(32618, 4_500_000.0, 580_000.0, 4.0)]
    public void ReadMetadata_MatchesTheWrittenInstanceBoundingBox(int epsg, double originLatitude, double originLongitude, double spacing)
    {
        var path = Write(epsg, originLatitude, originLongitude, spacing, spacing, rows: 6, columns: 5);

        using var file = PureHdfFile.Open(path);
        var extent = S102DatasetReader.ReadMetadata(file).Extent;
        var instance = file.Root.OpenGroup("BathymetryCoverage").OpenGroup("BathymetryCoverage.01");

        // The writer rounds the single-precision attributes outwards.
        AssertBox(
            extent,
            instance.ReadDoubleAttribute("southBoundLatitude"),
            instance.ReadDoubleAttribute("westBoundLongitude"),
            instance.ReadDoubleAttribute("northBoundLatitude"),
            instance.ReadDoubleAttribute("eastBoundLongitude"),
            tolerance: Math.Abs(originLatitude) * 1e-6);
    }

    [Fact]
    public void GeographicExtent_OfAUtmGrid_IsTheCellCornersInDegrees()
    {
        // NAD83 / UTM 18N is refused by the writer, so use WGS 84 / UTM 18N.
        var path = Write(32618, 4_500_000.0, 580_000.0, 100.0, 100.0, rows: 10, columns: 20);
        var factory = new ProjNetCrsTransformFactory();

        using var file = PureHdfFile.Open(path);
        var geographic = S102DatasetReader.ReadMetadata(file).GetGeographicExtent(factory);
        Assert.NotNull(geographic);

        // The cells run from 579,950 E 4,499,950 N to 581,950 E 4,500,950 N.
        var toWgs84 = factory.Create("EPSG:32618", "EPSG:4326");
        var corners = new[] { (579_950.0, 4_499_950.0), (581_950.0, 4_499_950.0), (579_950.0, 4_500_950.0), (581_950.0, 4_500_950.0) }
            .Select(corner => toWgs84.Transform(corner.Item1, corner.Item2))
            .ToList();
        Assert.Equal(corners.Min(c => c.Y), geographic.SouthLatitude, 9);
        Assert.Equal(corners.Max(c => c.Y), geographic.NorthLatitude, 9);
        Assert.Equal(corners.Min(c => c.X), geographic.WestLongitude, 9);
        Assert.Equal(corners.Max(c => c.X), geographic.EastLongitude, 9);
    }

    [Fact]
    public void CellExtent_WithNegativeSpacing_StillRunsSouthToNorthAndWestToEast()
    {
        var coverage = new BathymetryCoverage
        {
            OriginLatitude = 10.0,
            OriginLongitude = 20.0,
            SpacingLatitudinal = -1.0,
            SpacingLongitudinal = -2.0,
            NumPointsLatitudinal = 3,
            NumPointsLongitudinal = 2,
            Values = new BathymetryValue[6],
        };

        AssertBox(coverage.CellExtent, south: 7.5, west: 17.0, north: 10.5, east: 21.0);
    }

    [Fact]
    public void ReadMetadata_NoaaSample_MatchesItsInstanceBoundingBox()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "TestData", "102US004MI1CI262227.h5");
        Assert.SkipUnless(File.Exists(path), "The NOAA S-102 sample isn't available.");

        using var file = PureHdfFile.Open(path);
        var instance = file.Root.OpenGroup("BathymetryCoverage").OpenGroup("BathymetryCoverage.01");
        Assert.SkipUnless(instance.AttributeExists("westBoundLongitude"), "The NOAA sample has no instance bounding box.");
        var coverage = Assert.Single(S102DatasetReader.Read(file).Coverages);
        var extent = S102DatasetReader.ReadMetadata(file).Extent;

        // The attributes are single precision: allow a little more than one
        // ulp at the grid's coordinates, well under a tenth of a cell.
        double tolerance = Math.Min(Math.Abs(coverage.SpacingLatitudinal), Math.Abs(coverage.SpacingLongitudinal)) / 10;
        AssertBox(
            extent,
            instance.ReadDoubleAttribute("southBoundLatitude"),
            instance.ReadDoubleAttribute("westBoundLongitude"),
            instance.ReadDoubleAttribute("northBoundLatitude"),
            instance.ReadDoubleAttribute("eastBoundLongitude"),
            tolerance);
    }

    private string Write(
        int epsg, double originLatitude, double originLongitude, double spacingLatitudinal, double spacingLongitudinal, int rows, int columns)
    {
        var values = new BathymetryValue[rows * columns];
        for (int index = 0; index < values.Length; index++)
        {
            values[index] = new BathymetryValue(2 + index, 0.5f);
        }

        var dataset = new S102Dataset
        {
            HorizontalCRS = epsg,
            VerticalDatum = 12,
            IssueDate = "20260301",
            Coverages =
            [
                new BathymetryCoverage
                {
                    OriginLatitude = originLatitude,
                    OriginLongitude = originLongitude,
                    SpacingLatitudinal = spacingLatitudinal,
                    SpacingLongitudinal = spacingLongitudinal,
                    NumPointsLatitudinal = rows,
                    NumPointsLongitudinal = columns,
                    Values = values,
                },
            ],
        };

        var path = Path.Combine(_directory, $"{Guid.NewGuid():N}.h5");
        PureHdfWriter.Write(S102DatasetWriter.Encode(dataset), path);
        return path;
    }

    private static void AssertBox(BoundingBox? box, double south, double west, double north, double east, double tolerance = 1e-9)
    {
        Assert.NotNull(box);
        Assert.Equal(south, box.SouthLatitude, tolerance);
        Assert.Equal(west, box.WestLongitude, tolerance);
        Assert.Equal(north, box.NorthLatitude, tolerance);
        Assert.Equal(east, box.EastLongitude, tolerance);
    }
}
