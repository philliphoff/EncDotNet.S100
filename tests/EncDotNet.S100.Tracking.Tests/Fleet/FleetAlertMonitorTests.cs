using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Tracking.Voyage;

namespace EncDotNet.S100.Tracking.Tests.Fleet;

public sealed class FleetAlertMonitorTests
{
    private static readonly DateTimeOffset T0 = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly ImoNumber ImoAlpha = new(9074729);
    private static readonly ImoNumber ImoBravo = new(9321483);
    private static readonly ImoNumber ImoCharlie = new(9454436);
    private static readonly VesselKey KeyAlpha = VesselKey.ForImo(ImoAlpha);
    private static readonly VesselKey KeyBravo = VesselKey.ForImo(ImoBravo);
    private static readonly VesselKey KeyCharlie = VesselKey.ForImo(ImoCharlie);

    [Fact]
    public void Default_options_enable_high_signal_kinds_and_disable_opt_in_kinds()
    {
        var options = FleetAlertOptions.Default;

        Assert.True(options.IsEnabled(FleetAlertKind.VoyageDiverted));
        Assert.True(options.IsEnabled(FleetAlertKind.VoyageOffTrack));
        Assert.True(options.IsEnabled(FleetAlertKind.VoyageSignalLost));
        Assert.True(options.IsEnabled(FleetAlertKind.VoyageRiskAdded));
        Assert.True(options.IsEnabled(FleetAlertKind.VoyageRiskWorsened));
        Assert.True(options.IsEnabled(FleetAlertKind.MmsiRebound));
        Assert.True(options.IsEnabled(FleetAlertKind.UkcBreach));
        Assert.True(options.IsEnabled(FleetAlertKind.GroundingAhead));

        Assert.False(options.IsEnabled(FleetAlertKind.VoyageDelayed));
        Assert.False(options.IsEnabled(FleetAlertKind.DraftDiscrepancy));
        Assert.False(options.IsEnabled(FleetAlertKind.VesselSilent));
        Assert.False(options.IsEnabled(FleetAlertKind.VoyageArrived));

        Assert.Equal(FleetAlertSeverity.Warning, options.MinimumRiskSeverity);
        Assert.Equal(TimeSpan.FromHours(1), options.DefaultMuteDuration);
        Assert.Equal(TimeSpan.Zero, options.SilenceThreshold);
    }

