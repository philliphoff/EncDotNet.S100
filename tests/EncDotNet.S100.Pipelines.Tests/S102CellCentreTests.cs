using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.S102;
using EncDotNet.S100.Datasets.S102.Writing;
using EncDotNet.S100.Hdf5.PureHdf;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// S-102 grid points are cell centres (<c>dataOffsetCode</c> 5, S-102 Ed 3.0.0
/// §4.4.1 Figure 4-5): a cell runs half a spacing either side of its grid
/// point, and the outer cells reach half a spacing past the outer grid points.
/// The pick (and so the sampler and route checks' charted depth) and the
/// catalog bounds read the grid that way (#1849).
/// </summary>
public sealed class S102CellCentreTests : IDisposable
{
    private const int Rows = 4;
    private const int Columns = 5;

    private static readonly ProjNetCrsTransformFactory Factory = new();

    private readonly string _directory = Directory.CreateTempSubdirectory("s102-cells-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    public static TheoryData<int, double, double, double> Grids => new()
    {
        { 4326, 50.0, -1.5, 0.001 },
        { 32618, 4_500_000.0, 580_000.0, 100.0 },
    };

    [Theory]
    [MemberData(nameof(Grids))]
    public void Pick_AtACellCentre_ReturnsThatCellsDepth(int epsg, double originY, double originX, double spacing)
    {
        var source = Source(epsg, originY, originX, spacing);

        for (int row = 0; row < Rows; row++)
        {
            for (int column = 0; column < Columns; column++)
            {
                var sample = Pick(source, epsg, originX + (column * spacing), originY + (row * spacing));

                Assert.NotNull(sample);
                Assert.Equal((row, column), (sample.Row, sample.Col));
                Assert.Equal(Depth(row, column), sample.Values["depth"]);
            }
        }
    }

    [Theory]
    [MemberData(nameof(Grids))]
    public void Pick_JustInsideACellEdge_ReturnsThatCell(int epsg, double originY, double originX, double spacing)
    {
        var source = Source(epsg, originY, originX, spacing);
        double inside = 0.49 * spacing;

        // Cell (1, 2), just inside each of its edges and corners.
        foreach (var (dy, dx) in new[] { (-inside, 0.0), (inside, 0.0), (0.0, -inside), (0.0, inside), (-inside, -inside), (inside, inside) })
        {
            var sample = Pick(source, epsg, originX + (2 * spacing) + dx, originY + spacing + dy);

            Assert.NotNull(sample);
            Assert.Equal((1, 2), (sample.Row, sample.Col));
            Assert.Equal(Depth(1, 2), sample.Values["depth"]);
        }

        // Just across the edge is the neighbour.
        var north = Pick(source, epsg, originX + (2 * spacing), originY + spacing + (0.51 * spacing));
        Assert.Equal((2, 2), (north?.Row, north?.Col));
        var west = Pick(source, epsg, originX + (2 * spacing) - (0.51 * spacing), originY + spacing);
        Assert.Equal((1, 1), (west?.Row, west?.Col));
    }

    [Theory]
    [MemberData(nameof(Grids))]
    public void Pick_InTheOuterHalfCells_FindsTheEdgeCells_AndNothingBeyond(int epsg, double originY, double originX, double spacing)
    {
        var source = Source(epsg, originY, originX, spacing);

        // South-west of the origin, inside the first cell: the old lookup
        // floored from the origin and found nothing here.
        var southWest = Pick(source, epsg, originX - (0.49 * spacing), originY - (0.49 * spacing));
        Assert.Equal((0, 0), (southWest?.Row, southWest?.Col));

        // North-east of the last grid point, inside the last cell.
        var northEast = Pick(source, epsg, originX + ((Columns - 1 + 0.49) * spacing), originY + ((Rows - 1 + 0.49) * spacing));
        Assert.Equal((Rows - 1, Columns - 1), (northEast?.Row, northEast?.Col));

        // Just outside the cells: the old lookup found the last row here.
        Assert.Null(Pick(source, epsg, originX, originY - (0.51 * spacing)));
        Assert.Null(Pick(source, epsg, originX - (0.51 * spacing), originY));
        Assert.Null(Pick(source, epsg, originX, originY + ((Rows - 0.49) * spacing)));
        Assert.Null(Pick(source, epsg, originX + ((Columns - 0.49) * spacing), originY));
    }

    [Fact]
    public void CatalogBounds_AreTheOuterCellEdges()
    {
        var path = Write(4326, 50.0, -1.5, 0.001);

        using var stream = File.OpenRead(path);
        var loaded = LoadedDatasetProjector.Project(new DatasetId("s102"), "S-102", stream, transforms: Factory);

        Assert.NotNull(loaded);
        Assert.Equal(49.9995, loaded.Bounds.SouthLatitude, 9);
        Assert.Equal(-1.5005, loaded.Bounds.WestLongitude, 9);
        Assert.Equal(50.0035, loaded.Bounds.NorthLatitude, 9);
        Assert.Equal(-1.4955, loaded.Bounds.EastLongitude, 9);
    }

    private static CoveragePickHelper.SamplePoint? Pick(S102CoverageSource source, int epsg, double x, double y)
    {
        double latitude = y, longitude = x;
        if (epsg != 4326)
        {
            (longitude, latitude) = Factory.Create($"EPSG:{epsg}", "EPSG:4326").Transform(x, y);
        }

        return CoveragePickHelper.Sample(source, Factory, latitude, longitude);
    }

    private static float Depth(int row, int column) => 2 + (row * Columns) + column;

    private S102CoverageSource Source(int epsg, double originY, double originX, double spacing)
    {
        using var file = PureHdfFile.Open(Write(epsg, originY, originX, spacing));
        return new S102CoverageSource(S102DatasetReader.Read(file));
    }

    private string Write(int epsg, double originY, double originX, double spacing)
    {
        var values = new BathymetryValue[Rows * Columns];
        for (int row = 0; row < Rows; row++)
        {
            for (int column = 0; column < Columns; column++)
            {
                values[(row * Columns) + column] = new BathymetryValue(Depth(row, column), 0.5f);
            }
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
                    OriginLatitude = originY,
                    OriginLongitude = originX,
                    SpacingLatitudinal = spacing,
                    SpacingLongitudinal = spacing,
                    NumPointsLatitudinal = Rows,
                    NumPointsLongitudinal = Columns,
                    Values = values,
                },
            ],
        };

        var path = Path.Combine(_directory, $"{Guid.NewGuid():N}.h5");
        PureHdfWriter.Write(S102DatasetWriter.Encode(dataset), path);
        return path;
    }
}
