using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Quantities;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.Tracking.Tests;

public sealed class TargetTrackerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly TargetId VesselA = TargetId.ForMmsi(366999111);

    [Fact]
    public void Ingest_rejects_null_island_and_out_of_range_coordinates()
    {
        var tracker = new TargetTracker();

        var nullIsland = tracker.Ingest(MakeObs(VesselA, "feed-a", T0, new GeoPosition(0.0, 0.0)));
        Assert.Equal(ObservationIngestStatus.Rejected, nullIsland.Status);
        Assert.Equal(TargetAnomaly.ImplausiblePosition, nullIsland.Anomaly);

        var outOfRange = tracker.Ingest(MakeObs(VesselA, "feed-a", T0, new GeoPosition(95.0, -122.4)));
        Assert.Equal(ObservationIngestStatus.Rejected, outOfRange.Status);
        Assert.Equal(TargetAnomaly.ImplausiblePosition, outOfRange.Anomaly);

        var nanPos = tracker.Ingest(MakeObs(VesselA, "feed-a", T0, new GeoPosition(double.NaN, -122.4)));
        Assert.Equal(ObservationIngestStatus.Rejected, nanPos.Status);
        Assert.Equal(0, tracker.Count);
    }

    [Fact]
    public void Multi_source_deduplication_prefers_higher_priority_and_records_provenance()
    {
        var options = new TargetTrackerOptions
        {
            SourcePriorities = new Dictionary<string, int>
            {
                ["vhf-local"] = 100,
                ["aggregator"] = 10,
            },
            DeduplicationWindow = TimeSpan.FromSeconds(5),
        };
        var tracker = new TargetTracker(options);

        var pVhf = new GeoPosition(47.6000, -122.4000);
        var pAgg = new GeoPosition(47.6002, -122.4002);

        var r1 = tracker.Ingest(MakeObs(VesselA, "vhf-local", T0, pVhf, cog: 0, sogKnots: 10));
        var r2 = tracker.Ingest(MakeObs(VesselA, "aggregator", T0 + TimeSpan.FromSeconds(2), pAgg, cog: 15, sogKnots: 10));

        Assert.Equal(ObservationIngestStatus.Added, r1.Status);
        Assert.Equal(ObservationIngestStatus.Deduplicated, r2.Status);

        Assert.True(tracker.TryGetTarget(VesselA, out var snap));
        Assert.NotNull(snap);
        Assert.Equal("vhf-local", snap.LastSourceId);
        Assert.Equal(pVhf, snap.LastPosition);
        Assert.Equal(["aggregator", "vhf-local"], snap.SourceIds);

        // Once outside the deduplication window, the lower-priority feed can update if VHF goes silent.
        var pLater = Wgs84Geodesy.GeodesicDestination(pVhf, 0.0, Speed.FromKnots(10).DistanceOver(TimeSpan.FromSeconds(10)).TotalMetres);
        var r3 = tracker.Ingest(MakeObs(VesselA, "aggregator", T0 + TimeSpan.FromSeconds(10), pLater, cog: 0, sogKnots: 10));
        Assert.Equal(ObservationIngestStatus.Updated, r3.Status);
        Assert.True(tracker.TryGetTarget(VesselA, out snap));
        Assert.Equal("aggregator", snap!.LastSourceId);
    }

    [Fact]
    public void Implausible_jump_rejects_single_glitch_and_relocks_after_consistent_chain()
    {
        var options = new TargetTrackerOptions
        {
            MaxPlausibleSpeed = Speed.FromKnots(50),
            JumpTolerance = Length.FromMetres(200),
            JumpRelockCount = 3,
        };
        var tracker = new TargetTracker(options);

        var seattle = new GeoPosition(47.60, -122.40);
        var tokyo = new GeoPosition(35.65, 139.75);

        Assert.Equal(ObservationIngestStatus.Added, tracker.Ingest(MakeObs(VesselA, "a", T0, seattle, cog: 0, sogKnots: 10)).Status);

        // Single glitch far away is rejected; target stays in Seattle.
        var j1 = tracker.Ingest(MakeObs(VesselA, "b", T0 + TimeSpan.FromSeconds(5), tokyo, cog: 90, sogKnots: 12));
        Assert.Equal(ObservationIngestStatus.Rejected, j1.Status);
        Assert.True(j1.Anomaly.HasFlag(TargetAnomaly.ImplausibleJump));
        Assert.True(tracker.TryGetTarget(VesselA, out var snap));
        Assert.Equal(seattle, snap!.LastPosition);

        // Second consistent fix near Tokyo flags AmbiguousIdentity but still waits for 3rd.
        var tokyo2 = Wgs84Geodesy.GeodesicDestination(tokyo, 90.0, Speed.FromKnots(12).DistanceOver(TimeSpan.FromSeconds(5)).TotalMetres);
        var j2 = tracker.Ingest(MakeObs(VesselA, "b", T0 + TimeSpan.FromSeconds(10), tokyo2, cog: 90, sogKnots: 12));
        Assert.Equal(ObservationIngestStatus.Rejected, j2.Status);
        Assert.True(j2.Anomaly.HasFlag(TargetAnomaly.AmbiguousIdentity));

        // Third consistent fix triggers re-lock in a fresh segment (no straight line across Pacific).
        var tokyo3 = Wgs84Geodesy.GeodesicDestination(tokyo2, 90.0, Speed.FromKnots(12).DistanceOver(TimeSpan.FromSeconds(5)).TotalMetres);
        var j3 = tracker.Ingest(MakeObs(VesselA, "b", T0 + TimeSpan.FromSeconds(15), tokyo3, cog: 90, sogKnots: 12));
        Assert.Equal(ObservationIngestStatus.Updated, j3.Status);
        Assert.True(j3.Anomaly.HasFlag(TargetAnomaly.AmbiguousIdentity));

        Assert.True(tracker.TryGetTarget(VesselA, out snap));
        Assert.Equal(tokyo3, snap!.LastPosition);
        Assert.Equal(2, snap.History.Count);
        Assert.Single(snap.History[0].Samples);
        Assert.Equal(seattle, snap.History[0].Samples[0].Position);
        Assert.Equal(tokyo, snap.History[1].Samples[0].Position);
    }

    [Fact]
    public void Missing_sog_and_cog_are_derived_from_consecutive_fixes()
    {
        var tracker = new TargetTracker();
        var start = new GeoPosition(47.60, -122.40);
        var expectedSpeed = Speed.FromKnots(12);
        var next = Wgs84Geodesy.GeodesicDestination(start, 90.0, expectedSpeed.DistanceOver(TimeSpan.FromSeconds(10)).TotalMetres);

        tracker.Ingest(MakeObs(VesselA, "sparse", T0, start));
        tracker.Ingest(MakeObs(VesselA, "sparse", T0 + TimeSpan.FromSeconds(10), next));

        Assert.True(tracker.TryGetTarget(VesselA, out var snap));
        Assert.NotNull(snap);
        Assert.True(snap.IsKinematicsDerived);
        Assert.NotNull(snap.SpeedOverGround);
        Assert.NotNull(snap.CourseOverGround);
        Assert.InRange(snap.SpeedOverGround!.Value.TotalKnots, 11.5, 12.5);
        Assert.InRange(snap.CourseOverGround!.Value.TotalDegrees, 89.0, 91.0);
    }

    [Fact]
    public void Stationary_gps_jitter_does_not_invent_noisy_derived_cog()
    {
        var tracker = new TargetTracker();
        var anchor = new GeoPosition(47.60, -122.40);
        // 1 metre drift over 30 seconds (~0.06 kt, below 0.3 kt stationary threshold).
        var jittered = Wgs84Geodesy.GeodesicDestination(anchor, 137.0, 1.0);

        tracker.Ingest(MakeObs(VesselA, "sparse", T0, anchor));
        tracker.Ingest(MakeObs(VesselA, "sparse", T0 + TimeSpan.FromSeconds(30), jittered));

        Assert.True(tracker.TryGetTarget(VesselA, out var snap));
        Assert.NotNull(snap);
        Assert.True(snap.IsStationary);
        Assert.Null(snap.CourseOverGround);
    }

    [Fact]
    public void Out_of_order_observation_backfills_history_without_regressing_latest_state()
    {
        var tracker = new TargetTracker();
        var p0 = new GeoPosition(47.60, -122.40);
        var p1 = Wgs84Geodesy.GeodesicDestination(p0, 0.0, 100.0);
        var p2 = Wgs84Geodesy.GeodesicDestination(p0, 0.0, 200.0);

        tracker.Ingest(MakeObs(VesselA, "sat", T0, p0, cog: 0, sogKnots: 10));
        tracker.Ingest(MakeObs(VesselA, "sat", T0 + TimeSpan.FromSeconds(40), p2, cog: 0, sogKnots: 10));

        // Delayed report at T0 + 20s arrives after T0 + 40s.
        var backfill = tracker.Ingest(MakeObs(VesselA, "sat", T0 + TimeSpan.FromSeconds(20), p1, cog: 0, sogKnots: 10));
        Assert.Equal(ObservationIngestStatus.BackfilledHistory, backfill.Status);
        Assert.Equal(TargetAnomaly.OutOfOrderTimestamp, backfill.Anomaly);

        Assert.True(tracker.TryGetTarget(VesselA, out var snap));
        Assert.NotNull(snap);
        Assert.Equal(T0 + TimeSpan.FromSeconds(40), snap.LastObserved);
        Assert.Equal(p2, snap.LastPosition);

        var samples = snap.History.Single().Samples;
        Assert.Equal(3, samples.Count);
        Assert.Equal(T0, samples[0].Timestamp);
        Assert.Equal(T0 + TimeSpan.FromSeconds(20), samples[1].Timestamp);
        Assert.Equal(T0 + TimeSpan.FromSeconds(40), samples[2].Timestamp);
    }

    [Fact]
    public void Sweep_transitions_moving_and_stationary_targets_adaptively_and_expires_lost()
    {
        var clock = new FakeTimeProvider(T0);
        var tracker = new TargetTracker(TargetTrackerOptions.Default, clock);

        var moving = TargetId.ForMmsi(111111111);
        var anchored = TargetId.ForMmsi(222222222);

        tracker.Ingest(MakeObs(moving, "feed", T0, new GeoPosition(47.60, -122.40), cog: 0, sogKnots: 12));
        tracker.Ingest(MakeObs(anchored, "feed", T0, new GeoPosition(47.62, -122.40), cog: null, sogKnots: 0, isStationaryStatus: true));

        // At +50 s: moving enters Coasting (threshold 45 s), anchored remains Active.
        clock.Advance(TimeSpan.FromSeconds(50));
        var s1 = tracker.Sweep();
        Assert.Equal([moving], s1.TransitionedIds);
        Assert.Empty(s1.ExpiredIds);
        Assert.True(tracker.TryGetTarget(moving, out var mSnap));
        Assert.Equal(TargetLifecycleState.Coasting, mSnap!.LifecycleState);
        Assert.True(tracker.TryGetTarget(anchored, out var aSnap));
        Assert.Equal(TargetLifecycleState.Active, aSnap!.LifecycleState);

        // At +3 min 10 s: moving enters Lost (3 min), anchored enters Sleeping (3 min).
        clock.Advance(TimeSpan.FromSeconds(140));
        var s2 = tracker.Sweep();
        Assert.Contains(moving, s2.TransitionedIds);
        Assert.Contains(anchored, s2.TransitionedIds);
        Assert.True(tracker.TryGetTarget(moving, out mSnap));
        Assert.Equal(TargetLifecycleState.Lost, mSnap!.LifecycleState);
        Assert.True(tracker.TryGetTarget(anchored, out aSnap));
        Assert.Equal(TargetLifecycleState.Sleeping, aSnap!.LifecycleState);

        // At +5 min 10 s: moving expires (3 min lost + 2 min expire), anchored still Sleeping.
        clock.Advance(TimeSpan.FromMinutes(2));
        var s3 = tracker.Sweep();
        Assert.Equal([moving], s3.ExpiredIds);
        Assert.False(tracker.TryGetTarget(moving, out _));
        Assert.True(tracker.TryGetTarget(anchored, out _));

        // At +8 min 10 s: anchored expires (6 min lost + 2 min expire).
        clock.Advance(TimeSpan.FromMinutes(3));
        var s4 = tracker.Sweep();
        Assert.Equal([anchored], s4.ExpiredIds);
        Assert.Equal(0, tracker.Count);
    }

    private static TargetObservation MakeObs(
        TargetId id,
        string sourceId,
        DateTimeOffset timestamp,
        GeoPosition pos,
        double? cog = null,
        double? sogKnots = null,
        double? rot = null,
        bool isStationaryStatus = false) =>
        new()
        {
            Id = id,
            SourceId = sourceId,
            Timestamp = timestamp,
            Position = pos,
            CourseOverGround = cog is { } c ? Angle.FromDegrees(c) : null,
            SpeedOverGround = sogKnots is { } s ? Speed.FromKnots(s) : null,
            RateOfTurnDegPerMin = rot,
            IsStationaryStatus = isStationaryStatus,
        };
}
