using EncDotNet.S100.Core;
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Datasets.S102;
using EncDotNet.S100.Datasets.S102.Writing;
using EncDotNet.S100.Datasets.S104;
using EncDotNet.S100.Datasets.S104.Writing;
using EncDotNet.S100.Hdf5;
using EncDotNet.S100.Hdf5.PureHdf;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines.Coverage;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// Datasets with more than one vertical datum: a feature instance for each,
/// over the same grid, with its own <c>verticalDatum</c> and
/// <c>domainExtent.polygon</c> (S-102 Ed 3.0.0 §10.2.5, S-104 Ed 2.0.0 §7.8).
/// The instances here split a 4-column grid: the first two columns are on the
/// root's datum and the last two on another.
/// </summary>
public sealed class VerticalDatumInstanceTests : IDisposable
{
    private const int Lat = 23;
    private const int Mllw = 12;
    private const double South = 50.0;
    private const double West = -1.0;
    private const double Step = 0.1;
    private static readonly DateTime T0 = new(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc);

    private readonly string _directory = Directory.CreateTempSubdirectory("vertical-datum-instance-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void S102_reads_each_instances_datum_and_domain_extent()
    {
        var dataset = ReadS102();

        Assert.Equal(Mllw, dataset.VerticalDatum);
        Assert.Equal(2, dataset.Coverages.Count);
        var (first, second) = (dataset.Coverages[0], dataset.Coverages[1]);
        Assert.Null(first.VerticalDatum);
        Assert.Equal(Mllw, dataset.GetVerticalDatum(first));
        Assert.Equal(Lat, second.VerticalDatum);
        Assert.Equal(Lat, dataset.GetVerticalDatum(second));
        AssertSplit(first.DomainExtent, second.DomainExtent);
    }

    [Fact]
    public void S104_reads_each_instances_datum_domain_extent_and_dynamicity()
    {
        var dataset = ReadS104();

        Assert.Equal(Lat, dataset.VerticalDatum);
        Assert.Equal(4, dataset.Coverages.Count);
        var (first, second) = (dataset.Coverages[0], dataset.Coverages[2]);
        Assert.Null(first.VerticalDatum);
        Assert.Equal(Lat, dataset.GetVerticalDatum(first));
        Assert.Equal(5, first.DataDynamicity);
        Assert.Equal(Mllw, dataset.GetVerticalDatum(second));
        Assert.Equal(2, second.DataDynamicity);
        AssertSplit(first.DomainExtent, second.DomainExtent);
    }

    [Fact]
    public void Single_datum_datasets_have_no_override_or_domain_extent()
    {
        var s102 = Read(S102DatasetWriter.Encode(S102()), S102DatasetReader.Read);
        var s104 = Read(S104GriddedWriter.Encode(S104()), S104DatasetReader.Read);

        Assert.All(s102.Coverages, c => Assert.True(c.VerticalDatum is null && c.DomainExtent is null));
        Assert.All(s104.Coverages, c => Assert.True(c.VerticalDatum is null && c.DomainExtent is null));
    }

    // Before the readers read the instances, the steps of both instances were
    // one series on the root's datum. The second half then had a level on the
    // wrong datum, or none.
    [Fact]
    public void Water_level_comes_from_the_instance_with_a_value_there_on_its_own_datum()
    {
        var source = WaterLevel(ReadS104());

        var onRoot = Assert.Single(source.Locate(new GeoPosition(South, West)));
        var onOverride = Assert.Single(source.Locate(new GeoPosition(South, West + (3 * Step))));

        Assert.Equal(Lat, onRoot.Source.VerticalDatum);
        Assert.Equal(1.5, onRoot.ValueAt(T0.AddMinutes(30))!.Value.HeightMeters, 4);
        Assert.Equal(Mllw, onOverride.Source.VerticalDatum);
        Assert.Equal(3.5, onOverride.ValueAt(T0.AddMinutes(30))!.Value.HeightMeters, 4);
        Assert.Equal([Lat, Mllw], source.Datasets.Select(d => d.VerticalDatum));
    }

    [Fact]
    public void Water_level_adjustment_applies_only_where_the_instances_datum_matches()
    {
        var adjustment = new WaterLevelDepthAdjustment(new WaterLevelSnapshot(WaterLevel(ReadS104()), T0), false, "test");

        Assert.Equal(1.0, adjustment.At(South, West, Lat)!.Value.HeightMeters, 4);
        Assert.Null(adjustment.At(South, West + (3 * Step), Lat));
        Assert.Equal(3.0, adjustment.At(South, West + (3 * Step), Mllw)!.Value.HeightMeters, 4);
    }

    [Theory]
    [InlineData(1.0, 1.0, true)]
    [InlineData(0.0, 1.0, true)]
    [InlineData(2.0, 2.0, true)]
    [InlineData(1.5, 1.9, false)]
    [InlineData(-0.1, 1.0, false)]
    public void Domain_extent_includes_its_boundary(double x, double y, bool inside)
    {
        // A square with a notch cut from its top edge down to (1.5, 1).
        var extent = new CoverageDomainExtent([new(0, 0), new(0, 2), new(1, 2), new(1.5, 1), new(2, 2), new(2, 0), new(0, 0)]);

        Assert.Equal(inside, extent.Contains(x, y));
    }

    private static void AssertSplit(CoverageDomainExtent? first, CoverageDomainExtent? second)
    {
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal(5, first.Ring.Count);
        Assert.True(first.Contains(West + Step, South));
        Assert.False(first.Contains(West + (2 * Step), South));
        Assert.True(second.Contains(West + (2 * Step), South));
        Assert.False(second.Contains(West + Step, South));
    }

    private static IWaterLevelSource WaterLevel(S104Dataset dataset)
    {
        var source = new S104CoverageSource(dataset);
        var loaded = new LoadedDataset(
            new DatasetId("levels"), new SpecRef("S-104", new SpecVersion(2, 0, 0)), source.Metadata.NativeExtent, null, new S104CoverageData(source));
        return CatalogRouteCheckSources.FromDatasets([loaded], new ProjNetCrsTransformFactory()).WaterLevel
            ?? throw new InvalidOperationException("No water level source.");
    }

    private S102Dataset ReadS102()
    {
        var root = S102DatasetWriter.Encode(S102());
        var container = root.Groups["BathymetryCoverage"];
        SetHalf(container.Groups["BathymetryCoverage.01"], first: true);
        var second = AddInstance(container, "BathymetryCoverage.02", Lat);
        second.Group("Group_001").SetDataset("values", new BathymetryRow[] { Row(false), Row(false), Row(true), Row(true), Row(false), Row(false), Row(true), Row(true) }, 2, 4);
        return Read(root, S102DatasetReader.Read);

        static BathymetryRow Row(bool data) =>
            new() { Depth = data ? 20 : S102CoverageSource.FillValue, Uncertainty = data ? 0.5f : S102CoverageSource.FillValue };
    }

    private S104Dataset ReadS104()
    {
        var root = S104GriddedWriter.Encode(S104());
        var container = root.Groups["WaterLevel"];
        SetHalf(container.Groups["WaterLevel.01"], first: true);
        var second = AddInstance(container, "WaterLevel.02", Mllw).SetAttribute("dataDynamicity", (byte)2);
        for (var step = 0; step < 2; step++)
        {
            LevelRow fill = new() { Height = S104CoverageSource.FillValue }, level = new() { Height = 3 + step, Trend = 3 };
            second.Group($"Group_00{step + 1}")
                .SetAttribute("timePoint", T0.AddHours(step).ToString("yyyyMMdd'T'HHmmss'Z'", System.Globalization.CultureInfo.InvariantCulture))
                .SetDataset("values", new[] { fill, fill, level, level, fill, fill, level, level }, 2, 4);
        }

        return Read(root, S104DatasetReader.Read);
    }

    private static Hdf5WriteGroup AddInstance(Hdf5WriteGroup container, string name, int datum)
    {
        var instance = container.Group(name)
            .SetAttribute("gridOriginLatitude", South)
            .SetAttribute("gridOriginLongitude", West)
            .SetAttribute("gridSpacingLatitudinal", Step)
            .SetAttribute("gridSpacingLongitudinal", Step)
            .SetAttribute("numPointsLatitudinal", 2u)
            .SetAttribute("numPointsLongitudinal", 4u)
            .SetAttribute("verticalDatum", (ushort)datum);
        SetHalf(instance, first: false);
        return instance;
    }

    private static void SetHalf(Hdf5WriteGroup instance, bool first)
    {
        double west = West + ((first ? -0.5 : 1.5) * Step), east = West + ((first ? 1.5 : 3.5) * Step);
        double south = South - (Step / 2), north = South + (1.5 * Step);
        instance.SetDataset(Hdf5DomainExtent.DatasetName, new PolygonRow[]
        {
            new() { Longitude = (float)west, Latitude = (float)south },
            new() { Longitude = (float)west, Latitude = (float)north },
            new() { Longitude = (float)east, Latitude = (float)north },
            new() { Longitude = (float)east, Latitude = (float)south },
            new() { Longitude = (float)west, Latitude = (float)south },
        });
    }

    private T Read<T>(Hdf5WriteGroup root, Func<IHdf5File, T> read)
    {
        var path = Path.Combine(_directory, Guid.NewGuid().ToString("N") + ".h5");
        PureHdfWriter.Write(root, path);
        using var file = PureHdfFile.Open(path);
        return read(file);
    }

    private static S102Dataset S102() => new()
    {
        HorizontalCRS = 4326,
        VerticalDatum = Mllw,
        IssueDate = "20260301",
        Coverages =
        [
            new BathymetryCoverage
            {
                OriginLatitude = South,
                OriginLongitude = West,
                SpacingLatitudinal = Step,
                SpacingLongitudinal = Step,
                NumPointsLatitudinal = 2,
                NumPointsLongitudinal = 4,
                Values = [.. Enumerable.Range(0, 8).Select(i => i % 4 < 2
                    ? new BathymetryValue(10, 0.5f)
                    : new BathymetryValue(S102CoverageSource.FillValue, S102CoverageSource.FillValue))],
            },
        ],
    };

    private static S104Dataset S104() => new()
    {
        HorizontalCRS = 4326,
        VerticalDatum = Lat,
        IssueDate = "20260301",
        IssueTime = "110000Z",
        MethodWaterLevelProduct = "Synthetic",
        DataDynamicity = 5,
        WaterLevelTrendThreshold = 0.2,
        Coverages =
        [
            .. Enumerable.Range(0, 2).Select(step => new WaterLevelCoverage
            {
                OriginLatitude = South,
                OriginLongitude = West,
                SpacingLatitudinal = Step,
                SpacingLongitudinal = Step,
                NumPointsLatitudinal = 2,
                NumPointsLongitudinal = 4,
                TimePoint = T0.AddHours(step),
                Values = [.. Enumerable.Range(0, 8).Select(i => i % 4 < 2
                    ? new WaterLevelValue(1 + step, 3)
                    : new WaterLevelValue(S104CoverageSource.FillValue, 0))],
            }),
        ],
    };

    private struct BathymetryRow
    {
        [Hdf5Member("depth")] public float Depth;
        [Hdf5Member("uncertainty")] public float Uncertainty;
    }

    private struct LevelRow
    {
        [Hdf5Member("waterLevelHeight")] public float Height;
        [Hdf5Member("waterLevelTrend")] public byte Trend;
    }

    private struct PolygonRow
    {
        [Hdf5Member("longitude")] public float Longitude;
        [Hdf5Member("latitude")] public float Latitude;
    }
}