    [Fact]
    public void Options_and_risk_input_validate_arguments()
    {
        Assert.Throws<ArgumentNullException>(() => new FleetAlertOptions { EnabledKinds = null! });
        Assert.Throws<ArgumentOutOfRangeException>(() => new FleetAlertOptions { MinimumRiskSeverity = (FleetAlertSeverity)99 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new FleetAlertOptions { DefaultMuteDuration = TimeSpan.Zero });
        Assert.Throws<ArgumentOutOfRangeException>(() => new FleetAlertOptions { DefaultMuteDuration = TimeSpan.FromSeconds(-1) });
        Assert.Throws<ArgumentOutOfRangeException>(() => new FleetAlertOptions { SilenceThreshold = TimeSpan.FromSeconds(-1) });

        Assert.Throws<ArgumentOutOfRangeException>(() => new FleetVoyageRiskInput
        {
            VesselKey = KeyAlpha,
            EvaluatedAt = T0,
            AddedCount = -1,
        });
        Assert.Throws<ArgumentOutOfRangeException>(() => new FleetVoyageRiskInput
        {
            VesselKey = KeyAlpha,
            EvaluatedAt = T0,
            WorsenedCount = -1,
        });
        Assert.Throws<ArgumentOutOfRangeException>(() => new FleetVoyageRiskInput
        {
            VesselKey = KeyAlpha,
            EvaluatedAt = T0,
            WorstSeverity = (FleetAlertSeverity)42,
        });
        Assert.Throws<ArgumentOutOfRangeException>(() => new FleetVesselUkcStatus
        {
            VesselKey = KeyAlpha,
            EvaluatedAt = T0,
            TimeToReach = TimeSpan.FromSeconds(-1),
        });
    }

    [Fact]
    public void Opt_in_kinds_do_not_fire_under_default_options_and_fire_when_enabled()
    {
        var defaultMonitor = new FleetAlertMonitor();
        var allMonitor = new FleetAlertMonitor(new FleetAlertOptions
        {
            EnabledKinds = FleetAlertOptions.AllKinds,
        });

        var memberLive = MakeMember(KeyAlpha, "MV Alpha", FleetVesselPresence.Live, draftDiscrepancy: Depth.FromMetres(0.9));
        var fleet1 = MakeFleet("f1", "North Sea", T0, memberLive);
        var delayedVoyage = MakeAssessment(
            KeyAlpha,
            "v1",
            VoyageStatus.OnTrack,
            T0,
            isDelayed: true,
            scheduleVariance: TimeSpan.FromMinutes(45));
        var arrivedVoyage = MakeAssessment(
            KeyBravo,
            "v2",
            VoyageStatus.Arrived,
            T0);

        // Tick 1: Alpha is live with draft discrepancy + delayed; Bravo arrived.
        var defaultSnap1 = defaultMonitor.Evaluate(T0, [fleet1], [delayedVoyage, arrivedVoyage]);
        Assert.Empty(defaultSnap1.Alerts);

        var allSnap1 = allMonitor.Evaluate(T0, [fleet1], [delayedVoyage, arrivedVoyage]);
        Assert.Equal(3, allSnap1.Alerts.Count);
        Assert.Contains(allSnap1.Alerts, a => a.Kind == FleetAlertKind.DraftDiscrepancy && a.DraftDiscrepancy == Depth.FromMetres(0.9));
        Assert.Contains(allSnap1.Alerts, a => a.Kind == FleetAlertKind.VoyageDelayed && a.ScheduleVariance == TimeSpan.FromMinutes(45));
        Assert.Contains(allSnap1.Alerts, a => a.Kind == FleetAlertKind.VoyageArrived && a.Severity == FleetAlertSeverity.Info);

        // Tick 2: Alpha transitions Live -> Silent.
        var memberSilent = MakeMember(
            KeyAlpha,
            "MV Alpha",
            FleetVesselPresence.Silent,
            silenceDuration: TimeSpan.FromMinutes(12));
        var fleet2 = MakeFleet("f1", "North Sea", T0 + TimeSpan.FromMinutes(12), memberSilent);

        var defaultSnap2 = defaultMonitor.Evaluate(T0 + TimeSpan.FromMinutes(12), [fleet2]);
        Assert.Empty(defaultSnap2.Alerts);

        var allSnap2 = allMonitor.Evaluate(T0 + TimeSpan.FromMinutes(12), [fleet2]);
        var silentAlert = Assert.Single(allSnap2.Alerts);
        Assert.Equal(FleetAlertKind.VesselSilent, silentAlert.Kind);
        Assert.Equal(FleetAlertSeverity.Warning, silentAlert.Severity);
        Assert.Equal(TimeSpan.FromMinutes(12), silentAlert.SilenceDuration);
    }

    [Fact]
    public void High_signal_voyage_and_risk_alert_kinds_populate_structured_payloads()
    {
        var monitor = new FleetAlertMonitor();
        var posAlpha = new GeoPosition(52.0, 4.0);
        var posBravo = new GeoPosition(52.5, 4.5);
        var posCharlie = new GeoPosition(53.0, 5.0);

        var fleet = MakeFleet(
            "f1",
            "North Sea",
            T0,
            MakeMember(KeyAlpha, "MV Alpha", FleetVesselPresence.Live, position: posAlpha),
            MakeMember(KeyBravo, "MV Bravo", FleetVesselPresence.Live, position: posBravo),
            MakeMember(KeyCharlie, "MV Charlie", FleetVesselPresence.Silent, position: posCharlie, silenceDuration: TimeSpan.FromMinutes(25)));

        var voyages = new[]
        {
            MakeAssessment(KeyAlpha, "voyage-a", VoyageStatus.Diverted, T0, crossTrackMetres: 4500.0, routeName: "Rotterdam - Dover"),
            MakeAssessment(KeyBravo, "voyage-b", VoyageStatus.OffTrack, T0, crossTrackMetres: -650.0, routeName: "Dover - Hull"),
            MakeAssessment(KeyCharlie, "voyage-c", VoyageStatus.SignalLost, T0, routeName: "Hull - Oslo", silenceDuration: TimeSpan.FromMinutes(25)),
        };

        var risks = new[]
        {
            new FleetVoyageRiskInput
            {
                VesselKey = KeyBravo,
                RouteId = "voyage-b",
                RouteName = "Dover - Hull",
                EvaluatedAt = T0,
                AddedFindingKeys = ["s124.warn.1", "ukc.low.2"],
                WorsenedFindingKeys = ["weather.wind.1"],
                WorstAddedSeverity = FleetAlertSeverity.Critical,
                WorstWorsenedSeverity = FleetAlertSeverity.Warning,
                Summary = "2 new warnings ahead",
            },
        };

        var snapshot = monitor.Evaluate(T0, [fleet], voyages, risks);

        Assert.Equal(5, snapshot.Alerts.Count);
        Assert.Equal(5, snapshot.UnacknowledgedCount);
        Assert.Equal(FleetAlertSeverity.Critical, snapshot.WorstUnacknowledgedSeverity);

        var diverted = Assert.Single(snapshot.Alerts, a => a.Kind == FleetAlertKind.VoyageDiverted);
        Assert.Equal(FleetAlertSeverity.Critical, diverted.Severity);
        Assert.Equal("MV Alpha", diverted.VesselName);
        Assert.Equal(["f1"], diverted.FleetIds);
        Assert.Equal(posAlpha, diverted.Position);
        Assert.Equal(Length.FromMetres(4500.0), diverted.CrossTrackError);
        Assert.Equal("voyage-a", diverted.RouteId);
        Assert.Equal("Rotterdam - Dover", diverted.RouteName);

        var offTrack = Assert.Single(snapshot.Alerts, a => a.Kind == FleetAlertKind.VoyageOffTrack);
        Assert.Equal(FleetAlertSeverity.Warning, offTrack.Severity);
        Assert.Equal(Length.FromMetres(-650.0), offTrack.CrossTrackError);

        var signalLost = Assert.Single(snapshot.Alerts, a => a.Kind == FleetAlertKind.VoyageSignalLost);
        Assert.Equal(FleetAlertSeverity.Warning, signalLost.Severity);
        Assert.Equal(TimeSpan.FromMinutes(25), signalLost.SilenceDuration);
        Assert.Equal(posCharlie, signalLost.Position);

        var riskAdded = Assert.Single(snapshot.Alerts, a => a.Kind == FleetAlertKind.VoyageRiskAdded);
        Assert.Equal(FleetAlertSeverity.Critical, riskAdded.Severity);
        Assert.Equal(2, riskAdded.RiskFindingCount);
        Assert.Equal("2 new warnings ahead", riskAdded.Summary);

        var riskWorsened = Assert.Single(snapshot.Alerts, a => a.Kind == FleetAlertKind.VoyageRiskWorsened);
        Assert.Equal(FleetAlertSeverity.Warning, riskWorsened.Severity);
        Assert.Equal(1, riskWorsened.RiskFindingCount);
    }

    [Fact]
    public void Startup_silent_vessels_do_not_flood_and_only_active_to_silent_transitions_alert()
    {
        var monitor = new FleetAlertMonitor(new FleetAlertOptions
        {
            EnabledKinds = FleetAlertOptions.AllKinds,
        });

        // Tick 0: Alpha is already Silent (restored from IVesselLastKnownStore),
        // Bravo is Unheard, Charlie is Stale.
        var tick0 = MakeFleet(
            "f1",
            "North Sea",
            T0,
            MakeMember(KeyAlpha, "MV Alpha", FleetVesselPresence.Silent, silenceDuration: TimeSpan.FromHours(4)),
            MakeMember(KeyBravo, "MV Bravo", FleetVesselPresence.Unheard),
            MakeMember(KeyCharlie, "MV Charlie", FleetVesselPresence.Stale, silenceDuration: TimeSpan.FromMinutes(2)));

        var snap0 = monitor.Evaluate(T0, [tick0]);
        Assert.Empty(snap0.Alerts);

        // Tick 1: Alpha remains Silent, Bravo becomes Silent (never active), Charlie transitions Stale -> Silent.
        var t1 = T0 + TimeSpan.FromMinutes(10);
        var tick1 = MakeFleet(
            "f1",
            "North Sea",
            t1,
            MakeMember(KeyAlpha, "MV Alpha", FleetVesselPresence.Silent, silenceDuration: TimeSpan.FromHours(4) + TimeSpan.FromMinutes(10)),
            MakeMember(KeyBravo, "MV Bravo", FleetVesselPresence.Silent, silenceDuration: TimeSpan.FromMinutes(10)),
            MakeMember(KeyCharlie, "MV Charlie", FleetVesselPresence.Silent, silenceDuration: TimeSpan.FromMinutes(12)));

        var snap1 = monitor.Evaluate(t1, [tick1]);
        var charlieAlert = Assert.Single(snap1.Alerts);
        Assert.Equal(KeyCharlie, charlieAlert.VesselKey);
        Assert.Equal(FleetAlertKind.VesselSilent, charlieAlert.Kind);

        // Tick 2: Alpha comes Live; Charlie returns Live (auto-clears Charlie's silent alert).
        var t2 = T0 + TimeSpan.FromMinutes(20);
        var tick2 = MakeFleet(
            "f1",
            "North Sea",
            t2,
            MakeMember(KeyAlpha, "MV Alpha", FleetVesselPresence.Live),
            MakeMember(KeyCharlie, "MV Charlie", FleetVesselPresence.Live));

        var snap2 = monitor.Evaluate(t2, [tick2]);
        Assert.Empty(snap2.Alerts);

        // Tick 3: Alpha transitions Live -> Silent -> NOW it fires VesselSilent!
        var t3 = T0 + TimeSpan.FromMinutes(35);
        var tick3 = MakeFleet(
            "f1",
            "North Sea",
            t3,
            MakeMember(KeyAlpha, "MV Alpha", FleetVesselPresence.Silent, silenceDuration: TimeSpan.FromMinutes(15)),
            MakeMember(KeyCharlie, "MV Charlie", FleetVesselPresence.Live));

        var snap3 = monitor.Evaluate(t3, [tick3]);
        var alphaAlert = Assert.Single(snap3.Alerts);
        Assert.Equal(KeyAlpha, alphaAlert.VesselKey);
        Assert.Equal(FleetAlertKind.VesselSilent, alphaAlert.Kind);
    }

    [Fact]
    public void Silence_threshold_delays_vessel_silent_alert_until_elapsed()
    {
        var monitor = new FleetAlertMonitor(new FleetAlertOptions
        {
            EnabledKinds = new HashSet<FleetAlertKind> { FleetAlertKind.VesselSilent },
            SilenceThreshold = TimeSpan.FromMinutes(15),
        });

        monitor.Evaluate(T0, [MakeFleet("f1", "North Sea", T0, MakeMember(KeyAlpha, "MV Alpha", FleetVesselPresence.Live))]);

        var t1 = T0 + TimeSpan.FromMinutes(10);
        var snap1 = monitor.Evaluate(
            t1,
            [MakeFleet("f1", "North Sea", t1, MakeMember(KeyAlpha, "MV Alpha", FleetVesselPresence.Silent, silenceDuration: TimeSpan.FromMinutes(10)))]);
        Assert.Empty(snap1.Alerts);

        var t2 = T0 + TimeSpan.FromMinutes(16);
        var snap2 = monitor.Evaluate(
            t2,
            [MakeFleet("f1", "North Sea", t2, MakeMember(KeyAlpha, "MV Alpha", FleetVesselPresence.Silent, silenceDuration: TimeSpan.FromMinutes(16)))]);
        var alert = Assert.Single(snap2.Alerts);
        Assert.Equal(FleetAlertKind.VesselSilent, alert.Kind);
        Assert.Equal(TimeSpan.FromMinutes(16), alert.SilenceDuration);
    }

    [Fact]
    public void Deduplication_updates_in_place_without_resetting_ack_and_suppresses_noop_changed_events()
    {
        var monitor = new FleetAlertMonitor();
        var changedCount = 0;
        monitor.Changed += (_, _) => changedCount++;

        var fleet = MakeFleet("f1", "North Sea", T0, MakeMember(KeyAlpha, "MV Alpha", FleetVesselPresence.Live, position: new GeoPosition(52.0, 4.0)));
        var offTrack1 = MakeAssessment(KeyAlpha, "v1", VoyageStatus.OffTrack, T0, crossTrackMetres: 300.0);

        var snap1 = monitor.Evaluate(T0, [fleet], [offTrack1]);
        var alert1 = Assert.Single(snap1.Alerts);
        Assert.Equal(1, changedCount);
        Assert.Equal(FleetAlertState.New, alert1.State);
        Assert.Equal(T0, alert1.RaisedAt);
        Assert.Equal(T0, alert1.UpdatedAt);

        // Identical tick: no change event fired.
        var snapIdentical = monitor.Evaluate(T0 + TimeSpan.FromSeconds(5), [fleet], [offTrack1]);
        Assert.Equal(1, changedCount);
        Assert.Same(snap1, snapIdentical);

        // Acknowledge alert.
        var ackTime = T0 + TimeSpan.FromSeconds(10);
        Assert.True(monitor.Acknowledge(alert1.AlertId, ackTime));
        Assert.Equal(2, changedCount);
        Assert.Equal(0, monitor.Current.UnacknowledgedCount);
        Assert.Null(monitor.Current.WorstUnacknowledgedSeverity);

        // Repeated acknowledge is a no-op.
        Assert.False(monitor.Acknowledge(alert1.AlertId, ackTime + TimeSpan.FromSeconds(1)));
        Assert.Equal(2, changedCount);

        // Updated cross-track error while still OffTrack updates details/UpdatedAt without resetting Acknowledged -> New.
        var t2 = T0 + TimeSpan.FromMinutes(1);
        var offTrack2 = MakeAssessment(KeyAlpha, "v1", VoyageStatus.OffTrack, t2, crossTrackMetres: 420.0);
        var snap2 = monitor.Evaluate(t2, [fleet], [offTrack2]);
        var alert2 = Assert.Single(snap2.Alerts);
        Assert.Equal(3, changedCount);
        Assert.Equal(alert1.AlertId, alert2.AlertId);
        Assert.Equal(FleetAlertState.Acknowledged, alert2.State);
        Assert.Equal(T0, alert2.RaisedAt);
        Assert.Equal(t2, alert2.UpdatedAt);
        Assert.Equal(ackTime, alert2.AcknowledgedAt);
        Assert.Equal(Length.FromMetres(420.0), alert2.CrossTrackError);
        Assert.Equal(0, snap2.UnacknowledgedCount);
    }

    [Fact]
    public void OffTrack_escalating_to_Diverted_replaces_acknowledged_offtrack_with_new_critical_alert()
    {
        var monitor = new FleetAlertMonitor();
        var fleet = MakeFleet("f1", "North Sea", T0, MakeMember(KeyAlpha, "MV Alpha", FleetVesselPresence.Live));

        var snap1 = monitor.Evaluate(T0, [fleet], [MakeAssessment(KeyAlpha, "v1", VoyageStatus.OffTrack, T0, crossTrackMetres: 400.0)]);
        var offTrack = Assert.Single(snap1.Alerts);
        Assert.Equal(FleetAlertKind.VoyageOffTrack, offTrack.Kind);

        Assert.True(monitor.Acknowledge(offTrack.AlertId, T0 + TimeSpan.FromSeconds(10)));
        Assert.Equal(0, monitor.Current.UnacknowledgedCount);

        // Escalates to Diverted.
        var t2 = T0 + TimeSpan.FromMinutes(5);
        var snap2 = monitor.Evaluate(t2, [fleet], [MakeAssessment(KeyAlpha, "v1", VoyageStatus.Diverted, t2, crossTrackMetres: 3200.0)]);
        var diverted = Assert.Single(snap2.Alerts);
        Assert.Equal(FleetAlertKind.VoyageDiverted, diverted.Kind);
        Assert.Equal(FleetAlertSeverity.Critical, diverted.Severity);
        Assert.Equal(FleetAlertState.New, diverted.State);
        Assert.Equal(1, snap2.UnacknowledgedCount);
        Assert.Equal(FleetAlertSeverity.Critical, snap2.WorstUnacknowledgedSeverity);
    }

    [Fact]
    public void Voyage_risk_deduplicates_seen_keys_and_escalates_on_unseen_keys_or_higher_severity()
    {
        var monitor = new FleetAlertMonitor();
        var fleet = MakeFleet("f1", "North Sea", T0, MakeMember(KeyAlpha, "MV Alpha", FleetVesselPresence.Live));

        // Info-level risk is below default MinimumRiskSeverity (Warning) -> suppressed.
        var infoRisk = new FleetVoyageRiskInput
        {
            VesselKey = KeyAlpha,
            RouteId = "r1",
            EvaluatedAt = T0,
            AddedFindingKeys = ["info.1"],
            WorstSeverity = FleetAlertSeverity.Info,
        };
        Assert.Empty(monitor.Evaluate(T0, [fleet], risks: [infoRisk]).Alerts);

        // Warning-level added risk fires.
        var t1 = T0 + TimeSpan.FromMinutes(1);
        var risk1 = new FleetVoyageRiskInput
        {
            VesselKey = KeyAlpha,
            RouteId = "r1",
            RouteName = "North Corridor",
            EvaluatedAt = t1,
            AddedFindingKeys = ["warn.1"],
            WorstSeverity = FleetAlertSeverity.Warning,
        };
        var snap1 = monitor.Evaluate(t1, [fleet], risks: [risk1]);
        var alert1 = Assert.Single(snap1.Alerts);
        Assert.Equal(FleetAlertKind.VoyageRiskAdded, alert1.Kind);
        Assert.Equal(FleetAlertSeverity.Warning, alert1.Severity);
        Assert.Equal(FleetAlertState.New, alert1.State);

        // Acknowledge, then repeat with same finding key -> stays Acknowledged.
        Assert.True(monitor.Acknowledge(alert1.AlertId, t1 + TimeSpan.FromSeconds(5)));
        var t2 = T0 + TimeSpan.FromMinutes(2);
        var snap2 = monitor.Evaluate(t2, [fleet], risks: [risk1]);
        Assert.Equal(FleetAlertState.Acknowledged, Assert.Single(snap2.Alerts).State);

        // Unseen finding key arrives at same severity -> escalates Acknowledged -> New!
        var t3 = T0 + TimeSpan.FromMinutes(3);
        var riskUnseen = new FleetVoyageRiskInput
        {
            VesselKey = KeyAlpha,
            RouteId = "r1",
            RouteName = "North Corridor",
            EvaluatedAt = t3,
            AddedFindingKeys = ["warn.1", "warn.2"],
            WorstSeverity = FleetAlertSeverity.Warning,
        };
        var snap3 = monitor.Evaluate(t3, [fleet], risks: [riskUnseen]);
        var alert3 = Assert.Single(snap3.Alerts);
        Assert.Equal(FleetAlertState.New, alert3.State);
        Assert.Null(alert3.AcknowledgedAt);
        Assert.Equal(2, alert3.RiskFindingCount);

        // Acknowledge again, then severity escalates Warning -> Critical with same keys -> resets to New!
        Assert.True(monitor.Acknowledge(alert3.AlertId, t3 + TimeSpan.FromSeconds(5)));
        var t4 = T0 + TimeSpan.FromMinutes(4);
        var riskHigher = new FleetVoyageRiskInput
        {
            VesselKey = KeyAlpha,
            RouteId = "r1",
            RouteName = "North Corridor",
            EvaluatedAt = t4,
            AddedFindingKeys = ["warn.1", "warn.2"],
            WorstSeverity = FleetAlertSeverity.Critical,
        };
        var snap4 = monitor.Evaluate(t4, [fleet], risks: [riskHigher]);
        var alert4 = Assert.Single(snap4.Alerts);
        Assert.Equal(FleetAlertState.New, alert4.State);
        Assert.Equal(FleetAlertSeverity.Critical, alert4.Severity);

        // Risk resolved (empty list) -> auto-clears!
        var t5 = T0 + TimeSpan.FromMinutes(5);
        var snap5 = monitor.Evaluate(t5, [fleet], risks: []);
        Assert.Empty(snap5.Alerts);
    }

    [Fact]
    public void Voyage_risk_worsened_escalates_on_unseen_keys_and_clears_when_resolved()
    {
        var monitor = new FleetAlertMonitor();
        var fleet = MakeFleet("f1", "North Sea", T0, MakeMember(KeyAlpha, "MV Alpha", FleetVesselPresence.Live));

        var risk1 = new FleetVoyageRiskInput
        {
            VesselKey = KeyAlpha,
            RouteId = "r1",
            EvaluatedAt = T0,
            WorsenedFindingKeys = ["wind.1"],
            WorstWorsenedSeverity = FleetAlertSeverity.Warning,
        };
        var snap1 = monitor.Evaluate(T0, [fleet], risks: [risk1]);
        var alert1 = Assert.Single(snap1.Alerts);
        Assert.Equal(FleetAlertKind.VoyageRiskWorsened, alert1.Kind);
        Assert.Equal(FleetAlertSeverity.Warning, alert1.Severity);

        Assert.True(monitor.Acknowledge(alert1.AlertId, T0 + TimeSpan.FromSeconds(10)));

        // Unseen worsened finding escalates Acknowledged -> New.
        var risk2 = new FleetVoyageRiskInput
        {
            VesselKey = KeyAlpha,
            RouteId = "r1",
            EvaluatedAt = T0 + TimeSpan.FromMinutes(2),
            WorsenedFindingKeys = ["wind.1", "wave.2"],
            WorstWorsenedSeverity = FleetAlertSeverity.Critical,
        };
        var snap2 = monitor.Evaluate(T0 + TimeSpan.FromMinutes(2), [fleet], risks: [risk2]);
        var alert2 = Assert.Single(snap2.Alerts);
        Assert.Equal(FleetAlertState.New, alert2.State);
        Assert.Equal(FleetAlertSeverity.Critical, alert2.Severity);
        Assert.Equal(2, alert2.RiskFindingCount);

        // Resolved clears automatically.
        var snap3 = monitor.Evaluate(T0 + TimeSpan.FromMinutes(3), [fleet], risks: []);
        Assert.Empty(snap3.Alerts);
    }

    [Fact]
    public void Escalation_while_muted_resumes_as_new_when_mute_expires_and_disabling_option_auto_clears()
    {
        var monitor = new FleetAlertMonitor();
        var fleet = MakeFleet("f1", "North Sea", T0, MakeMember(KeyAlpha, "MV Alpha", FleetVesselPresence.Live));

        var risk1 = new FleetVoyageRiskInput
        {
            VesselKey = KeyAlpha,
            RouteId = "r1",
            EvaluatedAt = T0,
            AddedFindingKeys = ["f1"],
            WorstSeverity = FleetAlertSeverity.Warning,
        };

        var snap1 = monitor.Evaluate(T0, [fleet], risks: [risk1]);
        var alertId = Assert.Single(snap1.Alerts).AlertId;

        // Acknowledge, then mute for 10 minutes.
        Assert.True(monitor.Acknowledge(alertId, T0 + TimeSpan.FromMinutes(1)));
        Assert.True(monitor.Mute(alertId, T0 + TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10)));

        // Escalate while muted (Critical + unseen finding). Alert remains muted until expiry.
        var riskEscalated = new FleetVoyageRiskInput
        {
            VesselKey = KeyAlpha,
            RouteId = "r1",
            EvaluatedAt = T0 + TimeSpan.FromMinutes(5),
            AddedFindingKeys = ["f1", "f2"],
            WorstSeverity = FleetAlertSeverity.Critical,
        };
        var snapWhileMuted = monitor.Evaluate(T0 + TimeSpan.FromMinutes(5), [fleet], risks: [riskEscalated]);
        var mutedAlert = Assert.Single(snapWhileMuted.Alerts);
        Assert.Equal(FleetAlertState.Muted, mutedAlert.State);
        Assert.Equal(FleetAlertSeverity.Critical, mutedAlert.Severity);

        // Once mute expires at T0 + 12m, alert resumes as New (not Acknowledged!) because it escalated.
        var snapExpired = monitor.Evaluate(T0 + TimeSpan.FromMinutes(12), [fleet], risks: [riskEscalated]);
        var expiredAlert = Assert.Single(snapExpired.Alerts);
        Assert.Equal(FleetAlertState.New, expiredAlert.State);
        Assert.Null(expiredAlert.AcknowledgedAt);
        Assert.Equal(1, snapExpired.UnacknowledgedCount);

        // Disabling VoyageRiskAdded in Options auto-clears the alert on next Evaluate.
        monitor.Options = new FleetAlertOptions
        {
            EnabledKinds = new HashSet<FleetAlertKind>(),
        };
        var snapDisabled = monitor.Evaluate(T0 + TimeSpan.FromMinutes(13), [fleet], risks: [riskEscalated]);
        Assert.Empty(snapDisabled.Alerts);
    }

