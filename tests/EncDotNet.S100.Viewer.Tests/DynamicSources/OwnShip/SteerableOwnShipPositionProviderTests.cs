using EncDotNet.S100.Quantities;
using EncDotNet.S100.Timing;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.Viewer.Tests.DynamicSources.OwnShip;

public sealed class SteerableOwnShipPositionProviderTests
{
    private static OwnShipPosition Start(
        double cog = 90.0, double sogMs = 1.0,
        double lat = 0.0, double lon = 0.0, double? heading = null)
        => new(Latitude: lat, Longitude: lon,
            CourseOverGround: Angle.FromDegrees(cog), SpeedOverGround: Speed.FromMetresPerSecond(sogMs),
            Timestamp: DateTimeOffset.UnixEpoch, Heading: heading is { } h ? Angle.FromDegrees(h) : null);

    // ---- The operational clock (#2234) ----------------------------------

    private static AdjustableTimeProvider Clock(out FakeTimeProvider real) =>
        new(real = new FakeTimeProvider(DateTimeOffset.UnixEpoch));

    [Fact]
    public void Sails_at_the_clocks_rate()
    {
        var clock = Clock(out var real);
        using var provider = new SteerableOwnShipPositionProvider(Start(sogMs: 1.0), clock);
        clock.SetRate(60);

        for (var second = 0; second < 60; second++)
            real.Advance(TimeSpan.FromSeconds(1));

        // An hour at 1 m/s, as in Tick_DueEast.
        Assert.InRange(provider.Current!.Longitude, 0.032, 0.033);
        Assert.Equal(clock.GetUtcNow(), provider.Current.Timestamp);
    }

    [Fact]
    public void Setting_the_clock_does_not_move_the_vessel()
    {
        var clock = Clock(out var real);
        using var provider = new SteerableOwnShipPositionProvider(Start(sogMs: 10.0), clock);

        clock.SetNow(clock.GetUtcNow().AddDays(180));
        clock.SetNow(clock.GetUtcNow().AddDays(-90));
        Assert.Equal(0, provider.Current!.Longitude);

        // It sails on as usual afterwards, whichever way the clock went.
        real.Advance(TimeSpan.FromSeconds(1));
        Assert.InRange(provider.Current!.Longitude, 0.00008, 0.0001);
    }

    [Fact]
    public void Stands_still_while_the_clock_is_paused()
    {
        var clock = Clock(out var real);
        using var provider = new SteerableOwnShipPositionProvider(Start(sogMs: 10.0), clock);
        clock.Pause();

        real.Advance(TimeSpan.FromMinutes(10));

        Assert.Equal(0, provider.Current!.Longitude);
    }

    // In one step the vessel would finish the turn and then sail the whole minute on the new course.
    [Fact]
    public void Letting_time_pass_at_once_sails_the_same_turn_as_second_by_second()
    {
        OwnShipPosition Sail(Action<AdjustableTimeProvider> pass)
        {
            var clock = Clock(out _);
            clock.Pause();
            using var provider = new SteerableOwnShipPositionProvider(Start(cog: 0, sogMs: 10.0), clock);
            provider.SetCourse(90);
            pass(clock);
            return provider.Current!;
        }

        var steps = Sail(clock =>
        {
            for (var second = 0; second < 60; second++)
                clock.Advance(TimeSpan.FromSeconds(1));
        });
        var atOnce = Sail(clock => clock.Advance(TimeSpan.FromMinutes(1)));

        Assert.True(steps.Latitude > 0.0001);
        Assert.Equal(steps.Latitude, atOnce.Latitude, 1e-9);
        Assert.Equal(steps.Longitude, atOnce.Longitude, 1e-9);
    }

    // ---- Parity with the previous synthetic driver --------------------

