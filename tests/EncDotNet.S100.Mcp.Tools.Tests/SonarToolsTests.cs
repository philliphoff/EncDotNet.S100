using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Datasets.S102;
using EncDotNet.S100.Datasets.S104;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Mcp.Tools.Sonar;
using EncDotNet.S100.Mcp.Tools.Tests.Fakes;
using EncDotNet.S100.Navigation;

namespace EncDotNet.S100.Mcp.Tools.Tests;

/// <summary>
/// The live sonar tools (#2140) over synthetic S-102 and S-104 grids: charted
/// 10 m, with water levels of 1,5 / 1,6 / 1,7 m at 00:00 / 01:00 / 02:00 on
/// 1 January 2024, and a shoal 200 m ahead that the chart doesn't show.
/// </summary>
public class SonarToolsTests
{
    private const int Lat = 23;
    private const int Mllw = 12;
    private static readonly DateTimeOffset Now = new(2024, 1, 1, 0, 30, 10, TimeSpan.Zero);
    private static readonly DateTimeOffset Seen = Now.AddSeconds(-10);
    private static readonly GeoPosition Vessel = new(0.01, 0.01);
    private static readonly GeoPosition Shoal = Wgs84Geodesy.GeodesicDestination(Vessel, 0, 200);

    private static FakeDatasetCatalog Catalog(int? waterDatum = Lat)
    {
        var catalog = new FakeDatasetCatalog();
        catalog.Add(LoadedDatasetFactory.S102("102A", source: new S102CoverageSource(new S102Dataset
        {
            HorizontalCRS = 4326,
            VerticalDatum = Lat,
            Coverages = S102Synth.Dataset(depth: 10).Coverages,
        })));
        catalog.Add(LoadedDatasetFactory.S104("104A", source: new S104CoverageSource(new S104Dataset
        {
            HorizontalCRS = 4326,
            DataCodingFormat = 2,
            VerticalDatum = waterDatum,
            Coverages = S104Synth.Dataset().Coverages,
        })));
        return catalog;
    }

    private static DynamicCoverageCellSample? Seabed(GeoPosition p) =>
        FakeLiveSonar.Cell(Wgs84Geodesy.GeodesicDistanceMetres(p, Shoal) < 10 ? 6 : 11.5, Seen);

    private static FakeLiveSonar Sonar(FakeDatasetCatalog catalog, Func<GeoPosition, DynamicCoverageCellSample?>? cells = null) =>
        new(cells ?? Seabed, new RouteCheckSourceCache(new ProjNetCrsTransformFactory()).Get(catalog.Datasets), Vessel, Now);

    private static SampleSonarDepthResult Sample(ILiveSonar sonar, GeoPosition at)
    {
        var result = new SampleSonarDepthTool(sonar).Invoke(at);
        Assert.True(result.TryGetValue(out var value), result.TryGetError(out var e) ? e.Message : "");
        return value!;
    }

    private static ListSonarFindingsResult Findings(ILiveSonar sonar)
    {
        Assert.True(new ListSonarFindingsTool(sonar).Invoke().TryGetValue(out var value));
        return value!;
    }

    private static GetSonarStatusResult Status(ILiveSonar sonar)
    {
        Assert.True(new GetSonarStatusTool(sonar).Invoke().TryGetValue(out var value));
        return value!;
    }

    [Fact]
    public async Task A_sonar_depth_agrees_with_the_sample_tool_at_its_water_level_time()
    {
        var catalog = Catalog();

        var sonar = Sample(Sonar(catalog), Shoal);
        var sampled = await TestSampleTool.Create(catalog).InvokeAsync(
            new SampleRequest(SampleQuantity.Depth, Latitude: Shoal.Latitude, Longitude: Shoal.Longitude, Time: sonar.WaterLevelTime),
            TestContext.Current.CancellationToken);

        Assert.True(sampled.TryGetValue(out var output));
        var depth = output!.Depth!;
        Assert.Equal(Seen, sonar.WaterLevelTime);
        Assert.Equal(11.55, sonar.AdjustedChartedDepthMeters);
        Assert.Equal(depth.AvailableDepthMeters, sonar.AdjustedChartedDepthMeters);
        Assert.Equal(depth.Depth, sonar.Charted);
        Assert.Equal(depth.WaterLevel, sonar.WaterLevel);

        Assert.Equal((6, "waterline", 0.3, true), (sonar.ObservedDepthMeters, sonar.VerticalReference, sonar.UncertaintyMeters, sonar.Confirmed));
        Assert.Equal((10, Seen, 3), (sonar.AgeSeconds, sonar.ObservedAt, sonar.Soundings));
        Assert.Equal(("compared", -5.55, "same"), (sonar.Comparison, sonar.DifferenceMeters, sonar.Datum));
        Assert.Equal("simulator", sonar.Source);
    }

