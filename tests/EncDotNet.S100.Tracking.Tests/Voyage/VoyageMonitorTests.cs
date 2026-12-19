using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Tracking.Voyage;

namespace EncDotNet.S100.Tracking.Tests.Voyage;

public sealed class VoyageMonitorTests
{
    private static readonly DateTimeOffset T0 = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly GeoPosition Origin = new(47.60, -122.40);
    private static readonly VesselKey DefaultVessel = VesselKey.ForMmsi(366123456);
    private static readonly TargetId DefaultTargetId = TargetId.ForMmsi(366123456);

    [Fact]
    public void Full_progression_moves_from_before_start_across_multiple_legs_to_arrived()
    {
        var wp1 = At(Origin, 0, 5);
        var wp2 = At(wp1, 90, 5);
        var assignment = new VoyageAssignment(
            DefaultVessel,
            "VOY-001",
            [
                VoyageLeg.FromEncounterLeg(Leg(Origin, wp1), name: "WP1", plannedSpeed: Speed.FromKnots(10)),
                VoyageLeg.FromEncounterLeg(Leg(wp1, wp2), name: "WP2", plannedSpeed: Speed.FromKnots(10)),
            ],
            routeName: "Puget Sound Transit",
            departure: T0);

        var monitor = new VoyageMonitor();

        // 0.3 NM south of departure waypoint (before leg 0 start) -> BeforeStart.
        var before = monitor.Evaluate(assignment, Snapshot(At(Origin, 180, 0.3), cog: 0, knots: 10, at: T0), T0);
        Assert.Equal(VoyageStatus.BeforeStart, before.Status);
        Assert.Equal(0, before.NearestLegIndex);
        Assert.Equal(1, before.NextWaypointIndex);
        Assert.Equal(0.0, before.ProgressFraction, 4);
        Assert.Equal("Puget Sound Transit", before.RouteName);
        Assert.InRange(before.TotalRouteDistance.TotalNauticalMiles, 9.99, 10.01);

        // Midpoint of leg 0 -> OnTrack, 25% progress, 7.5 NM to go.
        var t1 = T0 + TimeSpan.FromMinutes(15);
        var leg0Mid = monitor.Evaluate(assignment, Snapshot(At(Origin, 0, 2.5), cog: 0, knots: 10, at: t1), t1);
        Assert.Equal(VoyageStatus.OnTrack, leg0Mid.Status);
        Assert.Equal(0, leg0Mid.NearestLegIndex);
        Assert.Equal(1, leg0Mid.NextWaypointIndex);
        Assert.InRange(leg0Mid.CrossTrack.TotalNauticalMiles, -0.01, 0.01);
        Assert.Equal(VoyageThresholds.Default.DefaultCrossTrackLimit, leg0Mid.ActiveCrossTrackLimit);
        Assert.InRange(leg0Mid.DistanceToGo.TotalNauticalMiles, 7.45, 7.55);
        Assert.InRange(leg0Mid.ProgressFraction, 0.24, 0.26);

        // Midpoint of leg 1 -> OnTrack, 75% progress, 2.5 NM to go.
        var t2 = T0 + TimeSpan.FromMinutes(45);
        var leg1Mid = monitor.Evaluate(assignment, Snapshot(At(wp1, 90, 2.5), cog: 90, knots: 10, at: t2), t2);
        Assert.Equal(VoyageStatus.OnTrack, leg1Mid.Status);
        Assert.Equal(1, leg1Mid.NearestLegIndex);
        Assert.Equal(2, leg1Mid.NextWaypointIndex);
        Assert.InRange(leg1Mid.DistanceToGo.TotalNauticalMiles, 2.45, 2.55);
        Assert.InRange(leg1Mid.ProgressFraction, 0.74, 0.76);

        // Within ArrivalRadius (0.5 NM) of final waypoint -> Arrived.
        var t3 = T0 + TimeSpan.FromMinutes(58);
        var arrived = monitor.Evaluate(assignment, Snapshot(At(wp1, 90, 4.7), cog: 90, knots: 6, at: t3), t3);
        Assert.Equal(VoyageStatus.Arrived, arrived.Status);
        Assert.Equal(1, arrived.NearestLegIndex);
        Assert.Equal(2, arrived.NextWaypointIndex);
        Assert.Equal(Length.Zero, arrived.DistanceToGo);
        Assert.Equal(1.0, arrived.ProgressFraction);
        Assert.Equal(t3, arrived.EstimatedArrival);
    }