    [Fact]
    public void Tick_DueEast_MovesEastButNotNorth()
    {
        using var provider = SteerableOwnShipPositionProvider.CreateManual(
            Start(cog: 90.0, sogMs: 1.0));

        provider.Tick(TimeSpan.FromHours(1));

        var c = provider.Current!;
        Assert.InRange(c.Latitude, -1e-6, 1e-6);
        // 3600 m at the equator ≈ 0.03237° of longitude.
        Assert.InRange(c.Longitude, 0.032, 0.033);
    }

    [Fact]
    public void Tick_DueNorth_MovesNorthButNotEast()
    {
        using var provider = SteerableOwnShipPositionProvider.CreateManual(
            Start(cog: 0.0, sogMs: 1.0));

        provider.Tick(TimeSpan.FromHours(1));

        var c = provider.Current!;
        Assert.InRange(c.Latitude, 0.032, 0.033);
        Assert.InRange(c.Longitude, -1e-6, 1e-6);
    }

    [Fact]
    public void Tick_RaisesUpdatedWithNewFix()
    {
        using var provider = SteerableOwnShipPositionProvider.CreateManual(
            Start(cog: 90.0, sogMs: 1.0));

        var fixes = new List<OwnShipPosition>();
        provider.Updated += (_, p) => fixes.Add(p);

        provider.Tick(TimeSpan.FromSeconds(1));
        provider.Tick(TimeSpan.FromSeconds(1));

        Assert.Equal(2, fixes.Count);
        Assert.True(fixes[1].Longitude > fixes[0].Longitude);
    }

    [Fact]
    public void Tick_PreservesCourseAndSpeed()
    {
        using var provider = SteerableOwnShipPositionProvider.CreateManual(
            Start(cog: 45.0, sogMs: 7.5));

        provider.Tick(TimeSpan.FromMinutes(5));

        var c = provider.Current!;
        Assert.Equal(45.0, c.CourseOverGround?.TotalDegrees);
        Assert.Equal(7.5, c.SpeedOverGround?.TotalMetresPerSecond);
    }

    // ---- Construction tolerates a motion-less seed --------------------

    [Fact]
    public void Constructor_AllowsNullCourseAndSpeed()
    {
        var start = new OwnShipPosition(10, 20, null, null, DateTimeOffset.UnixEpoch);
        using var provider = SteerableOwnShipPositionProvider.CreateManual(start);

        var c = provider.Current!;
        Assert.Equal(0.0, c.CourseOverGround?.TotalDegrees);
        Assert.Equal(0.0, c.SpeedOverGround?.TotalMetresPerSecond);
        Assert.Equal(10, c.Latitude);
        Assert.Equal(20, c.Longitude);
    }

    [Fact]
    public void Tick_WhenStationary_DoesNotMove()
    {
        using var provider = SteerableOwnShipPositionProvider.CreateManual(
            Start(cog: 90.0, sogMs: 0.0));

        provider.Tick(TimeSpan.FromHours(1));

        var c = provider.Current!;
        Assert.Equal(0.0, c.Latitude, 1e-9);
        Assert.Equal(0.0, c.Longitude, 1e-9);
    }

    // ---- Helm: absolute and relative steering -------------------------

    [Fact]
    public void SetState_ReplacesPositionAndKinematics()
    {
        using var provider = SteerableOwnShipPositionProvider.CreateManual(
            Start(cog: 90.0, sogMs: 5.0));

        provider.SetState(latitude: 47.6, longitude: -122.3,
            courseOverGroundDeg: 180.0, speedOverGroundMs: 3.0, headingDeg: 175.0);

        var c = provider.Current!;
        Assert.Equal(47.6, c.Latitude);
        Assert.Equal(-122.3, c.Longitude);
        Assert.Equal(180.0, c.CourseOverGround?.TotalDegrees);
        Assert.Equal(3.0, c.SpeedOverGround?.TotalMetresPerSecond);
        Assert.Equal(175.0, c.Heading?.TotalDegrees);
    }

