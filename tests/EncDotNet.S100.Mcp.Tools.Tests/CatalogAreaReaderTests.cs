using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Geometry;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Mcp.Tools.Tests.Fakes;
using DatasetBounds = EncDotNet.S100.Pipelines.BoundingBox;

namespace EncDotNet.S100.Mcp.Tools.Tests;

/// <summary><see cref="CatalogAreaReader"/> and the boxes it reads.</summary>
public sealed class CatalogAreaReaderTests
{
    private static readonly GeoBoundingBox Area = new(0, 0, 0.1, 0.1);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Charts_round_the_area_are_read_only_where_a_station_could_reach_it()
    {
        // 0.05° is 5.6 km.
        var inside = LoadedDatasetFactory.S101("US5IN", bounds: new DatasetBounds(0, 0, 0.1, 0.1));
        var beside = LoadedDatasetFactory.S101("US5BESIDE", bounds: new DatasetBounds(0, 0.15, 0.1, 0.25));
        var station = LoadedDatasetFactory.S104("104", bounds: new DatasetBounds(0.05, 0.16, 0.05, 0.16));

        var without = new LazyDatasetCatalog([inside, beside]);
        await new CatalogAreaReader(without).ReadStationsAsync([Area], 10_000, hasPredictions: false, Ct);
        Assert.Empty(without.Datasets);

        var with = new LazyDatasetCatalog([inside, beside, station]);
        await new CatalogAreaReader(with).ReadStationsAsync([Area], 10_000, hasPredictions: false, Ct);
        Assert.Equal(3, with.Datasets.Count);

        var predicted = new LazyDatasetCatalog([inside, beside]);
        await new CatalogAreaReader(predicted).ReadStationsAsync([Area], 10_000, hasPredictions: true, Ct);
        Assert.Equal(2, predicted.Datasets.Count);
    }

    [Fact]
    public async Task Unread_datasets_add_up_over_the_reads_and_go_once_read()
    {
        var catalog = new LazyDatasetCatalog(
            [
                LoadedDatasetFactory.S101("US5B", bounds: new DatasetBounds(0, 0, 0.1, 0.1)),
                LoadedDatasetFactory.S101("US5A", bounds: new DatasetBounds(1, 1, 1.1, 1.1)),
            ],
            unreadable: ["US5A", "US5B"]);
        var reader = new CatalogAreaReader(catalog);

        await reader.ReadAsync([Area], null, Ct);
        await reader.ReadAsync([new GeoBoundingBox(1, 1, 1.1, 1.1)], null, Ct);
        await reader.ReadAsync([Area], null, Ct);

        Assert.Equal(["US5A", "US5B"], reader.Unread);
        Assert.False(reader.ReachedLimit);
    }

    [Theory]
    [InlineData(0, 0, 1, 1, 0.5, 0.5, 2, 2, true)]
    [InlineData(0, 0, 1, 1, 0, 1.1, 1, 2, false)]
    [InlineData(0, 0, 1, 1, 1.1, 0, 2, 1, false)]
    [InlineData(0, 179, 1, -179, 0, -179.5, 1, -178, true)] // the area crosses ±180°
    [InlineData(0, -179.5, 1, -178, 0, 179, 1, -179, true)] // the dataset does
    [InlineData(0, 179, 1, -179, 0, -10, 1, 10, false)]
    [InlineData(-90, -180, 90, 180, 10, 20, 11, 21, true)]
    [InlineData(0, 0, 1, 1, 0.2, 0.2, 0.2, 0.2, true)] // a single station
    public void A_box_meets_what_it_shares_a_point_with(double s, double w, double n, double e, double ds, double dw, double dn, double de, bool meets) =>
        Assert.Equal(meets, new GeoBoundingBox(s, w, n, e).Meets(new DatasetBounds(ds, dw, dn, de)));

    [Fact]
    public void Expanding_a_box_goes_over_the_antimeridian_and_stops_at_a_pole()
    {
        var east = new GeoBoundingBox(0, 179.95, 0.1, 179.99).Expand(11_132);
        Assert.InRange(east.WestLongitude, 179.84, 179.86);
        Assert.InRange(east.EastLongitude, -179.92, -179.90);

        var pole = new GeoBoundingBox(89.99, 0, 90, 1).Expand(5_000);
        Assert.Equal(90, pole.NorthLatitude);
    }

    [Fact]
    public void Many_unread_datasets_are_counted_and_the_first_named()
    {
        Assert.Null(UnreadDatasets.From([]));

        var many = UnreadDatasets.From([.. Enumerable.Range(0, 30).Select(i => $"US5{i:00}")])!;

        Assert.Equal(30, many.Count);
        Assert.Equal(UnreadDatasets.MaxNames, many.Names.Count);
        Assert.Equal("US500", many.Names[0]);
    }
}
