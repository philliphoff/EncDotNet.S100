using EncDotNet.S100.Datasets.S102.Writing;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Datasets.S102.Tests.Writing;

/// <summary>
/// <see cref="S102GridCrop"/> keeps the cells (cell centres ± half a
/// spacing) that overlap a box, for geographic and UTM grids.
/// </summary>
public sealed class S102GridCropTests
{
    [Fact]
    public void GeographicGrid_KeepsOverlappingCells()
    {
        // 4 rows x 5 columns, 0.01° apart; point (row, column) has depth row * 10 + column.
        var dataset = Dataset(4326, origin: (50.0, -1.0), spacing: 0.01, rows: 4, columns: 5);

        // Covers columns 1..3 (cell 1 spans -0.995..-0.985) and rows 1..2.
        var cropped = S102GridCrop.Crop(dataset, new BoundingBox(50.006, -0.99, 50.024, -0.97));

        var coverage = Assert.Single(cropped.Coverages);
        Assert.Equal(2, coverage.NumPointsLatitudinal);
        Assert.Equal(3, coverage.NumPointsLongitudinal);
        Assert.Equal(50.01, coverage.OriginLatitude, 12);
        Assert.Equal(-0.99, coverage.OriginLongitude, 12);
        Assert.Equal([11f, 12f, 13f, 21f, 22f, 23f], coverage.Values.Select(v => v.Depth));
        Assert.Equal(12, cropped.VerticalDatum);
        Assert.Equal("20260301", cropped.IssueDate);
    }

    [Fact]
    public void CellThatOnlyTouchesTheBox_IsLeftOut()
    {
        var dataset = Dataset(4326, origin: (50.0, -1.0), spacing: 0.01, rows: 4, columns: 5);

        // East edge -0.985 is the boundary between columns 1 and 2.
        var coverage = S102GridCrop.Crop(dataset, new BoundingBox(49.0, -2.0, 51.0, -0.985)).Coverages[0];

        Assert.Equal(2, coverage.NumPointsLongitudinal);
        Assert.Equal(4, coverage.NumPointsLatitudinal);
    }

    [Fact]
    public void UtmGrid_ProjectsTheBox()
    {
        // EPSG:32619, 100 m cells around 69° W 42.4° N (easting 500 km on the central meridian).
        var dataset = Dataset(32619, origin: (4_690_000, 495_000), spacing: 100, rows: 100, columns: 100);

        // About 0.01° x 0.01° near the central meridian: roughly 820 m x 1110 m.
        var cropped = S102GridCrop.Crop(dataset, new BoundingBox(42.40, -69.01, 42.41, -69.0)).Coverages[0];

        Assert.InRange(cropped.NumPointsLongitudinal, 8, 11);
        Assert.InRange(cropped.NumPointsLatitudinal, 11, 14);
        Assert.InRange(cropped.OriginLongitude, 499_000, 499_300);
    }

    [Fact]
    public void BoxOutsideTheGrid_IsRefused()
    {
        var dataset = Dataset(4326, origin: (50.0, -1.0), spacing: 0.01, rows: 4, columns: 5);

        var error = Assert.Throws<ArgumentException>(() => S102GridCrop.Crop(dataset, new BoundingBox(10, 10, 11, 11)));

        Assert.Contains("No grid cell overlaps", error.Message);
    }

    [Fact]
    public void InvertedBox_IsRefused()
    {
        var dataset = Dataset(4326, origin: (50.0, -1.0), spacing: 0.01, rows: 4, columns: 5);

        Assert.Throws<ArgumentException>(() => S102GridCrop.Crop(dataset, new BoundingBox(50.03, -0.97, 50.0, -1.0)));
    }

    private static S102Dataset Dataset(int crs, (double Y, double X) origin, double spacing, int rows, int columns)
    {
        var values = new BathymetryValue[rows * columns];
        for (int row = 0; row < rows; row++)
        {
            for (int column = 0; column < columns; column++)
            {
                values[(row * columns) + column] = new BathymetryValue((row * 10) + column, 0.5f);
            }
        }

        return new S102Dataset
        {
            HorizontalCRS = crs,
            VerticalDatum = 12,
            IssueDate = "20260301",
            Coverages =
            [
                new BathymetryCoverage
                {
                    OriginLatitude = origin.Y,
                    OriginLongitude = origin.X,
                    SpacingLatitudinal = spacing,
                    SpacingLongitudinal = spacing,
                    NumPointsLatitudinal = rows,
                    NumPointsLongitudinal = columns,
                    Values = values,
                },
            ],
        };
    }
}
