using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Tests;

public sealed class EncounterAlertTrackerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly TargetId Target = TargetId.ForMmsi(366888888);

    [Fact]
    public void Alert_requires_debounce_dwell_and_holds_inside_hysteresis_band()
    {
        var thresholds = new EncounterThresholds
        {
            MaxCpa = Length.FromNauticalMiles(0.5),
            ExitCpa = Length.FromNauticalMiles(0.65),
            MaxTcpa = TimeSpan.FromMinutes(15),
            ExitTcpa = TimeSpan.FromMinutes(18),
            AlertDebounce = TimeSpan.FromSeconds(5),
        };
        var tracker = new EncounterAlertTracker(thresholds);

        // Single brief dangerous spike does NOT raise an active alert yet.
        var active0 = tracker.Update(T0, [MakeAssessment(T0, cpaNm: 0.4, tcpaMin: 8, isDangerous: true)]);
        Assert.Empty(active0);

        // Still dangerous after 5 s debounce -> confirmed Alerting.
        var active1 = tracker.Update(T0 + TimeSpan.FromSeconds(5), [MakeAssessment(T0 + TimeSpan.FromSeconds(5), cpaNm: 0.4, tcpaMin: 8, isDangerous: true)]);
        var alert = Assert.Single(active1);
        Assert.Equal(EncounterAlertState.Alerting, alert.State);
        Assert.Equal(T0 + TimeSpan.FromSeconds(5), alert.TriggeredAt);

        // Jitter into hysteresis band (0.55 NM: above 0.50 enter, below 0.65 exit) keeps alert firmly Alerting.
        var active2 = tracker.Update(T0 + TimeSpan.FromSeconds(15), [MakeAssessment(T0 + TimeSpan.FromSeconds(15), cpaNm: 0.55, tcpaMin: 9, isDangerous: false)]);
        alert = Assert.Single(active2);
        Assert.Equal(EncounterAlertState.Alerting, alert.State);

        // Moves outside ExitCpa (0.80 NM): enters PendingClear first, still visible until debounce elapses.
        var active3 = tracker.Update(T0 + TimeSpan.FromSeconds(20), [MakeAssessment(T0 + TimeSpan.FromSeconds(20), cpaNm: 0.80, tcpaMin: 9, isDangerous: false)]);
        alert = Assert.Single(active3);
        Assert.Equal(EncounterAlertState.PendingClear, alert.State);

        // After 5 s outside exit band, clears cleanly.
        var active4 = tracker.Update(T0 + TimeSpan.FromSeconds(25), [MakeAssessment(T0 + TimeSpan.FromSeconds(25), cpaNm: 0.85, tcpaMin: 9, isDangerous: false)]);
        Assert.Empty(active4);
        Assert.Empty(tracker.ActiveAlerts);
    }

    private static EncounterAssessment MakeAssessment(DateTimeOffset time, double cpaNm, double tcpaMin, bool isDangerous) =>
        new()
        {
            ReferenceId = TargetId.OwnShip,
            TargetId = Target,
            EvaluatedAt = time,
            CurrentRange = Length.FromNauticalMiles(2.0),
            TrueBearing = Angle.FromDegrees(45),
            RelativeBearing = Angle.FromDegrees(45),
            Cpa = Length.FromNauticalMiles(cpaNm),
            Tcpa = TimeSpan.FromMinutes(tcpaMin),
            IsApproaching = tcpaMin > 0,
            ReferencePositionAtCpa = new GeoPosition(47.61, -122.40),
            TargetPositionAtCpa = new GeoPosition(47.61, -122.39),
            ColregsKind = ColregsEncounterKind.CrossingGiveWay,
            IsDangerous = isDangerous,
        };
}
