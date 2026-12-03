using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.S111.Writing;
using EncDotNet.S100.Hdf5;
using EncDotNet.S100.Hdf5.PureHdf;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Datasets.S111.Tests.Writing;

/// <summary>
/// <see cref="S111GriddedWriter"/> writes the grid's cell extent as its
/// bounding boxes, half a spacing outside the outer grid points, because
/// each point is the sample point of a half-cell neighbourhood (S-111
/// Ed 2.0.0 §7.9); it writes no <c>dataOffsetCode</c>, which §7.9
/// says isn't encoded for that convention; and the file reads back to the
/// same grid and extent (#1849).
/// </summary>
public sealed class S111GriddedWriterCellExtentTests : IDisposable
{
    private static readonly DateTime Start = new(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc);

    private readonly string _directory = Directory.CreateTempSubdirectory("s111-cell-extent-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void Encode_RootAndInstanceBounds_AreTheCellExtent()
    {
        // Points at 50.0, 50.25, 50.5 N and 1.5, 1.375, 1.25, 1.125 W.
        var root = S111GriddedWriter.Encode(Dataset(50.0, -1.5, 0.25, 0.125, 3, 4));

        var instance = root.Groups["SurfaceCurrent"].Groups["SurfaceCurrent.01"];
        foreach (var group in new[] { root, instance })
        {
            Assert.Equal(-1.5625f, group.Attributes["westBoundLongitude"]);
            Assert.Equal(-1.0625f, group.Attributes["eastBoundLongitude"]);
            Assert.Equal(49.875f, group.Attributes["southBoundLatitude"]);
            Assert.Equal(50.625f, group.Attributes["northBoundLatitude"]);
        }
    }

    [Fact]
    public void Encode_WritesNoDataOffsetCode()
    {
        var root = S111GriddedWriter.Encode(Dataset(50.0, -1.5, 0.25, 0.125, 3, 4));

        var container = root.Groups["SurfaceCurrent"];
        Assert.DoesNotContain("dataOffsetCode", container.Attributes.Keys);
        Assert.DoesNotContain("dataOffsetCode", container.Groups["SurfaceCurrent.01"].Attributes.Keys);
    }

    [Fact]
    public void Encode_RoundsTheBoundsOutward()
    {
        // 0.1 isn't exact in binary, so the cell edges at 50.05 … 50.35 N
        // and 1.35 … 1.05 W fall between single-precision values.
        var dataset = Dataset(50.1, -1.3, 0.1, 0.1, 3, 3);
        var root = S111GriddedWriter.Encode(dataset);

        var cells = CellExtent(dataset);
        float west = (float)root.Attributes["westBoundLongitude"];
        float east = (float)root.Attributes["eastBoundLongitude"];
        float south = (float)root.Attributes["southBoundLatitude"];
        float north = (float)root.Attributes["northBoundLatitude"];
        Assert.True(west <= cells.WestLongitude && MathF.BitIncrement(west) > cells.WestLongitude);
        Assert.True(east >= cells.EastLongitude && MathF.BitDecrement(east) < cells.EastLongitude);
        Assert.True(south <= cells.SouthLatitude && MathF.BitIncrement(south) > cells.SouthLatitude);
        Assert.True(north >= cells.NorthLatitude && MathF.BitDecrement(north) < cells.NorthLatitude);
    }

    [Fact]
    public void Encode_KeepsTheBoundsOnTheGlobe()
    {
        // Points from 90 S to 90 N and 180 W to 135 E every 45°: the outer
        // cells reach past the poles and past 180° W.
        var root = S111GriddedWriter.Encode(Dataset(-90, -180, 45, 45, 5, 8));

        Assert.Equal(-180f, root.Attributes["westBoundLongitude"]);
        Assert.Equal(157.5f, root.Attributes["eastBoundLongitude"]);
        Assert.Equal(-90f, root.Attributes["southBoundLatitude"]);
        Assert.Equal(90f, root.Attributes["northBoundLatitude"]);
    }

    [Fact]
    public void WriteRead_KeepsTheGridAndTheExtent()
    {
        var dataset = Dataset(50.0, -1.5, 0.25, 0.125, 3, 4);
        var path = Path.Combine(_directory, "grid.h5");
        PureHdfWriter.Write(S111GriddedWriter.Encode(dataset), path);

        using var file = PureHdfFile.Open(path);
        var read = Assert.IsType<S111DatasetData.GriddedCoverage>(S111DatasetReader.ReadAny(file)).Dataset;
        var extent = Assert.IsType<BoundingBox>(S111DatasetReader.ReadMetadata(file).Extent);

        Assert.Null(read.DataOffsetCode);
        var written = dataset.Coverages[0];
        var coverage = Assert.Single(read.Coverages);
        Assert.Equal(written.OriginLatitude, coverage.OriginLatitude);
        Assert.Equal(written.OriginLongitude, coverage.OriginLongitude);
        Assert.Equal(written.SpacingLatitudinal, coverage.SpacingLatitudinal);
        Assert.Equal(written.SpacingLongitudinal, coverage.SpacingLongitudinal);
        Assert.Equal(written.NumPointsLatitudinal, coverage.NumPointsLatitudinal);
        Assert.Equal(written.NumPointsLongitudinal, coverage.NumPointsLongitudinal);
        Assert.Equal(written.Values.Select(value => value.Speed), coverage.Values.Select(value => value.Speed));
        Assert.Equal(CellExtent(dataset), extent);
        Assert.Equal(extent, new BoundingBox(
            RootBound(file, "southBoundLatitude"),
            RootBound(file, "westBoundLongitude"),
            RootBound(file, "northBoundLatitude"),
            RootBound(file, "eastBoundLongitude")));
    }

    private static double RootBound(IHdf5File file, string name) => file.Root.ReadDoubleAttribute(name);

    private static BoundingBox CellExtent(S111Dataset dataset)
    {
        var grid = dataset.Coverages[0];
        return EncDotNet.S100.Pipelines.Coverage.GridMetadata.GetCellExtent(
            grid.OriginLatitude,
            grid.OriginLongitude,
            grid.SpacingLatitudinal,
            grid.SpacingLongitudinal,
            grid.NumPointsLatitudinal,
            grid.NumPointsLongitudinal);
    }

    private static S111Dataset Dataset(
        double originLatitude,
        double originLongitude,
        double spacingLatitudinal,
        double spacingLongitudinal,
        int rows,
        int columns) => new()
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
                    OriginLatitude = originLatitude,
                    OriginLongitude = originLongitude,
                    SpacingLatitudinal = spacingLatitudinal,
                    SpacingLongitudinal = spacingLongitudinal,
                    NumPointsLatitudinal = rows,
                    NumPointsLongitudinal = columns,
                    TimePoint = Start,
                    Values = Enumerable.Range(0, rows * columns).Select(i => new SurfaceCurrentValue(i * 0.1f, 90f)).ToArray(),
                },
            ],
        };
}