    [Fact]
    public async Task A_depth_already_on_the_datum_is_compared_there_and_uses_the_present_water_level()
    {
        var catalog = Catalog();

        var sonar = Sample(Sonar(catalog, _ => FakeLiveSonar.Cell(9, Seen, Lat)), Shoal);
        var sampled = await TestSampleTool.Create(catalog).InvokeAsync(
            new SampleRequest(SampleQuantity.Depth, Latitude: Shoal.Latitude, Longitude: Shoal.Longitude, Time: sonar.WaterLevelTime),
            TestContext.Current.CancellationToken);

        Assert.True(sampled.TryGetValue(out var output));
        Assert.Equal(Now, sonar.WaterLevelTime);
        Assert.Equal(output!.Depth!.AvailableDepthMeters, sonar.AdjustedChartedDepthMeters);
        Assert.Equal(("vertical_datum", Lat), (sonar.VerticalReference, sonar.VerticalDatum?.Code));
        Assert.Equal(-1, sonar.DifferenceMeters);
    }

    [Fact]
    public void An_unconfirmed_depth_is_given_but_not_compared()
    {
        var sonar = Sample(Sonar(Catalog(), _ => FakeLiveSonar.Cell(4, Seen, confirmed: false)), Shoal);

        Assert.Equal((4, false, "not_confirmed"), (sonar.ObservedDepthMeters, sonar.Confirmed, sonar.Comparison));
        Assert.Null(sonar.DifferenceMeters);
        Assert.Equal(10, sonar.Charted?.DepthMeters);
    }

    [Fact]
    public void What_stops_a_comparison_is_named()
    {
        var mismatch = Sample(Sonar(Catalog(waterDatum: Mllw)), Shoal);
        Assert.Equal(("datum_mismatch", "different"), (mismatch.Comparison, mismatch.Datum));
        Assert.Null(mismatch.DifferenceMeters);
        Assert.Null(mismatch.AdjustedChartedDepthMeters);

        var uncharted = Sample(Sonar(new FakeDatasetCatalog()), Shoal);
        Assert.Equal("no_charted_depth", uncharted.Comparison);
        Assert.Null(uncharted.Charted);
        Assert.Null(uncharted.WaterLevel);

        var flagged = Sample(Sonar(Catalog(waterDatum: null)), Shoal);
        Assert.Equal(("compared", "unknown"), (flagged.Comparison, flagged.Datum));
    }

    [Fact]
    public void Sampling_fails_where_nothing_was_seen_and_when_off()
    {
        ToolError Error(ILiveSonar sonar, GeoPosition? at)
        {
            Assert.True(new SampleSonarDepthTool(sonar).Invoke(at).TryGetError(out var error));
            return error!;
        }

        var nothing = Assert.IsType<NoSonarDepth>(Error(Sonar(Catalog(), _ => null), Shoal));
        Assert.Equal(Shoal.Latitude, nothing.Latitude);

        var off = Sonar(Catalog());
        off.Status = LiveSonarStatus.Off;
        Assert.IsType<SonarOff>(Error(off, Shoal));

        Assert.IsType<InvalidArgument>(Error(off, null));
        Assert.IsType<InvalidArgument>(Error(off, new GeoPosition(91, 0)));
        Assert.IsType<InvalidArgument>(Error(off, new GeoPosition(0, double.NaN)));
    }

