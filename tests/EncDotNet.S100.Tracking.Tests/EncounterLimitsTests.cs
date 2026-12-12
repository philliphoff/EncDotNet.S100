using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Tests;

public sealed class EncounterLimitsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Presets_clear_beyond_their_limits()
    {
        AssertLimits(EncounterThresholds.Harbour, 0.2, 6, 0.26, 7.2);
        AssertLimits(EncounterThresholds.Default, 0.5, 15, 0.65, 18);
        AssertLimits(EncounterThresholds.Coastal, 1.0, 20, 1.3, 24);
    }

    [Fact]
    public void Long_limits_extend_the_prediction_and_crossing_ahead_is_optional()
    {
        var thresholds = EncounterThresholds.ForLimits(Length.FromNauticalMiles(2), TimeSpan.FromMinutes(60), includeCrossingAhead: false);

        Assert.Equal(TimeSpan.FromMinutes(72), thresholds.LookaheadHorizon);
        Assert.Null(thresholds.MinBowCrossingRange);
        Assert.Throws<ArgumentOutOfRangeException>(() => EncounterThresholds.ForLimits(Length.FromMetres(0), TimeSpan.FromMinutes(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => EncounterThresholds.ForLimits(Length.FromMetres(1), TimeSpan.Zero));
    }

    [Fact]
    public void SetSourcePriorities_applies_from_the_next_observation()
    {
        var tracker = new TargetTracker(new TargetTrackerOptions { SourcePriorities = new Dictionary<string, int> { ["a"] = 2, ["b"] = 1 } });
        tracker.Ingest(Observation("a", 0));
        Assert.Equal(ObservationIngestStatus.Deduplicated, tracker.Ingest(Observation("b", 1)).Status);

        tracker.SetSourcePriorities(new Dictionary<string, int> { ["a"] = 1, ["b"] = 2 });

        Assert.Equal(ObservationIngestStatus.Updated, tracker.Ingest(Observation("b", 2)).Status);
    }

    private static TargetObservation Observation(string source, int seconds) => new()
    {
        Id = TargetId.ForMmsi(366000001),
        SourceId = source,
        Timestamp = T0 + TimeSpan.FromSeconds(seconds),
        Position = new GeoPosition(47.6, -122.4),
    };

    private static void AssertLimits(EncounterThresholds thresholds, double cpa, double tcpa, double exitCpa, double exitTcpa)
    {
        Assert.Equal(cpa, thresholds.MaxCpa.TotalNauticalMiles, 6);
        Assert.Equal(tcpa, thresholds.MaxTcpa.TotalMinutes, 6);
        Assert.Equal(exitCpa, thresholds.ExitCpa.TotalNauticalMiles, 6);
        Assert.Equal(exitTcpa, thresholds.ExitTcpa.TotalMinutes, 6);
        Assert.Equal(cpa, thresholds.MinBowCrossingRange?.TotalNauticalMiles ?? 0, 6);
    }
}
