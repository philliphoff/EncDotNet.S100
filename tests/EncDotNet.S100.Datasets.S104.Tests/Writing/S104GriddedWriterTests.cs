using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.S104.Validation;
using EncDotNet.S100.Datasets.S104.Writing;
using EncDotNet.S100.Hdf5.PureHdf;
using PureHDF;

namespace EncDotNet.S100.Datasets.S104.Tests.Writing;

/// <summary>
/// <see cref="S104GriddedWriter"/> writes data coding format 2 that
/// <see cref="S104DatasetReader"/> reads back and the S-104 rules accept,
/// and refuses what S-104 can't carry.
/// </summary>
public sealed class S104GriddedWriterTests : IDisposable
{
    private const int Rows = 3;
    private const int Columns = 4;

    private static readonly DateTime Start = new(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc);

    private readonly string _directory = Directory.CreateTempSubdirectory("s104-grid-writer-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void ThreeSteps_RoundTrip()
    {
        var coverages = Enumerable.Range(0, 3).Select(step => Coverage(Start.AddHours(step), step)).ToArray();
        var dataset = Dataset(coverages);

        var read = WriteAndRead(dataset);

        Assert.Equal(2, read.DataCodingFormat);
        Assert.Equal(4326, read.HorizontalCRS);
        Assert.Equal(23, read.VerticalDatum);
        Assert.Equal("INT.IHO.S-104.2.0", read.DeclaredProductSpecification);
        Assert.Equal("20260301", read.IssueDate);
        Assert.Equal("110000Z", read.IssueTime);
        Assert.Equal("Model run", read.MethodWaterLevelProduct);
        Assert.Equal(5, read.DataDynamicity);
        Assert.Equal(0.2, Assert.IsType<double>(read.WaterLevelTrendThreshold), 6);
        Assert.Equal(60, read.TrendInterval);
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
            Assert.Equal("/WaterLevel/WaterLevel.01", actual.GroupPath);
            Assert.Equal(
                expected.Values.Select(value => float.IsNaN(value.Height) ? S104GriddedWriter.HeightFillValue : value.Height),
                actual.Values.Select(value => value.Height));
            Assert.Equal(expected.Values.Select(value => value.Trend), actual.Values.Select(value => value.Trend));
            Assert.Null(actual.Uncertainties);
        }

        Assert.Equal(S104GriddedWriter.HeightFillValue, read.Coverages[0].Values[Columns + 1].Height);
    }

    [Fact]
    public void WrittenDataset_PassesTheS104Rules()
    {
        var read = WriteAndRead(Dataset(Enumerable.Range(0, 4).Select(step => Coverage(Start.AddMinutes(30 * step), step)).ToArray()));

        var report = S104DatasetRules.Default.Run(read);

        Assert.True(report.IsValid);
        Assert.Empty(report.Findings);
        Assert.Equal(AxisOrderOutcome.AsEncoded, Assert.IsType<AxisOrderAssessment>(read.AxisOrder).Outcome);
    }

    [Fact]
    public void Uncertainty_RoundTrips_AndFillsStepsWithoutIt()
    {
        float[] uncertainties = [.. Enumerable.Range(0, Rows * Columns).Select(index => index * 0.01f)];
        uncertainties[2] = float.NaN;
        var withUncertainty = new WaterLevelCoverage
        {
            OriginLatitude = 50.0,
            OriginLongitude = -1.5,
            SpacingLatitudinal = 0.25,
            SpacingLongitudinal = 0.125,
            NumPointsLatitudinal = Rows,
            NumPointsLongitudinal = Columns,
            TimePoint = Start,
            Values = Values(0),
            Uncertainties = uncertainties,
        };

        var read = WriteAndRead(Dataset(withUncertainty, Coverage(Start.AddHours(1), 1)));

        var first = Assert.IsType<float[]>(read.Coverages[0].Uncertainties);
        Assert.Equal(uncertainties[5], first[5]);
        Assert.Equal(WaterLevelCoverage.UncertaintyFillValue, first[2]);
        Assert.All(Assert.IsType<float[]>(read.Coverages[1].Uncertainties), value => Assert.Equal(WaterLevelCoverage.UncertaintyFillValue, value));
    }