    [Fact]
    public void Passing_end_of_final_leg_while_previously_on_final_leg_reports_arrived()
    {
        var end = At(Origin, 0, 5);
        var assignment = new VoyageAssignment(
            DefaultVessel,
            "VOY-OVERSHOOT",
            [VoyageLeg.FromEncounterLeg(Leg(Origin, end))]);

        var monitor = new VoyageMonitor();

        // Enter leg 0 first.
        var onLeg = monitor.Evaluate(assignment, Snapshot(At(Origin, 0, 3.0), cog: 0, knots: 10, at: T0), T0);
        Assert.Equal(VoyageStatus.OnTrack, onLeg.Status);

        // Pass 0.7 NM beyond final waypoint (outside ArrivalRadius of 0.5 NM, aligned on track).
        var t1 = T0 + TimeSpan.FromMinutes(15);
        var pastEnd = monitor.Evaluate(assignment, Snapshot(At(end, 0, 0.7), cog: 0, knots: 10, at: t1), t1);
        Assert.Equal(VoyageStatus.Arrived, pastEnd.Status);
        Assert.Equal(Length.Zero, pastEnd.DistanceToGo);
        Assert.Equal(1.0, pastEnd.ProgressFraction);
        Assert.Equal(1, pastEnd.NextWaypointIndex);
    }

    [Fact]
    public void Off_track_requires_dwell_reports_signed_cross_track_and_clears_with_hysteresis()
    {
        var end = At(Origin, 0, 10);
        var mid = At(Origin, 0, 5);
        var encounterLeg = Leg(Origin, end) with
        {
            PortLimit = Length.FromNauticalMiles(0.20),
            StarboardLimit = Length.FromNauticalMiles(0.40),
        };
        var assignment = new VoyageAssignment(
            DefaultVessel,
            "VOY-XTD",
            [VoyageLeg.FromEncounterLeg(encounterLeg)]);

        var monitor = new VoyageMonitor();

        // Establish on-track state.
        var initial = monitor.Evaluate(assignment, Snapshot(mid, cog: 0, knots: 10, at: T0), T0);
        Assert.Equal(VoyageStatus.OnTrack, initial.Status);

        // Brief starboard excursion (0.50 NM > 0.40 NM) lasting < 30 s stays OnTrack.
        var starboardExcursion = At(mid, 90, 0.50);
        var t1 = T0 + TimeSpan.FromSeconds(10);
        var brief1 = monitor.Evaluate(assignment, Snapshot(starboardExcursion, cog: 0, knots: 10, at: t1), t1);
        Assert.Equal(VoyageStatus.OnTrack, brief1.Status);
        Assert.InRange(brief1.CrossTrack.TotalNauticalMiles, 0.48, 0.52);
        Assert.Equal(Length.FromNauticalMiles(0.40), brief1.ActiveCrossTrackLimit);

        var t2 = T0 + TimeSpan.FromSeconds(25);
        var brief2 = monitor.Evaluate(assignment, Snapshot(starboardExcursion, cog: 0, knots: 10, at: t2), t2);
        Assert.Equal(VoyageStatus.OnTrack, brief2.Status);

        // Return inside corridor resets the dwell timer.
        var t3 = T0 + TimeSpan.FromSeconds(30);
        var recovered = monitor.Evaluate(assignment, Snapshot(At(mid, 90, 0.10), cog: 0, knots: 10, at: t3), t3);
        Assert.Equal(VoyageStatus.OnTrack, recovered.Status);

        // Sustained starboard excursion for full 30 s transitions to OffTrack.
        var t4 = T0 + TimeSpan.FromSeconds(40);
        Assert.Equal(
            VoyageStatus.OnTrack,
            monitor.Evaluate(assignment, Snapshot(starboardExcursion, cog: 0, knots: 10, at: t4), t4).Status);

        var t5 = T0 + TimeSpan.FromSeconds(69);
        Assert.Equal(
            VoyageStatus.OnTrack,
            monitor.Evaluate(assignment, Snapshot(starboardExcursion, cog: 0, knots: 10, at: t5), t5).Status);

        var t6 = T0 + TimeSpan.FromSeconds(70);
        var offStarboard = monitor.Evaluate(assignment, Snapshot(starboardExcursion, cog: 0, knots: 10, at: t6), t6);
        Assert.Equal(VoyageStatus.OffTrack, offStarboard.Status);
        Assert.InRange(offStarboard.CrossTrack.TotalNauticalMiles, 0.48, 0.52);
        Assert.Equal(Length.FromNauticalMiles(0.40), offStarboard.ActiveCrossTrackLimit);

        // Inside 0.40 NM limit (0.37 NM) but outside 85% clear band (0.34 NM) stays OffTrack indefinitely.
        var deadbandPos = At(mid, 90, 0.37);
        var t7 = T0 + TimeSpan.FromSeconds(80);
        Assert.Equal(
            VoyageStatus.OffTrack,
            monitor.Evaluate(assignment, Snapshot(deadbandPos, cog: 0, knots: 10, at: t7), t7).Status);

        var t8 = T0 + TimeSpan.FromSeconds(120);
        Assert.Equal(
            VoyageStatus.OffTrack,
            monitor.Evaluate(assignment, Snapshot(deadbandPos, cog: 0, knots: 10, at: t8), t8).Status);

        // Inside 85% clear band (0.30 NM <= 0.34 NM) must hold for OffTrackClearDwell (20 s).
        var clearPos = At(mid, 90, 0.30);
        var t9 = T0 + TimeSpan.FromSeconds(130);
        Assert.Equal(
            VoyageStatus.OffTrack,
            monitor.Evaluate(assignment, Snapshot(clearPos, cog: 0, knots: 10, at: t9), t9).Status);

        var t10 = T0 + TimeSpan.FromSeconds(149);
        Assert.Equal(
            VoyageStatus.OffTrack,
            monitor.Evaluate(assignment, Snapshot(clearPos, cog: 0, knots: 10, at: t10), t10).Status);

        var t11 = T0 + TimeSpan.FromSeconds(150);
        var cleared = monitor.Evaluate(assignment, Snapshot(clearPos, cog: 0, knots: 10, at: t11), t11);
        Assert.Equal(VoyageStatus.OnTrack, cleared.Status);

        // Port excursion beyond asymmetric PortLimit (0.20 NM) yields negative CrossTrack and uses PortLimit.
        var portExcursion = At(mid, 270, 0.25);
        var t12 = T0 + TimeSpan.FromSeconds(160);
        monitor.Evaluate(assignment, Snapshot(portExcursion, cog: 0, knots: 10, at: t12), t12);
        var t13 = T0 + TimeSpan.FromSeconds(190);
        var offPort = monitor.Evaluate(assignment, Snapshot(portExcursion, cog: 0, knots: 10, at: t13), t13);
        Assert.Equal(VoyageStatus.OffTrack, offPort.Status);
        Assert.InRange(offPort.CrossTrack.TotalNauticalMiles, -0.27, -0.23);
        Assert.Equal(Length.FromNauticalMiles(0.20), offPort.ActiveCrossTrackLimit);
    }