    [Fact]
    public void SetState_NullComponents_LeaveExistingState()
    {
        using var provider = SteerableOwnShipPositionProvider.CreateManual(
            Start(cog: 90.0, sogMs: 5.0));

        provider.SetState(latitude: 1.0, longitude: 2.0);

        var c = provider.Current!;
        Assert.Equal(1.0, c.Latitude);
        Assert.Equal(2.0, c.Longitude);
        Assert.Equal(90.0, c.CourseOverGround?.TotalDegrees);
        Assert.Equal(5.0, c.SpeedOverGround?.TotalMetresPerSecond);
    }

    [Fact]
    public void SetState_RaisesUpdated()
    {
        using var provider = SteerableOwnShipPositionProvider.CreateManual(
            Start(cog: 90.0, sogMs: 5.0));
        OwnShipPosition? last = null;
        provider.Updated += (_, p) => last = p;

        provider.SetState(latitude: 5.0, longitude: 6.0);

        Assert.NotNull(last);
        Assert.Equal(5.0, last!.Latitude);
    }

    [Fact]
    public void SetCourse_And_NudgeCourse_Normalize()
    {
        using var provider = SteerableOwnShipPositionProvider.CreateManual(
            Start(cog: 10.0, sogMs: 1.0));

        provider.SetCourse(370.0);
        Assert.Equal(10.0, provider.OrderedCourseDeg, 1e-9);

        provider.NudgeCourse(-20.0);
        Assert.Equal(350.0, provider.OrderedCourseDeg, 1e-9);
    }

    [Fact]
    public void SetCourse_TurnsTowardOrderedCourse_AtTheTurnRate()
    {
        using var provider = SteerableOwnShipPositionProvider.CreateManual(
            Start(cog: 0.0, sogMs: 1.0));

        provider.SetCourse(90.0);
        Assert.Equal(0.0, provider.Current!.CourseOverGround!.Value.TotalDegrees, 1e-9);

        provider.Tick(TimeSpan.FromSeconds(10)); // default 3 °/s
        Assert.Equal(30.0, provider.Current!.CourseOverGround!.Value.TotalDegrees, 1e-6);
        Assert.Equal(90.0, provider.OrderedCourseDeg, 1e-9);

        provider.Tick(TimeSpan.FromSeconds(60)); // settles, no overshoot
        Assert.Equal(90.0, provider.Current!.CourseOverGround!.Value.TotalDegrees, 1e-6);
    }

    [Fact]
    public void Turn_TakesTheShorterWay_ThroughNorth()
    {
        using var provider = SteerableOwnShipPositionProvider.CreateManual(
            Start(cog: 350.0, sogMs: 0.0));

        provider.SetCourse(20.0);
        provider.Tick(TimeSpan.FromSeconds(5)); // +15° → 005°

        Assert.Equal(5.0, provider.Current!.CourseOverGround!.Value.TotalDegrees, 1e-6);
    }

    [Fact]
    public void SetSpeed_And_NudgeSpeed_ClampNonNegative()
    {
        using var provider = SteerableOwnShipPositionProvider.CreateManual(
            Start(cog: 90.0, sogMs: 5.0));

        provider.SetSpeed(-3.0);
        Assert.Equal(0.0, provider.OrderedSpeedMs);
        Assert.True(provider.IsHeld);

        provider.NudgeSpeed(2.5);
        Assert.Equal(2.5, provider.OrderedSpeedMs, 9);

        provider.NudgeSpeed(-10.0);
        Assert.Equal(0.0, provider.OrderedSpeedMs);
    }

    [Fact]
    public void Hold_Then_Resume_RestoresSpeed()
    {
        using var provider = SteerableOwnShipPositionProvider.CreateManual(
            Start(cog: 90.0, sogMs: 6.0));

        provider.Hold();
        Assert.Equal(0.0, provider.OrderedSpeedMs);
        provider.Tick(TimeSpan.FromMinutes(1)); // the ship answers: it slows to a stop
        Assert.Equal(0.0, provider.Current!.SpeedOverGround?.TotalMetresPerSecond);

        provider.Resume();
        Assert.Equal(6.0, provider.OrderedSpeedMs, 9);
    }

