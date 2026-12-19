using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Navigation.Tests;

/// <summary>The speed-based squat estimate (#1185) and where the checks apply it.</summary>
public class SquatEstimateTests
{
    private static PassageLeg Leg(double? speed, SquatEstimate? estimate, double squat = 0.3, double draft = 10, double required = 1) => new()
    {
        Points = [Fixture.Start, Fixture.End],
        Speed = speed is { } knots ? Speed.FromKnots(knots) : null,
        Draft = Depth.FromMetres(draft),
        Squat = Depth.FromMetres(squat),
        SquatEstimate = estimate,
        RequiredUkc = Depth.FromMetres(required),
    };

    [Theory]
    // Barrass open water: Cb × V² / 100.
    [InlineData(0.8, 10, 0.8)]
    [InlineData(0.6, 12, 0.864)]
    [InlineData(0.85, 0, 0)]
    public void Open_water_is_cb_times_speed_squared_over_one_hundred(double cb, double knots, double metres)
    {
        var squat = new SquatEstimate(cb).At(Speed.FromKnots(knots));

        Assert.Equal(metres, squat.TotalMetres, 6);
    }

    [Fact]
    public void A_confined_channel_doubles_the_estimate()
    {
        var open = new SquatEstimate(0.8, SquatWaterway.OpenWater).At(Speed.FromKnots(8));
        var confined = new SquatEstimate(0.8, SquatWaterway.Confined).At(Speed.FromKnots(8));

        Assert.Equal(0.512, open.TotalMetres, 6);
        Assert.Equal(2 * open.TotalMetres, confined.TotalMetres, 6);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-0.5)]
    [InlineData(1.01)]
    [InlineData(double.NaN)]
    public void A_block_coefficient_outside_zero_to_one_is_refused(double cb) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new SquatEstimate(cb));

    [Fact]
    public void Without_an_estimate_the_fixed_allowance_is_used()
    {
        var applied = Leg(speed: 10, estimate: null).AppliedSquat;

        Assert.Equal(SquatSource.Fixed, applied.Source);
        Assert.Equal(0.3, applied.Value.TotalMetres, 6);
        Assert.Null(applied.Speed);
        Assert.Null(applied.Estimate);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0.0)]
    public void A_leg_without_a_speed_falls_back_to_the_fixed_allowance(double? speed)
    {
        var applied = Leg(speed, new SquatEstimate(0.8)).AppliedSquat;

        Assert.Equal(SquatSource.Fixed, applied.Source);
        Assert.Equal(0.3, applied.Value.TotalMetres, 6);
    }

    [Fact]
    public void With_an_estimate_and_a_speed_the_estimate_replaces_the_allowance()
    {
        var estimate = new SquatEstimate(0.8);
        var applied = Leg(speed: 10, estimate).AppliedSquat;

        Assert.Equal(SquatSource.Estimated, applied.Source);
        Assert.Equal(0.8, applied.Value.TotalMetres, 6);
        Assert.Equal(10, applied.Speed?.TotalKnots ?? 0, 6);
        Assert.Same(estimate, applied.Estimate);
    }

    [Fact]
    public void The_chart_check_keel_uses_the_estimated_squat()
    {
        // 10 m draft + 0,8 m estimated squat + 1 m UKC.
        Assert.Equal(11.8, Leg(speed: 10, new SquatEstimate(0.8)).KeelMetres ?? 0, 6);
        Assert.Equal(11.3, Leg(speed: null, new SquatEstimate(0.8)).KeelMetres ?? 0, 6);
    }

    [Fact]
    public void The_clearance_check_applies_and_reports_the_estimated_squat()
    {
        var plan = new PassagePlan([Leg(speed: 10, new SquatEstimate(0.8, SquatWaterway.Confined))], Fixture.Departure);
        var result = Checks.Clearance(new FakeDepth((_, _) => FakeDepth.Bathymetry(15)), FakeWater.Constant(1), plan, Fixture.Settings()).Detail!.Clearance;

        Assert.NotEmpty(result.Samples);
        Assert.All(result.Samples, s =>
        {
            Assert.Equal(SquatSource.Estimated, s.SquatSource);
            Assert.Equal(1.6, s.SquatMeters, 6);
            Assert.Equal(15 + 1 - 10 - 1.6, s.ClearanceMeters ?? 0, 6);
        });
    }

    [Fact]
    public void The_clearance_check_reports_a_fixed_squat_by_default()
    {
        var plan = new PassagePlan([Fixture.Leg(squat: 0.5)], Fixture.Departure);
        var result = Checks.Clearance(new FakeDepth((_, _) => FakeDepth.Bathymetry(15)), FakeWater.Constant(1), plan, Fixture.Settings()).Detail!.Clearance;

        Assert.All(result.Samples, s =>
        {
            Assert.Equal(SquatSource.Fixed, s.SquatSource);
            Assert.Equal(0.5, s.SquatMeters, 6);
        });
    }

    [Fact]
    public void Adding_an_estimate_changes_a_leg_for_the_caches()
    {
        var check = new ClearanceCheck();
        var depth = new FakeDepth((_, _) => FakeDepth.Bathymetry(15));
        var water = FakeWater.Constant(1);
        var first = Checks.Run(check, new PassagePlan([Leg(speed: 10, null)], Fixture.Departure), Fixture.Settings(), new RouteCheckSources { Depth = depth, WaterLevel = water }).Detail!.Clearance;
        var second = Checks.Run(check, new PassagePlan([Leg(speed: 10, new SquatEstimate(0.8))], Fixture.Departure), Fixture.Settings(), new RouteCheckSources { Depth = depth, WaterLevel = water }).Detail!.Clearance;

        Assert.Equal(0.3, first.Samples[0].SquatMeters, 6);
        Assert.Equal(0.8, second.Samples[0].SquatMeters, 6);
    }

    [Fact]
    public void The_look_ahead_estimates_squat_from_speed_over_ground()
    {
        var vessel = new LookAheadVessel(new GeoPosition(0, 0), Angle.Zero, Depth.FromMetres(5))
        {
            SpeedOverGround = Speed.FromKnots(10),
            Squat = Depth.FromMetres(0.2),
            SquatEstimate = new SquatEstimate(0.7),
        };

        Assert.Equal(SquatSource.Estimated, vessel.AppliedSquat.Source);
        Assert.Equal(0.7, vessel.AppliedSquat.Value.TotalMetres, 6);
        Assert.Equal(SquatSource.Fixed, (vessel with { SpeedOverGround = null }).AppliedSquat.Source);
    }
}
