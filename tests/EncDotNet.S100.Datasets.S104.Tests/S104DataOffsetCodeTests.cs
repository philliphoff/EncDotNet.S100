using EncDotNet.S100.Datasets.S104.Writing;
using EncDotNet.S100.Hdf5.PureHdf;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Datasets.S104.Tests;

/// <summary>
/// The reader reports a <c>dataOffsetCode</c> (S-104 Ed 2.0.0 Table 12-2
/// row 14, S-100 Part 10c §10c-9.6.1) from the feature container or an
/// instance, and reads the grid the same way whatever it says: values at
/// the grid points, each standing for the cell around it (§7.9.1). The
/// S-164 test datasets declare 5 on the feature container with a full
/// <c>values</c> array, which this must keep reading unchanged.
/// </summary>
public sealed class S104DataOffsetCodeTests : IDisposable
{
    // Points at 50.0, 50.25, 50.5 N and 1.5, 1.375, 1.25, 1.125 W.
    private static readonly BoundingBox CellExtent = new(49.875, -1.5625, 50.625, -1.0625);

    private static readonly DateTime Start = new(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc);

    private readonly string _directory = Directory.CreateTempSubdirectory("s104-data-offset-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void Absent_IsNull()
    {
        var (dataset, _) = WriteAndRead(code: null, onInstance: false);

        Assert.Null(dataset.DataOffsetCode);
    }

    [Theory]
    [InlineData((byte)1, false)]
    [InlineData((byte)5, false)]
    [InlineData((byte)5, true)]
    [InlineData((byte)2, false)]
    [InlineData((byte)4, true)]
    public void Declared_IsReported_AndTheGridIsReadAsWithout(byte code, bool onInstance)
    {
        var (expected, _) = WriteAndRead(code: null, onInstance: false);

        var (dataset, extent) = WriteAndRead(code, onInstance);

        Assert.Equal(code, dataset.DataOffsetCode);
        var want = Assert.Single(expected.Coverages);
        var coverage = Assert.Single(dataset.Coverages);
        Assert.Equal(want.OriginLatitude, coverage.OriginLatitude);
        Assert.Equal(want.OriginLongitude, coverage.OriginLongitude);
        Assert.Equal(want.SpacingLatitudinal, coverage.SpacingLatitudinal);
        Assert.Equal(want.SpacingLongitudinal, coverage.SpacingLongitudinal);
        Assert.Equal(want.NumPointsLatitudinal, coverage.NumPointsLatitudinal);
        Assert.Equal(want.NumPointsLongitudinal, coverage.NumPointsLongitudinal);
        Assert.Equal(want.Values.Select(value => value.Height), coverage.Values.Select(value => value.Height));
        Assert.Equal(CellExtent, extent);
        Assert.Equal(CellExtent, new S104CoverageSource(dataset).Metadata.NativeExtent);
    }

    [Fact]
    public void ContainerCode_WinsOverAnInstanceCode()
    {
        var root = S104GriddedWriter.Encode(Dataset());
        var container = root.Groups["WaterLevel"];
        container.SetAttribute("dataOffsetCode", (byte)5);
        container.Groups["WaterLevel.01"].SetAttribute("dataOffsetCode", (byte)1);

        var (dataset, _) = Read(root);

        Assert.Equal(5, dataset.DataOffsetCode);
    }

    private (S104Dataset Dataset, BoundingBox Extent) WriteAndRead(byte? code, bool onInstance)
    {
        var root = S104GriddedWriter.Encode(Dataset());
        if (code is { } value)
        {
            var container = root.Groups["WaterLevel"];
            (onInstance ? container.Groups["WaterLevel.01"] : container).SetAttribute("dataOffsetCode", value);
        }

        return Read(root);
    }

    private (S104Dataset Dataset, BoundingBox Extent) Read(EncDotNet.S100.Hdf5.Hdf5WriteGroup root)
    {
        var path = Path.Combine(_directory, $"grid-{Guid.NewGuid():N}.h5");
        PureHdfWriter.Write(root, path);

        using var file = PureHdfFile.Open(path);
        var dataset = Assert.IsType<S104DatasetData.GriddedCoverage>(S104DatasetReader.ReadAny(file)).Dataset;
        var extent = Assert.IsType<BoundingBox>(S104DatasetReader.ReadMetadata(file).Extent);
        return (dataset, extent);
    }

    private static S104Dataset Dataset() => new()
    {
        HorizontalCRS = 4326,
        IssueDate = "20260301",
        IssueTime = "110000Z",
        VerticalDatum = 23,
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
}