    [Fact]
    public void RecordBindingChange_ignores_initial_bind_and_alerts_and_escalates_on_reflag()
    {
        var monitor = new FleetAlertMonitor();
        var changedEvents = 0;
        monitor.Changed += (_, _) => changedEvents++;

        // Initial bind (IsReflag == false) must NOT alert.
        var initialBind = new VesselBindingChangedEventArgs(
            KeyAlpha,
            previousMmsi: null,
            newMmsi: 244111222,
            occurredAt: T0,
            isReflag: false);

        var snap0 = monitor.RecordBindingChange(initialBind, "MV Alpha", ["f1"]);
        Assert.Empty(snap0.Alerts);
        Assert.Equal(0, changedEvents);

        // Reflag (IsReflag == true) raises MmsiRebound alert.
        var t1 = T0 + TimeSpan.FromMinutes(5);
        var reflag1 = new VesselBindingChangedEventArgs(
            KeyAlpha,
            previousMmsi: 244111222,
            newMmsi: 257999888,
            occurredAt: t1,
            isReflag: true);

        var snap1 = monitor.RecordBindingChange(reflag1, "MV Alpha", ["f1"]);
        var alert1 = Assert.Single(snap1.Alerts);
        Assert.Equal(FleetAlertKind.MmsiRebound, alert1.Kind);
        Assert.Equal(FleetAlertSeverity.Warning, alert1.Severity);
        Assert.Equal(FleetAlertState.New, alert1.State);
        Assert.Equal(244111222u, alert1.PreviousMmsi);
        Assert.Equal(257999888u, alert1.NewMmsi);
        Assert.Equal("MV Alpha", alert1.VesselName);
        Assert.Equal(["f1"], alert1.FleetIds);
        Assert.Equal(1, changedEvents);

        // Acknowledge, then Evaluate with same vessel still in fleet -> stays Acknowledged.
        Assert.True(monitor.Acknowledge(alert1.AlertId, t1 + TimeSpan.FromSeconds(10)));
        var fleetWithAlpha = MakeFleet(
            "f1",
            "North Sea",
            t1 + TimeSpan.FromSeconds(20),
            MakeMember(KeyAlpha, "MV Alpha", FleetVesselPresence.Live, lastBindingChange: reflag1));
        var snapEval = monitor.Evaluate(t1 + TimeSpan.FromSeconds(20), [fleetWithAlpha]);
        var afterEval = Assert.Single(snapEval.Alerts);
        Assert.Equal(FleetAlertState.Acknowledged, afterEval.State);

        // Second reflag to a third MMSI escalates Acknowledged -> New.
        var t2 = T0 + TimeSpan.FromMinutes(15);
        var reflag2 = new VesselBindingChangedEventArgs(
            KeyAlpha,
            previousMmsi: 257999888,
            newMmsi: 311000444,
            occurredAt: t2,
            isReflag: true);

        var snap2 = monitor.RecordBindingChange(reflag2, "MV Alpha", ["f1"]);
        var alert2 = Assert.Single(snap2.Alerts);
        Assert.Equal(FleetAlertState.New, alert2.State);
        Assert.Equal(257999888u, alert2.PreviousMmsi);
        Assert.Equal(311000444u, alert2.NewMmsi);

        // Vessel removed from all fleets -> MmsiRebound auto-clears.
        var emptyFleet = MakeFleet("f1", "North Sea", t2 + TimeSpan.FromMinutes(1));
        var snapCleared = monitor.Evaluate(t2 + TimeSpan.FromMinutes(1), [emptyFleet]);
        Assert.Empty(snapCleared.Alerts);
    }

