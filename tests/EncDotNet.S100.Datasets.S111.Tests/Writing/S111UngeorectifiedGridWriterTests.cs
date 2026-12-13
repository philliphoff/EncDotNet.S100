using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.S111.Writing;
using EncDotNet.S100.Hdf5.PureHdf;

namespace EncDotNet.S100.Datasets.S111.Tests.Writing;

/// <summary>
/// <see cref="S111UngeorectifiedGridWriter"/> writes data coding format 3
/// (S-111 Ed 2.0.0 Table 10-1, §10.2.2.6) that
/// <see cref="S111DatasetReader.ReadAny(EncDotNet.S100.Hdf5.IHdf5File)"/>
/// reads back node by node, and refuses what the format can't carry (#1845).
/// </summary>
public sealed class S111UngeorectifiedGridWriterTests : IDisposable
{
    private static readonly DateTime Start = new(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc);

    private static readonly (double Latitude, double Longitude)[] Positions =
    [
        (50.01, -1.49), (50.03, -1.45), (50.08, -1.40), (50.12, -1.47),
    ];

    private readonly string _directory = Directory.CreateTempSubdirectory("s111-dcf3-writer-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void Nodes_RoundTripThroughTheReader()
    {
        var dataset = Dataset(3);

        var read = WriteAndRead(dataset);

        Assert.Equal(3, read.DataCodingFormat);
        Assert.Equal(4326, read.HorizontalCRS);
        Assert.Equal("INT.IHO.S-111.2.0", read.DeclaredProductSpecification);
        Assert.Equal("20260301", read.IssueDate);
        Assert.Equal("110000Z", read.IssueTime);
        Assert.Equal("Model run at the mesh's own points", read.MethodCurrentsProduct);
        Assert.Equal(5, read.DataDynamicity);
        Assert.Equal(1, read.DepthTypeIndex);
        Assert.Equal(-2.5f, read.SurfaceCurrentDepth);
        Assert.Equal((int)VerticalDatum.SeaSurface, read.VerticalDatum);
        Assert.Equal(Start, read.MinTime);
        Assert.Equal(Start.AddHours(2), read.MaxTime);
        Assert.Equal(AxisOrderOutcome.AsEncoded, Assert.IsType<AxisOrderAssessment>(read.AxisOrder).Outcome);
        Assert.Equal(Positions.Length, read.Stations.Count);
        for (int node = 0; node < Positions.Length; node++)
        {
            var station = read.Stations[node];
            Assert.Equal(Positions[node].Latitude, station.Latitude, 9);
            Assert.Equal(Positions[node].Longitude, station.Longitude, 9);
            Assert.Equal(3, station.NumberOfTimes);
            Assert.Equal([Start, Start.AddHours(1), Start.AddHours(2)], Enumerable.Range(0, 3).Select(station.TimeAt));
            for (int step = 0; step < 3; step++)
            {
                var (speed, direction) = Value(node, step);
                Assert.Equal(float.IsNaN(speed) ? S111UngeorectifiedGridWriter.FillValue : speed, station.SpeedsKnots[step]);
                Assert.Equal(float.IsNaN(direction) ? S111UngeorectifiedGridWriter.FillValue : direction, station.DirectionsDegreesTrue[step]);
            }
        }
    }

    [Fact]
    public void Encode_WritesTheUngeorectifiedGridStructure()
    {
        var root = S111UngeorectifiedGridWriter.Encode(Dataset(2));

        var feature = root.Groups["SurfaceCurrent"];
        Assert.Equal(3, Convert.ToInt32(feature.Attributes["dataCodingFormat"]));
        Assert.Equal(10, Convert.ToInt32(feature.Attributes["interpolationType"]));
        var instance = feature.Groups["SurfaceCurrent.01"];
        Assert.Equal((uint)Positions.Length, Convert.ToUInt32(instance.Attributes["numberOfNodes"]));
        Assert.Equal(2, Convert.ToInt32(instance.Attributes["numGRP"]));
        Assert.Equal(2, Convert.ToInt32(instance.Attributes["numberOfTimes"]));
        Assert.Equal(3600, Convert.ToInt32(instance.Attributes["timeRecordInterval"]));
        Assert.Contains("Positioning", instance.Groups.Keys);
        Assert.Contains("geometryValues", instance.Groups["Positioning"].Datasets.Keys);
        Assert.Equal(["Group_001", "Group_002"], instance.Groups.Keys.Where(k => k.StartsWith("Group_", StringComparison.Ordinal)).Order());
        Assert.DoesNotContain("gridOriginLatitude", instance.Attributes.Keys);
    }

    [Fact]
    public void IrregularTimes_OmitTheTimeRecordInterval()
    {
        var times = new[] { Start, Start.AddHours(1), Start.AddHours(3) };
        var root = S111UngeorectifiedGridWriter.Encode(Dataset(3, times));

        Assert.DoesNotContain("timeRecordInterval", root.Groups["SurfaceCurrent"].Groups["SurfaceCurrent.01"].Attributes.Keys);
    }

    [Fact]
    public void AnotherDataCodingFormat_IsRefused()
    {
        var dataset = Copy(Dataset(2), dataCodingFormat: 8);

        var error = Assert.Throws<ArgumentException>(() => S111UngeorectifiedGridWriter.Encode(dataset));

        Assert.Contains("3", error.Message);
    }

    [Fact]
    public void NoNodes_AreRefused()
    {
        Assert.Throws<ArgumentException>(() => S111UngeorectifiedGridWriter.Encode(Copy(Dataset(2), stations: [])));
    }

    [Fact]
    public void NodesWithDifferentTimes_AreRefused()
    {
        var dataset = Dataset(2);
        var shifted = dataset.Stations.Select((station, index) => index == 1
            ? Station(index, [Start, Start.AddHours(2)])
            : station).ToList();

        var error = Assert.Throws<ArgumentException>(() => S111UngeorectifiedGridWriter.Encode(Copy(dataset, stations: shifted)));

        Assert.Contains("every node shares the times", error.Message);
    }

    [Fact]
    public void AMissingDepth_IsRefused()
    {
        var dataset = Dataset(2);
        var noDepth = new S111StationSeriesDataset
        {
            HorizontalCRS = dataset.HorizontalCRS,
            IssueDate = dataset.IssueDate,
            IssueTime = dataset.IssueTime,
            DataCodingFormat = 3,
            DataDynamicity = dataset.DataDynamicity,
            DepthTypeIndex = 1,
            VerticalDatum = dataset.VerticalDatum,
            Stations = dataset.Stations,
        };

        Assert.Throws<ArgumentException>(() => S111UngeorectifiedGridWriter.Encode(noDepth));
    }

    private S111StationSeriesDataset WriteAndRead(S111StationSeriesDataset dataset)
    {
        var path = Path.Combine(_directory, "points.h5");
        PureHdfWriter.Write(S111UngeorectifiedGridWriter.Encode(dataset), path);
        using var file = PureHdfFile.Open(path);
        return Assert.IsType<S111DatasetData.StationSeries>(S111DatasetReader.ReadAny(file)).Dataset;
    }

    // Node 2 is missing at step 1.
    private static (float Speed, float Direction) Value(int node, int step) =>
        node == 2 && step == 1 ? (float.NaN, float.NaN) : (0.5f + node + 0.25f * step, 30f * node + 10f * step);

    private static SurfaceCurrentStation Station(int node, DateTime[] times) => new()
    {
        Identifier = $"Node_{node + 1:D3}",
        Latitude = Positions[node].Latitude,
        Longitude = Positions[node].Longitude,
        StartTime = times[0],
        EndTime = times[^1],
        TimeRecordInterval = times.Length > 1 ? times[1] - times[0] : TimeSpan.Zero,
        SampleTimes = times,
        NumberOfTimes = times.Length,
        SpeedsKnots = [.. Enumerable.Range(0, times.Length).Select(step => Value(node, step).Speed)],
        DirectionsDegreesTrue = [.. Enumerable.Range(0, times.Length).Select(step => Value(node, step).Direction)],
    };

    private static S111StationSeriesDataset Dataset(int steps, DateTime[]? times = null)
    {
        times ??= [.. Enumerable.Range(0, steps).Select(step => Start.AddHours(step))];
        return new S111StationSeriesDataset
        {
            HorizontalCRS = 4326,
            IssueDate = "20260301",
            IssueTime = "110000Z",
            DataCodingFormat = 3,
            DataDynamicity = 5,
            DepthTypeIndex = 1,
            SurfaceCurrentDepth = -2.5f,
            VerticalDatum = (int)VerticalDatum.SeaSurface,
            MethodCurrentsProduct = "Model run at the mesh's own points",
            Stations = [.. Enumerable.Range(0, Positions.Length).Select(node => Station(node, times))],
            MinTime = times[0],
            MaxTime = times[^1],
        };
    }

    private static S111StationSeriesDataset Copy(
        S111StationSeriesDataset dataset,
        int? dataCodingFormat = null,
        IReadOnlyList<SurfaceCurrentStation>? stations = null) => new()
        {
            HorizontalCRS = dataset.HorizontalCRS,
            IssueDate = dataset.IssueDate,
            IssueTime = dataset.IssueTime,
            DataCodingFormat = dataCodingFormat ?? dataset.DataCodingFormat,
            DataDynamicity = dataset.DataDynamicity,
            DepthTypeIndex = dataset.DepthTypeIndex,
            SurfaceCurrentDepth = dataset.SurfaceCurrentDepth,
            VerticalDatum = dataset.VerticalDatum,
            MethodCurrentsProduct = dataset.MethodCurrentsProduct,
            Stations = stations ?? dataset.Stations,
            MinTime = dataset.MinTime,
            MaxTime = dataset.MaxTime,
        };
}