    [Fact]
    public void Encode_WritesTheRegularGridStructure()
    {
        var root = S104GriddedWriter.Encode(Dataset(Coverage(Start, 0), Coverage(Start.AddMinutes(10), 1)));

        Assert.Equal(23, root.Attributes["verticalDatum"]);
        Assert.Equal(6499, root.Attributes["verticalCS"]);
        // The cell extent: half a spacing outside the outer grid points (§7.9.1).
        Assert.Equal(-1.5625f, root.Attributes["westBoundLongitude"]);
        Assert.Equal(-1.0625f, root.Attributes["eastBoundLongitude"]);
        Assert.Equal(49.875f, root.Attributes["southBoundLatitude"]);
        Assert.Equal(50.625f, root.Attributes["northBoundLatitude"]);
        Assert.Equal(0.2f, root.Attributes["waterLevelTrendThreshold"]);
        Assert.Equal(60u, root.Attributes["trendInterval"]);

        var waterLevel = root.Groups["WaterLevel"];
        Assert.Equal(2, Convert.ToInt32(waterLevel.Attributes["dataCodingFormat"]));
        Assert.Equal((byte)2, waterLevel.Attributes["dimension"]);
        Assert.Equal(1, Convert.ToInt32(waterLevel.Attributes["sequencingRule.type"]));
        Assert.Equal("longitude,latitude", waterLevel.Attributes["sequencingRule.scanDirection"]);
        Assert.Equal(1, Convert.ToInt32(waterLevel.Attributes["interpolationType"]));
        Assert.Equal(-2.0f, waterLevel.Attributes["minDatasetHeight"]);
        Assert.Equal(["longitude", "latitude"], Assert.IsType<string[]>(waterLevel.Datasets["axisNames"].Values));

        var instance = waterLevel.Groups["WaterLevel.01"];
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
        Assert.Equal(["featureCode", "WaterLevel"], root.Groups["Group_F"].Datasets.Keys);
    }

    [Fact]
    public void Write_StoresTwoDimensionalValues()
    {
        var path = Path.Combine(_directory, "grid.h5");
        PureHdfWriter.Write(S104GriddedWriter.Encode(Dataset(Coverage(Start, 0))), path);

        using var file = H5File.OpenRead(path);
        var values = file.Dataset("/WaterLevel/WaterLevel.01/Group_001/values");
        Assert.Equal([(ulong)Rows, (ulong)Columns], values.Space.Dimensions);
        Assert.Equal(H5DataTypeClass.Compound, values.Type.Class);
    }

    [Fact]
    public void Write_DescribesTheAttributesAsTable10_3Requires()
    {
        var path = Path.Combine(_directory, "grid.h5");
        var withUncertainty = With(Coverage(Start, 0), uncertainties: [.. Enumerable.Repeat(0.1f, Rows * Columns)]);
        PureHdfWriter.Write(S104GriddedWriter.Encode(Dataset(withUncertainty)), path);

        using var file = H5File.OpenRead(path);
        var rows = file.Dataset("/Group_F/WaterLevel").Read<Dictionary<string, object>[]>();
        Assert.Equal(["waterLevelHeight", "waterLevelTrend", "uncertainty"], rows.Select(row => row["code"]));
        var uncertainty = rows[2];
        Assert.Equal("-1.00", uncertainty["fillValue"]);
        Assert.Equal("0.00", uncertainty["lower"]);
        Assert.Equal("99.99", uncertainty["upper"]);
        Assert.Equal("closedInterval", uncertainty["closure"]);
    }

    [Fact]
    public void ManySteps_KeepTheirOrder()
    {
        var coverages = Enumerable.Range(0, 1001).Select(step => Coverage(Start.AddMinutes(6 * step), step % 3, 1, 1)).ToArray();

        var root = S104GriddedWriter.Encode(Dataset(coverages));
        var instance = root.Groups["WaterLevel"].Groups["WaterLevel.01"];
        Assert.Equal("Group_0001", instance.Groups.Keys.First());
        Assert.Equal("Group_1001", instance.Groups.Keys.Last());

        var read = WriteAndRead(Dataset(coverages));
        Assert.Equal(coverages.Select(coverage => coverage.TimePoint), read.Coverages.Select(coverage => coverage.TimePoint));
    }

    [Fact]
    public void Encode_DefaultsTheProductSpecificationAndCrs()
    {
        var root = S104GriddedWriter.Encode(new S104Dataset
        {
            VerticalDatum = 12,
            IssueDate = "20260301",
            IssueTime = "000000Z",
            WaterLevelTrendThreshold = 0.1,
            DataDynamicity = 1,
            Coverages = [Coverage(Start, 0)],
        });

        Assert.Equal(S104GriddedWriter.ProductSpecification, root.Attributes["productSpecification"]);
        Assert.Equal(4326, root.Attributes["horizontalCRS"]);
        Assert.False(root.Attributes.ContainsKey("trendInterval"));
        Assert.False(root.Groups["WaterLevel"].Groups["WaterLevel.01"].Attributes.ContainsKey("timeRecordInterval"));
    }

