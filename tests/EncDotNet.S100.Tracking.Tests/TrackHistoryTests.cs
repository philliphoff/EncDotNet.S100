using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Tests;

public sealed class TrackHistoryTests
{
    private static readonly DateTimeOffset T0 = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly TargetId Vessel = TargetId.ForMmsi(366123456);

    [Fact]
    public void Straight_line_samples_are_thinned_while_preserving_periodic_ticks_and_tip()
    {
        var options = new TargetTrackerOptions
        {
            HistoryThinningMaxInterval = TimeSpan.FromSeconds(60),
            HistoryThinningCourseDelta = Angle.FromDegrees(5),
            HistoryThinningCrossTrackError = Length.FromMetres(20),
        };
        var tracker = new TargetTracker(options);

        var start = new GeoPosition(47.60, -122.40);
        var speed = Speed.FromKnots(10);

        // 30 fixes, 2 seconds apart (total 58 seconds) in a dead-straight north line.
        for (var i = 0; i < 30; i++)
        {
            var elapsed = TimeSpan.FromSeconds(i * 2);
            var pos = Wgs84Geodesy.GeodesicDestination(start, 0.0, speed.DistanceOver(elapsed).TotalMetres);
            tracker.Ingest(new TargetObservation
            {
                Id = Vessel,
                SourceId = "vhf",
                Timestamp = T0 + elapsed,
                Position = pos,
                CourseOverGround = Angle.FromDegrees(0),
                SpeedOverGround = speed,
            });
        }

        var history = tracker.GetHistory(Vessel);
        Assert.Single(history);
        // Only the initial anchor and latest tip are needed for a 58 s straight line!
        Assert.Equal(2, history[0].Samples.Count);
        Assert.Equal(T0, history[0].StartTime);
        Assert.Equal(T0 + TimeSpan.FromSeconds(58), history[0].EndTime);
    }

    [Fact]
    public void Course_change_commits_turn_vertex_in_history()
    {
        var tracker = new TargetTracker();
        var p0 = new GeoPosition(47.60, -122.40);
        var speed = Speed.FromKnots(10);
        var p1 = Wgs84Geodesy.GeodesicDestination(p0, 0.0, speed.DistanceOver(TimeSpan.FromSeconds(10)).TotalMetres);
        var p2 = Wgs84Geodesy.GeodesicDestination(p1, 90.0, speed.DistanceOver(TimeSpan.FromSeconds(10)).TotalMetres);

        tracker.Ingest(Obs(T0, p0, 0, speed));
        tracker.Ingest(Obs(T0 + TimeSpan.FromSeconds(10), p1, 0, speed));
        tracker.Ingest(Obs(T0 + TimeSpan.FromSeconds(20), p2, 90, speed));

        var samples = tracker.GetHistory(Vessel).Single().Samples;
        Assert.Equal(3, samples.Count);
        Assert.Equal(p1, samples[1].Position);
    }

    [Fact]
    public void Reporting_gap_splits_history_into_separate_segments()
    {
        var options = new TargetTrackerOptions
        {
            HistoryGapThreshold = TimeSpan.FromMinutes(3),
            HistoryRetention = TimeSpan.FromMinutes(30),
        };
        var tracker = new TargetTracker(options);

        var p0 = new GeoPosition(47.60, -122.40);
        var speed = Speed.FromKnots(10);
        var p1 = Wgs84Geodesy.GeodesicDestination(p0, 0.0, speed.DistanceOver(TimeSpan.FromSeconds(30)).TotalMetres);
        var p2 = Wgs84Geodesy.GeodesicDestination(p1, 0.0, speed.DistanceOver(TimeSpan.FromMinutes(6)).TotalMetres);
        var p3 = Wgs84Geodesy.GeodesicDestination(p2, 0.0, speed.DistanceOver(TimeSpan.FromSeconds(30)).TotalMetres);

        tracker.Ingest(Obs(T0, p0, 0, speed));
        tracker.Ingest(Obs(T0 + TimeSpan.FromSeconds(30), p1, 0, speed));
        // 6-minute gap exceeds 3-minute HistoryGapThreshold.
        tracker.Ingest(Obs(T0 + TimeSpan.FromMinutes(6) + TimeSpan.FromSeconds(30), p2, 0, speed));
        tracker.Ingest(Obs(T0 + TimeSpan.FromMinutes(7), p3, 0, speed));

        var segments = tracker.GetHistory(Vessel);
        Assert.Equal(2, segments.Count);
        Assert.Equal(T0, segments[0].StartTime);
        Assert.Equal(T0 + TimeSpan.FromSeconds(30), segments[0].EndTime);
        Assert.Equal(T0 + TimeSpan.FromMinutes(6) + TimeSpan.FromSeconds(30), segments[1].StartTime);
        Assert.Equal(T0 + TimeSpan.FromMinutes(7), segments[1].EndTime);
    }

    [Fact]
    public void GetHistory_with_window_trims_to_requested_lookback()
    {
        var options = new TargetTrackerOptions
        {
            HistoryThinningMaxInterval = TimeSpan.FromMinutes(1),
            HistoryRetention = TimeSpan.FromMinutes(30),
        };
        var tracker = new TargetTracker(options);

        var pos = new GeoPosition(47.60, -122.40);
        var speed = Speed.FromKnots(10);
        for (var min = 0; min <= 10; min++)
        {
            var p = Wgs84Geodesy.GeodesicDestination(pos, 0.0, speed.DistanceOver(TimeSpan.FromMinutes(min)).TotalMetres);
            tracker.Ingest(Obs(T0 + TimeSpan.FromMinutes(min), p, 0, speed));
        }

        var last3Min = tracker.GetHistory(Vessel, TimeSpan.FromMinutes(3));
        Assert.Single(last3Min);
        Assert.True(last3Min[0].StartTime >= T0 + TimeSpan.FromMinutes(7));
        Assert.Equal(T0 + TimeSpan.FromMinutes(10), last3Min[0].EndTime);
    }

    [Fact]
    public void History_respects_max_samples_bound()
    {
        var options = new TargetTrackerOptions
        {
            HistoryThinningMaxInterval = TimeSpan.FromSeconds(1),
            MaxHistorySamplesPerTarget = 5,
        };
        var tracker = new TargetTracker(options);

        var start = new GeoPosition(47.60, -122.40);
        var speed = Speed.FromKnots(10);
        for (var i = 0; i < 20; i++)
        {
            var elapsed = TimeSpan.FromSeconds(i * 5);
            var p = Wgs84Geodesy.GeodesicDestination(start, 0.0, speed.DistanceOver(elapsed).TotalMetres);
            tracker.Ingest(Obs(T0 + elapsed, p, 0, speed));
        }

        var totalSamples = tracker.GetHistory(Vessel).Sum(s => s.Samples.Count);
        Assert.Equal(5, totalSamples);
    }

    private static TargetObservation Obs(DateTimeOffset time, GeoPosition pos, double cog, Speed sog) =>
        new()
        {
            Id = Vessel,
            SourceId = "vhf",
            Timestamp = time,
            Position = pos,
            CourseOverGround = Angle.FromDegrees(cog),
            SpeedOverGround = sog,
        };
}