    [Fact]
    public void Findings_are_the_look_ahead_evaluators()
    {
        var sonar = Sonar(Catalog());

        var listed = Findings(sonar);

        Assert.Equal(["ukc_breach", "chart_discrepancy"], listed.Findings.Select(f => f.Kind));
        Assert.Equal(sonar.Report.Findings.Count, listed.Findings.Count);
        Assert.Equal((true, "simulator", Now), (listed.Checked, listed.Source, listed.CheckedAt));
        Assert.Equal((5, 2, 1), (listed.DraughtMeters, listed.RequiredUkcMeters, listed.MinimumClearanceMeters));
        Assert.Equal(1, listed.Corridor?.ConfirmedFraction);
        Assert.Equal(sonar.Report.Corridor.Length.TotalMetres, listed.Corridor?.LengthMeters ?? 0, 3);
        foreach (var (expected, actual) in sonar.Report.Findings.Zip(listed.Findings))
        {
            Assert.Equal((expected.Position.Latitude, expected.Position.Longitude), (actual.Position.Latitude, actual.Position.Longitude));
            Assert.Equal(expected.Range.TotalMetres, actual.RangeMeters, 3);
            Assert.Equal(expected.Clearance?.TotalMetres ?? 0, actual.ClearanceMeters ?? 0, 3);
            Assert.Equal(expected.Difference?.TotalMetres ?? 0, actual.DifferenceMeters ?? 0, 3);

            // The same place sampled gives the same figures.
            var sample = Sample(sonar, expected.Position);
            Assert.Equal(sample.ObservedDepthMeters, actual.ObservedDepthMeters);
            Assert.Equal(sample.AdjustedChartedDepthMeters, actual.AdjustedChartedDepthMeters);
            Assert.Equal(sample.DifferenceMeters, actual.DifferenceMeters);
            Assert.Equal(sample.Charted, actual.Charted);
        }
    }

    [Fact]
    public void No_findings_is_not_an_all_clear()
    {
        var unconfirmed = Findings(Sonar(Catalog(), _ => FakeLiveSonar.Cell(4, Seen, confirmed: false)));
        Assert.Empty(unconfirmed.Findings);
        Assert.False(unconfirmed.Checked);
        Assert.Equal(0, unconfirmed.Corridor?.ConfirmedFraction);

        var waiting = Sonar(Catalog());
        waiting.Status = LiveSonarStatus.WaitingForPings;
        var listed = Findings(waiting);
        Assert.Equal(("waiting_for_pings", false), (listed.Status, listed.Checked));
        Assert.Null(listed.Corridor);
        Assert.Null(listed.CheckedAt);
    }

    [Fact]
    public void Status_describes_the_swath_and_its_reference()
    {
        var sonar = Sonar(Catalog());
        sonar.WaterLevel = new WaterLevelAtPoint(WaterLevelStatus.NoCoverage);

        var status = Status(sonar);

        Assert.Equal(("running", true, "simulator"), (status.Status, status.Active, status.Source));
        Assert.Equal((Now, Now), (status.Time, status.LastPingAt));
        Assert.Equal((4, "EPSG:3857"), (status.CellSize, status.HorizontalCrs));
        // Web Mercator stretches by two at 60° north.
        Assert.InRange(status.CellSizeOnGroundMeters ?? 0, 1.98, 2.02);
        Assert.Equal(59, status.Bounds?.SouthLatitude);
        Assert.Equal("waterline", status.VerticalReference);
        Assert.Equal("no_coverage", status.WaterLevel?.Status);

        Assert.Equal(
            [
                new SonarInputDto("simulator", "Simulator", "simulator", "receiving", null, Now),
                new SonarInputDto("bow", "Bow sonar", "live", "failed", "Port in use", null),
            ],
            status.Inputs);

        sonar.Status = LiveSonarStatus.Off;
        var off = Status(sonar);
        Assert.Equal(("off", false), (off.Status, off.Active));
        Assert.Null(off.CellSize);
        Assert.Null(off.VerticalReference);
    }

    [Fact]
    public void A_recording_says_so_and_gives_the_water_level_time_it_was_recorded_at()
    {
        var sonar = Sonar(Catalog());
        sonar.SourceKind = LiveSonarSourceKind.Replayed;
        sonar.RecordingTimeOffset = TimeSpan.FromDays(3);

        var sample = Sample(sonar, Shoal);

        Assert.Equal(("recording", "recording", "recording"), (Status(sonar).Source, Findings(sonar).Source, sample.Source));
        Assert.Equal((Seen, Seen.AddDays(-3)), (sample.ObservedAt, sample.WaterLevelTime));
    }
}
