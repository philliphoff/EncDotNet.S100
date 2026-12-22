using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Navigation.Tests;

/// <summary>A live coverage whose cells are a function of position.</summary>
internal sealed class FakeLive(Func<GeoPosition, DynamicCoverageCellSample?> sampleAt, double cellSize = 2, int? confirmationPings = 3) : IDynamicCoverageSource
{
    public string Id => "sonar.test";

    public DynamicCoverageMetadata Metadata { get; } = new()
    {
        DisplayName = "Test sonar",
        HorizontalCrs = "EPSG:32631",
        CellSize = cellSize,
        TileSize = 64,
        ConfirmationPings = confirmationPings,
    };

    public IReadOnlyList<DynamicCoverageTileKey> ActiveTileKeys => [];

    public BoundingBox? GeographicExtent { get; init; } = new(-1, -1, 1, 1);

    public DynamicCoverageTileSnapshot? GetTileSnapshot(DynamicCoverageTileKey key) => null;

    public DynamicCoverageCellSample? Sample(GeoPosition position) => sampleAt(position);

    public event EventHandler<DynamicCoverageChangedEventArgs>? Changed
    {
        add { }
        remove { }
    }

    /// <summary>A confirmed cell; <paramref name="datum"/> makes it a depth already reduced to that datum.</summary>
    public static DynamicCoverageCellSample Cell(double depth, int? datum = null, TimeSpan? age = null, float confidence = 0.9f, bool confirmed = true) =>
        new(
            (float)depth,
            0.3f,
            confidence,
            Fixture.Departure - (age ?? TimeSpan.Zero),
            confirmed ? 3 : 1,
            datum is null ? DynamicCoverageVerticalReferenceKind.InstantaneousWaterline : DynamicCoverageVerticalReferenceKind.VerticalDatum,
            datum,
            confirmed ? (float)depth : null);
}