    [Fact]
    public void Resume_WhenMoving_IsNoOp()
    {
        using var provider = SteerableOwnShipPositionProvider.CreateManual(
            Start(cog: 90.0, sogMs: 6.0));

        provider.Resume();
        Assert.Equal(6.0, provider.Current!.SpeedOverGround?.TotalMetresPerSecond);
    }

    // ---- Helm-state readback (IOwnShipHelmState) ----------------------

    [Fact]
    public void HelmState_ReflectsHoldResume()
    {
        using var provider = SteerableOwnShipPositionProvider.CreateManual(
            Start(cog: 90.0, sogMs: 6.0));

        Assert.False(provider.IsHeld);
        Assert.Equal(6.0, provider.OrderedSpeedMs);

        provider.Hold();
        Assert.True(provider.IsHeld);
        Assert.Equal(0.0, provider.OrderedSpeedMs);
        Assert.Equal(6.0, provider.ResumeSpeedMs); // remembered for Resume

        provider.Resume();
        Assert.False(provider.IsHeld);
        Assert.Equal(6.0, provider.OrderedSpeedMs);
    }

    [Fact]
    public void HelmState_ReflectsCommandedSpeed()
    {
        using var provider = SteerableOwnShipPositionProvider.CreateManual(
            Start(cog: 90.0, sogMs: 6.0));

        provider.SetSpeed(3.5);
        Assert.Equal(3.5, provider.OrderedSpeedMs);
        Assert.False(provider.IsHeld);
    }

    [Fact]
    public void Hold_WhenAlreadyStopped_IsStillHeld()
    {
        using var provider = SteerableOwnShipPositionProvider.CreateManual(
            Start(cog: 90.0, sogMs: 0.0));

        provider.Hold();

        Assert.True(provider.IsHeld);
    }

    [Fact]
    public void OrderingASpeed_EndsTheHold()
    {
        using var provider = SteerableOwnShipPositionProvider.CreateManual(
            Start(cog: 90.0, sogMs: 6.0));
        provider.Hold();

        provider.SetSpeed(2.0);

        Assert.False(provider.IsHeld);
        Assert.Equal(2.0, provider.OrderedSpeedMs, 9);
    }

    [Fact]
    public void CaptureAndRestoreHeld_RoundTrip()
    {
        using var source = SteerableOwnShipPositionProvider.CreateManual(
            Start(cog: 0.0, sogMs: 4.0, lat: 47.6, lon: -122.3));
        source.SetCourse(135.0);
        source.SetTurnRate(1.0);
        var snapshot = source.Capture();

        using var restored = SteerableOwnShipPositionProvider.CreateManual(Start());
        restored.RestoreHeld(snapshot);

        Assert.True(restored.IsHeld);
        Assert.Equal(47.6, restored.Current!.Latitude, 9);
        Assert.Equal(-122.3, restored.Current!.Longitude, 9);
        Assert.Equal(135.0, restored.Current!.CourseOverGround!.Value.TotalDegrees, 9);
        Assert.Equal(0.0, restored.Current!.SpeedOverGround?.TotalMetresPerSecond);
        Assert.Equal(1.0, restored.TurnRateDegPerSec);

        restored.Resume();
        Assert.Equal(4.0, restored.OrderedSpeedMs, 9);
    }

    [Fact]
    public void HelmState_ReflectsTurnRate()
    {
        using var provider = SteerableOwnShipPositionProvider.CreateManual(
            Start(cog: 0.0, sogMs: 0.0));

        Assert.Equal(SteerableOwnShipPositionProvider.DefaultTurnRateDegPerSec, provider.TurnRateDegPerSec);

        provider.SetTurnRate(2.5);
        Assert.Equal(2.5, provider.TurnRateDegPerSec);

        provider.SetTurnRate(-100.0); // sign ignored, clamped
        Assert.Equal(SteerableOwnShipPositionProvider.MaxTurnRateDegPerSec, provider.TurnRateDegPerSec);
    }