    public static TheoryData<string, string> MissingMandatoryAttributes() => new()
    {
        { "issueTime", "Table 12-1" },
        { "waterLevelTrendThreshold", "Table 12-1" },
        { "dataDynamicity", "Table 12-3" },
    };

    [Theory]
    [MemberData(nameof(MissingMandatoryAttributes))]
    public void Encode_RefusesADatasetWithoutAMandatoryAttribute(string attribute, string table)
    {
        var good = Dataset(Coverage(Start, 0));
        var dataset = new S104Dataset
        {
            VerticalDatum = good.VerticalDatum,
            IssueDate = good.IssueDate,
            IssueTime = attribute == "issueTime" ? null : good.IssueTime,
            WaterLevelTrendThreshold = attribute == "waterLevelTrendThreshold" ? null : good.WaterLevelTrendThreshold,
            DataDynamicity = attribute == "dataDynamicity" ? null : good.DataDynamicity,
            Coverages = good.Coverages,
        };

        var exception = Assert.Throws<ArgumentException>(() => S104GriddedWriter.Encode(dataset));
        Assert.Equal("dataset", exception.ParamName);
        Assert.Contains($"requires {attribute}", exception.Message, StringComparison.Ordinal);
        Assert.Contains(table, exception.Message, StringComparison.Ordinal);
        Assert.Contains("S-104 Edition 2.0.0", exception.Message, StringComparison.Ordinal);
    }

    public static TheoryData<string> InvalidDatasets() =>
    [
        "format", "no datum", "unknown datum", "projected", "no issue date", "dynamicity", "hindcast", "threshold",
        "no coverages", "no points", "zero spacing", "negative spacing", "past antimeridian", "past pole",
        "other grid", "start sequence", "values length", "uncertainty length", "trend", "height",
        "local time", "decreasing", "uneven", "fractional", "long step",
    ];