    [Fact]
    public void Diverted_triggers_on_sustained_large_cross_track_and_clears_when_rejoining()
    {
        var end = At(Origin, 0, 10);
        var mid = At(Origin, 0, 5);
        var assignment = new VoyageAssignment(
            DefaultVessel,
            "VOY-DIV-XTD",
            [VoyageLeg.FromEncounterLeg(Leg(Origin, end))]);

        var monitor = new VoyageMonitor();
        monitor.Evaluate(assignment, Snapshot(mid, cog: 0, knots: 10, at: T0), T0);

        // 2.5 NM starboard exceeds default DiversionCrossTrack (2.0 NM).
        var farStarboard = At(mid, 90, 2.5);
        var t1 = T0 + TimeSpan.FromSeconds(10);
        Assert.Equal(
            VoyageStatus.OnTrack,
            monitor.Evaluate(assignment, Snapshot(farStarboard, cog: 0, knots: 10, at: t1), t1).Status);

        // After 30 s escalates to OffTrack first.
        var t2 = T0 + TimeSpan.FromSeconds(40);
        var offTrack = monitor.Evaluate(assignment, Snapshot(farStarboard, cog: 0, knots: 10, at: t2), t2);
        Assert.Equal(VoyageStatus.OffTrack, offTrack.Status);
        Assert.InRange(offTrack.CrossTrack.TotalNauticalMiles, 2.45, 2.55);

        // Just before 2 min diversion dwell -> still OffTrack.
        var t3 = T0 + TimeSpan.FromSeconds(129);
        Assert.Equal(
            VoyageStatus.OffTrack,
            monitor.Evaluate(assignment, Snapshot(farStarboard, cog: 0, knots: 10, at: t3), t3).Status);

        // At 2 min diversion dwell -> Diverted, with signed CrossTrack still populated.
        var t4 = T0 + TimeSpan.FromSeconds(130);
        var diverted = monitor.Evaluate(assignment, Snapshot(farStarboard, cog: 0, knots: 10, at: t4), t4);
        Assert.Equal(VoyageStatus.Diverted, diverted.Status);
        Assert.InRange(diverted.CrossTrack.TotalNauticalMiles, 2.45, 2.55);

        // Rejoining inside clear band for OffTrackClearDwell (20 s) returns to OnTrack.
        var t5 = T0 + TimeSpan.FromSeconds(200);
        Assert.Equal(
            VoyageStatus.Diverted,
            monitor.Evaluate(assignment, Snapshot(At(mid, 90, 0.10), cog: 0, knots: 10, at: t5), t5).Status);

        var t6 = T0 + TimeSpan.FromSeconds(220);
        Assert.Equal(
            VoyageStatus.OnTrack,
            monitor.Evaluate(assignment, Snapshot(At(mid, 90, 0.10), cog: 0, knots: 10, at: t6), t6).Status);
    }

