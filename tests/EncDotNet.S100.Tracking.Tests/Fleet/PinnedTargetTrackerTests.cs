using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Tests.Fleet;

public sealed class PinnedTargetTrackerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly TargetId PinnedVessel = TargetId.ForMmsi(366111222);
    private static readonly TargetId UnpinnedVessel = TargetId.ForMmsi(366333444);

    [Fact]
    public void Pinned_target_transitions_to_silent_instead_of_expiring()
    {
        var options = new TargetTrackerOptions
        {
            MovingCoastingAfter = TimeSpan.FromSeconds(45),
            MovingLostAfter = TimeSpan.FromMinutes(3),
            ExpireAfterLost = TimeSpan.FromMinutes(2),
        };
        var tracker = new TargetTracker(options);
        tracker.SetPinnedTargets([PinnedVessel]);

        Assert.True(tracker.IsPinned(PinnedVessel));
        Assert.False(tracker.IsPinned(UnpinnedVessel));
        Assert.Single(tracker.PinnedTargets);
        Assert.Contains(PinnedVessel, tracker.PinnedTargets);

        var pos = new GeoPosition(47.60, -122.40);
        tracker.Ingest(MakeObs(PinnedVessel, T0, pos, cog: 90, sogKnots: 12));
        tracker.Ingest(MakeObs(UnpinnedVessel, T0, new GeoPosition(47.61, -122.41), cog: 180, sogKnots: 10));

        // Past MovingLostAfter + ExpireAfterLost (5 min): unpinned expires, pinned becomes Silent.
        var sweep = tracker.Sweep(T0 + TimeSpan.FromMinutes(6));

        Assert.Contains(UnpinnedVessel, sweep.ExpiredIds);
        Assert.DoesNotContain(PinnedVessel, sweep.ExpiredIds);
        Assert.Contains(PinnedVessel, sweep.TransitionedIds);

        Assert.False(tracker.TryGetTarget(UnpinnedVessel, out _));
        Assert.True(tracker.TryGetTarget(PinnedVessel, out var pinnedSnap));
        Assert.NotNull(pinnedSnap);
        Assert.Equal(TargetLifecycleState.Silent, pinnedSnap.LifecycleState);
        Assert.Equal(pos, pinnedSnap.LastPosition);

        // Subsequent sweeps keep the pinned vessel in Silent without re-emitting a transition.
        var secondSweep = tracker.Sweep(T0 + TimeSpan.FromHours(2));
        Assert.False(secondSweep.HasChanges);
        Assert.True(tracker.TryGetTarget(PinnedVessel, out pinnedSnap));
        Assert.NotNull(pinnedSnap);
        Assert.Equal(TargetLifecycleState.Silent, pinnedSnap.LifecycleState);
    }

    [Fact]
    public void Pinned_target_retains_24h_history_beyond_standard_retention()
    {
        var options = new TargetTrackerOptions
        {
            HistoryRetention = TimeSpan.FromMinutes(30),
            PinnedHistoryRetention = TimeSpan.FromHours(24),
            HistoryThinningMaxInterval = TimeSpan.FromMinutes(1),
            HistoryGapThreshold = TimeSpan.FromHours(1),
        };
        var tracker = new TargetTracker(options);
        tracker.SetPinnedTargets([PinnedVessel]);

        var start = new GeoPosition(47.60, -122.40);
        // Feed observations spaced 30 minutes apart over 6 hours.
        for (var i = 0; i <= 12; i++)
        {
            var elapsed = TimeSpan.FromMinutes(30 * i);
            var distMetres = Speed.FromKnots(10).DistanceOver(elapsed).TotalMetres;
            var pos = Wgs84Geodesy.GeodesicDestination(start, 90.0, distMetres);
            var t = T0 + elapsed;

            tracker.Ingest(MakeObs(PinnedVessel, t, pos, cog: 90, sogKnots: 10));
            tracker.Ingest(MakeObs(UnpinnedVessel, t, pos, cog: 90, sogKnots: 10));
        }

        Assert.True(tracker.TryGetTarget(PinnedVessel, out var pinnedSnap));
        Assert.True(tracker.TryGetTarget(UnpinnedVessel, out var unpinnedSnap));
        Assert.NotNull(pinnedSnap);
        Assert.NotNull(unpinnedSnap);

        var pinnedSamples = pinnedSnap.History.SelectMany(s => s.Samples).ToList();
        var unpinnedSamples = unpinnedSnap.History.SelectMany(s => s.Samples).ToList();

        // Pinned retains the full 6-hour history (well within 24h); unpinned pruned everything older than 30m.
        Assert.Equal(T0, pinnedSamples[0].Timestamp);
        Assert.True(pinnedSamples.Count > unpinnedSamples.Count);
        Assert.True(unpinnedSamples[0].Timestamp >= T0 + TimeSpan.FromHours(6) - options.HistoryRetention);

        // Sweeping at +25h prunes samples older than 24h while keeping the target itself Silent.
        tracker.Sweep(T0 + TimeSpan.FromHours(25));
        Assert.True(tracker.TryGetTarget(PinnedVessel, out var afterLongSilence));
        Assert.NotNull(afterLongSilence);
        Assert.Equal(TargetLifecycleState.Silent, afterLongSilence.LifecycleState);

        var remaining = afterLongSilence.History.SelectMany(s => s.Samples).ToList();
        Assert.All(remaining, s => Assert.True(s.Timestamp >= T0 + TimeSpan.FromHours(1)));
    }

    [Fact]
    public void Unpinning_silent_target_allows_next_sweep_to_expire_it()
    {
        var tracker = new TargetTracker();
        tracker.SetPinnedTargets([PinnedVessel]);

        tracker.Ingest(MakeObs(PinnedVessel, T0, new GeoPosition(47.60, -122.40), cog: 90, sogKnots: 10));
        tracker.Sweep(T0 + TimeSpan.FromMinutes(10));

        Assert.True(tracker.TryGetTarget(PinnedVessel, out var snap));
        Assert.NotNull(snap);
        Assert.Equal(TargetLifecycleState.Silent, snap.LifecycleState);

        // Unpin and sweep again -> target expires.
        tracker.SetPinnedTargets([]);
        Assert.False(tracker.IsPinned(PinnedVessel));

        var sweep = tracker.Sweep(T0 + TimeSpan.FromMinutes(11));
        Assert.Contains(PinnedVessel, sweep.ExpiredIds);
        Assert.False(tracker.TryGetTarget(PinnedVessel, out _));
    }

    [Fact]
    public void Silent_target_projection_holds_at_last_position_without_extrapolating()
    {
        var tracker = new TargetTracker();
        tracker.SetPinnedTargets([PinnedVessel]);

        var lastPos = new GeoPosition(47.60, -122.40);
        tracker.Ingest(MakeObs(PinnedVessel, T0, lastPos, cog: 90, sogKnots: 15));
        tracker.Sweep(T0 + TimeSpan.FromMinutes(10));

        Assert.True(tracker.TryGetTarget(PinnedVessel, out var silentSnap));
        Assert.NotNull(silentSnap);
        Assert.Equal(TargetLifecycleState.Silent, silentSnap.LifecycleState);

        var projected = TargetKinematics.Project(silentSnap, T0 + TimeSpan.FromMinutes(20), tracker.Options);

        Assert.Equal(TargetLifecycleState.Silent, projected.LifecycleState);
        Assert.Equal(lastPos, projected.Position);
        Assert.False(projected.IsExtrapolated);
        Assert.False(projected.IsTurnProjected);
        Assert.Equal(TimeSpan.FromMinutes(20), projected.CoastingDuration);

        var path = TargetKinematics.SamplePredictedPath(
            silentSnap,
            TimeSpan.FromMinutes(10),
            TimeSpan.FromMinutes(1),
            tracker.Options);
        Assert.Single(path);
        Assert.Equal(lastPos, path[0]);
    }

    private static TargetObservation MakeObs(
        TargetId id,
        DateTimeOffset timestamp,
        GeoPosition position,
        double? cog = null,
        double? sogKnots = null) =>
        new()
        {
            Id = id,
            SourceId = "ais-vhf",
            Timestamp = timestamp,
            Position = position,
            CourseOverGround = cog is { } c ? Angle.FromDegrees(c) : null,
            SpeedOverGround = sogKnots is { } s ? Speed.FromKnots(s) : null,
        };
}
