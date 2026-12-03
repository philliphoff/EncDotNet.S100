using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.S111.Validation;
using EncDotNet.S100.Datasets.S111.Writing;
using EncDotNet.S100.Hdf5.PureHdf;
using PureHDF;

namespace EncDotNet.S100.Datasets.S111.Tests.Writing;

/// <summary>
/// <see cref="S111GriddedWriter"/> writes data coding format 2 that
/// <see cref="S111DatasetReader"/> reads back and the S-111 rules accept,
/// and refuses what S-111 Edition 2.0.0 can't carry (#1845).
/// </summary>
public sealed class S111GriddedWriterTests : IDisposable
{
    private const int Rows = 3;
    private const int Columns = 4;
    private const int SeaSurface = (int)VerticalDatum.SeaSurface;

    private static readonly DateTime Start = new(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc);

    private readonly string _directory = Directory.CreateTempSubdirectory("s111-grid-writer-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void ThreeSteps_RoundTrip()
    {
        var coverages = Enumerable.Range(0, 3).Select(step => Coverage(Start.AddHours(step), step)).ToArray();
        var dataset = Dataset(coverages);

        var read = WriteAndRead(dataset);

        Assert.Equal(2, read.DataCodingFormat);
        Assert.Equal(4326, read.HorizontalCRS);
        Assert.Equal("INT.IHO.S-111.2.0", read.DeclaredProductSpecification);
        Assert.Equal("20260301", read.IssueDate);
        Assert.Equal("110000Z", read.IssueTime);
        Assert.Equal("Model run", read.MethodCurrentsProduct);
        Assert.Equal(5, read.DataDynamicity);
        Assert.Equal(1, read.DepthTypeIndex);
        Assert.Equal(-1.5f, read.SurfaceCurrentDepth);
        Assert.Equal(SeaSurface, read.VerticalDatum);
        Assert.Null(read.TypeOfCurrentData);
        Assert.Equal(3, read.Coverages.Count);
        for (int step = 0; step < 3; step++)
        {
            var expected = coverages[step];
            var actual = read.Coverages[step];
            Assert.Equal(expected.TimePoint, actual.TimePoint);
            Assert.Equal(50.0, actual.OriginLatitude);
            Assert.Equal(-1.5, actual.OriginLongitude);
            Assert.Equal(0.25, actual.SpacingLatitudinal);
            Assert.Equal(0.125, actual.SpacingLongitudinal);
            Assert.Equal(Rows, actual.NumPointsLatitudinal);
            Assert.Equal(Columns, actual.NumPointsLongitudinal);
            Assert.Equal("0,0", actual.StartSequence);
            Assert.Equal(
                expected.Values.Select(value => float.IsNaN(value.Speed) ? S111GriddedWriter.FillValue : value.Speed),
                actual.Values.Select(value => value.Speed));
            Assert.Equal(
                expected.Values.Select(value => float.IsNaN(value.Direction) ? S111GriddedWriter.FillValue : value.Direction),
                actual.Values.Select(value => value.Direction));
        }

        Assert.Equal(S111GriddedWriter.FillValue, read.Coverages[0].Values[Columns + 1].Speed);
        Assert.Equal(S111GriddedWriter.FillValue, read.Coverages[0].Values[Columns + 1].Direction);
    }

    [Fact]
    public void WrittenDataset_PassesTheS111Rules()
    {
        var read = WriteAndRead(Dataset(Enumerable.Range(0, 4).Select(step => Coverage(Start.AddMinutes(30 * step), step)).ToArray()));

        var report = S111SurfaceCurrentRules.Default.Run(read);

        Assert.True(report.IsValid);
        Assert.Empty(report.Findings);
        Assert.Equal(AxisOrderOutcome.AsEncoded, Assert.IsType<AxisOrderAssessment>(read.AxisOrder).Outcome);
    }

    [Fact]
    public void Encode_WritesTheRegularGridStructure()
    {
        var root = S111GriddedWriter.Encode(Dataset(Coverage(Start, 0), Coverage(Start.AddMinutes(10), 1)));

        Assert.Equal(1, Convert.ToInt32(root.Attributes["depthTypeIndex"]));
        Assert.Equal(-1.5f, root.Attributes["surfaceCurrentDepth"]);
        Assert.Equal(6499, root.Attributes["verticalCS"]);
        Assert.Equal(2, Convert.ToInt32(root.Attributes["verticalCoordinateBase"]));
        Assert.Equal(1, Convert.ToInt32(root.Attributes["verticalDatumReference"]));
        Assert.Equal(SeaSurface, root.Attributes["verticalDatum"]);
        // The cell extent: half a spacing outside the outer grid points (§7.9).
        Assert.Equal(-1.5625f, root.Attributes["westBoundLongitude"]);
        Assert.Equal(-1.0625f, root.Attributes["eastBoundLongitude"]);
        Assert.Equal(49.875f, root.Attributes["southBoundLatitude"]);
        Assert.Equal(50.625f, root.Attributes["northBoundLatitude"]);

        var surfaceCurrent = root.Groups["SurfaceCurrent"];
        Assert.Equal(2, Convert.ToInt32(surfaceCurrent.Attributes["dataCodingFormat"]));
        Assert.Equal((byte)2, surfaceCurrent.Attributes["dimension"]);
        Assert.Equal(3, Convert.ToInt32(surfaceCurrent.Attributes["commonPointRule"]));
        Assert.Equal(1, Convert.ToInt32(surfaceCurrent.Attributes["sequencingRule.type"]));
        Assert.Equal("longitude,latitude", surfaceCurrent.Attributes["sequencingRule.scanDirection"]);
        Assert.Equal(10, Convert.ToInt32(surfaceCurrent.Attributes["interpolationType"]));
        Assert.Equal(0.25, surfaceCurrent.Attributes["minDatasetCurrentSpeed"]);
        Assert.Equal(3.5, surfaceCurrent.Attributes["maxDatasetCurrentSpeed"]);
        Assert.Equal(["longitude", "latitude"], Assert.IsType<string[]>(surfaceCurrent.Datasets["axisNames"].Values));

        var instance = surfaceCurrent.Groups["SurfaceCurrent.01"];
        Assert.Equal(2u, instance.Attributes["numberOfTimes"]);
        Assert.Equal(2u, instance.Attributes["numGRP"]);
        Assert.Equal((ushort)600, instance.Attributes["timeRecordInterval"]);
        Assert.Equal("20260301T120000Z", instance.Attributes["dateTimeOfFirstRecord"]);
        Assert.Equal("20260301T121000Z", instance.Attributes["dateTimeOfLastRecord"]);
        Assert.Equal(5, Convert.ToInt32(instance.Attributes["dataDynamicity"]));
        Assert.Equal(50.0, instance.Attributes["gridOriginLatitude"]);
        Assert.Equal(0.125, instance.Attributes["gridSpacingLongitudinal"]);
        Assert.Equal((uint)Rows, instance.Attributes["numPointsLatitudinal"]);
        Assert.Equal((uint)Columns, instance.Attributes["numPointsLongitudinal"]);
        Assert.Equal("0,0", instance.Attributes["startSequence"]);
        Assert.Equal(["Group_001", "Group_002"], instance.Groups.Keys);
        Assert.Equal("20260301T121000Z", instance.Groups["Group_002"].Attributes["timePoint"]);
        Assert.Equal([(ulong)Rows, (ulong)Columns], instance.Groups["Group_001"].Datasets["values"].Dimensions);
        Assert.Equal(["featureCode", "SurfaceCurrent"], root.Groups["Group_F"].Datasets.Keys);
    }

    [Fact]
    public void Encode_WritesALayerAverageWithoutADatum()
    {
        var good = Dataset(Coverage(Start, 0));
        var root = S111GriddedWriter.Encode(Copy(good, depthTypeIndex: 2, surfaceCurrentDepth: 10f, verticalDatum: 0));

        Assert.Equal(2, Convert.ToInt32(root.Attributes["depthTypeIndex"]));
        Assert.Equal(10f, root.Attributes["surfaceCurrentDepth"]);
        Assert.Equal(2, Convert.ToInt32(root.Attributes["verticalCoordinateBase"]));
        Assert.False(root.Attributes.ContainsKey("verticalCS"));
        Assert.False(root.Attributes.ContainsKey("verticalDatum"));
        Assert.False(root.Attributes.ContainsKey("verticalDatumReference"));
    }

    [Fact]
    public void Write_DescribesTheAttributesAsTable10_3Requires()
    {
        var path = Path.Combine(_directory, "grid.h5");
        PureHdfWriter.Write(S111GriddedWriter.Encode(Dataset(Coverage(Start, 0))), path);

        using var file = H5File.OpenRead(path);
        var values = file.Dataset("/SurfaceCurrent/SurfaceCurrent.01/Group_001/values");
        Assert.Equal([(ulong)Rows, (ulong)Columns], values.Space.Dimensions);
        Assert.Equal(H5DataTypeClass.Compound, values.Type.Class);
        var rows = file.Dataset("/Group_F/SurfaceCurrent").Read<Dictionary<string, object>[]>();
        Assert.Equal(["surfaceCurrentSpeed", "surfaceCurrentDirection"], rows.Select(row => row["code"]));
        Assert.Equal(["knot", "degree"], rows.Select(row => row["uom.name"]));
        Assert.Equal(["-9999.00", "-9999.0"], rows.Select(row => row["fillValue"]));
        Assert.Equal(["0.00", "0.0"], rows.Select(row => row["lower"]));
        Assert.Equal(["99.00", "359.9"], rows.Select(row => row["upper"]));
        Assert.Equal(["geSemiInterval", "closedInterval"], rows.Select(row => row["closure"]));
    }

    [Fact]
    public void ManySteps_KeepTheirOrder()
    {
        var coverages = Enumerable.Range(0, 1001).Select(step => Coverage(Start.AddMinutes(6 * step), step % 3, 1, 1)).ToArray();

        var root = S111GriddedWriter.Encode(Dataset(coverages));
        var instance = root.Groups["SurfaceCurrent"].Groups["SurfaceCurrent.01"];
        Assert.Equal("Group_0001", instance.Groups.Keys.First());
        Assert.Equal("Group_1001", instance.Groups.Keys.Last());

        var read = WriteAndRead(Dataset(coverages));
        Assert.Equal(coverages.Select(coverage => coverage.TimePoint), read.Coverages.Select(coverage => coverage.TimePoint));
    }

    [Fact]
    public void Encode_DefaultsTheProductSpecificationAndCrs_AndAnUnknownSpeedRange()
    {
        var calm = With(Coverage(Start, 0), values: [.. Enumerable.Repeat(new SurfaceCurrentValue(0f, 0f), Rows * Columns)]);
        var root = S111GriddedWriter.Encode(new S111Dataset
        {
            IssueDate = "20260301",
            IssueTime = "000000Z",
            DepthTypeIndex = 1,
            SurfaceCurrentDepth = 0f,
            VerticalDatum = SeaSurface,
            DataDynamicity = 1,
            Coverages = [calm],
        });

        Assert.Equal(S111GriddedWriter.ProductSpecification, root.Attributes["productSpecification"]);
        Assert.Equal(4326, root.Attributes["horizontalCRS"]);
        var surfaceCurrent = root.Groups["SurfaceCurrent"];
        Assert.Equal(0.0, surfaceCurrent.Attributes["minDatasetCurrentSpeed"]);
        Assert.Equal(-1.0, surfaceCurrent.Attributes["maxDatasetCurrentSpeed"]);
        Assert.False(surfaceCurrent.Groups["SurfaceCurrent.01"].Attributes.ContainsKey("timeRecordInterval"));
    }

    public static TheoryData<string, string> MissingMandatoryAttributes() => new()
    {
        { "issueTime", "Table 12-1" },
        { "depthTypeIndex", "Table 12-1" },
        { "surfaceCurrentDepth", "Table 12-1" },
        { "verticalDatum", "Table 12-1" },
        { "dataDynamicity", "Table 12-3" },
    };

    [Theory]
    [MemberData(nameof(MissingMandatoryAttributes))]
    public void Encode_RefusesADatasetWithoutAMandatoryAttribute(string attribute, string table)
    {
        var good = Dataset(Coverage(Start, 0));
        var dataset = new S111Dataset
        {
            IssueDate = good.IssueDate,
            IssueTime = attribute == "issueTime" ? null : good.IssueTime,
            DepthTypeIndex = attribute == "depthTypeIndex" ? null : good.DepthTypeIndex,
            SurfaceCurrentDepth = attribute == "surfaceCurrentDepth" ? null : good.SurfaceCurrentDepth,
            VerticalDatum = attribute == "verticalDatum" ? null : good.VerticalDatum,
            DataDynamicity = attribute == "dataDynamicity" ? null : good.DataDynamicity,
            Coverages = good.Coverages,
        };

        var exception = Assert.Throws<ArgumentException>(() => S111GriddedWriter.Encode(dataset));
        Assert.Equal("dataset", exception.ParamName);
        Assert.Contains($"requires {attribute}", exception.Message, StringComparison.Ordinal);
        Assert.Contains(table, exception.Message, StringComparison.Ordinal);
        Assert.Contains("S-111 Edition 2.0.0", exception.Message, StringComparison.Ordinal);
    }

    public static TheoryData<string> InvalidDatasets() =>
    [
        "format", "projected", "no issue date", "dynamicity", "depth type", "unknown datum", "layer thickness",
        "infinite depth", "no coverages", "no points", "zero spacing", "negative spacing", "other grid",
        "start sequence", "values length", "fast", "negative speed", "direction 360", "speed without direction",
        "local time", "decreasing", "uneven", "fractional", "long step",
    ];

    [Theory]
    [MemberData(nameof(InvalidDatasets))]
    public void Encode_RefusesInvalidDatasets(string problem)
    {
        var good = Dataset(Coverage(Start, 0), Coverage(Start.AddHours(1), 1), Coverage(Start.AddHours(2), 2));
        var first = good.Coverages[0];
        SurfaceCurrentValue[] WithLast(SurfaceCurrentValue value) => [.. Values(0)[..^1], value];
        S111Dataset dataset = problem switch
        {
            "format" => Copy(good, dataCodingFormat: 3),
            "projected" => Copy(good, horizontalCrs: 32630),
            "no issue date" => Copy(good, issueDate: ""),
            "dynamicity" => Copy(good, dataDynamicity: 11),
            "depth type" => Copy(good, depthTypeIndex: 3),
            "unknown datum" => Copy(good, verticalDatum: 9999),
            "layer thickness" => Copy(good, depthTypeIndex: 2, surfaceCurrentDepth: -5f),
            "infinite depth" => Copy(good, surfaceCurrentDepth: float.PositiveInfinity),
            "no coverages" => Copy(good, coverages: []),
            "no points" => Copy(good, coverages: [Coverage(Start, 0, 0, 0)]),
            "zero spacing" => Copy(good, coverages: [With(first, spacingLatitudinal: 0)]),
            "negative spacing" => Copy(good, coverages: [With(first, spacingLongitudinal: -0.125)]),
            "other grid" => Copy(good, coverages: [first, With(good.Coverages[1], originLatitude: 50.1)]),
            "start sequence" => Copy(good, coverages: [With(first, startSequence: "0,2")]),
            "values length" => Copy(good, coverages: [With(first, values: Values(0)[1..])]),
            "fast" => Copy(good, coverages: [With(first, values: WithLast(new SurfaceCurrentValue(99.5f, 10f)))]),
            "negative speed" => Copy(good, coverages: [With(first, values: WithLast(new SurfaceCurrentValue(-0.5f, 10f)))]),
            "direction 360" => Copy(good, coverages: [With(first, values: WithLast(new SurfaceCurrentValue(1f, 360f)))]),
            "speed without direction" => Copy(good, coverages: [With(first, values: WithLast(new SurfaceCurrentValue(1f, float.NaN)))]),
            "local time" => Copy(good, coverages: [Coverage(new DateTime(2026, 3, 1, 12, 0, 0, DateTimeKind.Local), 0)]),
            "decreasing" => Copy(good, coverages: [good.Coverages[1], first]),
            "uneven" => Copy(good, coverages: [first, good.Coverages[1], Coverage(Start.AddHours(3), 2)]),
            "fractional" => Copy(good, coverages: [first, Coverage(Start.AddMilliseconds(1500), 1)]),
            "long step" => Copy(good, coverages: [first, Coverage(Start.AddDays(1), 1)]),
            _ => throw new ArgumentOutOfRangeException(nameof(problem)),
        };

        var exception = Assert.Throws<ArgumentException>(() => S111GriddedWriter.Encode(dataset));
        Assert.Equal("dataset", exception.ParamName);
        Assert.Contains("S-111 Edition 2.0.0", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Reader_AcceptsEditionOneDepthCodesTheWriterWouldRefuse()
    {
        // Read leniently, write strictly: an Edition 1.0 file (NOAA's) has a
        // depthTypeIndex 2 with a negative depth, which Edition 2.0.0 reads
        // as a layer thickness the writer refuses.
        var encoded = S111GriddedWriter.Encode(Dataset(Coverage(Start, 0)));
        encoded.SetAttribute("depthTypeIndex", (byte)2).SetAttribute("surfaceCurrentDepth", -4.5f);
        var path = Path.Combine(_directory, "edition1.h5");
        PureHdfWriter.Write(encoded, path);

        using var file = PureHdfFile.Open(path);
        var read = S111DatasetReader.Read(file);
        Assert.Equal(2, read.DepthTypeIndex);
        Assert.Equal(-4.5f, read.SurfaceCurrentDepth);
        Assert.Throws<ArgumentException>(() => S111GriddedWriter.Encode(read));
    }

    private S111Dataset WriteAndRead(S111Dataset dataset)
    {
        var path = Path.Combine(_directory, "grid.h5");
        PureHdfWriter.Write(S111GriddedWriter.Encode(dataset), path);
        using var file = PureHdfFile.Open(path);
        var read = S111DatasetReader.Read(file);
        _ = read.Coverages.Select(coverage => coverage.Values).ToList();
        return read;
    }

    private static S111Dataset Dataset(params SurfaceCurrentCoverage[] coverages) => new()
    {
        HorizontalCRS = 4326,
        IssueDate = "20260301",
        IssueTime = "110000Z",
        MethodCurrentsProduct = "Model run",
        DataDynamicity = 5,
        DepthTypeIndex = 1,
        SurfaceCurrentDepth = -1.5f,
        VerticalDatum = SeaSurface,
        Coverages = coverages,
    };

    private static S111Dataset Copy(
        S111Dataset dataset,
        int? dataCodingFormat = null,
        int? horizontalCrs = null,
        string? issueDate = null,
        int? dataDynamicity = null,
        int? depthTypeIndex = null,
        float? surfaceCurrentDepth = null,
        int? verticalDatum = null,
        IReadOnlyList<SurfaceCurrentCoverage>? coverages = null) => new()
        {
            DataCodingFormat = dataCodingFormat ?? dataset.DataCodingFormat,
            HorizontalCRS = horizontalCrs ?? dataset.HorizontalCRS,
            IssueDate = issueDate ?? dataset.IssueDate,
            IssueTime = dataset.IssueTime,
            DataDynamicity = dataDynamicity ?? dataset.DataDynamicity,
            DepthTypeIndex = depthTypeIndex ?? dataset.DepthTypeIndex,
            SurfaceCurrentDepth = surfaceCurrentDepth ?? dataset.SurfaceCurrentDepth,
            VerticalDatum = verticalDatum ?? dataset.VerticalDatum,
            Coverages = coverages ?? dataset.Coverages,
        };

    private static SurfaceCurrentCoverage With(
        SurfaceCurrentCoverage coverage,
        double? originLatitude = null,
        double? spacingLatitudinal = null,
        double? spacingLongitudinal = null,
        string? startSequence = null,
        SurfaceCurrentValue[]? values = null) => new()
        {
            OriginLatitude = originLatitude ?? coverage.OriginLatitude,
            OriginLongitude = coverage.OriginLongitude,
            SpacingLatitudinal = spacingLatitudinal ?? coverage.SpacingLatitudinal,
            SpacingLongitudinal = spacingLongitudinal ?? coverage.SpacingLongitudinal,
            NumPointsLatitudinal = coverage.NumPointsLatitudinal,
            NumPointsLongitudinal = coverage.NumPointsLongitudinal,
            StartSequence = startSequence ?? coverage.StartSequence,
            TimePoint = coverage.TimePoint,
            Values = values ?? coverage.Values,
        };

    private static SurfaceCurrentCoverage Coverage(DateTime time, int step, int rows = Rows, int columns = Columns) => new()
    {
        OriginLatitude = 50.0,
        OriginLongitude = -1.5,
        SpacingLatitudinal = 0.25,
        SpacingLongitudinal = 0.125,
        NumPointsLatitudinal = rows,
        NumPointsLongitudinal = columns,
        TimePoint = time,
        Values = Values(step, rows, columns),
    };

    // Speeds and directions that differ by node and step, and a missing
    // node (NaN, written as the fill value) at row 1, column 1.
    private static SurfaceCurrentValue[] Values(int step, int rows = Rows, int columns = Columns)
    {
        var values = new SurfaceCurrentValue[rows * columns];
        for (int index = 0; index < values.Length; index++)
        {
            values[index] = index == columns + 1 && rows > 1
                ? new SurfaceCurrentValue(float.NaN, float.NaN)
                : new SurfaceCurrentValue(0.25f + (index * 0.25f) + (step * 0.5f), (index * 30f + step * 7.5f) % 360f);
        }

        return values;
    }
}