    [Fact]
    public void Diverted_triggers_on_sustained_course_reversal_while_moving_but_not_when_drifting()
    {
        var end = At(Origin, 0, 10);
        var mid = At(Origin, 0, 5);
        var assignment = new VoyageAssignment(
            DefaultVessel,
            "VOY-DIV-COG",
            [VoyageLeg.FromEncounterLeg(Leg(Origin, end))]);

        // Drifting vessel pointing 180° opposite leg bearing must NOT divert.
        var driftingMonitor = new VoyageMonitor();
        driftingMonitor.Evaluate(assignment, Snapshot(mid, cog: 0, knots: 10, at: T0), T0);
        var tDrift = T0 + TimeSpan.FromMinutes(5);
        var drifting = driftingMonitor.Evaluate(
            assignment,
            Snapshot(mid, cog: 180, knots: 0.1, at: tDrift),
            tDrift);
        Assert.Equal(VoyageStatus.OnTrack, drifting.Status);

        // Moving vessel steering 130° off leg bearing (>= 110°) for 2 min becomes Diverted.
        var movingMonitor = new VoyageMonitor();
        movingMonitor.Evaluate(assignment, Snapshot(mid, cog: 0, knots: 10, at: T0), T0);

        var tStart = T0 + TimeSpan.FromSeconds(10);
        movingMonitor.Evaluate(assignment, Snapshot(mid, cog: 130, knots: 10, at: tStart), tStart);

        var tOff = T0 + TimeSpan.FromSeconds(40);
        Assert.Equal(
            VoyageStatus.OffTrack,
            movingMonitor.Evaluate(assignment, Snapshot(mid, cog: 130, knots: 10, at: tOff), tOff).Status);

        var tDiv = T0 + TimeSpan.FromSeconds(130);
        Assert.Equal(
            VoyageStatus.Diverted,
            movingMonitor.Evaluate(assignment, Snapshot(mid, cog: 130, knots: 10, at: tDiv), tDiv).Status);
    }

    [Fact]
    public void Signal_lost_handles_null_lost_silent_and_timeout_while_preserving_last_known_geometry()
    {
        var wp1 = At(Origin, 0, 5);
        var wp2 = At(wp1, 90, 5);
        var assignment = new VoyageAssignment(
            DefaultVessel,
            "VOY-SIG",
            [
                VoyageLeg.FromEncounterLeg(Leg(Origin, wp1)),
                VoyageLeg.FromEncounterLeg(Leg(wp1, wp2)),
            ]);

        var monitor = new VoyageMonitor();

        // Untracked (null target) before any observation.
        var initialNull = monitor.Evaluate(assignment, null, T0);
        Assert.Equal(VoyageStatus.SignalLost, initialNull.Status);
        Assert.Equal(0, initialNull.NearestLegIndex);
        Assert.Null(initialNull.SilenceDuration);
        Assert.Null(initialNull.EstimatedArrival);

        // Establish a known position on leg 1, 0.15 NM starboard (south of eastbound leg).
        var leg1Pos = At(At(wp1, 90, 2.0), 180, 0.15);
        var t1 = T0 + TimeSpan.FromMinutes(10);
        var onTrack = monitor.Evaluate(assignment, Snapshot(leg1Pos, cog: 90, knots: 10, at: t1), t1);
        Assert.Equal(VoyageStatus.OnTrack, onTrack.Status);
        Assert.Equal(1, onTrack.NearestLegIndex);

        // Subsequent null target still remembers leg 1 and cross-track.
        var t2 = t1 + TimeSpan.FromMinutes(2);
        var laterNull = monitor.Evaluate(assignment, null, t2);
        Assert.Equal(VoyageStatus.SignalLost, laterNull.Status);
        Assert.Equal(1, laterNull.NearestLegIndex);
        Assert.InRange(laterNull.CrossTrack.TotalNauticalMiles, 0.13, 0.17);
        Assert.Null(laterNull.SilenceDuration);

        // LifecycleState.Lost reports SignalLost with last known leg/XTD.
        var lostTarget = Snapshot(leg1Pos, cog: 90, knots: 10, at: t1, lifecycle: TargetLifecycleState.Lost);
        var lostAssessment = monitor.Evaluate(assignment, lostTarget, t1 + TimeSpan.FromMinutes(1));
        Assert.Equal(VoyageStatus.SignalLost, lostAssessment.Status);
        Assert.Equal(1, lostAssessment.NearestLegIndex);
        Assert.InRange(lostAssessment.CrossTrack.TotalNauticalMiles, 0.13, 0.17);
        Assert.Equal(TimeSpan.FromMinutes(1), lostAssessment.SilenceDuration);

        // LifecycleState.Silent reports SignalLost with last known leg/XTD.
        var silentTarget = Snapshot(leg1Pos, cog: 90, knots: 10, at: t1, lifecycle: TargetLifecycleState.Silent);
        var silentAssessment = monitor.Evaluate(assignment, silentTarget, t1 + TimeSpan.FromMinutes(2));
        Assert.Equal(VoyageStatus.SignalLost, silentAssessment.Status);
        Assert.Equal(1, silentAssessment.NearestLegIndex);
        Assert.InRange(silentAssessment.CrossTrack.TotalNauticalMiles, 0.13, 0.17);

        // Active lifecycle state exceeding SignalLostAfter (15 min) reports SignalLost.
        var staleTarget = Snapshot(leg1Pos, cog: 90, knots: 10, at: t1, lifecycle: TargetLifecycleState.Active);
        var tStale = t1 + TimeSpan.FromMinutes(15);
        var staleAssessment = monitor.Evaluate(assignment, staleTarget, tStale);
        Assert.Equal(VoyageStatus.SignalLost, staleAssessment.Status);
        Assert.Equal(TimeSpan.FromMinutes(15), staleAssessment.SilenceDuration);
        Assert.Equal(1, staleAssessment.NearestLegIndex);
        Assert.InRange(staleAssessment.CrossTrack.TotalNauticalMiles, 0.13, 0.17);
    }