internal sealed class FixedTime(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

public sealed class CompositeChartedDepthSourceTests
{
    private static readonly GeoPosition Here = new(0.01, 0.01);

    private static CompositeChartedDepthSource Composite(
        DepthFusionPolicy policy,
        ChartedDepth? charted,
        DynamicCoverageCellSample? live,
        IWaterLevelSource? water,
        bool allowUndeclared = false) =>
        new(
            new FakeDepth((_, _) => charted, gridSpacingMeters: 8),
            new FakeLive(_ => live),
            water,
            new CompositeDepthOptions { Policy = policy, AllowUndeclaredDatum = allowUndeclared },
            new FixedTime(Fixture.Departure));

    // The sonar sees 7 m below a surface 2 m above datum: 5 m on the chart's datum.
    [Theory]
    [InlineData(DepthFusionPolicy.ChartOnly, 8, 8, ChartedDepthKind.Bathymetry)]
    [InlineData(DepthFusionPolicy.ShoalBiased, 8, 5, ChartedDepthKind.LiveSonar)]
    [InlineData(DepthFusionPolicy.ShoalBiased, 4, 4, ChartedDepthKind.Bathymetry)]
    [InlineData(DepthFusionPolicy.LiveSensorPriority, 8, 5, ChartedDepthKind.LiveSonar)]
    [InlineData(DepthFusionPolicy.LiveSensorPriority, 4, 5, ChartedDepthKind.LiveSonar)]
    public void Policy_combines_depths_on_the_chart_datum(DepthFusionPolicy policy, double charted, double expected, ChartedDepthKind kind)
    {
        var depth = Composite(policy, FakeDepth.Bathymetry(charted), FakeLive.Cell(7), FakeWater.Constant(2)).Sample(Here);

        Assert.NotNull(depth);
        Assert.Equal(expected, depth.DepthMeters, 4);
        Assert.Equal(kind, depth.Kind);
        Assert.Equal(Fixture.Lat, depth.VerticalDatum);
    }

    [Fact]
    public void Sample_all_adds_the_live_depth_after_the_charted_ones_unless_chart_only()
    {
        var charted = FakeDepth.Bathymetry(8);

        var fused = Composite(DepthFusionPolicy.ShoalBiased, charted, FakeLive.Cell(7), FakeWater.Constant(2)).SampleAll(Here);
        var chartOnly = Composite(DepthFusionPolicy.ChartOnly, charted, FakeLive.Cell(7), FakeWater.Constant(2)).SampleAll(Here);

        Assert.Equal([ChartedDepthKind.Bathymetry, ChartedDepthKind.LiveSonar], fused.Select(d => d.Kind));
        Assert.Equal(5, fused[1].DepthMeters, 4);
        Assert.Equal([charted], chartOnly);
    }

    [Fact]
    public void Default_policy_is_chart_only() =>
        Assert.Equal(DepthFusionPolicy.ChartOnly, new CompositeDepthOptions().Policy);

    [Fact]
    public void Waterline_depth_without_water_level_is_never_mixed_with_the_chart()
    {
        var charted = FakeDepth.Bathymetry(8);

        Assert.Same(charted, Composite(DepthFusionPolicy.ShoalBiased, charted, FakeLive.Cell(3), water: null).Sample(Here));
        Assert.Same(charted, Composite(DepthFusionPolicy.LiveSensorPriority, charted, FakeLive.Cell(3), FakeWater.Constant(2, Fixture.Mllw)).Sample(Here));
        Assert.Same(charted, Composite(DepthFusionPolicy.ShoalBiased, charted, FakeLive.Cell(3, Fixture.Mllw), FakeWater.Constant(2)).Sample(Here));
    }

    [Fact]
    public void Undeclared_datum_needs_opting_in()
    {
        var charted = FakeDepth.Bathymetry(8, datum: null);

        Assert.Same(charted, Composite(DepthFusionPolicy.ShoalBiased, charted, FakeLive.Cell(7), FakeWater.Constant(2)).Sample(Here));
        Assert.Equal(5, Composite(DepthFusionPolicy.ShoalBiased, charted, FakeLive.Cell(7), FakeWater.Constant(2), allowUndeclared: true).Sample(Here)?.DepthMeters ?? 0, 4);
    }

    [Fact]
    public void Untrusted_observations_are_ignored()
    {
        var charted = FakeDepth.Bathymetry(8);
        DynamicCoverageCellSample[] untrusted =
        [
            FakeLive.Cell(3, confirmed: false),
            FakeLive.Cell(3, confidence: 0.2f),
            FakeLive.Cell(3, age: TimeSpan.FromMinutes(6)),
        ];

        foreach (var cell in untrusted)
        {
            Assert.Same(charted, Composite(DepthFusionPolicy.ShoalBiased, charted, cell, FakeWater.Constant(0)).Sample(Here));
        }
    }

    [Fact]
    public void Live_depth_fills_uncharted_water_on_its_own_datum()
    {
        var depth = Composite(DepthFusionPolicy.ShoalBiased, null, FakeLive.Cell(7), FakeWater.Constant(2)).Sample(Here);

        Assert.Equal(5, depth?.DepthMeters ?? 0, 4);
        Assert.Equal(Fixture.Lat, depth?.VerticalDatum);
    }

    [Fact]
    public void Official_bathymetry_grid_spacing_and_grid_sampling_follow_the_policy()
    {
        var charted = FakeDepth.Bathymetry(8);
        var fused = Composite(DepthFusionPolicy.ShoalBiased, charted, FakeLive.Cell(7), FakeWater.Constant(2));
        var plain = Composite(DepthFusionPolicy.ChartOnly, charted, FakeLive.Cell(7), FakeWater.Constant(2));
        var box = new BoundingBox(0, 0, 0.1, 0.1);

        Assert.Same(charted, fused.SampleBathymetry(Here));
        Assert.Equal(2, fused.FinestGridSpacingMeters(box));
        Assert.Equal(8, plain.FinestGridSpacingMeters(box));
        Assert.Equal(8, fused.FinestGridSpacingMeters(new BoundingBox(50, 50, 51, 51)));
    }

    [Fact]
    public void Clearance_check_marks_live_depth_and_lists_its_source()
    {
        var source = Composite(DepthFusionPolicy.ShoalBiased, FakeDepth.Bathymetry(30), FakeLive.Cell(13), FakeWater.Constant(2));

        var result = Checks.Clearance(source, FakeWater.Constant(2), Fixture.Plan(), Fixture.Settings()).Detail?.Clearance;

        Assert.NotNull(result);
        Assert.True(result.Confidence.HasFlag(ConfidenceReasons.DepthFromLiveSonar));
        Assert.False(result.Confidence.HasFlag(ConfidenceReasons.ChartedDepthFromS101));
        Assert.Equal(["sonar.test"], result.Sources.LiveDepthSources);
        Assert.Empty(result.Sources.FallbackDatasets);
    }
}

public sealed class LookAheadCorridorTests
{
    private static readonly GeoPosition Start = new(50, -1);

    private static LookAheadVessel Vessel(double heading = 0, double knots = 10, double turn = 0) =>
        new(Start, Angle.FromDegrees(heading), Depth.FromMetres(5))
        {
            SpeedOverGround = Speed.FromKnots(knots),
            TurnRateDegreesPerMinute = turn,
            Beam = Length.FromMetres(20),
        };

    private static GeoPosition From(GeoPosition p, double bearing, double metres) => Wgs84Geodesy.GeodesicDestination(p, bearing, metres);

    [Fact]
    public void Straight_corridor_runs_ahead_and_widens()
    {
        var corridor = LookAheadCorridor.Create(Vessel(heading: 60), LookAheadOptions.Default);

        // 10 knots for 3 minutes.
        Assert.Equal(926, corridor.Length.TotalMetres, 0);
        Assert.Null(corridor.TurnRadius);
        Assert.Equal(20, corridor.HalfWidthAt(Length.Zero).TotalMetres, 6);
        Assert.Equal(20 + (500 * Math.Tan(2 * Math.PI / 180)), corridor.HalfWidthAt(Length.FromMetres(500)).TotalMetres, 6);

        Assert.True(corridor.TryLocate(From(Start, 60, 500), out var along, out var across));
        Assert.Equal(500, along.TotalMetres, 1);
        Assert.Equal(0, across.TotalMetres, 1);

        var starboard = From(From(Start, 60, 500), 150, 30);
        Assert.True(corridor.TryLocate(starboard, out _, out across));
        Assert.Equal(30, across.TotalMetres, 0);

        Assert.False(corridor.TryLocate(From(From(Start, 60, 500), 150, 45), out _, out _));
        Assert.False(corridor.TryLocate(From(Start, 240, 10), out _, out _));
        Assert.False(corridor.TryLocate(From(Start, 60, 940), out _, out _));
    }

    [Theory]
    [InlineData(30, 90)]
    [InlineData(-30, 270)]
    public void Turning_corridor_follows_the_arc(double turn, double side)
    {
        var corridor = LookAheadCorridor.Create(Vessel(turn: turn), LookAheadOptions.Default);

        // 5.14 m/s at 0.5 degrees a second; 3 minutes turns 90 degrees.
        var radius = corridor.TurnRadius?.TotalMetres ?? 0;
        Assert.Equal(589.5, radius, 0);

        // 45 degrees round: R sin 45 ahead, R (1 - cos 45) to the side.
        var ahead = radius * Math.Sin(Math.PI / 4);
        var abeam = radius * (1 - Math.Cos(Math.PI / 4));
        var onPath = From(From(Start, 0, ahead), side, abeam);
        Assert.True(corridor.TryLocate(onPath, out var along, out var across));
        Assert.Equal(radius * Math.PI / 4, along.TotalMetres, 0);
        Assert.InRange(across.TotalMetres, -0.5, 0.5);

        // Straight ahead at that distance is outside the turn.
        Assert.False(corridor.TryLocate(From(Start, 0, 500), out _, out _));

        // Outside the turn is port for a starboard turn.
        Assert.True(corridor.TryLocate(From(From(Start, 0, ahead + 10), side, abeam - 10), out _, out across));
        Assert.Equal(Math.Sign(-turn), Math.Sign(across.TotalMetres));
    }

    [Fact]
    public void Stopped_vessel_looks_the_minimum_distance_along_its_heading()
    {
        var vessel = Vessel(heading: 90, knots: 0.1, turn: 60) with { CourseOverGround = Angle.FromDegrees(200), BowOffset = Length.FromMetres(25) };

        var corridor = LookAheadCorridor.Create(vessel, LookAheadOptions.Default);

        Assert.Equal(100, corridor.Length.TotalMetres);
        Assert.Equal(90, corridor.Direction.TotalDegrees, 6);
        Assert.Null(corridor.TurnRadius);
        Assert.Equal(25, Wgs84Geodesy.GeodesicDistanceMetres(Start, corridor.Origin), 3);
    }

    [Fact]
    public void Tight_turn_stops_at_half_a_circle_and_outline_is_closed()
    {
        var corridor = LookAheadCorridor.Create(Vessel(turn: 180), LookAheadOptions.Default);

        Assert.Equal(Math.PI, corridor.Length.TotalMetres / (corridor.TurnRadius?.TotalMetres ?? 1), 6);
        Assert.Equal(corridor.Outline[0], corridor.Outline[^1]);
    }
}

public sealed class LookAheadEvaluatorTests
{
    private static readonly GeoPosition Shoal = new(0.0036, 0);

    private static LookAheadVessel Vessel(double draft = 5, double required = 1) =>
        new(new GeoPosition(0, 0), Angle.Zero, Depth.FromMetres(draft))
        {
            SpeedOverGround = Speed.FromKnots(10),
            Beam = Length.FromMetres(20),
            Squat = Depth.FromMetres(0.5),
            RequiredUkc = Depth.FromMetres(required),
        };

    // Deep water with a shoal of 8 m radius about 400 m ahead.
    private static DynamicCoverageCellSample? Seabed(GeoPosition p, DynamicCoverageCellSample deep, DynamicCoverageCellSample shoal) =>
        Wgs84Geodesy.GeodesicDistanceMetres(p, Shoal) < 8 ? shoal : deep;

    private static LookAheadReport Evaluate(
        Func<GeoPosition, DynamicCoverageCellSample?> live,
        ChartedDepth? charted,
        IWaterLevelSource? water,
        LookAheadVessel? vessel = null,
        LookAheadOptions? options = null,
        int? confirmationPings = 3) =>
        new LookAheadEvaluator(
            new FakeLive(live, cellSize: 4, confirmationPings),
            charted is null ? null : new FakeDepth((_, _) => charted),
            water,
            options ?? LookAheadOptions.Default)
            .Evaluate(vessel ?? Vessel(), Fixture.Departure, TestContext.Current.CancellationToken);

    [Fact]
    public void Uncharted_shoal_is_a_breach_and_a_discrepancy_with_its_figures()
    {
        // Chart 10 m + 2 m of water = 12 m; the sonar sees 12 m, and 6 m on the shoal.
        var report = Evaluate(p => Seabed(p, FakeLive.Cell(12), FakeLive.Cell(6, age: TimeSpan.FromSeconds(4))), FakeDepth.Bathymetry(10), FakeWater.Constant(2));

        Assert.Equal([LookAheadFindingKind.UkcBreach, LookAheadFindingKind.ChartDiscrepancy], report.Findings.Select(f => f.Kind));
        Assert.Equal(0.5, report.MinimumClearance?.TotalMetres ?? 0, 4);
        Assert.True(report.HasLiveData);
        Assert.Equal(1, report.TrustedFraction);
        Assert.Equal(report.TrustedPoints, report.ComparedPoints);

        var finding = report.Findings[1];
        Assert.InRange(Wgs84Geodesy.GeodesicDistanceMetres(finding.Position, Shoal), 0, 8);
        Assert.InRange(finding.Range.TotalMetres, 389, 407);
        Assert.InRange(Math.IEEERemainder(finding.Bearing.TotalDegrees, 360), -1.5, 1.5);
        Assert.InRange(finding.TimeToReach?.TotalSeconds ?? 0, 75, 80);
        Assert.Equal(6, finding.ObservedDepth.TotalMetres, 4);
        Assert.Equal(10, finding.Charted?.DepthMeters);
        Assert.Equal(12, finding.AdjustedChartedDepth?.TotalMetres ?? 0, 4);
        Assert.Equal(-6, finding.Difference?.TotalMetres ?? 0, 4);
        Assert.Equal(0.5, finding.Clearance?.TotalMetres ?? 0, 4);
        Assert.Equal(0.3, finding.Uncertainty?.TotalMetres ?? 0, 4);
        Assert.Equal(TimeSpan.FromSeconds(4), finding.Age);
        Assert.Equal(DatumAgreement.Same, finding.Datum);
        Assert.Equal(WaterLevelStatus.Applied, finding.WaterLevel?.Status);
    }

    // Draught 5 + squat 0.5 + required 1 = 6.5 m needed.
    [Theory]
    [InlineData(6.5, 0)]
    [InlineData(6.49, 1)]
    public void Breach_is_strictly_below_the_required_clearance(double depth, int breaches) =>
        Assert.Equal(breaches > 0, Evaluate(_ => FakeLive.Cell(depth), null, null).Findings.Count > 0);

    [Theory]
    [InlineData(11.0, false)]
    [InlineData(10.9, true)]
    public void Discrepancy_needs_more_than_the_tolerance(double observed, bool reported) =>
        Assert.Equal(
            reported,
            Evaluate(_ => FakeLive.Cell(observed), FakeDepth.DepthArea(10), FakeWater.Constant(2)).Findings.Any(f => f.Kind == LookAheadFindingKind.ChartDiscrepancy));

    [Fact]
    public void Unconfirmed_echo_raises_nothing_and_is_not_counted_as_checked()
    {
        var report = Evaluate(p => Seabed(p, FakeLive.Cell(12), FakeLive.Cell(1, confirmed: false)), FakeDepth.Bathymetry(10), FakeWater.Constant(2));
        Assert.Empty(report.Findings);
        Assert.True(report.TrustedPoints < report.ObservedPoints);

        // A source that doesn't track confirmation falls back on the hits.
        Assert.Empty(Evaluate(_ => FakeLive.Cell(1, confirmed: false), null, null, confirmationPings: null).Findings);
        Assert.NotEmpty(Evaluate(_ => FakeLive.Cell(1), null, null, confirmationPings: null).Findings);
    }

    [Fact]
    public void No_live_data_is_not_a_clear_result()
    {
        var report = Evaluate(_ => null, FakeDepth.Bathymetry(10), FakeWater.Constant(2));

        Assert.Empty(report.Findings);
        Assert.False(report.HasLiveData);
        Assert.Null(report.MinimumClearance);
        Assert.True(report.SampledPoints > 0);
    }

    [Fact]
    public void Chart_is_not_compared_without_a_compatible_water_level()
    {
        foreach (var water in (IWaterLevelSource?[])[null, FakeWater.Constant(2, Fixture.Mllw)])
        {
            var report = Evaluate(_ => FakeLive.Cell(8), FakeDepth.Bathymetry(20), water);
            Assert.Empty(report.Findings);
            Assert.Equal(0, report.ComparedPoints);
            Assert.Equal(report.TrustedPoints, report.ClearancePoints);
        }
    }

    [Fact]
    public void Undeclared_datum_is_compared_and_flagged()
    {
        var report = Evaluate(_ => FakeLive.Cell(8), FakeDepth.Bathymetry(20, datum: null), FakeWater.Constant(2));

        Assert.Equal(DatumAgreement.Unknown, report.Findings[0].Datum);
    }

    [Fact]
    public void Reduced_depth_is_compared_on_the_datum_and_needs_water_for_clearance()
    {
        // 5 m on the datum + 2 m of water = 7 m: enough for 6.5 m, but 5 m shoaler than charted.
        var withWater = Evaluate(_ => FakeLive.Cell(5, Fixture.Lat), FakeDepth.Bathymetry(10), FakeWater.Constant(2));
        Assert.All(withWater.Findings, f => Assert.Equal(LookAheadFindingKind.ChartDiscrepancy, f.Kind));
        Assert.Equal(-5, withWater.Findings[0].Difference?.TotalMetres ?? 0, 4);
        Assert.Equal(1.5, withWater.MinimumClearance?.TotalMetres ?? 0, 4);

        var without = Evaluate(_ => FakeLive.Cell(5, Fixture.Lat), FakeDepth.Bathymetry(10), null);
        Assert.Equal(0, without.ClearancePoints);
        Assert.Null(without.MinimumClearance);
        Assert.NotEmpty(without.Findings);

        Assert.Equal(0, Evaluate(_ => FakeLive.Cell(5, Fixture.Mllw), FakeDepth.Bathymetry(10), null).ComparedPoints);
    }

    [Fact]
    public void Reading_a_place_agrees_with_the_look_ahead()
    {
        var evaluator = new LookAheadEvaluator(
            new FakeLive(p => Seabed(p, FakeLive.Cell(12), FakeLive.Cell(6, age: TimeSpan.FromSeconds(4))), cellSize: 4),
            new FakeDepth((_, _) => FakeDepth.Bathymetry(10)),
            FakeWater.Constant(2),
            LookAheadOptions.Default);
        var finding = evaluator.Evaluate(Vessel(), Fixture.Departure, TestContext.Current.CancellationToken).Findings[1];

        var reading = evaluator.ReadAt(finding.Position, Fixture.Departure);

        Assert.NotNull(reading);
        Assert.Equal(finding.ObservedDepth, reading.TrustedDepth);
        Assert.Equal(finding.Difference, reading.Difference);
        Assert.Equal(finding.AdjustedChartedDepth, reading.AdjustedChartedDepth);
        Assert.Equal(finding.Charted, reading.Charted);
        Assert.Equal(DatumAgreement.Same, reading.Datum);
        Assert.Equal(TimeSpan.FromSeconds(4), reading.Age);
        Assert.Equal(12, reading.ReferenceDepth?.TotalMetres ?? 0, 4);
    }

    [Fact]
    public void Reading_keeps_what_it_cannot_compare()
    {
        LiveDepthReading? Read(DynamicCoverageCellSample? live, ChartedDepth? charted, IWaterLevelSource? water) =>
            new LookAheadEvaluator(new FakeLive(_ => live), new FakeDepth((_, _) => charted), water, LookAheadOptions.Default)
                .ReadAt(Shoal, Fixture.Departure);

        Assert.Null(Read(null, FakeDepth.Bathymetry(20), null));

        var unconfirmed = Read(FakeLive.Cell(8, confirmed: false), FakeDepth.Bathymetry(20), FakeWater.Constant(2));
        Assert.NotNull(unconfirmed);
        Assert.Null(unconfirmed.TrustedDepth);
        Assert.Null(unconfirmed.Difference);
        Assert.Equal(LiveDepthComparison.NotConfirmed, unconfirmed.Comparison);
        Assert.Equal(LiveDepthComparison.NoChartedDepth, Read(FakeLive.Cell(8), null, FakeWater.Constant(2))?.Comparison);
        Assert.Equal(LiveDepthComparison.Compared, Read(FakeLive.Cell(8), FakeDepth.Bathymetry(20), FakeWater.Constant(2))?.Comparison);
        Assert.Equal(LiveDepthComparison.DatumMismatch, Read(FakeLive.Cell(8), FakeDepth.Bathymetry(20), FakeWater.Constant(2, Fixture.Mllw))?.Comparison);

        var noWater = Read(FakeLive.Cell(8), FakeDepth.Bathymetry(20), null);
        Assert.Equal(20, noWater?.Charted?.DepthMeters);
        Assert.Null(noWater?.ReferenceDepth);
        Assert.Null(noWater?.Difference);
        Assert.Equal(LiveDepthComparison.NoWaterLevel, noWater?.Comparison);

        var sounding = Read(FakeLive.Cell(8), new ChartedDepth(20, ChartedDepthKind.Sounding, VerticalDatum: Fixture.Lat), FakeWater.Constant(2));
        Assert.NotNull(sounding?.Charted);
        Assert.Null(sounding.Difference);
        Assert.Equal(LiveDepthComparison.ChartedSounding, sounding.Comparison);

        // Already on the chart's datum: no water level needed.
        Assert.Equal(-12, Read(FakeLive.Cell(8, Fixture.Lat), FakeDepth.Bathymetry(20), null)?.Difference?.TotalMetres ?? 0, 4);
    }

    [Fact]
    public void Nearby_sounding_is_not_contradicted()
    {
        var sounding = new ChartedDepth(20, ChartedDepthKind.Sounding, VerticalDatum: Fixture.Lat);

        Assert.Equal(0, Evaluate(_ => FakeLive.Cell(8), sounding, FakeWater.Constant(2)).ComparedPoints);
    }

    [Fact]
    public void Findings_merge_nearby_places_and_are_capped()
    {
        var report = Evaluate(_ => FakeLive.Cell(3), null, null, options: new LookAheadOptions { MaximumFindings = 4 });

        Assert.Equal(4, report.Findings.Count);
        for (var i = 1; i < report.Findings.Count; i++)
        {
            Assert.True(Wgs84Geodesy.GeodesicDistanceMetres(report.Findings[i - 1].Position, report.Findings[i].Position) > 50);
        }
    }

    [Fact]
    public void Charted_depth_is_read_once_per_place_between_evaluations()
    {
        var charted = new FakeDepth((_, _) => FakeDepth.Bathymetry(10));
        var evaluator = new LookAheadEvaluator(new FakeLive(_ => FakeLive.Cell(12), cellSize: 4), charted, FakeWater.Constant(2), LookAheadOptions.Default);
        var first = evaluator.Evaluate(Vessel(), Fixture.Departure, TestContext.Current.CancellationToken);
        Assert.Equal(first.TrustedPoints, charted.Calls);

        evaluator.Evaluate(Vessel(), Fixture.Departure.AddSeconds(1), TestContext.Current.CancellationToken);
        Assert.Equal(first.TrustedPoints, charted.Calls);

        // 5 m further on, only the new edge is read.
        evaluator.Evaluate(Vessel() with { Position = new GeoPosition(0.000045, 0) }, Fixture.Departure.AddSeconds(2), TestContext.Current.CancellationToken);
        Assert.InRange(charted.Calls - first.TrustedPoints, 1, first.TrustedPoints / 10);
    }

    [Fact]
    public void Sampling_is_coarsened_and_said_so_beyond_the_maximum()
    {
        var report = Evaluate(_ => FakeLive.Cell(12), null, null, options: new LookAheadOptions { MaximumSamples = 500 });

        Assert.True(report.IsSpacingLimited);
        Assert.InRange(report.SampledPoints, 300, 700);
    }
}
