using EncDotNet.S100.Addins.Host.HostServices;
using EncDotNet.S100.Core;
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Mcp.Tools.Tests.Fakes;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.Addins;
using Synth = EncDotNet.S100.Mcp.Tools.Tests.Fakes.S101AreaSynth;

namespace EncDotNet.S100.Viewer.Tests.Addins;

/// <summary>
/// SoundCharts' sources for <c>host.environment.v1</c> and
/// <c>host.view.v1</c> (#2177).
/// </summary>
public sealed class ViewerEnvironmentAndViewHostSourceTests
{
    private static readonly (double Lat, double Lon)[] CoastalBox = Synth.Box(-0.1, -0.1, 0.2, 0.2);
    private static readonly (double Lat, double Lon)[] HarbourBox = Synth.Box(-0.05, -0.05, 0.15, 0.15);

    private static LoadedDataset Cell(string id, int compilationScale, (double Lat, double Lon)[] coverage, double drval1) =>
        new(
            new DatasetId(id),
            new SpecRef("S-101", new SpecVersion(2, 0, 0)),
            new BoundingBox(-0.1, -0.1, 0.2, 0.2),
            null,
            new S101DatasetData(Synth.Cell([Synth.DataCoverage(coverage), Synth.DepthArea(drval1, coverage)]), CompilationScale: compilationScale));

    [Fact]
    public async Task Sample_depth_lists_every_cell_marks_the_one_used_and_adds_the_sonar()
    {
        var catalog = new Catalog([Cell("US4", 45_000, CoastalBox, 0), Cell("US5", 12_000, HarbourBox, 15)]);
        var sonar = new HostDepthValue(new ChartedDepth(14, ChartedDepthKind.LiveSonar)) { SonarMode = HostSonarMode.Simulated };
        var source = new ViewerEnvironmentHostSource(catalog, new RouteCheckSourceCache(new ProjNetCrsTransformFactory()), _ => sonar);

        var samples = (await source.SampleDepthAsync(
            [new GeoPosition(0, 0.05), new GeoPosition(5, 5)], DateTimeOffset.UnixEpoch, TestContext.Current.CancellationToken)).Samples;

        var inside = samples[0];
        Assert.Equal(WaterMaskClass.Water, inside.WaterMask);
        Assert.Equal(["US5", "US4", null], inside.Values.Select(v => v.Depth.DatasetId));
        Assert.Equal([true, false, false], inside.Values.Select(v => v.IsPreferred));
        Assert.Equal(["S-101", "S-101", null], inside.Values.Select(v => v.Product));
        Assert.Equal(Navigation.WaterLevelStatus.NoCoverage, inside.Values[0].WaterLevel?.Status);
        Assert.Same(sonar, inside.Values[2]);

        var outside = samples[1];
        Assert.Equal(WaterMaskClass.Uncharted, outside.WaterMask);
        Assert.Equal([ChartedDepthKind.LiveSonar], outside.Values.Select(v => v.Depth.Kind));
    }

    [Fact]
    public async Task Sample_depth_without_a_time_reads_no_water_level()
    {
        var source = new ViewerEnvironmentHostSource(
            new Catalog([Cell("US5", 12_000, HarbourBox, 15)]), new RouteCheckSourceCache(new ProjNetCrsTransformFactory()), null);

        var sample = Assert.Single((await source.SampleDepthAsync([new GeoPosition(0, 0.05)], null, TestContext.Current.CancellationToken)).Samples);

        Assert.Null(Assert.Single(sample.Values).WaterLevel);
    }

    [Fact]
    public async Task Sample_depth_reads_the_charts_no_map_has_shown_and_names_those_it_cannot()
    {
        var catalog = new LazyDatasetCatalog([Cell("US4", 45_000, CoastalBox, 0), Cell("US5", 12_000, HarbourBox, 15)], unreadable: ["US4"]);
        var source = new ViewerEnvironmentHostSource(catalog, new RouteCheckSourceCache(new ProjNetCrsTransformFactory()), null);

        var answer = await source.SampleDepthAsync([new GeoPosition(0, 0.05)], null, TestContext.Current.CancellationToken);

        Assert.Equal("US5", Assert.Single(Assert.Single(answer.Samples).Values).Depth.DatasetId);
        Assert.Equal(["US4"], answer.DatasetsNotRead);
    }

    [Fact]
    public void The_view_reports_each_map_its_area_scale_and_time()
    {
        var main = new MapViewId("main");
        var second = new MapViewId("second");
        var view = ViewerViewHostSource.Compute(
            [main, second],
            second,
            map => map == main
                ? new MapViewportSnapshot { MinLatitude = 47, MinLongitude = -123, MaxLatitude = 48, MaxLongitude = -122, MercatorResolution = 10 }
                : null,
            hasViewTime: true,
            map => map == main
                ? (new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc), true, TimeSpan.FromHours(6))
                : (new DateTime(2026, 12, 21, 18, 0, 0, DateTimeKind.Utc), false, TimeSpan.Zero),
            PaletteType.Dusk);

        Assert.Equal(PaletteType.Dusk, view.Palette);
        var first = view.Maps[0];
        Assert.Equal("main", first.MapId);
        Assert.False(first.IsActive);
        Assert.Equal(new BoundingBox(47, -123, 48, -122), first.Extent);
        Assert.Equal(MapScaleFormatter.ResolutionToScaleDenominator(10, 47.5) is { } scale ? Math.Round(scale) : null, first.ScaleDenominator);
        Assert.True(first.FollowsClock);
        Assert.Equal(TimeSpan.FromHours(6), first.ClockOffset);
        Assert.Null(first.Time);

        var other = view.Maps[1];
        Assert.True(other.IsActive);
        Assert.Null(other.Extent);
        Assert.False(other.FollowsClock);
        Assert.Equal(new DateTimeOffset(2026, 12, 21, 18, 0, 0, TimeSpan.Zero), other.Time);
    }

    [Fact]
    public void Without_time_dependent_data_a_map_has_no_time()
    {
        var map = new MapViewId("main");
        var view = ViewerViewHostSource.Compute([map], map, _ => null, hasViewTime: false, _ => (DateTime.UtcNow, true, TimeSpan.Zero), PaletteType.Day);

        var only = Assert.Single(view.Maps);
        Assert.False(only.FollowsClock);
        Assert.Null(only.Time);
    }

    [Theory]
    [InlineData(170, 190, 170, -170)]
    [InlineData(-190, -170, 170, -170)]
    [InlineData(-10, 10, -10, 10)]
    [InlineData(-200, 200, -180, 180)]
    public void A_viewport_across_the_antimeridian_wraps(double west, double east, double expectedWest, double expectedEast)
    {
        var extent = ViewerViewHostSource.Extent(new MapViewportSnapshot { MinLatitude = 0, MinLongitude = west, MaxLatitude = 1, MaxLongitude = east });

        Assert.Equal(expectedWest, extent.WestLongitude, 9);
        Assert.Equal(expectedEast, extent.EastLongitude, 9);
    }

    private sealed class Catalog(IReadOnlyList<LoadedDataset> datasets) : IDatasetCatalog
    {
        public IReadOnlyList<LoadedDataset> Datasets { get; } = datasets;

        public event EventHandler<DatasetCatalogChangedEventArgs>? Changed
        {
            add { }
            remove { }
        }
    }
}
