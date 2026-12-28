using EncDotNet.S100.Core;
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Datasets.S104;
using EncDotNet.S100.Mcp.Tools.Tests.Fakes;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Mcp.Tools.Tests;

/// <summary>
/// The catalog adapters behind the passage check: S-102 with S-101 fallback,
/// and S-104 grids and stations, on synthetic datasets.
/// </summary>
public class CatalogRouteCheckSourcesTests
{
    private const int Lat = 23;
    private const int Mllw = 12;

    private static RouteCheckSources Sources(params LoadedDataset[] datasets) =>
        CatalogRouteCheckSources.FromDatasets(datasets, new ProjNetCrsTransformFactory());

    private static LoadedDataset S102(string id, float depth = 12.5f, double spacing = 0.01, int n = 4, Func<int, int, float>? depthAt = null, int? datum = Lat)
    {
        var dataset = S102Synth.Dataset(spacingLat: spacing, spacingLon: spacing, numRows: n, numCols: n, depth: depth, depthAt: depthAt);
        dataset = new Datasets.S102.S102Dataset { HorizontalCRS = 4326, VerticalDatum = datum, Coverages = dataset.Coverages };
        return LoadedDatasetFactory.S102(id, LoadedDatasetFactory.Box(0, 0, spacing * n, spacing * n), S102Synth.Source(dataset));
    }

    private static LoadedDataset S101(params S101AreaSynth.AreaFeature[] areas) =>
        LoadedDatasetFactory.S101("101AREAS", S101AreaSynth.Cell(areas), LoadedDatasetFactory.Box(-0.1, -0.1, 0.2, 0.2));

    [Fact]
    public void S102_supplies_depth_uncertainty_datum_and_cell()
    {
        var sources = Sources(S102("102A", depthAt: (r, c) => 10 + r + c / 10f));

        // Grid points are cell centres: (0.01, 0.02) is cell 1,2's centre, and
        // a point 0.004° from it is still in it.
        var depth = Assert.IsType<ChartedDepth>(sources.Depth!.Sample(new GeoPosition(0.014, 0.016)));

        Assert.Equal(ChartedDepthKind.Bathymetry, depth.Kind);
        Assert.Equal(11.2, depth.DepthMeters, 4);
        Assert.Equal(0.25, depth.UncertaintyMeters!.Value, 4);
        Assert.Equal(Lat, depth.VerticalDatum);
        Assert.Equal("102A", depth.DatasetId);
        Assert.Equal("1,2", depth.Reference);
        Assert.False(depth.IsLowConfidence);
        Assert.Null(sources.Depth!.Sample(new GeoPosition(0.5, 0.5)));
    }

    [Fact]
    public void Sample_all_lists_s102_then_the_s101_areas_under_it()
    {
        var box = S101AreaSynth.Box(-0.1, -0.1, 0.2, 0.2);
        var sources = Sources(
            S102("102A", depth: 12.5f),
            S101(S101AreaSynth.DepthArea(10, box), S101AreaSynth.DredgedArea(11, box)));

        var depths = sources.Depth!.SampleAll(new GeoPosition(0.014, 0.016));

        Assert.Equal(
            [ChartedDepthKind.Bathymetry, ChartedDepthKind.DredgedArea, ChartedDepthKind.DepthArea],
            depths.Select(d => d.Kind));
        Assert.Equal(12.5, depths[0].DepthMeters, 4);
        Assert.Equal(sources.Depth!.Sample(new GeoPosition(0.014, 0.016)), depths[0]);
        Assert.Equal([11d, 10d], depths.Skip(1).Select(d => d.DepthMeters));
    }

    [Fact]
    public void The_cache_builds_the_sources_once_per_snapshot()
    {
        var cache = new RouteCheckSourceCache(new ProjNetCrsTransformFactory());
        IReadOnlyList<LoadedDataset> first = [S102("102A")];
        IReadOnlyList<LoadedDataset> second = [S102("102A")];

        var a = cache.Get(first);

        Assert.Same(a, cache.Get(first));
        Assert.NotSame(a, cache.Get(second));
    }