    [Fact]
    public void Mute_unmute_acknowledge_all_and_mute_expiry_work_correctly()
    {
        var monitor = new FleetAlertMonitor(new FleetAlertOptions
        {
            DefaultMuteDuration = TimeSpan.FromMinutes(30),
        });

        var fleet = MakeFleet(
            "f1",
            "North Sea",
            T0,
            MakeMember(KeyAlpha, "MV Alpha", FleetVesselPresence.Live),
            MakeMember(KeyBravo, "MV Bravo", FleetVesselPresence.Live));
        var voyages = new[]
        {
            MakeAssessment(KeyAlpha, "v1", VoyageStatus.Diverted, T0, crossTrackMetres: 4000.0),
            MakeAssessment(KeyBravo, "v2", VoyageStatus.OffTrack, T0, crossTrackMetres: 500.0),
        };

        var snap1 = monitor.Evaluate(T0, [fleet], voyages);
        Assert.Equal(2, snap1.UnacknowledgedCount);
        Assert.Equal(FleetAlertSeverity.Critical, snap1.WorstUnacknowledgedSeverity);

        var diverted = Assert.Single(snap1.Alerts, a => a.Kind == FleetAlertKind.VoyageDiverted);
        var offTrack = Assert.Single(snap1.Alerts, a => a.Kind == FleetAlertKind.VoyageOffTrack);

        // Mute Diverted with default duration (30m).
        Assert.True(monitor.Mute(diverted.AlertId, T0));
        Assert.Equal(1, monitor.Current.UnacknowledgedCount);
        Assert.Equal(FleetAlertSeverity.Warning, monitor.Current.WorstUnacknowledgedSeverity);
        var mutedDiverted = Assert.Single(monitor.Current.Alerts, a => a.AlertId == diverted.AlertId);
        Assert.Equal(FleetAlertState.Muted, mutedDiverted.State);
        Assert.Equal(T0 + TimeSpan.FromMinutes(30), mutedDiverted.MutedUntil);

        // AcknowledgeAll acknowledges only New alerts (OffTrack), leaving Diverted Muted.
        var ackedCount = monitor.AcknowledgeAll(T0 + TimeSpan.FromMinutes(1));
        Assert.Equal(1, ackedCount);
        Assert.Equal(0, monitor.Current.UnacknowledgedCount);
        Assert.Equal(FleetAlertState.Muted, Assert.Single(monitor.Current.Alerts, a => a.AlertId == diverted.AlertId).State);
        Assert.Equal(FleetAlertState.Acknowledged, Assert.Single(monitor.Current.Alerts, a => a.AlertId == offTrack.AlertId).State);

        // Before mute expires (29m): Diverted remains Muted.
        var snapBeforeExpiry = monitor.Evaluate(T0 + TimeSpan.FromMinutes(29), [fleet], voyages);
        Assert.Equal(FleetAlertState.Muted, Assert.Single(snapBeforeExpiry.Alerts, a => a.AlertId == diverted.AlertId).State);
        Assert.Equal(0, snapBeforeExpiry.UnacknowledgedCount);

        // At mute expiry (30m): Diverted resumes alerting as New!
        var snapExpired = monitor.Evaluate(T0 + TimeSpan.FromMinutes(30), [fleet], voyages);
        var resumed = Assert.Single(snapExpired.Alerts, a => a.AlertId == diverted.AlertId);
        Assert.Equal(FleetAlertState.New, resumed.State);
        Assert.Null(resumed.MutedUntil);
        Assert.Equal(1, snapExpired.UnacknowledgedCount);
        Assert.Equal(FleetAlertSeverity.Critical, snapExpired.WorstUnacknowledgedSeverity);

        // Explicit mute + Unmute immediately restores New.
        Assert.True(monitor.Mute(diverted.AlertId, T0 + TimeSpan.FromMinutes(31), TimeSpan.FromHours(2)));
        Assert.Equal(FleetAlertState.Muted, Assert.Single(monitor.Current.Alerts, a => a.AlertId == diverted.AlertId).State);
        Assert.True(monitor.Unmute(diverted.AlertId));
        Assert.Equal(FleetAlertState.New, Assert.Single(monitor.Current.Alerts, a => a.AlertId == diverted.AlertId).State);
        Assert.False(monitor.Unmute(diverted.AlertId));

        // Invalid mute durations throw.
        Assert.Throws<ArgumentOutOfRangeException>(() => monitor.Mute(diverted.AlertId, T0, TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => monitor.Mute(diverted.AlertId, T0, TimeSpan.FromSeconds(-5)));
    }

    [Fact]
    public void Dismiss_suppresses_unchanged_condition_until_cleared_and_retriggered()
    {
        var monitor = new FleetAlertMonitor();
        var fleet = MakeFleet("f1", "North Sea", T0, MakeMember(KeyAlpha, "MV Alpha", FleetVesselPresence.Live));
        var offTrack = MakeAssessment(KeyAlpha, "v1", VoyageStatus.OffTrack, T0, crossTrackMetres: 500.0);

        var snap1 = monitor.Evaluate(T0, [fleet], [offTrack]);
        var alert = Assert.Single(snap1.Alerts);

        Assert.True(monitor.Dismiss(alert.AlertId));
        Assert.Empty(monitor.Current.Alerts);
        Assert.False(monitor.Dismiss(alert.AlertId));

        // Same OffTrack condition on next tick stays dismissed.
        var snap2 = monitor.Evaluate(T0 + TimeSpan.FromMinutes(1), [fleet], [offTrack]);
        Assert.Empty(snap2.Alerts);

        // Vessel returns OnTrack -> clears dismissal marker.
        var onTrack = MakeAssessment(KeyAlpha, "v1", VoyageStatus.OnTrack, T0 + TimeSpan.FromMinutes(2));
        Assert.Empty(monitor.Evaluate(T0 + TimeSpan.FromMinutes(2), [fleet], [onTrack]).Alerts);

        // Vessel goes OffTrack again -> raises a fresh alert!
        var offTrackAgain = MakeAssessment(KeyAlpha, "v1", VoyageStatus.OffTrack, T0 + TimeSpan.FromMinutes(3), crossTrackMetres: 550.0);
        var snap4 = monitor.Evaluate(T0 + TimeSpan.FromMinutes(3), [fleet], [offTrackAgain]);
        var fresh = Assert.Single(snap4.Alerts);
        Assert.Equal(FleetAlertState.New, fresh.State);
        Assert.Equal(T0 + TimeSpan.FromMinutes(3), fresh.RaisedAt);
    }

    [Fact]
    public void Auto_clear_removes_alerts_when_conditions_resolve_or_memberships_end()
    {
        var monitor = new FleetAlertMonitor(new FleetAlertOptions
        {
            EnabledKinds = FleetAlertOptions.AllKinds,
        });

        var fleet1 = MakeFleet(
            "f1",
            "North Sea",
            T0,
            MakeMember(KeyAlpha, "MV Alpha", FleetVesselPresence.Live, draftDiscrepancy: Depth.FromMetres(1.2)));
        var voyage1 = MakeAssessment(KeyAlpha, "v1", VoyageStatus.OffTrack, T0, crossTrackMetres: 600.0, isDelayed: true, scheduleVariance: TimeSpan.FromMinutes(30));

        var snap1 = monitor.Evaluate(T0, [fleet1], [voyage1]);
        Assert.Equal(3, snap1.Alerts.Count);

        // Resolve draft discrepancy + return OnTrack + no longer delayed -> all 3 clear.
        var t1 = T0 + TimeSpan.FromMinutes(5);
        var fleet2 = MakeFleet("f1", "North Sea", t1, MakeMember(KeyAlpha, "MV Alpha", FleetVesselPresence.Live));
        var voyage2 = MakeAssessment(KeyAlpha, "v1", VoyageStatus.OnTrack, t1, isDelayed: false);

        var snap2 = monitor.Evaluate(t1, [fleet2], [voyage2]);
        Assert.Empty(snap2.Alerts);

        // Re-raise off-track, then end voyage (empty voyages) -> clears.
        var t2 = T0 + TimeSpan.FromMinutes(10);
        Assert.Single(monitor.Evaluate(t2, [fleet2], [MakeAssessment(KeyAlpha, "v1", VoyageStatus.OffTrack, t2, crossTrackMetres: 500.0)]).Alerts);
        Assert.Empty(monitor.Evaluate(t2 + TimeSpan.FromMinutes(1), [fleet2], voyages: []).Alerts);

        // Clear resets monitor cleanly.
        monitor.Evaluate(t2 + TimeSpan.FromMinutes(2), [fleet1]);
        Assert.Single(monitor.Current.Alerts);
        monitor.Clear();
        Assert.Empty(monitor.Current.Alerts);
    }

    [Fact]
    public void Vessel_in_multiple_fleets_is_deduplicated_and_snapshot_orders_worst_then_newest_first()
    {
        var monitor = new FleetAlertMonitor(new FleetAlertOptions
        {
            EnabledKinds = FleetAlertOptions.AllKinds,
        });

        var memberA = MakeMember(KeyAlpha, "MV Alpha", FleetVesselPresence.Live);
        var memberB = MakeMember(KeyBravo, "MV Bravo", FleetVesselPresence.Live);
        var memberC = MakeMember(KeyCharlie, "MV Charlie", FleetVesselPresence.Live);

        var fleet1 = MakeFleet("f1", "Fleet One", T0, memberA, memberB);
        var fleet2 = MakeFleet("f2", "Fleet Two", T0, memberA, memberC);

        // Raise older Warning (Bravo OffTrack) and Info (Charlie Arrived) at T0.
        monitor.Evaluate(
            T0,
            [fleet1, fleet2],
            [
                MakeAssessment(KeyBravo, "vb", VoyageStatus.OffTrack, T0, crossTrackMetres: 400.0),
                MakeAssessment(KeyCharlie, "vc", VoyageStatus.Arrived, T0),
            ]);

        // Raise newer Warning (Alpha OffTrack across both fleets) and Critical (Bravo RiskAdded) at T0 + 1m.
        var t1 = T0 + TimeSpan.FromMinutes(1);
        var snap = monitor.Evaluate(
            t1,
            [fleet1, fleet2],
            [
                MakeAssessment(KeyAlpha, "va", VoyageStatus.OffTrack, t1, crossTrackMetres: 500.0),
                MakeAssessment(KeyBravo, "vb", VoyageStatus.OffTrack, T0, crossTrackMetres: 400.0),
                MakeAssessment(KeyCharlie, "vc", VoyageStatus.Arrived, T0),
            ],
            [
                new FleetVoyageRiskInput
                {
                    VesselKey = KeyBravo,
                    RouteId = "vb",
                    EvaluatedAt = t1,
                    AddedFindingKeys = ["ukc.1"],
                    WorstSeverity = FleetAlertSeverity.Critical,
                },
            ]);

        Assert.Equal(4, snap.Alerts.Count);

        // Order: Critical first, then newer Warning (Alpha), then older Warning (Bravo), then Info (Charlie).
        Assert.Equal(FleetAlertSeverity.Critical, snap.Alerts[0].Severity);
        Assert.Equal(FleetAlertKind.VoyageRiskAdded, snap.Alerts[0].Kind);

        Assert.Equal(FleetAlertSeverity.Warning, snap.Alerts[1].Severity);
        Assert.Equal(KeyAlpha, snap.Alerts[1].VesselKey);
        Assert.Equal(["f1", "f2"], snap.Alerts[1].FleetIds);

        Assert.Equal(FleetAlertSeverity.Warning, snap.Alerts[2].Severity);
        Assert.Equal(KeyBravo, snap.Alerts[2].VesselKey);

        Assert.Equal(FleetAlertSeverity.Info, snap.Alerts[3].Severity);
        Assert.Equal(KeyCharlie, snap.Alerts[3].VesselKey);
    }

    [Fact]
    public void End_to_end_integration_with_fleet_monitor_and_voyage_monitor()
    {
        var store = new InMemoryVesselLastKnownStore();
        store.Set(new VesselLastKnownState
        {
            Key = KeyBravo,
            BoundMmsi = 244222333,
            Position = new GeoPosition(52.1, 4.1),
            ObservedAt = T0 - TimeSpan.FromHours(2),
            SourceId = "ais",
        });

        var fleetMonitor = new FleetMonitor(store);
        fleetMonitor.AddOrUpdateFleet(new FleetDefinition
        {
            Id = "ops",
            Name = "North Sea Ops",
            Vessels =
            [
                new VesselProfile { Key = KeyAlpha, Imo = ImoAlpha, BoundMmsi = 244111222, Name = "MV Alpha", Draft = Depth.FromMetres(9.0) },
                new VesselProfile { Key = KeyBravo, Imo = ImoBravo, BoundMmsi = 244222333, Name = "MV Bravo" },
            ],
        });

        var tracker = new TargetTracker();
        tracker.SetPinnedTargets(fleetMonitor.GetPinnedTargetIds());

        var alertMonitor = new FleetAlertMonitor(new FleetAlertOptions
        {
            EnabledKinds = FleetAlertOptions.AllKinds,
        });
        fleetMonitor.VesselBindingChanged += (_, e) => alertMonitor.RecordBindingChange(e);

        // Alpha is live; Bravo is pre-existing silent from store.
        tracker.Ingest(new TargetObservation
        {
            Id = TargetId.ForMmsi(244111222),
            SourceId = "ais",
            Timestamp = T0,
            Position = new GeoPosition(52.0, 4.0),
            CourseOverGround = Angle.FromDegrees(0),
            SpeedOverGround = Speed.FromKnots(12),
        });

        var fleets0 = fleetMonitor.Evaluate(tracker, T0);
        var snap0 = alertMonitor.Evaluate(T0, fleets0);
        // Bravo was pre-existing silent at startup -> zero alerts!
        Assert.Empty(snap0.Alerts);

        // Reflag Alpha + report discrepant draught + ingest live position on new MMSI.
        fleetMonitor.IngestStaticMetadata(new VesselStaticMetadata
        {
            Mmsi = 257999888,
            Imo = ImoAlpha,
            Draught = Depth.FromMetres(10.5),
            ObservedAt = T0 + TimeSpan.FromMinutes(1),
        });

        Assert.Single(alertMonitor.Current.Alerts, a => a.Kind == FleetAlertKind.MmsiRebound);

        tracker.SetPinnedTargets(fleetMonitor.GetPinnedTargetIds());
        tracker.Ingest(new TargetObservation
        {
            Id = TargetId.ForMmsi(257999888),
            SourceId = "ais",
            Timestamp = T0 + TimeSpan.FromMinutes(2),
            Position = new GeoPosition(52.05, 4.05),
            CourseOverGround = Angle.FromDegrees(0),
            SpeedOverGround = Speed.FromKnots(12),
        });

        var voyageMonitor = new VoyageMonitor();
        voyageMonitor.SetAssignment(new VoyageAssignment(
            KeyAlpha,
            "voyage-alpha",
            [
                new VoyageLeg(new EncounterRouteLeg
                {
                    Start = new GeoPosition(52.0, 4.0),
                    End = new GeoPosition(53.0, 4.0),
                    PortLimit = Length.FromMetres(200),
                    StarboardLimit = Length.FromMetres(200),
                }),
            ],
            routeName: "Northbound",
            boundTargetId: TargetId.ForMmsi(257999888),
            thresholds: new VoyageThresholds { OffTrackDwell = TimeSpan.Zero, DiversionDwell = TimeSpan.Zero }));

        var fleets1 = fleetMonitor.Evaluate(tracker, T0 + TimeSpan.FromMinutes(2));
        var voyages1 = voyageMonitor.Evaluate(tracker, T0 + TimeSpan.FromMinutes(2));
        var snap1 = alertMonitor.Evaluate(T0 + TimeSpan.FromMinutes(2), fleets1, voyages1);
        Assert.Equal(3, snap1.Alerts.Count);
        Assert.Contains(snap1.Alerts, a => a.Kind == FleetAlertKind.MmsiRebound && a.NewMmsi == 257999888u);
        Assert.Contains(snap1.Alerts, a => a.Kind == FleetAlertKind.DraftDiscrepancy);
        Assert.Contains(snap1.Alerts, a => a.Kind == FleetAlertKind.VoyageOffTrack && a.RouteId == "voyage-alpha");
    }

    [Fact]
    public async Task Concurrent_evaluations_and_operator_actions_are_thread_safe()
    {
        var monitor = new FleetAlertMonitor(new FleetAlertOptions
        {
            EnabledKinds = FleetAlertOptions.AllKinds,
        });

        var changedSnapshots = 0;
        monitor.Changed += (_, _) => Interlocked.Increment(ref changedSnapshots);

        var ct = TestContext.Current.CancellationToken;
        var tasks = new List<Task>();
        for (var worker = 0; worker < 4; worker++)
        {
            var workerId = worker;
            tasks.Add(Task.Run(() =>
            {
                for (var i = 0; i < 60; i++)
                {
                    var now = T0 + TimeSpan.FromSeconds(i * 5 + workerId);
                    var presence = (i + workerId) % 3 == 0 ? FleetVesselPresence.Silent : FleetVesselPresence.Live;
                    var status = (i + workerId) % 2 == 0 ? VoyageStatus.OffTrack : VoyageStatus.Diverted;
                    var fleet = MakeFleet(
                        "f1",
                        "Concurrent Fleet",
                        now,
                        MakeMember(KeyAlpha, "MV Alpha", presence, draftDiscrepancy: i % 2 == 0 ? Depth.FromMetres(0.8) : null));
                    var voyage = MakeAssessment(KeyAlpha, "v1", status, now, crossTrackMetres: 400.0 + i);
                    var snap = monitor.Evaluate(now, [fleet], [voyage]);

                    foreach (var alert in snap.Alerts)
                    {
                        if (i % 4 == 0)
                        {
                            monitor.Acknowledge(alert.AlertId, now);
                        }
                        else if (i % 4 == 1)
                        {
                            monitor.Mute(alert.AlertId, now, TimeSpan.FromSeconds(10));
                        }
                        else if (i % 4 == 2)
                        {
                            monitor.Unmute(alert.AlertId);
                        }
                        else
                        {
                            monitor.Dismiss(alert.AlertId);
                        }
                    }

                    _ = monitor.Current;
                }
            }, ct));
        }

        tasks.Add(Task.Run(() =>
        {
            for (var i = 0; i < 30; i++)
            {
                var reflag = new VesselBindingChangedEventArgs(
                    KeyAlpha,
                    previousMmsi: (uint)(244000000 + i),
                    newMmsi: (uint)(244000001 + i),
                    occurredAt: T0 + TimeSpan.FromSeconds(i * 10),
                    isReflag: true);
                monitor.RecordBindingChange(reflag, "MV Alpha", ["f1"]);
            }
        }, ct));

        await Task.WhenAll(tasks);

        Assert.True(changedSnapshots > 0);
        Assert.NotNull(monitor.Current);
    }

    [Fact]
    public void Ukc_and_grounding_alerts_noop_when_absent_or_clear_and_fire_for_off_route_fleet_vessels()
    {
        var monitor = new FleetAlertMonitor();
        var posAlpha = new GeoPosition(52.10, 4.10);
        var posBravo = new GeoPosition(52.20, 4.20);
        var fleet = MakeFleet(
            "f1",
            "Coastal Fleet",
            T0,
            MakeMember(KeyAlpha, "MV Alpha", FleetVesselPresence.Live, position: posAlpha),
            MakeMember(KeyBravo, "MV Bravo", FleetVesselPresence.Live, position: posBravo));

        // No UKC statuses supplied (existing overload / null) -> safe no-op.
        Assert.Empty(monitor.Evaluate(T0, [fleet]).Alerts);

        // Non-breaching UKC status -> safe no-op.
        var safeStatus = new FleetVesselUkcStatus
        {
            VesselKey = KeyAlpha,
            EvaluatedAt = T0,
            UnderHullUkc = Length.FromMetres(4.5),
            MinimumLookAheadUkc = Length.FromMetres(3.8),
            RequiredUkc = Depth.FromMetres(1.5),
            WaterDepth = Depth.FromMetres(12.5),
            DepthBasis = "adjusted",
            IsUkcBreach = false,
            IsGroundingAhead = false,
        };
        Assert.Empty(monitor.Evaluate(T0, [fleet], ukcStatuses: [safeStatus]).Alerts);

        // Off-route / no-voyage fleet vessels: Alpha has look-ahead UKC breach (Warning),
        // Bravo has immediate grounding ahead (Critical) + under-hull UKC breach (Critical).
        var t1 = T0 + TimeSpan.FromMinutes(1);
        var ukcStatuses = new[]
        {
            new FleetVesselUkcStatus
            {
                VesselKey = KeyAlpha,
                EvaluatedAt = t1,
                UnderHullUkc = Length.FromMetres(3.0),
                MinimumLookAheadUkc = Length.FromMetres(0.9),
                RequiredUkc = Depth.FromMetres(1.5),
                WaterDepth = Depth.FromMetres(9.9),
                DepthBasis = "adjusted",
                IsUkcBreach = true,
                IsGroundingAhead = false,
                TimeToReach = TimeSpan.FromMinutes(8),
            },
            new FleetVesselUkcStatus
            {
                VesselKey = KeyBravo,
                EvaluatedAt = t1,
                UnderHullUkc = Length.FromMetres(0.6),
                MinimumLookAheadUkc = Length.FromMetres(-0.4),
                RequiredUkc = Depth.FromMetres(1.2),
                WaterDepth = Depth.FromMetres(7.6),
                DepthBasis = "charted_only",
                IsUkcBreach = true,
                IsGroundingAhead = true,
                TimeToReach = TimeSpan.FromMinutes(3),
                HazardSummary = "Charted drying shoal 500 m ahead",
            },
        };

        var snap = monitor.Evaluate(t1, [fleet], voyages: null, risks: null, ukcStatuses: ukcStatuses);
        Assert.Equal(3, snap.Alerts.Count);

        var alphaUkc = Assert.Single(snap.Alerts, a => a.VesselKey == KeyAlpha && a.Kind == FleetAlertKind.UkcBreach);
        Assert.Equal(FleetAlertSeverity.Warning, alphaUkc.Severity);
        Assert.Equal(FleetAlertState.New, alphaUkc.State);
        Assert.Equal("MV Alpha", alphaUkc.VesselName);
        Assert.Equal(["f1"], alphaUkc.FleetIds);
        Assert.Equal(posAlpha, alphaUkc.Position);
        Assert.Equal(Length.FromMetres(0.9), alphaUkc.ObservedUkc);
        Assert.Equal(Depth.FromMetres(1.5), alphaUkc.RequiredUkc);
        Assert.Equal(Depth.FromMetres(9.9), alphaUkc.WaterDepth);
        Assert.Equal(TimeSpan.FromMinutes(8), alphaUkc.TimeToReach);
        Assert.Equal("adjusted", alphaUkc.DepthBasis);
        Assert.Null(alphaUkc.RouteId);
        Assert.Contains("0.9 m", alphaUkc.Summary, StringComparison.Ordinal);

        var bravoUkc = Assert.Single(snap.Alerts, a => a.VesselKey == KeyBravo && a.Kind == FleetAlertKind.UkcBreach);
        Assert.Equal(FleetAlertSeverity.Critical, bravoUkc.Severity);
        Assert.Equal(Length.FromMetres(-0.4), bravoUkc.ObservedUkc);
        Assert.Equal("charted_only", bravoUkc.DepthBasis);

        var bravoGrounding = Assert.Single(snap.Alerts, a => a.VesselKey == KeyBravo && a.Kind == FleetAlertKind.GroundingAhead);
        Assert.Equal(FleetAlertSeverity.Critical, bravoGrounding.Severity);
        Assert.Equal("Grounding ahead", bravoGrounding.Title);
        Assert.Equal("Charted drying shoal 500 m ahead", bravoGrounding.Summary);
        Assert.Equal(TimeSpan.FromMinutes(3), bravoGrounding.TimeToReach);
        Assert.Equal(posBravo, bravoGrounding.Position);
    }

    [Fact]
    public void Ukc_breach_deduplicates_worsens_mutes_dismisses_and_clears()
    {
        var monitor = new FleetAlertMonitor();
        var changedCount = 0;
        monitor.Changed += (_, _) => changedCount++;

        var fleet = MakeFleet("f1", "North Sea", T0, MakeMember(KeyAlpha, "MV Alpha", FleetVesselPresence.Live));

        // 1. Raise look-ahead UKC breach (Warning, 1.0 m UKC, 10m TTR).
        var status1 = new FleetVesselUkcStatus
        {
            VesselKey = KeyAlpha,
            EvaluatedAt = T0,
            UnderHullUkc = Length.FromMetres(2.5),
            MinimumLookAheadUkc = Length.FromMetres(1.0),
            RequiredUkc = Depth.FromMetres(1.5),
            WaterDepth = Depth.FromMetres(10.0),
            DepthBasis = "adjusted",
            IsUkcBreach = true,
            TimeToReach = TimeSpan.FromMinutes(10),
        };
        var snap1 = monitor.Evaluate(T0, [fleet], ukcStatuses: [status1]);
        var alert1 = Assert.Single(snap1.Alerts);
        Assert.Equal(FleetAlertKind.UkcBreach, alert1.Kind);
        Assert.Equal(FleetAlertSeverity.Warning, alert1.Severity);
        Assert.Equal(1, changedCount);

        // Identical tick suppresses Changed.
        var snapSame = monitor.Evaluate(T0 + TimeSpan.FromSeconds(10), [fleet], ukcStatuses: [status1]);
        Assert.Same(snap1, snapSame);
        Assert.Equal(1, changedCount);

        // 2. Acknowledge, then minor fluctuation (0.8 m -> drop 0.2 m < 0.5 m) updates in place without resetting ack.
        var ackAt = T0 + TimeSpan.FromSeconds(20);
        Assert.True(monitor.Acknowledge(alert1.AlertId, ackAt));
        Assert.Equal(2, changedCount);

        var tMinor = T0 + TimeSpan.FromMinutes(1);
        var statusMinor = status1 with
        {
            EvaluatedAt = tMinor,
            MinimumLookAheadUkc = Length.FromMetres(0.8),
            TimeToReach = TimeSpan.FromMinutes(9),
        };
        var snapMinor = monitor.Evaluate(tMinor, [fleet], ukcStatuses: [statusMinor]);
        var alertMinor = Assert.Single(snapMinor.Alerts);
        Assert.Equal(FleetAlertState.Acknowledged, alertMinor.State);
        Assert.Equal(ackAt, alertMinor.AcknowledgedAt);
        Assert.Equal(Length.FromMetres(0.8), alertMinor.ObservedUkc);
        Assert.Equal(3, changedCount);

        // 3. Gradual shoaling reaches >= 0.5 m drop from acknowledged baseline (1.0 m -> 0.45 m) -> re-alerts as New!
        var tWorse = T0 + TimeSpan.FromMinutes(2);
        var statusWorse = status1 with
        {
            EvaluatedAt = tWorse,
            MinimumLookAheadUkc = Length.FromMetres(0.45),
            TimeToReach = TimeSpan.FromMinutes(8),
        };
        var snapWorse = monitor.Evaluate(tWorse, [fleet], ukcStatuses: [statusWorse]);
        var alertWorse = Assert.Single(snapWorse.Alerts);
        Assert.Equal(FleetAlertState.New, alertWorse.State);
        Assert.Null(alertWorse.AcknowledgedAt);
        Assert.Equal(Length.FromMetres(0.45), alertWorse.ObservedUkc);

        // 4. Acknowledge and mute for 10m; escalate Warning -> Critical (imminent <= 5m) while muted.
        Assert.True(monitor.Acknowledge(alertWorse.AlertId, tWorse + TimeSpan.FromSeconds(5)));
        Assert.True(monitor.Mute(alertWorse.AlertId, tWorse + TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(10)));

        var tImminent = tWorse + TimeSpan.FromMinutes(3);
        var statusCritical = statusWorse with
        {
            EvaluatedAt = tImminent,
            TimeToReach = TimeSpan.FromMinutes(4),
        };
        var snapMuted = monitor.Evaluate(tImminent, [fleet], ukcStatuses: [statusCritical]);
        var alertMuted = Assert.Single(snapMuted.Alerts);
        Assert.Equal(FleetAlertState.Muted, alertMuted.State);
        Assert.Equal(FleetAlertSeverity.Critical, alertMuted.Severity);

        // Once mute expires, escalated alert resumes as New!
        var tExpired = tWorse + TimeSpan.FromMinutes(11);
        var snapExpired = monitor.Evaluate(tExpired, [fleet], ukcStatuses: [statusCritical]);
        var alertExpired = Assert.Single(snapExpired.Alerts);
        Assert.Equal(FleetAlertState.New, alertExpired.State);
        Assert.Equal(FleetAlertSeverity.Critical, alertExpired.Severity);

        // 5. Dismiss suppresses unchanged breach, but crossing UKC <= 0 re-alerts immediately.
        Assert.True(monitor.Dismiss(alertExpired.AlertId));
        Assert.Empty(monitor.Evaluate(tExpired + TimeSpan.FromSeconds(10), [fleet], ukcStatuses: [statusCritical]).Alerts);

        var statusZero = statusCritical with
        {
            EvaluatedAt = tExpired + TimeSpan.FromSeconds(20),
            MinimumLookAheadUkc = Length.FromMetres(0.0),
        };
        var snapRealert = monitor.Evaluate(tExpired + TimeSpan.FromSeconds(20), [fleet], ukcStatuses: [statusZero]);
        Assert.Equal(FleetAlertState.New, Assert.Single(snapRealert.Alerts).State);

        // 6. Clearing breach resolves the alert automatically.
        var statusClear = statusZero with
        {
            EvaluatedAt = tExpired + TimeSpan.FromSeconds(30),
            IsUkcBreach = false,
            MinimumLookAheadUkc = Length.FromMetres(3.5),
        };
        Assert.Empty(monitor.Evaluate(tExpired + TimeSpan.FromSeconds(30), [fleet], ukcStatuses: [statusClear]).Alerts);
    }

    [Fact]
    public void Grounding_ahead_escalates_on_new_hazard_or_imminent_ttr_and_respects_option_toggle()
    {
        var monitor = new FleetAlertMonitor();
        var fleet = MakeFleet("f1", "North Sea", T0, MakeMember(KeyAlpha, "MV Alpha", FleetVesselPresence.Live));

        // Grounding ahead 10m away with positive UKC starts as Warning.
        var status1 = new FleetVesselUkcStatus
        {
            VesselKey = KeyAlpha,
            EvaluatedAt = T0,
            MinimumLookAheadUkc = Length.FromMetres(1.2),
            WaterDepth = Depth.FromMetres(8.2),
            DepthBasis = "charted_only",
            IsGroundingAhead = true,
            TimeToReach = TimeSpan.FromMinutes(10),
            HazardSummary = "Shoal bank ahead",
        };
        var snap1 = monitor.Evaluate(T0, [fleet], ukcStatuses: [status1]);
        var alert1 = Assert.Single(snap1.Alerts);
        Assert.Equal(FleetAlertKind.GroundingAhead, alert1.Kind);
        Assert.Equal(FleetAlertSeverity.Warning, alert1.Severity);

        // Acknowledge, then new hazard summary arrives -> re-alerts!
        Assert.True(monitor.Acknowledge(alert1.AlertId, T0 + TimeSpan.FromSeconds(10)));
        var statusNewHazard = status1 with
        {
            EvaluatedAt = T0 + TimeSpan.FromMinutes(1),
            HazardSummary = "Isolated wreck ahead",
        };
        var snap2 = monitor.Evaluate(T0 + TimeSpan.FromMinutes(1), [fleet], ukcStatuses: [statusNewHazard]);
        var alert2 = Assert.Single(snap2.Alerts);
        Assert.Equal(FleetAlertState.New, alert2.State);
        Assert.Equal("Isolated wreck ahead", alert2.Summary);

        // Acknowledge at TTR 4m (Critical), then TTR drops to <= 1m -> re-alerts!
        var statusCrit = statusNewHazard with
        {
            EvaluatedAt = T0 + TimeSpan.FromMinutes(2),
            TimeToReach = TimeSpan.FromMinutes(4),
        };
        var snapCrit = monitor.Evaluate(T0 + TimeSpan.FromMinutes(2), [fleet], ukcStatuses: [statusCrit]);
        var alertCrit = Assert.Single(snapCrit.Alerts);
        Assert.Equal(FleetAlertSeverity.Critical, alertCrit.Severity);
        Assert.True(monitor.Acknowledge(alertCrit.AlertId, T0 + TimeSpan.FromMinutes(2) + TimeSpan.FromSeconds(5)));

        var statusFinal = statusCrit with
        {
            EvaluatedAt = T0 + TimeSpan.FromMinutes(5),
            TimeToReach = TimeSpan.FromSeconds(45),
        };
        var snapFinal = monitor.Evaluate(T0 + TimeSpan.FromMinutes(5), [fleet], ukcStatuses: [statusFinal]);
        Assert.Equal(FleetAlertState.New, Assert.Single(snapFinal.Alerts).State);

        // Disabling GroundingAhead in Options auto-clears the alert.
        monitor.Options = new FleetAlertOptions
        {
            EnabledKinds = new HashSet<FleetAlertKind> { FleetAlertKind.UkcBreach },
        };
        Assert.Empty(monitor.Evaluate(T0 + TimeSpan.FromMinutes(6), [fleet], ukcStatuses: [statusFinal]).Alerts);
    }

    private static FleetSnapshot MakeFleet(
        string id,
        string name,
        DateTimeOffset evaluatedAt,
        params FleetMemberSnapshot[] members) =>
        new(
            new FleetDefinition
            {
                Id = id,
                Name = name,
                Vessels = members.Select(m => m.Profile).ToArray(),
            },
            evaluatedAt,
            members);

    private static FleetMemberSnapshot MakeMember(
        VesselKey key,
        string? name,
        FleetVesselPresence presence,
        GeoPosition? position = null,
        TimeSpan? silenceDuration = null,
        Depth? draftDiscrepancy = null,
        VesselBindingChangedEventArgs? lastBindingChange = null)
    {
        var profile = new VesselProfile
        {
            Key = key,
            Imo = key.Imo,
            Name = name,
            Draft = draftDiscrepancy is not null ? Depth.FromMetres(10.0) : null,
        };

        VesselLastKnownState? lastKnown = position is { } pos
            ? new VesselLastKnownState
            {
                Key = key,
                Position = pos,
                ObservedAt = T0,
            }
            : null;

        return new FleetMemberSnapshot
        {
            Profile = profile,
            BindingStatus = VesselBindingStatus.Bound,
            Presence = presence,
            LastKnown = lastKnown,
            SilenceDuration = silenceDuration,
            HasDraftDiscrepancy = draftDiscrepancy is not null,
            DraftDiscrepancy = draftDiscrepancy,
            LastBindingChange = lastBindingChange,
        };
    }

    private static VoyageAssessment MakeAssessment(
        VesselKey key,
        string voyageId,
        VoyageStatus status,
        DateTimeOffset evaluatedAt,
        double crossTrackMetres = 0.0,
        string? routeName = "Test Route",
        bool isDelayed = false,
        TimeSpan? scheduleVariance = null,
        TimeSpan? silenceDuration = null) =>
        new()
        {
            VesselKey = key,
            VoyageId = voyageId,
            RouteName = routeName,
            EvaluatedAt = evaluatedAt,
            Status = status,
            NearestLegIndex = 0,
            NearestPointOnRoute = new GeoPosition(52.0, 4.0),
            CrossTrack = Length.FromMetres(crossTrackMetres),
            ActiveCrossTrackLimit = Length.FromMetres(200.0),
            DistanceToGo = Length.FromNauticalMiles(10.0),
            TotalRouteDistance = Length.FromNauticalMiles(20.0),
            ProgressFraction = 0.5,
            NextWaypointIndex = 1,
            IsScheduleDelayed = isDelayed,
            ScheduleVariance = scheduleVariance,
            SilenceDuration = silenceDuration,
        };
}