    [Fact]
    public void SteerToward_PointsCourseAtTarget()
    {
        using var provider = SteerableOwnShipPositionProvider.CreateManual(
            Start(cog: 0.0, sogMs: 1.0, lat: 0.0, lon: 0.0));

        // A point due east on the equator → bearing 90°.
        provider.SteerToward(latitude: 0.0, longitude: 10.0);
        Assert.Equal(90.0, provider.OrderedCourseDeg, 1e-3);

        // A point due north → bearing 0°.
        provider.SteerToward(latitude: 10.0, longitude: 0.0);
        Assert.Equal(0.0, provider.OrderedCourseDeg, 1e-3);
    }

    // ---- Turn rate ----------------------------------------------------

    [Fact]
    public void SetTurnRate_SetsHowFastTheTurnIs()
    {
        using var provider = SteerableOwnShipPositionProvider.CreateManual(
            Start(cog: 0.0, sogMs: 0.0));

        provider.SetTurnRate(1.0);
        provider.SetCourse(180.0);
        provider.Tick(TimeSpan.FromSeconds(10));

        // 180° away both ways: the starboard turn wins the tie.
        Assert.Equal(10.0, provider.Current!.CourseOverGround!.Value.TotalDegrees, 1e-6);
    }

    // ---- Heading passthrough ------------------------------------------

    [Fact]
    public void Heading_DefaultsToNull_SoSourceMirrorsCourse()
    {
        using var provider = SteerableOwnShipPositionProvider.CreateManual(
            Start(cog: 90.0, sogMs: 1.0, heading: null));

        Assert.Null(provider.Current!.Heading);
    }

    // ---- Lifecycle ----------------------------------------------------

    [Fact]
    public void Tick_AfterDispose_DoesNothing()
    {
        var provider = SteerableOwnShipPositionProvider.CreateManual(
            Start(cog: 90.0, sogMs: 1.0));
        var before = provider.Current!;
        provider.Dispose();

        provider.Tick(TimeSpan.FromHours(1));

        Assert.Equal(before.Longitude, provider.Current!.Longitude);
    }

    [Fact]
    public void Dispose_IsIdempotent()
    {
        var provider = SteerableOwnShipPositionProvider.CreateManual(
            Start(cog: 90.0, sogMs: 1.0));
        provider.Dispose();
        provider.Dispose(); // must not throw
    }

    // ---- Engine orders (own-ship UX design P5a, Q7) ----------------------

    [Fact]
    public void An_engine_order_orders_its_speed_and_the_ship_ramps_to_it()
    {
        using var provider = SteerableOwnShipPositionProvider.CreateManual(Start(cog: 90.0, sogMs: 0.0));

        provider.SetEngineOrder(EngineOrder.Half);

        Assert.Equal(EngineOrder.Half, provider.EngineOrder);
        Assert.Equal(Speed.FromKnots(9.0).TotalMetresPerSecond, provider.OrderedSpeedMs, 9);
        provider.Tick(TimeSpan.FromSeconds(10));
        var sog = provider.Current!.SpeedOverGround!.Value.TotalMetresPerSecond;
        Assert.InRange(sog, 1.0, provider.OrderedSpeedMs - 0.5); // still gathering way
        provider.Tick(TimeSpan.FromMinutes(1));
        Assert.Equal(provider.OrderedSpeedMs, provider.Current!.SpeedOverGround!.Value.TotalMetresPerSecond, 9);
    }