    [Fact]
    public void Concurrent_reads_give_the_same_answers_as_one_at_a_time()
    {
        // S-102 over the west, the S-101 fallback (built lazily on first
        // read) everywhere else, read from many threads at once.
        RouteCheckSources Build() => Sources(
            S102("102A", spacing: 0.001, n: 20, depthAt: (r, c) => 10 + r + c / 10f),
            S101(
                S101AreaSynth.DepthArea(9, S101AreaSynth.Box(0, 0, 0.1, 0.1)),
                S101AreaSynth.SoundingDatum(Lat, S101AreaSynth.Box(-0.1, -0.1, 0.2, 0.2))));
        var points = Enumerable.Range(0, 4_000).Select(i => new GeoPosition((i % 63) * 0.0015, (i / 63) * 0.0015)).ToArray();
        var sequential = Build();
        var expected = points.Select(p => sequential.Depth!.Sample(p)).ToArray();
        var sources = Build();

        var actual = new ChartedDepth?[points.Length];
        Parallel.For(0, points.Length, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i => actual[i] = sources.Depth!.Sample(points[i]));

        Assert.Equal(expected, actual);
        Assert.Contains(actual, d => d?.Kind == ChartedDepthKind.Bathymetry);
        Assert.Contains(actual, d => d?.Kind == ChartedDepthKind.DepthArea);
    }

    [Fact]
    public void The_finest_overlapping_grid_sets_the_spacing_and_wins()
    {
        var sources = Sources(S102("coarse", depth: 20, spacing: 0.01), S102("fine", depth: 15, spacing: 0.001, n: 20));

        var spacing = sources.Depth!.FinestGridSpacingMeters(new BoundingBox(0, 0, 0.01, 0.01));

        // 0,001° of longitude at the equator is about 111 m.
        Assert.InRange(spacing!.Value, 110, 112);
        Assert.Equal("fine", sources.Depth!.Sample(new GeoPosition(0.005, 0.005))!.DatasetId);
        Assert.Equal("coarse", sources.Depth!.Sample(new GeoPosition(0.03, 0.03))!.DatasetId);
        Assert.Null(sources.Depth!.FinestGridSpacingMeters(new BoundingBox(1, 1, 2, 2)));
    }

    [Fact]
    public void S102_nodata_falls_through_to_the_s101_depth_area()
    {
        var sources = Sources(
            S102("102A", depthAt: (r, c) => r == 0 && c == 0 ? Datasets.S102.S102CoverageSource.FillValue : 20),
            S101(S101AreaSynth.DepthArea(5, S101AreaSynth.Box(-0.05, -0.05, 0.05, 0.05))));

        var masked = sources.Depth!.Sample(new GeoPosition(0.002, 0.002))!;
        Assert.Equal(ChartedDepthKind.DepthArea, masked.Kind);
        Assert.Equal(5, masked.DepthMeters);
        Assert.True(masked.IsLowConfidence);

        Assert.Equal(ChartedDepthKind.Bathymetry, sources.Depth!.Sample(new GeoPosition(0.008, 0.008))!.Kind);
    }

    [Fact]
    public void S101_fallback_prefers_dredged_areas_takes_the_shoalest_and_honours_holes()
    {
        var sources = Sources(S101(
            S101AreaSynth.DepthArea(10, S101AreaSynth.Box(0, 0, 0.1, 0.1), hole: S101AreaSynth.Box(0.04, 0.04, 0.06, 0.06)),
            S101AreaSynth.DepthArea(7, S101AreaSynth.Box(0, 0, 0.03, 0.03)),
            S101AreaSynth.DredgedArea(12, S101AreaSynth.Box(0.07, 0.07, 0.09, 0.09)),
            S101AreaSynth.SoundingDatum(Mllw, S101AreaSynth.Box(-0.1, -0.1, 0.2, 0.2))));

        var overlap = sources.Depth!.Sample(new GeoPosition(0.01, 0.01))!;
        Assert.Equal(7, overlap.DepthMeters);
        Assert.Equal(ChartedDepthKind.DepthArea, overlap.Kind);
        Assert.Equal(Mllw, overlap.VerticalDatum);

        var dredged = sources.Depth!.Sample(new GeoPosition(0.08, 0.08))!;
        Assert.Equal(ChartedDepthKind.DredgedArea, dredged.Kind);
        Assert.Equal(12, dredged.DepthMeters);

        // The chart check's S-102-only read doesn't fall back to S-101.
        Assert.Null(sources.Depth!.SampleBathymetry(new GeoPosition(0.08, 0.08)));

        Assert.Null(sources.Depth!.Sample(new GeoPosition(0.05, 0.05)));
    }

