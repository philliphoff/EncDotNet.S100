using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Tests;

public sealed class EncounterAnalyzerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Head_on_collision_course_computes_zero_cpa_exact_tcpa_and_colregs_head_on()
    {
        var startA = new GeoPosition(47.60, -122.40);
        // Vessel B is 2 NM due north of A, steaming south at 12 kt while A steams north at 12 kt.
        // Closing speed = 24 kt -> TCPA = 2 / 24 h = 5 minutes.
        var startB = Wgs84Geodesy.GeodesicDestination(startA, 0.0, Length.FromNauticalMiles(2.0).TotalMetres);

        var a = new EncounterParticipant
        {
            Id = TargetId.OwnShip,
            Position = startA,
            CourseOverGround = Angle.FromDegrees(0),
            Heading = Angle.FromDegrees(0),
            SpeedOverGround = Speed.FromKnots(12),
        };
        var b = new EncounterParticipant
        {
            Id = TargetId.ForMmsi(366111111),
            Position = startB,
            CourseOverGround = Angle.FromDegrees(180),
            Heading = Angle.FromDegrees(180),
            SpeedOverGround = Speed.FromKnots(12),
        };

        var result = EncounterAnalyzer.EvaluatePair(a, b, T0);

        Assert.True(result.IsApproaching);
        Assert.True(result.IsDangerous);
        Assert.Equal(ColregsEncounterKind.HeadOn, result.ColregsKind);
        Assert.True(result.Cpa.TotalMetres < 5.0, $"Expected near-zero CPA, got {result.Cpa.TotalMetres} m.");
        Assert.InRange(result.Tcpa.TotalMinutes, 4.9, 5.1);
    }

    [Fact]
    public void Crossing_starboard_and_port_classify_give_way_stand_on_bcr_and_crossing_point()
    {
        // Crossing point is 1 NM north of A (at 47.60, -122.40).
        // A goes north at 10 kt (reaches crossing in 6 min).
        // B starts 1 NM east of the crossing point, goes west at 12 kt (reaches crossing in 5 min -> crosses ahead of A's bow!).
        var posA = new GeoPosition(47.60, -122.40);
        var crossing = Wgs84Geodesy.GeodesicDestination(posA, 0.0, Length.FromNauticalMiles(1.0).TotalMetres);
        var posB = Wgs84Geodesy.GeodesicDestination(crossing, 90.0, Length.FromNauticalMiles(1.0).TotalMetres);

        var a = new EncounterParticipant
        {
            Id = TargetId.OwnShip,
            Position = posA,
            CourseOverGround = Angle.FromDegrees(0),
            Heading = Angle.FromDegrees(0),
            SpeedOverGround = Speed.FromKnots(10),
        };
        var b = new EncounterParticipant
        {
            Id = TargetId.ForMmsi(366222222),
            Position = posB,
            CourseOverGround = Angle.FromDegrees(270),
            Heading = Angle.FromDegrees(270),
            SpeedOverGround = Speed.FromKnots(12),
        };

        var fromA = EncounterAnalyzer.EvaluatePair(a, b, T0);
        Assert.Equal(ColregsEncounterKind.CrossingGiveWay, fromA.ColregsKind);
        Assert.True(fromA.IsApproaching);
        Assert.True(fromA.IsDangerous);
        Assert.NotNull(fromA.BowCrossingRange);
        Assert.True(fromA.BowCrossingRange!.Value.TotalMetres > 0, "B crosses ahead of A's bow (positive BCR).");
        Assert.NotNull(fromA.TimeToBowCrossing);
        Assert.InRange(fromA.TimeToBowCrossing!.Value.TotalMinutes, 4.9, 5.1);
        Assert.NotNull(fromA.PathCrossingPoint);
        Assert.True(Wgs84Geodesy.GeodesicDistanceMetres(crossing, fromA.PathCrossingPoint!.Value) < 15.0);
        Assert.InRange(fromA.ReferenceTimeToCrossing!.Value.TotalMinutes, 5.9, 6.1);
        Assert.InRange(fromA.TargetTimeToCrossing!.Value.TotalMinutes, 4.9, 5.1);

        // From B's perspective, A is on B's port bow -> Stand-On, and A passes astern of B (negative BCR).
        var fromB = EncounterAnalyzer.EvaluatePair(b, a, T0);
        Assert.Equal(ColregsEncounterKind.CrossingStandOn, fromB.ColregsKind);
        Assert.NotNull(fromB.BowCrossingRange);
        Assert.True(fromB.BowCrossingRange!.Value.TotalMetres < 0, "A passes astern of B (negative BCR).");
    }

    [Fact]
    public void Overtaking_and_being_overtaken_are_classified_per_colregs_rule_13()
    {
        var posLead = Wgs84Geodesy.GeodesicDestination(new GeoPosition(47.60, -122.40), 0.0, Length.FromNauticalMiles(1.0).TotalMetres);
        var posFast = new GeoPosition(47.60, -122.40);

        var fast = new EncounterParticipant
        {
            Id = TargetId.OwnShip,
            Position = posFast,
            CourseOverGround = Angle.FromDegrees(0),
            SpeedOverGround = Speed.FromKnots(18),
        };
        var slow = new EncounterParticipant
        {
            Id = TargetId.ForMmsi(366333333),
            Position = posLead,
            CourseOverGround = Angle.FromDegrees(0),
            SpeedOverGround = Speed.FromKnots(8),
        };

        var fastView = EncounterAnalyzer.EvaluatePair(fast, slow, T0);
        Assert.Equal(ColregsEncounterKind.Overtaking, fastView.ColregsKind);
        Assert.InRange(fastView.Tcpa.TotalMinutes, 5.9, 6.1);

        var slowView = EncounterAnalyzer.EvaluatePair(slow, fast, T0);
        Assert.Equal(ColregsEncounterKind.BeingOvertaken, slowView.ColregsKind);
    }

    [Fact]
    public void Diverging_targets_report_zero_tcpa_and_not_dangerous()
    {
        var posA = new GeoPosition(47.60, -122.40);
        var posB = Wgs84Geodesy.GeodesicDestination(posA, 90.0, Length.FromNauticalMiles(2.0).TotalMetres);

        var a = new EncounterParticipant
        {
            Id = TargetId.OwnShip,
            Position = posA,
            CourseOverGround = Angle.FromDegrees(270),
            SpeedOverGround = Speed.FromKnots(10),
        };
        var b = new EncounterParticipant
        {
            Id = TargetId.ForMmsi(366444444),
            Position = posB,
            CourseOverGround = Angle.FromDegrees(90),
            SpeedOverGround = Speed.FromKnots(10),
        };

        var result = EncounterAnalyzer.EvaluatePair(a, b, T0);
        Assert.False(result.IsApproaching);
        Assert.False(result.IsDangerous);
        Assert.Equal(TimeSpan.Zero, result.Tcpa);
        Assert.Equal(ColregsEncounterKind.None, result.ColregsKind);
        Assert.Null(result.PathCrossingPoint);
    }

    [Fact]
    public void Hull_geometry_reduces_hull_clearance_cpa_below_centre_cpa()
    {
        var posA = new GeoPosition(47.60, -122.40);
        // Parallel opposite courses separated by 300 m east-west -> centre CPA ≈ 300 m.
        var posB = Wgs84Geodesy.GeodesicDestination(
            Wgs84Geodesy.GeodesicDestination(posA, 0.0, Length.FromNauticalMiles(1.0).TotalMetres),
            90.0,
            300.0);

        var a = new EncounterParticipant
        {
            Id = TargetId.OwnShip,
            Position = posA,
            CourseOverGround = Angle.FromDegrees(0),
            SpeedOverGround = Speed.FromKnots(10),
            VesselGeometry = new DynamicVesselGeometry { LengthMetres = 200, BeamMetres = 32, BowOffsetMetres = 100, PortOffsetMetres = 16 },
        };
        var b = new EncounterParticipant
        {
            Id = TargetId.ForMmsi(366555555),
            Position = posB,
            CourseOverGround = Angle.FromDegrees(180),
            SpeedOverGround = Speed.FromKnots(10),
            VesselGeometry = new DynamicVesselGeometry { LengthMetres = 300, BeamMetres = 48, BowOffsetMetres = 150, PortOffsetMetres = 24 },
        };

        var result = EncounterAnalyzer.EvaluatePair(a, b, T0);
        Assert.InRange(result.Cpa.TotalMetres, 290.0, 310.0);
        Assert.NotNull(result.HullClearanceCpa);
        // Envelope radii: 100 m + 150 m = 250 m -> hull clearance ≈ 50 m.
        Assert.InRange(result.HullClearanceCpa!.Value.TotalMetres, 40.0, 60.0);
    }

    [Fact]
    public void Ctrv_refinement_accounts_for_turning_vessel_trajectory()
    {
        var posA = new GeoPosition(47.60, -122.40);
        var posB = Wgs84Geodesy.GeodesicDestination(posA, 0.0, Length.FromNauticalMiles(1.5).TotalMetres);

        // Straight head-on would have CPA ≈ 0, but B is turning hard to starboard (westward from south).
        var a = new EncounterParticipant
        {
            Id = TargetId.OwnShip,
            Position = posA,
            CourseOverGround = Angle.FromDegrees(0),
            SpeedOverGround = Speed.FromKnots(10),
        };
        var b = new EncounterParticipant
        {
            Id = TargetId.ForMmsi(366666666),
            Position = posB,
            CourseOverGround = Angle.FromDegrees(180),
            SpeedOverGround = Speed.FromKnots(10),
            RateOfTurnDegPerMin = 30.0,
        };

        var result = EncounterAnalyzer.EvaluatePair(a, b, T0);
        Assert.True(result.Cpa.TotalMetres > 200.0, $"Expected curved turn to open CPA, got {result.Cpa.TotalMetres} m.");
    }

    [Fact]
    public void Spatial_grid_all_pairs_matches_close_encounters_in_dense_traffic()
    {
        var participants = new List<EncounterParticipant>();
        var origin = new GeoPosition(47.50, -122.50);

        // 50 scattered vessels across Puget Sound, plus one known head-on pair inside the grid.
        for (var i = 0; i < 50; i++)
        {
            var lat = origin.Latitude + (i % 10) * 0.08;
            var lon = origin.Longitude + (i / 10) * 0.08;
            participants.Add(new EncounterParticipant
            {
                Id = TargetId.ForMmsi((uint)(366000000 + i)),
                Position = new GeoPosition(lat, lon),
                CourseOverGround = Angle.FromDegrees(0),
                SpeedOverGround = Speed.FromKnots(5),
            });
        }

        var pairA = new EncounterParticipant
        {
            Id = TargetId.ForMmsi(366900001),
            Position = new GeoPosition(47.60, -122.40),
            CourseOverGround = Angle.FromDegrees(0),
            SpeedOverGround = Speed.FromKnots(12),
        };
        var pairB = new EncounterParticipant
        {
            Id = TargetId.ForMmsi(366900002),
            Position = Wgs84Geodesy.GeodesicDestination(pairA.Position, 0.0, Length.FromNauticalMiles(1.5).TotalMetres),
            CourseOverGround = Angle.FromDegrees(180),
            SpeedOverGround = Speed.FromKnots(12),
        };
        participants.Add(pairA);
        participants.Add(pairB);

        var thresholds = new EncounterThresholds
        {
            BroadPhaseRange = Length.FromNauticalMiles(5.0),
            MaxCpa = Length.FromNauticalMiles(0.25),
            MaxTcpa = TimeSpan.FromMinutes(10),
        };

        var dangerous = EncounterAnalyzer.EvaluateAllPairs(participants, T0, thresholds, dangerousOnly: true);

        Assert.Contains(dangerous, e =>
            (e.ReferenceId == pairA.Id && e.TargetId == pairB.Id)
            || (e.ReferenceId == pairB.Id && e.TargetId == pairA.Id));
    }

    [Fact]
    public void Evaluate_against_route_detects_crossing_on_second_leg()
    {
        var wp0 = new GeoPosition(47.60, -122.40);
        // Leg 0: 1 NM north at 12 kt -> takes 5 minutes.
        var wp1 = Wgs84Geodesy.GeodesicDestination(wp0, 0.0, Length.FromNauticalMiles(1.0).TotalMetres);
        // Leg 1: 2 NM east at 12 kt -> takes 10 minutes (T0+5m .. T0+15m).
        var wp2 = Wgs84Geodesy.GeodesicDestination(wp1, 90.0, Length.FromNauticalMiles(2.0).TotalMetres);

        // Midpoint of leg 1 is reached at T0 + 10 min.
        var leg1Mid = Wgs84Geodesy.GeodesicDestination(wp1, 90.0, Length.FromNauticalMiles(1.0).TotalMetres);
        // Target starts 2 NM south of leg1Mid, steaming north at 12 kt -> reaches leg1Mid at T0 + 10 min!
        var targetStart = Wgs84Geodesy.GeodesicDestination(leg1Mid, 180.0, Length.FromNauticalMiles(2.0).TotalMetres);
        var target = new EncounterParticipant
        {
            Id = TargetId.ForMmsi(366777777),
            Position = targetStart,
            CourseOverGround = Angle.FromDegrees(0),
            SpeedOverGround = Speed.FromKnots(12),
        };

        var encounters = EncounterAnalyzer.EvaluateAgainstRoute(
            [wp0, wp1, wp2],
            Speed.FromKnots(12),
            T0,
            [target],
            T0);

        var hit = Assert.Single(encounters);
        Assert.Equal(1, hit.LegIndex);
        Assert.True(hit.IsDangerous);
        Assert.True(hit.Cpa.TotalMetres < 15.0, $"Expected direct route crossing, got CPA {hit.Cpa.TotalMetres} m.");
        Assert.InRange(hit.Tcpa.TotalMinutes, 9.9, 10.1);
    }
}
