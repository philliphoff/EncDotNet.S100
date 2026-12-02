using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Datasets.S104;
using EncDotNet.S100.Datasets.S104.Writing;
using EncDotNet.S100.Datasets.S111;
using EncDotNet.S100.Datasets.S111.Writing;
using EncDotNet.S100.Hdf5.PureHdf;
using static EncDotNet.S100.TestSupport.GribFixtures;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// One extent for each regular grid, everywhere it's used (#1849). Every grid
/// point stands for the cell around it (S-104 Ed 2.0.0 §7.9.1, S-111 Ed 2.0.0
/// §7.9; GRIB2 and CF values at grid points), so the processor's metadata,
/// the catalog's bounds and the S-111 frame for S-98 rules all run half a
/// spacing outside the outer points, and a pick finds the nearest point out
/// to that edge and nothing past it.
/// </summary>
public sealed class RegularGridExtentTests : IDisposable
{
    // Points at 50.0, 50.25, 50.5 N and 1.5, 1.375, 1.25, 1.125 W.
    private const double OriginLatitude = 50.0;
    private const double OriginLongitude = -1.5;
    private const double SpacingLatitudinal = 0.25;
    private const double SpacingLongitudinal = 0.125;
    private const int Rows = 3;
    private const int Columns = 4;

    private const double South = 49.875;
    private const double West = -1.5625;
    private const double North = 50.625;
    private const double East = -1.0625;

    private static readonly DateTime Start = new(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc);

    private static readonly ProjNetCrsTransformFactory Transforms = new();