    // Two overlapping cells as at Calshot Spit (#938): a harbour-band cell
    // charts DRVAL1 0 m over 0…0,05°, a coastal-band cell −10 m everywhere.
    private static LoadedDataset Banded(string id, int minimumDisplayScale, (double Lat, double Lon)[] coverage, params S101AreaSynth.AreaFeature[] areas) =>
        LoadedDatasetFactory.S101(
            id,
            S101AreaSynth.Cell([S101AreaSynth.DataCoverage(minimumDisplayScale, coverage), .. areas]),
            LoadedDatasetFactory.Box(-0.1, -0.1, 0.2, 0.2));

    private static LoadedDataset Coastal(int datum = Mllw) =>
        Banded("coastal", 90_000, S101AreaSynth.Box(-0.1, -0.1, 0.2, 0.2),
            S101AreaSynth.DepthArea(-10, S101AreaSynth.Box(-0.1, -0.1, 0.2, 0.2)),
            S101AreaSynth.SoundingDatum(datum, S101AreaSynth.Box(-0.1, -0.1, 0.2, 0.2)));

    [Fact]
    public void Overlapping_s101_cells_take_the_finest_cell_over_a_shoaler_coarser_one()
    {
        var sources = Sources(
            Coastal(),
            Banded("harbour", 22_000, S101AreaSynth.Box(0, 0, 0.05, 0.05),
                S101AreaSynth.DepthArea(0, S101AreaSynth.Box(0, 0, 0.05, 0.05)),
                S101AreaSynth.SoundingDatum(Lat, S101AreaSynth.Box(0, 0, 0.05, 0.05))));

        var inHarbour = sources.Depth!.Sample(new GeoPosition(0.01, 0.01))!;
        Assert.Equal(0, inHarbour.DepthMeters);
        Assert.Equal("harbour", inHarbour.DatasetId);
        Assert.Equal(Lat, inHarbour.VerticalDatum);

        // Inside the harbour cell's bounds but outside its data coverage.
        var outside = sources.Depth!.Sample(new GeoPosition(0.08, 0.08))!;
        Assert.Equal(-10, outside.DepthMeters);
        Assert.Equal("coastal", outside.DatasetId);
        Assert.Equal(Mllw, outside.VerticalDatum);
    }

    [Fact]
    public void Overlapping_s101_cells_of_the_same_band_take_the_shoalest()
    {
        var sources = Sources(
            Banded("deeper", 22_000, S101AreaSynth.Box(-0.1, -0.1, 0.2, 0.2), S101AreaSynth.DepthArea(5, S101AreaSynth.Box(-0.1, -0.1, 0.2, 0.2))),
            Banded("shoaler", 22_000, S101AreaSynth.Box(0, 0, 0.05, 0.05), S101AreaSynth.DepthArea(3, S101AreaSynth.Box(0, 0, 0.05, 0.05))));

        var depth = sources.Depth!.Sample(new GeoPosition(0.01, 0.01))!;
        Assert.Equal(3, depth.DepthMeters);
        Assert.Equal("shoaler", depth.DatasetId);
    }