    [Fact]
    public void Self_crossing_route_preserves_monotonic_leg_progression()
    {
        // East leg (0) crossed northward by leg (3) at `crossing`.
        var a = Origin;
        var b = At(a, 90, 4);
        var c = At(b, 180, 2);
        var d = At(c, 270, 2);
        var e = At(d, 0, 4);
        var crossing = At(a, 90, 2);

        var assignment = new VoyageAssignment(
            DefaultVessel,
            "VOY-CROSS",
            [
                VoyageLeg.FromEncounterLeg(Leg(a, b)),
                VoyageLeg.FromEncounterLeg(Leg(b, c)),
                VoyageLeg.FromEncounterLeg(Leg(c, d)),
                VoyageLeg.FromEncounterLeg(Leg(d, e)),
            ]);

        var monitor = new VoyageMonitor();

        // Approaching crossing on leg 0.
        var step0 = monitor.Evaluate(assignment, Snapshot(At(crossing, 270, 0.2), cog: 90, knots: 10, at: T0), T0);
        Assert.Equal(VoyageStatus.OnTrack, step0.Status);
        Assert.Equal(0, step0.NearestLegIndex);

        // Right on the crossing with a 50° course swing (heading 40°) must stay on leg 0.
        var t1 = T0 + TimeSpan.FromMinutes(1);
        var step1 = monitor.Evaluate(assignment, Snapshot(crossing, cog: 40, knots: 10, at: t1), t1);
        Assert.Equal(VoyageStatus.OnTrack, step1.Status);
        Assert.Equal(0, step1.NearestLegIndex);

        // Advance around the loop onto leg 1, leg 2, then leg 3 approaching crossing northward.
        var t2 = T0 + TimeSpan.FromMinutes(20);
        Assert.Equal(1, monitor.Evaluate(assignment, Snapshot(At(b, 180, 1.0), cog: 180, knots: 10, at: t2), t2).NearestLegIndex);

        var t3 = T0 + TimeSpan.FromMinutes(30);
        Assert.Equal(2, monitor.Evaluate(assignment, Snapshot(At(c, 270, 1.0), cog: 270, knots: 10, at: t3), t3).NearestLegIndex);

        var t4 = T0 + TimeSpan.FromMinutes(40);
        Assert.Equal(3, monitor.Evaluate(assignment, Snapshot(At(crossing, 180, 0.2), cog: 0, knots: 10, at: t4), t4).NearestLegIndex);

        // Right on the crossing heading 40° must stay on leg 3 rather than snapping back to leg 0.
        var t5 = T0 + TimeSpan.FromMinutes(41);
        var step5 = monitor.Evaluate(assignment, Snapshot(crossing, cog: 40, knots: 10, at: t5), t5);
        Assert.Equal(VoyageStatus.OnTrack, step5.Status);
        Assert.Equal(3, step5.NearestLegIndex);
    }

