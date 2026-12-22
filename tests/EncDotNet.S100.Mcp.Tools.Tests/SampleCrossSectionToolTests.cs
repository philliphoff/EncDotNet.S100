using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Datasets.Pipelines.Time;
using EncDotNet.S100.Datasets.S102;
using EncDotNet.S100.Datasets.S104;
using EncDotNet.S100.Mcp.Tools.Tests.Fakes;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Tides.Stations;

namespace EncDotNet.S100.Mcp.Tools.Tests;

/// <summary>
/// <c>sample_cross_section</c> (#2129) on synthetic S-102 and S-104 grids: 4 × 4
/// cells of 0,01° from (0, 0), the middle columns deep and the outer ones
/// 5 m, with water levels of 1,5 / 1,6 / 1,7 m at 00:00 / 01:00 / 02:00 on
/// 1 January 2024.
/// </summary>
public class SampleCrossSectionToolTests
{
    private const int Lat = 23;
    private const int Mllw = 12;
    private static readonly DateTimeOffset Midnight = new(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly GeoPosition A = new(0.01, 0.001);
    private static readonly GeoPosition B = new(0.01, 0.029);

    private static FakeDatasetCatalog Catalog(int? waterDatum = Lat, bool water = true, int? depthDatum = Lat)
    {
        var catalog = new FakeDatasetCatalog();
        catalog.Add(LoadedDatasetFactory.S102("102A", source: new S102CoverageSource(new S102Dataset
        {
            HorizontalCRS = 4326,
            VerticalDatum = depthDatum,
            Coverages = S102Synth.Dataset(depthAt: (_, c) => c is 1 or 2 ? 10f : 5f).Coverages,
        })));
        if (water)
        {
            catalog.Add(LoadedDatasetFactory.S104("104A", source: new S104CoverageSource(new S104Dataset
            {
                HorizontalCRS = 4326,
                DataCodingFormat = 2,
                VerticalDatum = waterDatum,
                Coverages = S104Synth.Dataset().Coverages,
            })));
        }

        return catalog;
    }

    private static SampleCrossSectionTool Tool(IDatasetCatalog catalog, EncDotNet.S100.Hosting.ICapabilityAccessor<IMapDrawState>? maps = null, RouteCheckSourceOptions? options = null) =>
        new(catalog, new RouteCheckSourceCache(new ProjNetCrsTransformFactory(), options), new FixedTime(Midnight.AddDays(3)), maps);

    private static SampleCrossSectionRequest Request(double? needed = 11, DateTimeOffset? time = null) =>
        new(A, B, needed, Time: time);

    private static async Task<SampleCrossSectionResult> Ok(SampleCrossSectionTool tool, SampleCrossSectionRequest request)
    {
        var result = await tool.InvokeAsync(request, TestContext.Current.CancellationToken);
        Assert.True(result.TryGetValue(out var value), result.TryGetError(out var e) ? e.Message : "");
        return value!;
    }

    private static async Task<ToolError> Err(SampleCrossSectionTool tool, SampleCrossSectionRequest request)
    {
        var result = await tool.InvokeAsync(request, TestContext.Current.CancellationToken);
        Assert.True(result.TryGetError(out var error));
        return error!;
    }

    [Fact]
    public async Task A_section_gives_the_width_where_depth_plus_water_level_is_enough()
    {
        var value = await Ok(Tool(Catalog()), Request(needed: 11, time: Midnight));

        // Columns 1 and 2 are 10 m + 1,5 m, about 0,02° (2,2 km) of the line.
        Assert.InRange(value.NavigableWidthMeters, 1_000, 2_227);
        var stretch = Assert.Single(value.Stretches);
        Assert.Equal(value.NavigableWidthMeters, stretch.WidthMeters);
        Assert.Equal(("too_shallow", "too_shallow"), (stretch.StartLimit, stretch.EndLimit));
        Assert.False(value.IsAtLeast);
        Assert.Equal(11.5, stretch.ShallowestDepthMeters);
        Assert.Equal(1, value.StretchCount);
        Assert.Equal(11, value.NeededDepthMeters);
        Assert.Null(value.ShortfallMeters);
        Assert.Equal(("requested", "in_range", Midnight), (value.TimeBasis, value.TimeStatus, value.Time));
        Assert.InRange(value.BearingDegrees, 89.9, 90.1);
        Assert.Empty(value.WaterLevelReasons);
        Assert.Empty(value.Confidence);
        Assert.Empty(value.Gaps);
        Assert.Empty(value.Dangers);
        Assert.Null(value.Widths);

        var depth = Assert.Single(value.DepthSources);
        Assert.Equal("102A", depth.DatasetId);
        Assert.Equal(["bathymetry"], depth.Kinds);
        Assert.Equal(Lat, depth.VerticalDatum!.Code);
        // One entry for the grid, not one per cell crossed.
        var water = Assert.Single(value.WaterLevelSources);
        Assert.Equal(("104A", "grid"), (water.DatasetId, water.SourceKind));
        Assert.Null(water.Source);
        Assert.Contains(value.Samples, s => s is { State: "navigable", ChartedDepthMeters: 10, WaterLevelMeters: 1.5, DepthMeters: 11.5, Kind: "bathymetry", WaterLevelStatus: "applied" });
    }

    [Fact]
    public async Task It_agrees_with_the_sample_tool_at_its_ends()
    {
        var catalog = Catalog();
        var section = await Ok(Tool(catalog), Request(time: Midnight.AddMinutes(30)));

        var sampled = await TestSampleTool.Create(catalog).InvokeAsync(
            new SampleRequest(SampleQuantity.Depth, Latitude: A.Latitude, Longitude: A.Longitude, Time: Midnight.AddMinutes(30)), TestContext.Current.CancellationToken);

        Assert.True(sampled.TryGetValue(out var output));
        Assert.Equal(output!.Depth!.AvailableDepthMeters, section.Samples[0].DepthMeters);
        Assert.Equal(output.Depth.WaterLevel!.HeightMeters, section.Samples[0].WaterLevelMeters);
    }

    [Fact]
    public async Task A_refused_datum_measures_at_chart_datum_for_the_same_needed_depth()
    {
        var refused = await Ok(Tool(Catalog(waterDatum: Mllw)), Request(needed: 11, time: Midnight));

        Assert.Equal(["datum_mismatch"], refused.WaterLevelReasons);
        Assert.Equal(11, refused.NeededDepthMeters);
        Assert.Equal(0, refused.NavigableWidthMeters);
        Assert.Equal(1, refused.ShortfallMeters);
        Assert.Empty(refused.Stretches);
        Assert.Equal(Mllw, Assert.Single(refused.WaterLevelSources).VerticalDatum!.Code);
        Assert.All(refused.Samples, s =>
        {
            Assert.Equal("datum_mismatch", s.WaterLevelStatus);
            Assert.Null(s.WaterLevelMeters);
            Assert.Equal(s.ChartedDepthMeters, s.DepthMeters);
        });
    }

    [Fact]
    public async Task An_undeclared_datum_is_applied_and_flagged()
    {
        var value = await Ok(Tool(Catalog(waterDatum: null)), Request(time: Midnight));

        Assert.Equal(["datum_unconfirmed"], value.Confidence);
        Assert.True(value.NavigableWidthMeters > 0);
    }

    [Fact]
    public async Task A_time_outside_the_data_is_refused_or_moved_to_the_nearest()
    {
        var tool = Tool(Catalog());
        var late = Midnight.AddHours(8);

        var error = Assert.IsType<TimeOutOfRange>(await Err(tool, Request(time: late)));
        Assert.Equal("time_out_of_range", error.Code);
        Assert.Equal("time", error.Parameter);
        Assert.Equal(late, error.RequestedTime);
        Assert.Equal("104A", error.DatasetId.Value);
        Assert.Equal((Midnight, Midnight.AddHours(2)), (error.ValidFrom, error.ValidTo));
        Assert.Equal(Midnight.AddHours(2), error.NearestStep);
        Assert.Single(error.Candidates);

        var after = await Ok(tool, Request(time: late) with { OutOfRange = TimeOutOfRangePolicy.Nearest });
        Assert.Equal(("after_end", Midnight.AddHours(2)), (after.TimeStatus, after.Time));
        var before = await Ok(tool, Request(time: Midnight.AddHours(-1)) with { OutOfRange = TimeOutOfRangePolicy.Nearest });
        Assert.Equal(("before_start", Midnight), (before.TimeStatus, before.Time));
    }

    [Fact]
    public async Task Without_a_time_it_follows_the_map_then_the_first_step_then_now()
    {
        var mapped = await Ok(Tool(Catalog(), new MapDrawStates(("map-1", Midnight.AddHours(1)), ("map-2", Midnight.AddHours(2)))), Request());
        Assert.Equal(("map", Midnight.AddHours(2)), (mapped.TimeBasis, mapped.Time));
        var named = await Ok(Tool(Catalog(), new MapDrawStates(("map-1", Midnight.AddHours(1)), ("map-2", Midnight.AddHours(2)))), Request() with { Map = "map-1" });
        Assert.Equal(Midnight.AddHours(1), named.Time);

        var headless = await Ok(Tool(Catalog()), Request());
        Assert.Equal(("first_step", Midnight), (headless.TimeBasis, headless.Time));

        var dry = await Ok(Tool(Catalog(water: false)), Request());
        Assert.Equal(("now", Midnight.AddDays(3)), (dry.TimeBasis, dry.Time));
        Assert.Equal(["no_coverage"], dry.WaterLevelReasons);
    }

    [Fact]
    public async Task An_unknown_map_is_refused()
    {
        Assert.Equal("map_not_found", (await Err(Tool(Catalog()), Request() with { Map = "map-2" })).Code);
        Assert.Equal("map_not_found", (await Err(Tool(Catalog(), new MapDrawStates(("map-1", Midnight))), Request() with { Map = "map-9" })).Code);
    }

    [Fact]
    public async Task The_needed_depth_is_given_or_summed_from_the_draft()
    {
        var tool = Tool(Catalog());

        var direct = await Ok(tool, Request(needed: 11, time: Midnight));
        var summed = await Ok(tool, Request(needed: null, time: Midnight) with { DraftMeters = 9.5, SquatMeters = 0.5, RequiredUkcMeters = 1 });
        var draftOnly = await Ok(tool, Request(needed: null, time: Midnight) with { DraftMeters = 9.5 });

        Assert.Equal(11, summed.NeededDepthMeters);
        Assert.Equal(direct.NavigableWidthMeters, summed.NavigableWidthMeters);
        Assert.Equal(9.5, draftOnly.NeededDepthMeters);
    }

    [Fact]
    public async Task Bad_arguments_are_named()
    {
        var tool = Tool(Catalog());
        async Task Refused(string parameter, SampleCrossSectionRequest request) =>
            Assert.Equal(parameter, Assert.IsType<InvalidArgument>(await Err(tool, request)).Parameter);

        await Refused("neededDepthMeters", Request(needed: null));
        await Refused("neededDepthMeters", Request() with { DraftMeters = 9 });
        await Refused("neededDepthMeters", Request(needed: 0));
        await Refused("draftMeters", Request(needed: null) with { DraftMeters = -1 });
        await Refused("squatMeters", Request() with { SquatMeters = 1 });
        await Refused("requiredUkcMeters", Request(needed: null) with { DraftMeters = 9, RequiredUkcMeters = -1 });
        await Refused("a", Request() with { A = new GeoPosition(91, 0) });
        await Refused("b", Request() with { B = new GeoPosition(0, double.NaN) });
        await Refused("b", Request() with { B = A });
        await Refused("maxSamples", Request() with { MaxSamples = 1 });
        await Refused("times", Request() with { Times = TimeQuery.Every(Midnight, Midnight.AddHours(2), TimeSpan.FromSeconds(1)) });
    }

    [Fact]
    public async Task Samples_are_thinned_to_the_shallowest_of_each_run_and_the_widths_are_not()
    {
        var tool = Tool(Catalog());
        var few = await Ok(tool, Request(time: Midnight) with { MaxSamples = 4 });
        var none = await Ok(tool, Request(time: Midnight) with { MaxSamples = 0 });
        var all = await Ok(tool, Request(time: Midnight) with { MaxSamples = CrossSection.MaxSamples });

        Assert.InRange(few.Samples.Count, 2, 4);
        Assert.Equal(0, few.Samples[0].DistanceMeters);
        Assert.Equal(few.LengthMeters, few.Samples[^1].DistanceMeters);
        Assert.Empty(none.Samples);
        Assert.Null(none.ReturnedEveryMeters);
        Assert.Equal(all.SampleCount, all.Samples.Count);
        Assert.Equal(all.SampleSpacingMeters, all.ReturnedEveryMeters);
        Assert.All([few, none], r => Assert.Equal(all.NavigableWidthMeters, r.NavigableWidthMeters));
    }

    [Fact]
    public async Task Thinning_keeps_a_one_sample_shoal()
    {
        // 40 cells of 0,001° (111 m), one of them 2 m deep.
        var catalog = new FakeDatasetCatalog();
        catalog.Add(LoadedDatasetFactory.S102("102A", source: new S102CoverageSource(
            S102Synth.Dataset(spacingLon: 0.001, numCols: 40, depthAt: (_, c) => c == 17 ? 2f : 20f))));

        var value = await Ok(Tool(catalog), Request() with { MaxSamples = 5 });

        Assert.True(value.SampleCount > 5);
        Assert.True(value.ReturnedEveryMeters > value.SampleSpacingMeters);
        Assert.Contains(value.Samples, s => s is { ChartedDepthMeters: 2, State: "too_shallow" });
    }

    [Fact]
    public async Task A_window_adds_the_width_at_each_step()
    {
        // 11,55 m needed: deep enough only from 00:30, on 1,55 m of water.
        var value = await Ok(Tool(Catalog()), Request(needed: 11.55, time: Midnight) with
        {
            Times = TimeQuery.Between(Midnight, Midnight.AddHours(3)),
        });

        Assert.Equal(0, value.NavigableWidthMeters);
        Assert.Equal(1800, value.WidthStepSeconds);
        Assert.Equal(7, value.Widths!.Count);
        Assert.Equal(0, value.Widths[0].NavigableWidthMeters);
        Assert.True(value.Widths[2].NavigableWidthMeters > 0);
        Assert.True(value.Widths[2].HasSurface);
        // Past the last step the width is unknown, not zero.
        Assert.Null(value.Widths[^1].NavigableWidthMeters);
        Assert.False(value.Widths[^1].HasSurface);
    }

    [Fact]
    public async Task A_window_with_no_data_is_refused_and_an_instant_is_the_time()
    {
        var tool = Tool(Catalog());

        var error = Assert.IsType<TimeOutOfRange>(await Err(tool, Request(time: Midnight) with { Times = TimeQuery.Between(Midnight.AddDays(1), Midnight.AddDays(1).AddHours(2)) }));
        Assert.Equal("times", error.Parameter);
        Assert.Null(error.RequestedTime);
        Assert.Equal(Midnight.AddHours(2), error.NearestStep);

        // Steps that fall either side of the data overlap its range.
        var straddling = Assert.IsType<TimeOutOfRange>(await Err(tool, Request(time: Midnight) with { Times = TimeQuery.Every(Midnight.AddHours(-1), Midnight.AddHours(5), TimeSpan.FromHours(6)) }));
        Assert.Equal(Midnight, straddling.NearestStep);

        var instant = await Ok(tool, Request() with { Times = TimeQuery.At(Midnight.AddHours(1)) });
        Assert.Equal(("requested", Midnight.AddHours(1)), (instant.TimeBasis, instant.Time));
        Assert.Null(instant.Widths);
    }

    [Fact]
    public async Task S101_areas_are_low_confidence_and_uncharted_water_is_a_gap()
    {
        var catalog = new FakeDatasetCatalog();
        catalog.Add(LoadedDatasetFactory.S101("101A", S101AreaSynth.Cell(
        [
            S101AreaSynth.DataCoverage(12_000, S101AreaSynth.Box(0, 0, 0.02, 0.03)),
            S101AreaSynth.DepthArea(12, S101AreaSynth.Box(0, 0, 0.02, 0.015)),
        ])));

        var value = await Ok(Tool(catalog), Request());

        Assert.Equal(["charted_depth_from_s101"], value.Confidence);
        Assert.True(value.IsAtLeast);
        var stretch = Assert.Single(value.Stretches);
        Assert.True(stretch.FromDepthAreas);
        Assert.Equal(("line_end", "gap"), (stretch.StartLimit, stretch.EndLimit));
        Assert.Equal("no_charted_depth", Assert.Single(value.Gaps).Reason);
        Assert.Equal(["depth_area"], Assert.Single(value.DepthSources).Kinds);
    }

    [Fact]
    public async Task A_prediction_is_flagged_and_carries_its_caveat()
    {
        var stations = await TideStationCatalogueFile.LoadAsync(Path.Combine(AppContext.BaseDirectory, "TestData", "Tides", "puget-sound.json"), TestContext.Current.CancellationToken);
        var catalog = new FakeDatasetCatalog();
        catalog.Add(LoadedDatasetFactory.S102("102A", source: new S102CoverageSource(new S102Dataset
        {
            HorizontalCRS = 4326,
            VerticalDatum = Mllw,
            Coverages = S102Synth.Dataset(originLat: 47.59, originLon: -122.36, depth: 20).Coverages,
        })));
        var tool = Tool(catalog, options: new RouteCheckSourceOptions { TidePredictions = stations });

        var value = await Ok(tool, new SampleCrossSectionRequest(new GeoPosition(47.605, -122.345), new GeoPosition(47.605, -122.335), 10));

        Assert.Equal("now", value.TimeBasis);
        Assert.Equal(["water_level_predicted"], value.Confidence);
        var source = Assert.Single(value.WaterLevelSources);
        Assert.Equal(("prediction", "9447130"), (source.SourceKind, source.StationId));
        Assert.Equal("Astronomical tide only, not a forecast.", source.Source!.Caveat);
        Assert.Equal(stations.Retrieved, source.Source.CatalogueDate);
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class MapDrawStates(params (string Map, DateTimeOffset Time)[] maps) : EncDotNet.S100.Hosting.IMapCapabilityAccessor<IMapDrawState>
    {
        public IMapDrawState? Current => Get(maps[^1].Map);

        public IReadOnlyList<string> Maps => maps.Select(m => m.Map).ToList();

        public IMapDrawState? Get(string map) =>
            maps.Where(m => m.Map == map).Select(m => (IMapDrawState)new At(m.Time)).FirstOrDefault();

        private sealed class At(DateTimeOffset time) : IMapDrawState
        {
            public DateTimeOffset? Time => time;

            public IReadOnlySet<string>? HiddenFeatures(LoadedDataset dataset) => null;

            public DateTimeOffset? TimeOf(LoadedDataset dataset) => time;
        }
    }
}