    [Fact]
    public void The_finest_cell_s_sounding_beats_a_coarser_cell_s_depth_area()
    {
        var harbour = LoadedDatasetFactory.S101(
            "harbour",
            S101AreaSynth.Cell([S101AreaSynth.DataCoverage(22_000, S101AreaSynth.Box(0, 0, 0.05, 0.05))], [(0.01, 0.01, 4.2)]),
            LoadedDatasetFactory.Box(-0.1, -0.1, 0.2, 0.2));
        var sources = Sources(Coastal(), harbour);

        var depth = sources.Depth!.Sample(new GeoPosition(0.0101, 0.01))!;
        Assert.Equal(ChartedDepthKind.Sounding, depth.Kind);
        Assert.Equal(4.2, depth.DepthMeters, 6);
        Assert.Equal("harbour", depth.DatasetId);
    }

    [Fact]
    public void The_passage_result_names_the_finer_cell_as_its_charted_depth_source()
    {
        var sources = Sources(
            Coastal(),
            Banded("harbour", 22_000, S101AreaSynth.Box(0, 0, 0.05, 0.05),
                S101AreaSynth.DepthArea(8, S101AreaSynth.Box(0, 0, 0.05, 0.05)),
                S101AreaSynth.SoundingDatum(Mllw, S101AreaSynth.Box(0, 0, 0.05, 0.05))));
        var leg = new PassageLeg
        {
            Points = [new GeoPosition(0.01, 0.01), new GeoPosition(0.01, 0.04)],
            Draft = Depth.FromMetres(5),
            Speed = Speed.FromKnots(6),
            RequiredUkc = Depth.FromMetres(1),
        };
        var departure = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var plan = new PassagePlan([leg], departure);

        var result = new ClearanceCheck().Run(new RouteCheckContext(plan, new RouteCheckSettings { At = departure }, sources), TestContext.Current.CancellationToken).Detail!.Clearance;

        Assert.Equal(["harbour"], result.Sources.FallbackDatasets);
        Assert.All(result.Samples, s => Assert.Equal(8, s.Depth!.DepthMeters));
    }

    [Theory]
    [InlineData("S-57")]
    [InlineData("S-401")]
    [InlineData("S-101")]
    public void A_charted_depth_carries_its_cell_s_own_product(string spec)
    {
        var area = Banded("area", 22_000, S101AreaSynth.Box(0, 0, 0.05, 0.05), S101AreaSynth.DepthArea(3, S101AreaSynth.Box(0, 0, 0.05, 0.05)));
        var sounding = LoadedDatasetFactory.S101("sounding", S101AreaSynth.Cell([], [(0.0, 0.0, 6.4)]), LoadedDatasetFactory.Box(-0.1, -0.1, 0.1, 0.1));

        var fromArea = Sources(area with { Spec = new SpecRef(spec, default) }).Depth!.Sample(new GeoPosition(0.01, 0.01))!;
        var fromSounding = Sources(sounding with { Spec = new SpecRef(spec, default) }).Depth!.Sample(new GeoPosition(0.0001, 0))!;

        Assert.Equal((ChartedDepthKind.DepthArea, spec), (fromArea.Kind, fromArea.Product));
        Assert.Equal((ChartedDepthKind.Sounding, spec), (fromSounding.Kind, fromSounding.Product));
    }

    [Fact]
    public void A_nearby_sounding_is_the_last_resort()
    {
        var cell = S101AreaSynth.Cell([], [(0.0, 0.0, 6.4), (0.0, 0.01, 3.0)]);
        var sources = Sources(LoadedDatasetFactory.S101("101S", cell, LoadedDatasetFactory.Box(-0.1, -0.1, 0.1, 0.1)));

        // About 111 m from the first sounding.
        var near = sources.Depth!.Sample(new GeoPosition(0.001, 0.0))!;
        Assert.Equal(ChartedDepthKind.Sounding, near.Kind);
        Assert.Equal(6.4, near.DepthMeters, 6);
        Assert.InRange(near.SoundingDistanceMeters!.Value, 105, 115);

        // More than 250 m from both.
        Assert.Null(sources.Depth!.Sample(new GeoPosition(0.005, 0.005)));
    }

