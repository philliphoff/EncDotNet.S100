using EncDotNet.S100.Datasets.S104.Writing;
using EncDotNet.S100.Hdf5.PureHdf;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Datasets.S104.Tests;

/// <summary>
/// The extent of an S-104 regular grid. Values are at the grid points, the
/// origin is the south-western point (S-104 Ed 2.0.0 §4.5.2), and each point
/// stands for a neighbourhood half a cell in each direction (§7.9.1), so the
/// coverage source and <see cref="S104DatasetReader.ReadMetadata"/> both
/// report the outer cell edges (#1849).
/// </summary>
public sealed class S104GridExtentTests : IDisposable
{
    // Points at 50.0, 50.25, 50.5 N and 1.5, 1.375, 1.25, 1.125 W.
    private const double South = 49.875;
    private const double West = -1.5625;
    private const double North = 50.625;
    private const double East = -1.0625;

    private static readonly DateTime Start = new(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc);

    private readonly string _directory = Directory.CreateTempSubdirectory("s104-grid-extent-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void CoverageSource_NativeExtent_IsTheOuterCellEdges()
    {
        var source = new S104CoverageSource(Dataset());

        AssertBox(source.Metadata.NativeExtent);
    }

    [Fact]
    public void ReadMetadata_Extent_MatchesTheCoverageSource()
    {
        var path = Path.Combine(_directory, "grid.h5");
        PureHdfWriter.Write(S104GriddedWriter.Encode(Dataset()), path);

        using var file = PureHdfFile.Open(path);
        var extent = S104DatasetReader.ReadMetadata(file).Extent;

        AssertBox(Assert.IsType<BoundingBox>(extent));
    }

    private static S104Dataset Dataset() => new()
    {
        HorizontalCRS = 4326,
        VerticalDatum = 23,
        IssueDate = "20260301",
        IssueTime = "110000Z",
        MethodWaterLevelProduct = "Model run",
        DataDynamicity = 5,
        WaterLevelTrendThreshold = 0.2,
        Coverages =
        [
            new WaterLevelCoverage
            {
                OriginLatitude = 50.0,
                OriginLongitude = -1.5,
                SpacingLatitudinal = 0.25,
                SpacingLongitudinal = 0.125,
                NumPointsLatitudinal = 3,
                NumPointsLongitudinal = 4,
                TimePoint = Start,
                Values = Enumerable.Range(0, 12).Select(i => new WaterLevelValue(i * 0.1f, 3)).ToArray(),
            },
        ],
    };

    private static void AssertBox(BoundingBox box)
    {
        Assert.Equal(South, box.SouthLatitude, 9);
        Assert.Equal(West, box.WestLongitude, 9);
        Assert.Equal(North, box.NorthLatitude, 9);
        Assert.Equal(East, box.EastLongitude, 9);
    }
}