    [Fact]
    public void Stepping_engine_orders_stops_at_the_ends()
    {
        using var provider = SteerableOwnShipPositionProvider.CreateManual(Start(cog: 90.0, sogMs: 0.0));
        provider.Hold();

        provider.StepEngineOrder(1);
        Assert.Equal(EngineOrder.DeadSlow, provider.EngineOrder);
        provider.StepEngineOrder(10);
        Assert.Equal(EngineOrder.Full, provider.EngineOrder);
        provider.StepEngineOrder(-10);
        Assert.Equal(EngineOrder.Stop, provider.EngineOrder);
        Assert.True(provider.IsHeld);
    }

    [Fact]
    public void Trim_adjusts_the_order_and_trimming_to_nothing_stops()
    {
        using var provider = SteerableOwnShipPositionProvider.CreateManual(Start(cog: 90.0, sogMs: 0.0));
        provider.SetEngineOrder(EngineOrder.DeadSlow);

        provider.TrimSpeed(0.5);
        Assert.Equal(0.5, provider.TrimKnots, 9);
        Assert.Equal(Speed.FromKnots(3.5).TotalMetresPerSecond, provider.OrderedSpeedMs, 9);

        provider.TrimSpeed(-4.0);
        Assert.True(provider.IsHeld);
        Assert.Equal(EngineOrder.DeadSlow, provider.ResumeEngineOrder);
    }

    [Fact]
    public void Stop_remembers_the_order_and_resume_returns_to_it()
    {
        using var provider = SteerableOwnShipPositionProvider.CreateManual(Start(cog: 90.0, sogMs: 0.0));
        provider.SetEngineOrder(EngineOrder.Slow);
        provider.TrimSpeed(-0.5);

        provider.SetEngineOrder(EngineOrder.Stop);
        Assert.True(provider.IsHeld);
        Assert.Equal(EngineOrder.Slow, provider.ResumeEngineOrder);

        provider.Resume();
        Assert.Equal(EngineOrder.Slow, provider.EngineOrder);
        Assert.Equal(-0.5, provider.TrimKnots, 9);
    }

    [Fact]
    public void New_order_speeds_apply_to_the_current_order()
    {
        using var provider = SteerableOwnShipPositionProvider.CreateManual(Start(cog: 90.0, sogMs: 0.0));
        provider.SetEngineOrder(EngineOrder.Full);

        provider.SetEngineOrderSpeeds(new EngineOrderSpeeds(2.0, 4.0, 6.0, 8.0));

        Assert.Equal(EngineOrder.Full, provider.EngineOrder);
        Assert.Equal(Speed.FromKnots(8.0).TotalMetresPerSecond, provider.OrderedSpeedMs, 9);
    }

    [Fact]
    public void Rate_of_turn_is_signed_while_turning_and_zero_on_course()
    {
        using var provider = SteerableOwnShipPositionProvider.CreateManual(Start(cog: 90.0, sogMs: 5.0));
        provider.SetTurnRate(3.0);

        provider.SetCourse(60.0);
        Assert.Equal(-180.0, provider.RateOfTurnDegPerMin, 9);
        provider.SetCourse(120.0);
        Assert.Equal(180.0, provider.RateOfTurnDegPerMin, 9);
        provider.SetCourse(90.0);
        Assert.Equal(0.0, provider.RateOfTurnDegPerMin, 9);
    }

    [Fact]
    public void A_held_restore_brings_back_the_engine_order()
    {
        using var source = SteerableOwnShipPositionProvider.CreateManual(Start(cog: 0.0, sogMs: 0.0));
        source.SetEngineOrder(EngineOrder.Half);
        source.TrimSpeed(1.0);
        var snapshot = source.Capture();

        using var restored = SteerableOwnShipPositionProvider.CreateManual(Start());
        restored.RestoreHeld(snapshot);

        Assert.True(restored.IsHeld);
        Assert.Equal(EngineOrder.Half, restored.ResumeEngineOrder);
        restored.Resume();
        Assert.Equal(EngineOrder.Half, restored.EngineOrder);
        Assert.Equal(1.0, restored.TrimKnots, 9);
    }
}
