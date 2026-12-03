using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.S111.Writing;
using EncDotNet.S100.Hdf5.PureHdf;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Datasets.S111.Tests;

/// <summary>
/// The extent of an S-111 regular grid. Values are at the grid points, the
/// origin is the south-western point (S-111 Ed 2.0.0 §4.5.2), and each point
/// stands for a neighbourhood half a cell in each direction (§7.9), so the
/// coverage source and <see cref="S111DatasetReader.ReadMetadata"/> both
/// report the outer cell edges (#1849).
/// </summary>
public sealed class S111GridExtentTests : IDisposable
{
    // Points at 50.0, 50.25, 50.5 N and 1.5, 1.375, 1.25, 1.125 W.
    private const double South = 49.875;
    private const double West = -1.5625;
    private const double North = 50.625;
    private const double East = -1.0625;

    private static readonly DateTime Start = new(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc);

    private readonly string _directory = Directory.CreateTempSubdirectory("s111-grid-extent-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void CoverageSource_NativeExtent_IsTheOuterCellEdges()
    {
        var source = new S111CoverageSource(Dataset());

        AssertBox(source.Metadata.NativeExtent);
    }

    [Fact]
    public void ReadMetadata_Extent_MatchesTheCoverageSource()
    {
        var path = Path.Combine(_directory, "grid.h5");
        PureHdfWriter.Write(S111GriddedWriter.Encode(Dataset()), path);

        using var file = PureHdfFile.Open(path);
        var extent = S111DatasetReader.ReadMetadata(file).Extent;

        AssertBox(Assert.IsType<BoundingBox>(extent));
    }

    private static S111Dataset Dataset() => new()
    {
        HorizontalCRS = 4326,
        IssueDate = "20260301",
        IssueTime = "110000Z",
        MethodCurrentsProduct = "Model run",
        DataDynamicity = 5,
        DepthTypeIndex = 1,
        SurfaceCurrentDepth = -1.5f,
        VerticalDatum = (int)VerticalDatum.SeaSurface,
        Coverages =
        [
            new SurfaceCurrentCoverage
            {
                OriginLatitude = 50.0,
                OriginLongitude = -1.5,
                SpacingLatitudinal = 0.25,
                SpacingLongitudinal = 0.125,
                NumPointsLatitudinal = 3,
                NumPointsLongitudinal = 4,
                TimePoint = Start,
                Values = Enumerable.Range(0, 12).Select(i => new SurfaceCurrentValue(i * 0.1f, 90f)).ToArray(),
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