    private readonly string _directory = Directory.CreateTempSubdirectory("grid-extent-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    // -----------------------------------------------------------------
    // S-104
    // -----------------------------------------------------------------

    [Fact]
    public void S104_MetadataAndCatalogBounds_AreTheOuterCellEdges()
    {
        var processor = new S104DatasetProcessor(WriteS104(), Transforms);

        AssertBox(Assert.IsType<BoundingBox>(processor.Metadata.Extent));
        AssertBox(Assert.IsType<LoadedDataset>(LoadedDatasetProjector.Project(new DatasetId("s104"), processor, transforms: Transforms)).Bounds);
        AssertBox(Assert.IsType<LoadedDataset>(LoadedDatasetProjector.Project(new DatasetId("s104"), processor)).Bounds);
    }

    [Theory]
    [MemberData(nameof(Picks))]
    public void S104_Pick_FindsTheNearestPointOutToTheCellEdge(double latitude, double longitude, int? row, int? column)
    {
        var processor = new S104DatasetProcessor(WriteS104(), Transforms);

        AssertPick(processor, latitude, longitude, row, column, "waterLevelHeight");
    }

    // -----------------------------------------------------------------
    // S-111
    // -----------------------------------------------------------------

    [Fact]
    public void S111_MetadataAndCatalogBounds_AreTheOuterCellEdges()
    {
        using var catalogues = S111TestCatalogues.Create();
        using var processor = new S111DatasetProcessor(WriteS111(), catalogues, Transforms);

        AssertBox(Assert.IsType<BoundingBox>(processor.Metadata.Extent));
        AssertBox(Assert.IsType<LoadedDataset>(LoadedDatasetProjector.Project(new DatasetId("s111"), processor, transforms: Transforms)).Bounds);
    }

    [Fact]
    public async Task S111_CoverageExtent_ForTheS98Rules_IsTheOuterCellEdges()
    {
        using var catalogues = S111TestCatalogues.Create();
        using var processor = new S111DatasetProcessor(WriteS111(), catalogues, Transforms);

        var result = await processor.BuildCoveragePortrayalAsync(cancellationToken: Ct);

        var extent = Assert.IsType<GeographicBounds>(result.CoverageExtent);
        Assert.Equal(South, extent.MinLatitude, 9);
        Assert.Equal(West, extent.MinLongitude, 9);
        Assert.Equal(North, extent.MaxLatitude, 9);
        Assert.Equal(East, extent.MaxLongitude, 9);
    }

    [Theory]
    [MemberData(nameof(Picks))]
    public void S111_Pick_FindsTheNearestPointOutToTheCellEdge(double latitude, double longitude, int? row, int? column)
    {
        using var catalogues = S111TestCatalogues.Create();
        using var processor = new S111DatasetProcessor(WriteS111(), catalogues, Transforms);

        AssertPick(processor, latitude, longitude, row, column, "surfaceCurrentSpeed");
    }

    // -----------------------------------------------------------------
    // Weather (GRIB2 0.25° crop)
    // -----------------------------------------------------------------

    [Fact]
    public void Weather_PickAndCatalogBounds_StopAtTheSameCellEdge()
    {
        using var processor = new GribDatasetProcessor(Fixture(WaveFilter), Transforms);
        var extent = Assert.IsType<BoundingBox>(processor.Metadata.Extent);
        var bounds = Assert.IsType<LoadedDataset>(LoadedDatasetProjector.Project(new DatasetId("grib"), processor)).Bounds;

        Assert.Equal(CropSouth - 0.125, extent.SouthLatitude, 9);
        Assert.Equal(CropNorth + 0.125, extent.NorthLatitude, 9);
        Assert.Equal(CropWest - 0.125, extent.WestLongitude, 9);
        Assert.Equal(CropEast + 0.125, extent.EastLongitude, 9);
        Assert.Equal(extent, bounds);

        // Just inside the south-west cell edge finds the corner point; just
        // outside finds nothing.
        Assert.NotEmpty(processor.FindSites(new CoverageSampleQuery(CropSouth - 0.12, CropWest - 0.12, Transforms)).Sites);
        Assert.NotEmpty(processor.FindSites(new CoverageSampleQuery(CropNorth + 0.12, CropEast + 0.12, Transforms)).Sites);
        Assert.True(processor.FindSites(new CoverageSampleQuery(CropSouth - 0.13, CropWest, Transforms)).OutsideGrid);
        Assert.True(processor.FindSites(new CoverageSampleQuery(CropNorth, CropEast + 0.13, Transforms)).OutsideGrid);
    }

    /// <summary>
    /// A point, the row and column of the grid point a pick should find, or
    /// <c>null</c> when it should find none.
    /// </summary>
    public static TheoryData<double, double, int?, int?> Picks => new()
    {
        // On the points.
        { OriginLatitude, OriginLongitude, 0, 0 },
        { OriginLatitude + (2 * SpacingLatitudinal), OriginLongitude + (3 * SpacingLongitudinal), 2, 3 },
        // Just inside the outer cell edges: the outer points.
        { South + 0.001, West + 0.001, 0, 0 },
        { North - 0.001, East - 0.001, 2, 3 },
        // Just across an inner cell edge: the next point.
        { OriginLatitude + (0.5 * SpacingLatitudinal) + 0.001, OriginLongitude, 1, 0 },
        { OriginLatitude, OriginLongitude + (0.5 * SpacingLongitudinal) - 0.001, 0, 0 },
        // Past the outer cell edges, including one spacing past the last
        // point, which the old extent covered.
        { South - 0.001, OriginLongitude, null, null },
        { OriginLatitude, West - 0.001, null, null },
        { North + 0.001, OriginLongitude, null, null },
        { OriginLatitude, East + 0.001, null, null },
        { OriginLatitude + (3 * SpacingLatitudinal), OriginLongitude + (4 * SpacingLongitudinal), null, null },
    };

    // Each point's first value is its index, row × columns + column, over ten.
    private static void AssertPick(ICoverageSampler sampler, double latitude, double longitude, int? row, int? column, string field)
    {
        var search = sampler.FindSites(new CoverageSampleQuery(latitude, longitude, Transforms));
        if (row is not { } r || column is not { } c)
        {
            Assert.Empty(search.Sites);
            Assert.True(search.OutsideGrid);
            return;
        }

        var site = Assert.Single(search.Sites);
        var reading = Assert.IsType<CoverageReading.Value>(site.Read(null));
        var value = reading.Sample.GetFields().Single(f => f.Name == field).Value;
        Assert.Equal(((r * Columns) + c) / 10.0, Assert.IsType<double>(value), 4);
    }

    private string WriteS104()
    {
        var dataset = new S104Dataset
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
                    OriginLatitude = OriginLatitude,
                    OriginLongitude = OriginLongitude,
                    SpacingLatitudinal = SpacingLatitudinal,
                    SpacingLongitudinal = SpacingLongitudinal,
                    NumPointsLatitudinal = Rows,
                    NumPointsLongitudinal = Columns,
                    TimePoint = Start,
                    Values = Enumerable.Range(0, Rows * Columns).Select(i => new WaterLevelValue(i / 10f, 3)).ToArray(),
                },
            ],
        };

        var path = Path.Combine(_directory, "water-level.h5");
        PureHdfWriter.Write(S104GriddedWriter.Encode(dataset), path);
        return path;
    }

    private string WriteS111()
    {
        var dataset = new S111Dataset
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
                    OriginLatitude = OriginLatitude,
                    OriginLongitude = OriginLongitude,
                    SpacingLatitudinal = SpacingLatitudinal,
                    SpacingLongitudinal = SpacingLongitudinal,
                    NumPointsLatitudinal = Rows,
                    NumPointsLongitudinal = Columns,
                    TimePoint = Start,
                    Values = Enumerable.Range(0, Rows * Columns).Select(i => new SurfaceCurrentValue(i / 10f, 90f)).ToArray(),
                },
            ],
        };

        var path = Path.Combine(_directory, "currents.h5");
        PureHdfWriter.Write(S111GriddedWriter.Encode(dataset), path);
        return path;
    }

    private static void AssertBox(BoundingBox box)
    {
        Assert.Equal(South, box.SouthLatitude, 9);
        Assert.Equal(West, box.WestLongitude, 9);
        Assert.Equal(North, box.NorthLatitude, 9);
        Assert.Equal(East, box.EastLongitude, 9);
    }
}