    [Theory]
    [MemberData(nameof(InvalidDatasets))]
    public void Encode_RefusesInvalidDatasets(string problem)
    {
        var good = Dataset(Coverage(Start, 0), Coverage(Start.AddHours(1), 1), Coverage(Start.AddHours(2), 2));
        var first = good.Coverages[0];
        S104Dataset dataset = problem switch
        {
            "format" => Copy(good, dataCodingFormat: 3),
            "no datum" => new S104Dataset { IssueDate = good.IssueDate, Coverages = good.Coverages },
            "unknown datum" => Copy(good, verticalDatum: 42),
            "projected" => Copy(good, horizontalCrs: 32630),
            "no issue date" => new S104Dataset { VerticalDatum = good.VerticalDatum, Coverages = good.Coverages },
            "dynamicity" => Copy(good, dataDynamicity: 9),
            "hindcast" => Copy(good, dataDynamicity: 4),
            "threshold" => Copy(good, waterLevelTrendThreshold: -0.1),
            "no coverages" => Copy(good, coverages: []),
            "no points" => Copy(good, coverages: [Coverage(Start, 0, 0, 0)]),
            "zero spacing" => Copy(good, coverages: [With(first, spacingLatitudinal: 0)]),
            "negative spacing" => Copy(good, coverages: [With(first, spacingLongitudinal: -0.125)]),
            "past antimeridian" => Copy(good, coverages: [With(first, originLongitude: 179.9)]),
            "past pole" => Copy(good, coverages: [With(first, originLatitude: 89.9)]),
            "other grid" => Copy(good, coverages: [first, With(good.Coverages[1], originLatitude: 50.1)]),
            "start sequence" => Copy(good, coverages: [With(first, startSequence: "0,2")]),
            "values length" => Copy(good, coverages: [With(first, values: Values(0)[1..])]),
            "uncertainty length" => Copy(good, coverages: [With(first, uncertainties: [0.1f])]),
            "trend" => Copy(good, coverages: [With(first, values: [.. Values(0)[1..], new WaterLevelValue(1f, 4)])]),
            "height" => Copy(good, coverages: [With(first, values: [.. Values(0)[1..], new WaterLevelValue(150f, 0)])]),
            "local time" => Copy(good, coverages: [Coverage(new DateTime(2026, 3, 1, 12, 0, 0, DateTimeKind.Local), 0)]),
            "decreasing" => Copy(good, coverages: [good.Coverages[1], first]),
            "uneven" => Copy(good, coverages: [first, good.Coverages[1], Coverage(Start.AddHours(3), 2)]),
            "fractional" => Copy(good, coverages: [first, Coverage(Start.AddMilliseconds(1500), 1)]),
            "long step" => Copy(good, coverages: [first, Coverage(Start.AddDays(1), 1)]),
            _ => throw new ArgumentOutOfRangeException(nameof(problem)),
        };

        var exception = Assert.Throws<ArgumentException>(() => S104GriddedWriter.Encode(dataset));
        Assert.Equal("dataset", exception.ParamName);
        Assert.Contains("S-104 Edition 2.0.0", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Reader_AcceptsTheHindcastDataDynamicityTheWriterRefuses()
    {
        // Read leniently, write strictly: a file from an earlier edition with
        // dataDynamicity 4 (hydrodynamic hindcast) still reads.
        var encoded = S104GriddedWriter.Encode(Dataset(Coverage(Start, 0)));
        encoded.Group("WaterLevel").Group("WaterLevel.01").SetAttribute("dataDynamicity", (byte)4);
        var path = Path.Combine(_directory, "hindcast.h5");
        PureHdfWriter.Write(encoded, path);

        using var file = PureHdfFile.Open(path);
        var read = Assert.IsType<S104DatasetData.GriddedCoverage>(S104DatasetReader.ReadAny(file)).Dataset;
        Assert.Equal(4, read.DataDynamicity);
    }

    private S104Dataset WriteAndRead(S104Dataset dataset)
    {
        var path = Path.Combine(_directory, "grid.h5");
        PureHdfWriter.Write(S104GriddedWriter.Encode(dataset), path);
        using var file = PureHdfFile.Open(path);
        return Assert.IsType<S104DatasetData.GriddedCoverage>(S104DatasetReader.ReadAny(file)).Dataset;
    }

    private static S104Dataset Dataset(params WaterLevelCoverage[] coverages) => new()
    {
        HorizontalCRS = 4326,
        VerticalDatum = 23,
        IssueDate = "20260301",
        IssueTime = "110000Z",
        MethodWaterLevelProduct = "Model run",
        DataDynamicity = 5,
        WaterLevelTrendThreshold = 0.2,
        TrendInterval = 60,
        Coverages = coverages,
    };

    private static S104Dataset Copy(
        S104Dataset dataset,
        int? dataCodingFormat = null,
        int? verticalDatum = null,
        int? horizontalCrs = null,
        int? dataDynamicity = null,
        double? waterLevelTrendThreshold = null,
        IReadOnlyList<WaterLevelCoverage>? coverages = null) => new()
        {
            DataCodingFormat = dataCodingFormat ?? dataset.DataCodingFormat,
            VerticalDatum = verticalDatum ?? dataset.VerticalDatum,
            HorizontalCRS = horizontalCrs ?? dataset.HorizontalCRS,
            IssueDate = dataset.IssueDate,
            IssueTime = dataset.IssueTime,
            DataDynamicity = dataDynamicity ?? dataset.DataDynamicity,
            WaterLevelTrendThreshold = waterLevelTrendThreshold ?? dataset.WaterLevelTrendThreshold,
            TrendInterval = dataset.TrendInterval,
            Coverages = coverages ?? dataset.Coverages,
        };

    private static WaterLevelCoverage With(
        WaterLevelCoverage coverage,
        double? originLatitude = null,
        double? originLongitude = null,
        double? spacingLatitudinal = null,
        double? spacingLongitudinal = null,
        string? startSequence = null,
        WaterLevelValue[]? values = null,
        float[]? uncertainties = null) => new()
        {
            OriginLatitude = originLatitude ?? coverage.OriginLatitude,
            OriginLongitude = originLongitude ?? coverage.OriginLongitude,
            SpacingLatitudinal = spacingLatitudinal ?? coverage.SpacingLatitudinal,
            SpacingLongitudinal = spacingLongitudinal ?? coverage.SpacingLongitudinal,
            NumPointsLatitudinal = coverage.NumPointsLatitudinal,
            NumPointsLongitudinal = coverage.NumPointsLongitudinal,
            StartSequence = startSequence ?? coverage.StartSequence,
            TimePoint = coverage.TimePoint,
            Values = values ?? coverage.Values,
            Uncertainties = uncertainties ?? coverage.Uncertainties,
        };

    private static WaterLevelCoverage Coverage(DateTime time, int step, int rows = Rows, int columns = Columns) => new()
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

    // Heights that differ by node and step, a NaN (written as the fill
    // value) at row 1, column 1, and every trend code.
    private static WaterLevelValue[] Values(int step, int rows = Rows, int columns = Columns)
    {
        var values = new WaterLevelValue[rows * columns];
        for (int index = 0; index < values.Length; index++)
        {
            float height = index == columns + 1 && rows > 1 ? float.NaN : -2.0f + (index * 0.25f) + (step * 0.5f);
            values[index] = new WaterLevelValue(height, (byte)((index + step) % 4));
        }

        return values;
    }
}