    [Fact]
    public void Doubling_back_route_does_not_arrive_at_departure_and_progresses_monotonically()
    {
        var turnaround = At(Origin, 0, 5);
        var assignment = new VoyageAssignment(
            DefaultVessel,
            "VOY-ROUNDTRIP",
            [
                VoyageLeg.FromEncounterLeg(Leg(Origin, turnaround)),
                VoyageLeg.FromEncounterLeg(Leg(turnaround, Origin)),
            ]);

        var monitor = new VoyageMonitor();

        // Stationary at Origin before departure must be BeforeStart, NOT Arrived.
        var start = monitor.Evaluate(
            assignment,
            Snapshot(Origin, cog: 0, knots: 0, at: T0, isStationary: true),
            T0);
        Assert.Equal(VoyageStatus.BeforeStart, start.Status);
        Assert.Equal(0, start.NearestLegIndex);

        // Outbound on leg 0.
        var t1 = T0 + TimeSpan.FromMinutes(15);
        var outbound = monitor.Evaluate(assignment, Snapshot(At(Origin, 0, 2.5), cog: 0, knots: 10, at: t1), t1);
        Assert.Equal(VoyageStatus.OnTrack, outbound.Status);
        Assert.Equal(0, outbound.NearestLegIndex);

        // Turning around onto leg 1.
        var t2 = T0 + TimeSpan.FromMinutes(35);
        var inbound = monitor.Evaluate(assignment, Snapshot(At(turnaround, 180, 1.0), cog: 180, knots: 10, at: t2), t2);
        Assert.Equal(VoyageStatus.OnTrack, inbound.Status);
        Assert.Equal(1, inbound.NearestLegIndex);

        // Returning within ArrivalRadius of Origin on leg 1 -> Arrived.
        var t3 = T0 + TimeSpan.FromMinutes(59);
        var returned = monitor.Evaluate(assignment, Snapshot(At(Origin, 0, 0.2), cog: 180, knots: 8, at: t3), t3);
        Assert.Equal(VoyageStatus.Arrived, returned.Status);
        Assert.Equal(1, returned.NearestLegIndex);
        Assert.Equal(2, returned.NextWaypointIndex);
        Assert.Equal(1.0, returned.ProgressFraction);
    }

    [Fact]
    public void Eta_and_schedule_variance_reflect_actual_sog_planned_speeds_and_slip_threshold()
    {
        var wp1 = At(Origin, 0, 10);
        var wp2 = At(wp1, 90, 10);
        var assignment = new VoyageAssignment(
            DefaultVessel,
            "VOY-ETA",
            [
                new VoyageLeg(Leg(Origin, wp1), plannedSpeed: Speed.FromKnots(10)),
                new VoyageLeg(Leg(wp1, wp2), plannedSpeed: Speed.FromKnots(10)),
            ],
            departure: T0);

        // PlannedArrival auto-computed: 20 NM at 10 kn = 2 hours after T0.
        Assert.NotNull(assignment.PlannedArrival);
        Assert.InRange(Math.Abs((assignment.PlannedArrival.Value - (T0 + TimeSpan.FromHours(2))).TotalSeconds), 0, 2);

        var tEval = T0 + TimeSpan.FromMinutes(30);

        // On schedule: 5 NM along leg 0 at 10 kn -> 30 min to WP1, 90 min to WP2 (variance ~0).
        var onTimeMonitor = new VoyageMonitor();
        var onTime = onTimeMonitor.Evaluate(assignment, Snapshot(At(Origin, 0, 5), cog: 0, knots: 10, at: tEval), tEval);
        Assert.NotNull(onTime.EstimatedNextWaypointTime);
        Assert.NotNull(onTime.EstimatedArrival);
        Assert.NotNull(onTime.ScheduleVariance);
        Assert.InRange(Math.Abs((onTime.EstimatedNextWaypointTime.Value - (T0 + TimeSpan.FromHours(1))).TotalSeconds), 0, 5);
        Assert.InRange(Math.Abs(onTime.ScheduleVariance.Value.TotalSeconds), 0, 5);
        Assert.False(onTime.IsScheduleDelayed);

        // Ahead of schedule: 6 NM along leg 0 at 12 kn -> 20 min to WP1 + 60 min on leg 1 = 10 min early.
        var aheadMonitor = new VoyageMonitor();
        var ahead = aheadMonitor.Evaluate(assignment, Snapshot(At(Origin, 0, 6), cog: 0, knots: 12, at: tEval), tEval);
        Assert.NotNull(ahead.ScheduleVariance);
        Assert.InRange(ahead.ScheduleVariance.Value.TotalMinutes, -10.2, -9.8);
        Assert.False(ahead.IsScheduleDelayed);

        // Slightly behind (< 30 min slip threshold): 3 NM along leg 0 at 10 kn -> 12 min late, not delayed.
        var slightDelayMonitor = new VoyageMonitor();
        var slightDelay = slightDelayMonitor.Evaluate(
            assignment,
            Snapshot(At(Origin, 0, 3), cog: 0, knots: 10, at: tEval),
            tEval);
        Assert.NotNull(slightDelay.ScheduleVariance);
        Assert.InRange(slightDelay.ScheduleVariance.Value.TotalMinutes, 11.8, 12.2);
        Assert.False(slightDelay.IsScheduleDelayed);

        // Delayed (>= 30 min slip threshold): 1.5 NM along leg 0 at 8 kn -> 63.75 min to WP1 + 60 min on leg 1 = +33.75 min.
        var delayedMonitor = new VoyageMonitor();
        var delayed = delayedMonitor.Evaluate(
            assignment,
            Snapshot(At(Origin, 0, 1.5), cog: 0, knots: 8, at: tEval),
            tEval);
        Assert.NotNull(delayed.ScheduleVariance);
        Assert.InRange(delayed.ScheduleVariance.Value.TotalMinutes, 33.5, 34.0);
        Assert.True(delayed.IsScheduleDelayed);

        // Stationary on current leg falls back to planned speed (10 kn).
        var stationaryMonitor = new VoyageMonitor();
        var stationary = stationaryMonitor.Evaluate(
            assignment,
            Snapshot(At(Origin, 0, 5), cog: 0, knots: 0, at: tEval, isStationary: true),
            tEval);
        Assert.NotNull(stationary.EstimatedArrival);
        Assert.InRange(Math.Abs((stationary.EstimatedArrival.Value - (T0 + TimeSpan.FromHours(2))).TotalSeconds), 0, 5);
    }