    [Fact]
    public void S104_grids_interpolate_in_time_and_report_the_cell_and_step()
    {
        // S104Synth heights are 1,5 / 1,6 / 1,7 m at 00:00 / 01:00 / 02:00.
        var sources = Sources(LoadedDatasetFactory.S104("104G"));

        var series = Assert.Single(sources.WaterLevel!.Locate(new GeoPosition(0.011, 0.019)));
        Assert.Equal(WaterLevelSourceKind.Grid, series.Source.Kind);
        Assert.Equal("1,2", series.Source.GridCell);
        Assert.Equal(new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc), series.Start);
        Assert.Equal(new DateTime(2024, 1, 1, 2, 0, 0, DateTimeKind.Utc), series.End);

        var reading = series.ValueAt(new DateTime(2024, 1, 1, 0, 40, 0, DateTimeKind.Utc))!.Value;
        Assert.Equal(1.5 + 0.1 * 40 / 60, reading.HeightMeters, 4);
        Assert.Equal(new DateTime(2024, 1, 1, 1, 0, 0, DateTimeKind.Utc), reading.StepTime);

        Assert.Empty(sources.WaterLevel!.Locate(new GeoPosition(1, 1)));
    }

    [Fact]
    public void S104_fill_values_are_no_data()
    {
        var dataset = S104Synth.Dataset(height: S104CoverageSource.FillValue);
        // S104Synth adds 0,1 m per step; force every step to the fill value.
        foreach (var coverage in dataset.Coverages)
        {
            for (var i = 0; i < coverage.Values.Length; i++)
            {
                coverage.Values[i] = new WaterLevelValue(S104CoverageSource.FillValue, 0);
            }
        }

        var series = Assert.Single(Sources(LoadedDatasetFactory.S104("104G", source: S104Synth.Source(dataset))).WaterLevel!.Locate(new GeoPosition(0.01, 0.01)));

        Assert.Null(series.ValueAt(new DateTime(2024, 1, 1, 1, 0, 0, DateTimeKind.Utc)));
    }

    [Fact]
    public void Stations_apply_within_range_after_grids_nearest_first()
    {
        // StationSeries puts STN_001 at (47,0, −122,0) and STN_002 at (47,1, −122,1).
        var stations = LoadedDatasetFactory.S104Stations("104S", S104Synth.StationSeries());
        var sources = Sources(stations);

        var near = Assert.Single(sources.WaterLevel!.Locate(new GeoPosition(47.01, -122.0)));
        Assert.Equal(WaterLevelSourceKind.Station, near.Source.Kind);
        Assert.Equal("STN_001", near.Source.StationId);
        Assert.InRange(near.Source.DistanceMeters!.Value, 1100, 1125);

        // Interpolates between hourly samples: 1,0 m at 00:00, 1,1 m at 01:00.
        Assert.Equal(1.05, near.ValueAt(new DateTime(2024, 1, 1, 0, 30, 0, DateTimeKind.Utc))!.Value.HeightMeters, 4);

        Assert.Empty(sources.WaterLevel!.Locate(new GeoPosition(48, -122.0)));
    }

    [Fact]
    public void S104_uncertainty_is_the_nearest_step_or_the_larger_bracketing_one()
    {
        // 0,2 m at 00:00, 0,4 m at 01:00, fill (none) at 02:00.
        var dataset = S104Synth.Dataset(uncertaintyAtStep: t => t switch { 0 => 0.2f, 1 => 0.4f, _ => -1f });
        var series = Assert.Single(Sources(LoadedDatasetFactory.S104("104G", source: S104Synth.Source(dataset))).WaterLevel!.Locate(new GeoPosition(0.01, 0.01)));

        Assert.Equal(0.2, series.ValueAt(new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc))!.Value.UncertaintyMeters!.Value, 6);
        Assert.Equal(0.4, series.ValueAt(new DateTime(2024, 1, 1, 0, 20, 0, DateTimeKind.Utc))!.Value.UncertaintyMeters!.Value, 6);
        Assert.Equal(0.4, series.ValueAt(new DateTime(2024, 1, 1, 1, 30, 0, DateTimeKind.Utc))!.Value.UncertaintyMeters!.Value, 6);
        Assert.Null(series.ValueAt(new DateTime(2024, 1, 1, 2, 0, 0, DateTimeKind.Utc))!.Value.UncertaintyMeters);
    }

    [Fact]
    public void S104_without_uncertainty_reports_none()
    {
        var series = Assert.Single(Sources(LoadedDatasetFactory.S104("104G")).WaterLevel!.Locate(new GeoPosition(0.01, 0.01)));

        Assert.Null(series.ValueAt(new DateTime(2024, 1, 1, 0, 30, 0, DateTimeKind.Utc))!.Value.UncertaintyMeters);
    }

    [Fact]
    public void S104_series_list_their_steps_within_a_period()
    {
        var series = Assert.Single(Sources(LoadedDatasetFactory.S104("104G")).WaterLevel!.Locate(new GeoPosition(0.01, 0.01)));

        var steps = series.StepsWithin(new DateTime(2024, 1, 1, 0, 30, 0, DateTimeKind.Utc), new DateTime(2024, 1, 1, 2, 0, 0, DateTimeKind.Utc));

        Assert.Equal([new DateTime(2024, 1, 1, 1, 0, 0, DateTimeKind.Utc), new DateTime(2024, 1, 1, 2, 0, 0, DateTimeKind.Utc)], steps);
    }

    [Fact]
    public void S104_source_lists_its_datasets_and_footprint()
    {
        var water = Sources(LoadedDatasetFactory.S104("104G"), LoadedDatasetFactory.S104Stations("104S", S104Synth.StationSeries())).WaterLevel!;

        Assert.Equal(["104G", "104S"], water.Datasets.Select(d => d.DatasetId));
        Assert.Equal(3, water.Footprint.Count); // the grid and two station discs
        Assert.Contains(water.Footprint, a => a.Contains(0.015, 0.015));
        Assert.Contains(water.Footprint, a => a.Contains(47.05, -122.0));
        Assert.DoesNotContain(water.Footprint, a => a.Contains(1, 1));
    }

    [Fact]
    public void S104_grids_reach_half_a_cell_past_the_outer_nodes()
    {
        // S104Synth: 4 × 4 nodes at 0–0,03° every 0,01°, so the cells run from
        // −0,005° to 0,035° (S-104 Ed 2.0.0 §7.9.1, #1849).
        var water = Sources(LoadedDatasetFactory.S104("104G")).WaterLevel!;

        Assert.Equal("0,3", Assert.Single(water.Locate(new GeoPosition(-0.004, 0.034))).Source.GridCell);
        Assert.Equal("3,0", Assert.Single(water.Locate(new GeoPosition(0.034, -0.004))).Source.GridCell);
        Assert.Empty(water.Locate(new GeoPosition(-0.006, 0.01)));
        Assert.Empty(water.Locate(new GeoPosition(0.01, 0.036)));

        var footprint = Assert.Single(water.Footprint);
        Assert.True(footprint.Contains(-0.004, 0.034));
        Assert.True(footprint.Contains(0.034, -0.004));
        Assert.False(footprint.Contains(-0.006, 0.01));
        Assert.False(footprint.Contains(0.01, 0.036));
    }

    [Fact]
    public void Snapshot_over_the_catalog_matches_the_series()
    {
        var water = Sources(LoadedDatasetFactory.S104("104G")).WaterLevel!;
        var time = new DateTime(2024, 1, 1, 0, 40, 0, DateTimeKind.Utc);

        var sample = new WaterLevelSnapshot(water, time).Sample(new GeoPosition(0.011, 0.019))!.Value;

        Assert.Equal(1.5 + 0.1 * 40 / 60, sample.HeightMeters, 4);
        Assert.Equal("104G", sample.Source.DatasetId);
    }
}