    [Fact]
    public void Remaining_legs_without_planned_speed_fall_back_to_actual_sog()
    {
        var wp1 = At(Origin, 0, 10);
        var wp2 = At(wp1, 90, 10);
        var plannedArrival = T0 + TimeSpan.FromHours(2);
        var assignment = new VoyageAssignment(
            DefaultVessel,
            "VOY-FALLBACK-SOG",
            [
                VoyageLeg.FromEncounterLeg(Leg(Origin, wp1)),
                VoyageLeg.FromEncounterLeg(Leg(wp1, wp2), plannedArrival: plannedArrival),
            ]);

        Assert.Equal(plannedArrival, assignment.PlannedArrival);

        var monitor = new VoyageMonitor();
        var tEval = T0 + TimeSpan.FromMinutes(30);
        var assessment = monitor.Evaluate(assignment, Snapshot(At(Origin, 0, 5), cog: 0, knots: 10, at: tEval), tEval);

        Assert.NotNull(assessment.EstimatedArrival);
        Assert.InRange(Math.Abs((assessment.EstimatedArrival.Value - plannedArrival).TotalSeconds), 0, 5);
        Assert.False(assessment.IsScheduleDelayed);
    }

    [Fact]
    public void Monitor_manages_assignments_and_evaluates_against_target_tracker()
    {
        var end = At(Origin, 0, 5);
        var imoVessel = VesselKey.ForImo(new ImoNumber(9074729));
        var mmsiVessel = VesselKey.ForMmsi(366555666);
        var boundTarget = TargetId.ForMmsi(366111222);

        var imoAssignment = new VoyageAssignment(
            imoVessel,
            "VOY-IMO",
            [VoyageLeg.FromEncounterLeg(Leg(Origin, end))],
            boundTargetId: boundTarget);
        var mmsiAssignment = new VoyageAssignment(
            mmsiVessel,
            "VOY-MMSI",
            [VoyageLeg.FromEncounterLeg(Leg(Origin, end))]);

        var monitor = new VoyageMonitor();
        monitor.SetAssignment(imoAssignment);
        monitor.SetAssignment(mmsiAssignment);

        Assert.Equal(2, monitor.Assignments.Count);
        Assert.True(monitor.TryGetAssignment(imoVessel, out var fetched));
        Assert.Same(imoAssignment, fetched);

        var tracker = new TargetTracker();
        tracker.Ingest(new TargetObservation
        {
            Id = boundTarget,
            SourceId = "ais",
            Timestamp = T0,
            Position = At(Origin, 0, 2.0),
            CourseOverGround = Angle.FromDegrees(0),
            SpeedOverGround = Speed.FromKnots(10),
        });

        var assessments = monitor.Evaluate(tracker, T0);
        Assert.Equal(2, assessments.Count);

        var imoAssessment = Assert.Single(assessments, a => a.VesselKey == imoVessel);
        var mmsiAssessment = Assert.Single(assessments, a => a.VesselKey == mmsiVessel);
        Assert.Equal(VoyageStatus.OnTrack, imoAssessment.Status);
        Assert.Equal(VoyageStatus.SignalLost, mmsiAssessment.Status);

        // Ingest observation for the MMSI-keyed vessel without explicit BoundTargetId -> resolves via TargetId.ForMmsi.
        tracker.Ingest(new TargetObservation
        {
            Id = TargetId.ForMmsi(366555666),
            SourceId = "ais",
            Timestamp = T0,
            Position = At(Origin, 0, 1.5),
            CourseOverGround = Angle.FromDegrees(0),
            SpeedOverGround = Speed.FromKnots(12),
        });

        var updated = monitor.Evaluate(tracker, T0);
        Assert.Equal(VoyageStatus.OnTrack, Assert.Single(updated, a => a.VesselKey == mmsiVessel).Status);

        Assert.True(monitor.RemoveAssignment(imoVessel));
        Assert.False(monitor.RemoveAssignment(imoVessel));
        Assert.False(monitor.TryGetAssignment(imoVessel, out _));
        Assert.Single(monitor.Assignments);

        monitor.Clear();
        Assert.Empty(monitor.Assignments);
    }

    [Fact]
    public void Constructors_validate_inputs_and_voyage_leg_delegates_properties()
    {
        var end = At(Origin, 90, 3);
        var encounterLeg = Leg(Origin, end) with
        {
            PortLimit = Length.FromNauticalMiles(0.15),
            StarboardLimit = Length.FromNauticalMiles(0.35),
        };

        var voyageLeg = VoyageLeg.FromEncounterLeg(
            encounterLeg,
            plannedArrival: T0 + TimeSpan.FromMinutes(20),
            name: "Channel Entry",
            plannedSpeed: Speed.FromKnots(9));

        Assert.Same(encounterLeg, voyageLeg.Leg);
        Assert.Equal(Origin, voyageLeg.Start);
        Assert.Equal(end, voyageLeg.End);
        Assert.Equal(encounterLeg.PortLimit, voyageLeg.PortLimit);
        Assert.Equal(encounterLeg.StarboardLimit, voyageLeg.StarboardLimit);
        Assert.InRange(voyageLeg.LengthMetres, Length.FromNauticalMiles(2.99).TotalMetres, Length.FromNauticalMiles(3.01).TotalMetres);
        Assert.Equal("Channel Entry", voyageLeg.Name);
        Assert.Equal(Speed.FromKnots(9), voyageLeg.PlannedSpeed);

        Assert.Throws<ArgumentOutOfRangeException>(() => new VoyageLeg(encounterLeg, plannedSpeed: Speed.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => new VoyageLeg(encounterLeg, plannedSpeed: Speed.FromKnots(-5)));

        Assert.Throws<ArgumentException>(() => new VoyageAssignment(default, "VOY", [voyageLeg]));
        Assert.Throws<ArgumentException>(() => new VoyageAssignment(DefaultVessel, "   ", [voyageLeg]));
        Assert.Throws<ArgumentException>(() => new VoyageAssignment(DefaultVessel, "VOY", []));
    }

    private static GeoPosition At(GeoPosition origin, double bearingDegrees, double nauticalMiles) =>
        Wgs84Geodesy.RhumbDestination(
            origin,
            bearingDegrees,
            Length.FromNauticalMiles(nauticalMiles).TotalMetres);

    private static EncounterRouteLeg Leg(GeoPosition start, GeoPosition end) =>
        new() { Start = start, End = end };

    private static TrackedTargetSnapshot Snapshot(
        GeoPosition position,
        double cog,
        double knots,
        DateTimeOffset at,
        TargetLifecycleState lifecycle = TargetLifecycleState.Active,
        bool isStationary = false) =>
        new(
            id: DefaultTargetId,
            firstSeen: T0,
            lastObserved: at,
            lastPosition: position,
            courseOverGround: Angle.FromDegrees(cog),
            heading: Angle.FromDegrees(cog),
            speedOverGround: Speed.FromKnots(knots),
            rateOfTurnDegPerMin: null,
            positionAccuracy: null,
            isKinematicsDerived: false,
            isStationary: isStationary,
            lifecycleState: lifecycle,
            anomalies: TargetAnomaly.None,
            lastSourceId: "ais",
            sourceIds: ["ais"],
            history: [],
            observationCount: 1);
}
