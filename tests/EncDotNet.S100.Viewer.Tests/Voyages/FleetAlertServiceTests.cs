using System.Globalization;
using Avalonia.Controls;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Datasets.Pipelines.Watch;
using EncDotNet.S100.Mcp.Tools.Fleet;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.McpTools.Groups;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.Services.Voyages;
using EncDotNet.S100.Viewer.Services.Watch;
using EncDotNet.S100.Viewer.Tests.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.Tests.Notifications;
using EncDotNet.S100.Viewer.Tests.RouteTraffic;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.ViewModels.Activities;
using EncDotNet.S100.Viewer.ViewModels.Notifications;
using EncDotNet.S100.Viewer.Views.Notifications;
using EncDotNet.S100.Viewer.Views.Settings;
using static EncDotNet.S100.Viewer.Tests.Voyages.VoyageRiskRig;

namespace EncDotNet.S100.Viewer.Tests.Voyages;

/// <summary>
/// Proactive fleet alerts (#2223): <see cref="FleetAlertService"/>,
/// <see cref="FleetAlertToast"/>, <see cref="TrafficAlertBadge"/>,
/// <see cref="FleetAlertSettings"/>, and <see cref="ViewerFleetHost"/>.
/// </summary>
public sealed class FleetAlertServiceTests : IAsyncDisposable
{
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;
    private readonly VoyageRiskRig _rig = new();
    private readonly ViewerSettings _viewerSettings = new() { IsReadOnly = true };
    private readonly ViewerSettingsService _settings;
    private readonly FleetAlertService _service;

    public FleetAlertServiceTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        _settings = new ViewerSettingsService(_viewerSettings);
        _service = new FleetAlertService(
            _rig.Voyage.Fleets,
            _rig.Voyage.Service,
            _rig.Risks,
            _settings,
            () => _rig.Voyage.Traffic.Layer.Tracker,
            _rig.Voyage.Traffic.Clock,
            action => action(),
            start: false);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync()
    {
        _service.Dispose();
        await _rig.DisposeAsync();
        CultureInfo.CurrentCulture = _culture;
    }

    [Fact]
    public async Task Voyage_diversion_and_lifecycle_operations_update_snapshot()
    {
        // Put MV AURORA well off the route (3 NM east of leg 1 start) and hold past DiversionDwell (2 min).
        var divertedPos = RouteTrafficFixture.At(RouteTrafficFixture.Start, 90, 3.0);
        await _rig.ReportAsync(VoyageBindingService.Interval, divertedPos, 90);
        await _rig.ReportAsync(TimeSpan.FromMinutes(2) + TimeSpan.FromSeconds(5), divertedPos, 90);

        var alert = Assert.Single(_service.Current.Alerts, a => a.Kind == FleetAlertKind.VoyageDiverted);
        Assert.Equal(FleetAlertSeverity.Critical, alert.Severity);
        Assert.Equal(FleetAlertState.New, alert.State);
        Assert.Equal(1, _service.Current.UnacknowledgedCount);
        Assert.NotNull(alert.Position);

        Assert.True(_service.Acknowledge(alert.AlertId));
        Assert.Equal(FleetAlertState.Acknowledged, Assert.Single(_service.Current.Alerts).State);
        Assert.Equal(0, _service.Current.UnacknowledgedCount);
        Assert.False(_service.Acknowledge(alert.AlertId));

        Assert.True(_service.Mute(alert.AlertId, TimeSpan.FromMinutes(30)));
        Assert.Equal(FleetAlertState.Muted, Assert.Single(_service.Current.Alerts).State);

        Assert.True(_service.Unmute(alert.AlertId));
        Assert.Equal(FleetAlertState.Acknowledged, Assert.Single(_service.Current.Alerts).State);

        Assert.True(_service.Dismiss(alert.AlertId));
        Assert.Empty(_service.Current.Alerts);
    }

    [Fact]
    public async Task Voyage_risk_delta_raises_alert_and_review_clears_it()
    {
        _rig.AddWarning("1/26", OnSecondLeg(2));
        await _rig.ReportAsync(VoyageBindingService.Interval, OnFirstLeg(4.9), 0);
        await _rig.ReportAsync(VoyageRiskService.Cadence, OnSecondLeg(1), 90);
        Assert.DoesNotContain(_service.Current.Alerts, a => a.Kind == FleetAlertKind.VoyageRiskAdded);

        _rig.AddWarning("2/26", OnSecondLeg(6));
        await _rig.ReportAsync(VoyageRiskService.MinimumGap, OnSecondLeg(1.1), 90);

        var riskAlert = Assert.Single(_service.Current.Alerts, a => a.Kind == FleetAlertKind.VoyageRiskAdded);
        Assert.Equal(VoyageRig.Aurora, riskAlert.VesselKey);
        Assert.Equal(1, riskAlert.RiskFindingCount);
        Assert.NotEmpty(riskAlert.Summary);

        // Reviewing the vessel's findings resets the delta and clears the alert.
        Assert.True(_rig.Risks.Review(VoyageRig.Aurora));
        Assert.DoesNotContain(_service.Current.Alerts, a => a.Kind == FleetAlertKind.VoyageRiskAdded);
    }

    [Fact]
    public void Mmsi_rebound_event_raises_alert_and_settings_toggles_gate_triggers()
    {
        var now = _rig.Voyage.Traffic.Clock.GetUtcNow();
        _rig.Voyage.Fleets.Monitor.IngestStaticMetadata(new VesselStaticMetadata
        {
            Mmsi = 999000111,
            Imo = VoyageRig.AuroraImo,
            Name = "MV AURORA",
            ObservedAt = now,
        });

        var rebound = Assert.Single(_service.Current.Alerts, a => a.Kind == FleetAlertKind.MmsiRebound);
        Assert.Equal(VoyageRig.AuroraMmsi, rebound.PreviousMmsi);
        Assert.Equal(999000111u, rebound.NewMmsi);

        // Disabling the master switch clears all active alerts immediately.
        _settings.UpdateFleetAlerts(s => s with { Enabled = false });
        Assert.Empty(_service.Current.Alerts);

        // Re-enabling allows subsequent reflags to fire; disabling only MmsiRebound clears it.
        _settings.UpdateFleetAlerts(s => s with { Enabled = true });
        _rig.Voyage.Fleets.Monitor.IngestStaticMetadata(new VesselStaticMetadata
        {
            Mmsi = 999000222,
            Imo = VoyageRig.AuroraImo,
            Name = "MV AURORA",
            ObservedAt = now.AddSeconds(10),
        });
        Assert.Contains(_service.Current.Alerts, a => a.Kind == FleetAlertKind.MmsiRebound);

        _settings.UpdateFleetAlerts(s => s with { MmsiRebound = false });
        Assert.DoesNotContain(_service.Current.Alerts, a => a.Kind == FleetAlertKind.MmsiRebound);
    }

    [Fact]
    public void Opt_in_draft_discrepancy_is_off_by_default_and_fires_when_enabled()
    {
        _rig.Voyage.Fleets.AddOrUpdateVessel(_rig.Voyage.Fleet.Id, new VesselProfile
        {
            Key = VoyageRig.Aurora,
            Imo = VoyageRig.AuroraImo,
            BoundMmsi = VoyageRig.AuroraMmsi,
            Name = "MV AURORA",
            Draft = Quantities.Depth.FromMetres(7.0),
        });
        _rig.Voyage.Fleets.Monitor.IngestStaticMetadata(new VesselStaticMetadata
        {
            Mmsi = VoyageRig.AuroraMmsi,
            Imo = VoyageRig.AuroraImo,
            Name = "MV AURORA",
            Draught = Quantities.Depth.FromMetres(9.5),
            ObservedAt = _rig.Voyage.Traffic.Clock.GetUtcNow(),
        });
        _service.EvaluateNow();

        Assert.DoesNotContain(_service.Current.Alerts, a => a.Kind == FleetAlertKind.DraftDiscrepancy);

        _settings.UpdateFleetAlerts(s => s with { DraftDiscrepancy = true });
        Assert.Contains(_service.Current.Alerts, a => a.Kind == FleetAlertKind.DraftDiscrepancy);
    }

    [Fact]
    public async Task Viewer_fleet_host_reports_alert_counts_filters_and_acknowledges()
    {
        var host = new ViewerFleetHost(
            _rig.Voyage.Service,
            _rig.Risks,
            () => _rig.Voyage.Traffic.Layer,
            action =>
            {
                PassageCheckFixture.Serially(action);
                return Task.CompletedTask;
            },
            _service);

        var divertedPos = RouteTrafficFixture.At(RouteTrafficFixture.Start, 90, 3.0);
        await _rig.ReportAsync(VoyageBindingService.Interval, divertedPos, 90);
        await _rig.ReportAsync(TimeSpan.FromMinutes(2) + TimeSpan.FromSeconds(5), divertedPos, 90);

        var status = Value(await new GetFleetStatusTool(host).InvokeAsync(null, Ct));
        var fleet = Assert.Single(status.Fleets);
        Assert.Equal((1, 1), (fleet.ActiveAlertCount, fleet.UnacknowledgedAlertCount));
        var vessel = Assert.Single(fleet.Vessels);
        Assert.Equal((1, 1), (vessel.ActiveAlertCount, vessel.UnacknowledgedAlertCount));

        var alerts = Value(await new GetFleetAlertsTool(host).InvokeAsync(fleet.Id, "MV AURORA", unacknowledgedOnly: true, minSeverity: "critical", Ct));
        var alertDto = Assert.Single(alerts.Alerts);
        Assert.Equal(("voyage_diverted", "critical", "new"), (alertDto.Kind, alertDto.Severity, alertDto.State));
        Assert.Equal("critical", alerts.WorstUnacknowledgedSeverity);

        var ack = Value(await new AcknowledgeFleetAlertTool(host).InvokeAsync(alertDto.AlertId, Ct));
        Assert.True(ack.Acknowledged);
        Assert.Equal("acknowledged", ack.Alert.State);

        var ackAgain = Value(await new AcknowledgeFleetAlertTool(host).InvokeAsync(alertDto.AlertId, Ct));
        Assert.False(ackAgain.Acknowledged);

        var remainingUnack = Value(await new GetFleetAlertsTool(host).InvokeAsync(null, null, unacknowledgedOnly: true, minSeverity: null, Ct));
        Assert.Empty(remainingUnack.Alerts);

        var statusAfter = Value(await new GetFleetStatusTool(host).InvokeAsync(null, Ct));
        Assert.Equal((1, 0), (statusAfter.Fleets[0].ActiveAlertCount, statusAfter.Fleets[0].UnacknowledgedAlertCount));

        var missing = await new AcknowledgeFleetAlertTool(host).InvokeAsync("does-not-exist", Ct);
        Assert.True(missing.TryGetError(out var error));
        Assert.Equal("fleet_alert_not_found", error!.Code);
    }

    [Fact]
    public void Toast_coalesces_alerts_updates_in_place_and_announces_once()
    {
        var fake = new FakeFleetAlertService();
        var notifications = TestNotifications.Create();
        var announced = new List<string>();
        notifications.Announced += (_, text) => announced.Add(text);
        var shown = new List<string>();
        var reviewed = new List<string>();
        var openedVessels = 0;

        using var toast = new FleetAlertToast(
            fake,
            notifications,
            new FleetAlertToastActions(
                a => shown.Add(a.AlertId),
                a => reviewed.Add(a.AlertId),
                () => openedVessels++));

        Assert.Empty(notifications.Active);

        // Single voyage risk alert with position folds Show on chart + Mute into More… to stay on one row.
        var riskAlert = MakeAlert("a1", "MV AURORA", FleetAlertKind.VoyageRiskAdded, FleetAlertSeverity.Warning, position: new GeoPosition(47.6, -122.4));
        fake.Set(riskAlert);

        var card = Assert.Single(notifications.Active);
        Assert.Equal("New voyage risk: MV AURORA", card.Title);
        Assert.Equal(["More…", "Review findings", "Acknowledge"], card.Actions.Select(a => a.Label));
        Assert.Single(announced);

        card.Actions.Single(a => a.Label == "More…").MenuItems.Single(i => i.Label == "Show on chart").Command!.Execute(null);
        card.Actions.Single(a => a.Label == "Review findings").Command.Execute(null);
        Assert.Equal(["a1"], shown);
        Assert.Equal(["a1"], reviewed);

        // Single alert without position omits Show on chart and Review findings.
        var rebound = MakeAlert("a2", "HARBOUR HAWK", FleetAlertKind.MmsiRebound, FleetAlertSeverity.Warning, position: null);
        fake.Set(rebound);
        Assert.Same(card, Assert.Single(notifications.Active));
        Assert.Equal(["Mute…", "Acknowledge"], card.Actions.Select(a => a.Label));

        // Multiple alerts share the same persistent card, ordered worst severity first.
        var diverted = MakeAlert("a3", "NORDIC STAR", FleetAlertKind.VoyageDiverted, FleetAlertSeverity.Critical, position: new GeoPosition(47.7, -122.5));
        fake.Set(diverted, riskAlert, rebound);
        Assert.Same(card, Assert.Single(notifications.Active));
        Assert.Equal("3 fleet alerts", card.Title);
        Assert.Equal(NotificationSeverity.Error, card.Severity);
        var list = Assert.IsType<FleetAlertListViewModel>(card.CustomContent);
        Assert.Equal(3, list.Rows.Count);
        Assert.Equal("NORDIC STAR", list.Rows[0].VesselName);
        Assert.True(list.Rows[0].IsCritical);
        Assert.False(list.HasMore);
        Assert.Equal(["Open Vessels", "Acknowledge all 3"], card.Actions.Select(a => a.Label));

        // More than 3 alerts caps rows at 3 and offers only Open Vessels.
        var fourth = MakeAlert("a4", "SEA SPRITE", FleetAlertKind.VoyageOffTrack, FleetAlertSeverity.Warning, position: null);
        fake.Set(diverted, riskAlert, rebound, fourth);
        list = Assert.IsType<FleetAlertListViewModel>(card.CustomContent);
        Assert.Equal(3, list.Rows.Count);
        Assert.Equal("+1 more in Vessels", list.MoreText);
        Assert.Equal(["Open Vessels"], card.Actions.Select(a => a.Label));
        card.Actions[0].Command.Execute(null);
        Assert.Equal(1, openedVessels);

        // Closing the card does not acknowledge; it returns only when another alert becomes new.
        fake.Set(diverted, riskAlert);
        card.CloseCommand.Execute(null);
        Assert.Empty(notifications.Active);
        Assert.Equal(2, fake.Current.UnacknowledgedCount);

        fake.Set(diverted, riskAlert); // No new alert
        Assert.Empty(notifications.Active);

        fake.Set(diverted, riskAlert, rebound); // Rebound became new again
        Assert.Single(notifications.Active);

        // Acknowledging all dismisses the card.
        Assert.Single(notifications.Active).Actions.Single(a => a.Label == "Acknowledge all 3").Command.Execute(null);
        Assert.Empty(notifications.Active);
        Assert.Equal(0, fake.Current.UnacknowledgedCount);
    }

    [AvaloniaFact]
    public void Toast_list_renders_in_notification_host_and_announces_live_region()
    {
        var fake = new FakeFleetAlertService();
        var notifications = TestNotifications.Create();
        var view = new NotificationHost { ItemsSource = notifications.Active };
        notifications.Announced += (_, text) => view.Announce(text);

        using var toast = new FleetAlertToast(
            fake,
            notifications,
            new FleetAlertToastActions(_ => { }, _ => { }, () => { }));
        using var host = ViewHost.Show(view, width: 420, height: 400);

        fake.Set(
            MakeAlert("a1", "NORDIC STAR", FleetAlertKind.VoyageDiverted, FleetAlertSeverity.Critical, new GeoPosition(47.7, -122.5)),
            MakeAlert("a2", "MV AURORA", FleetAlertKind.VoyageOffTrack, FleetAlertSeverity.Warning, new GeoPosition(47.6, -122.4)));
        host.Settle();

        Assert.True(host.IsShown("Notification.FleetAlerts"));
        Assert.Contains(host.All<TextBlock>(), t => t.Text == "NORDIC STAR");
        Assert.Contains(host.All<TextBlock>(), t => t.Text == "MV AURORA");
        Assert.Contains("NORDIC STAR", host.Find<TextBlock>("Notification.Announcement").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Vessels_activity_badge_folds_own_ship_and_fleet_alert_counts()
    {
        var traffic = new FakeTrafficAlerts();
        var fleet = new FakeFleetAlertService();
        var badge = TrafficAlertBadge.ForOwnShip(traffic, fleet);
        var tab = new ActivityTab<object, UserControl>(
            "Vessels", 60, () => "VESSELS", "AIS vessels", () => new Border(), new object(),
            persistAsLastSelected: false, visibility: null, name: "Vessels", badge: badge);

        Assert.Equal(0, badge.BadgeCount);
        Assert.Equal("Vessels", ((IActivityTab)tab).NameWithBadge);

        fleet.Set(MakeAlert("f1", "MV AURORA", FleetAlertKind.VoyageDiverted, FleetAlertSeverity.Critical, null));
        Assert.Equal(1, badge.BadgeCount);
        Assert.Equal("Vessels, 1 new fleet alert", ((IActivityTab)tab).NameWithBadge);

        traffic.Set(FakeTrafficAlerts.Petrel);
        Assert.Equal(2, badge.BadgeCount);
        Assert.Equal("Vessels, 1 new close approach, 1 new fleet alert", ((IActivityTab)tab).NameWithBadge);

        fleet.Acknowledge("f1");
        Assert.Equal(1, badge.BadgeCount);
        Assert.Equal("Vessels, 1 new close approach", ((IActivityTab)tab).NameWithBadge);
    }

    [AvaloniaFact]
    public void Settings_page_toggles_persist_fleet_alert_preferences()
    {
        var traffic = new VesselTrafficState(_viewerSettings);
        var page = new VesselsSettingsPageViewModel(_settings, traffic);
        using var host = ViewHost.Show(new VesselsSettingsPage { DataContext = page }, width: 520, height: 2400);

        Assert.True(page.FleetAlertsEnabled);
        Assert.True(page.FleetAlertUkcBreach);
        Assert.True(page.FleetAlertGroundingAhead);
        Assert.True(page.FleetAlertVoyageDiverted);
        Assert.False(page.FleetAlertVoyageDelayed);
        Assert.False(page.FleetAlertDraftDiscrepancy);
        Assert.False(page.FleetAlertVesselSilent);
        Assert.False(page.FleetAlertVoyageArrived);

        var ukcBox = host.Find<CheckBox>("Settings.FleetAlerts.UkcBreach");
        ukcBox.BringIntoView();
        host.Click(ukcBox);
        Assert.False(page.FleetAlertUkcBreach);
        Assert.False(_viewerSettings.FleetAlerts!.UkcBreach);

        var groundingBox = host.Find<CheckBox>("Settings.FleetAlerts.GroundingAhead");
        groundingBox.BringIntoView();
        host.Click(groundingBox);
        Assert.False(page.FleetAlertGroundingAhead);
        Assert.False(_viewerSettings.FleetAlerts!.GroundingAhead);

        var delayedBox = host.Find<CheckBox>("Settings.FleetAlerts.VoyageDelayed");
        delayedBox.BringIntoView();
        host.Click(delayedBox);
        Assert.True(page.FleetAlertVoyageDelayed);
        Assert.True(_viewerSettings.FleetAlerts!.VoyageDelayed);

        var enabledSwitch = host.Find<ToggleSwitch>("Settings.FleetAlerts.Enabled");
        enabledSwitch.BringIntoView();
        host.Click(enabledSwitch);
        Assert.False(page.FleetAlertsEnabled);
        Assert.False(_viewerSettings.FleetAlerts!.Enabled);
    }

    /// <summary>
    /// Fleet alerts compare their text to tell a new danger from one the user
    /// dismissed, so that text stays English and the language changes nothing (#2253).
    /// </summary>
    [Fact]
    public async Task Alerts_fire_repeat_and_clear_the_same_in_every_language()
    {
        var (english, shownInEnglish) = await RunAlertsAsync("en", "en-US");
        var (pseudo, shownInPseudo) = await RunAlertsAsync("qps-ploc", "de-DE");

        Assert.Equal(english, pseudo);
        Assert.Contains(english, line => line.Contains("Land ahead at", StringComparison.Ordinal));
        Assert.Contains(english, line => line.StartsWith("dismissed:", StringComparison.Ordinal) && !line.Contains("GroundingAhead", StringComparison.Ordinal));
        Assert.Contains(english, line => line.StartsWith("new danger:", StringComparison.Ordinal) && line.Contains("GroundingAhead", StringComparison.Ordinal));
        Assert.NotEmpty(shownInEnglish);
        Assert.Equal(shownInEnglish.Count, shownInPseudo.Count);
        Assert.All(shownInEnglish, text => Assert.False(text.StartsWith('[')));
        Assert.All(shownInPseudo, text => Assert.StartsWith("[", text, StringComparison.Ordinal));
    }

    private static async Task<(List<string> Log, List<string> Shown)> RunAlertsAsync(string language, string region)
    {
        var (culture, strings, uiCulture) = (CultureInfo.CurrentCulture, Resources.Strings.Culture, CultureInfo.CurrentUICulture);
        await using var rig = new VoyageRiskRig();
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(region);
            Resources.Strings.Culture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);

            const uint mmsi = 366888999;
            rig.Voyage.Fleets.AddOrUpdateVessel(rig.Voyage.Fleet.Id, new VesselProfile
            {
                Key = VesselKey.ForMmsi(mmsi),
                BoundMmsi = mmsi,
                Name = "FREE ROVER",
                Draft = Depth.FromMetres(10),
                RequiredUkc = Depth.FromMetres(1),
            });
            GeoPosition[] Box(double south) =>
            [
                new(south, -122.425), new(south + 0.004, -122.425), new(south + 0.004, -122.415), new(south, -122.415), new(south, -122.425),
            ];
            var sources = new RouteCheckSources { Depth = new ConstantDepthSource(10.4), Charts = new LandAheadChartSource(Box(47.622)) };
            using var compliance = new WatchComplianceService(
                rig.Voyage.Traffic.Session,
                new WatchAreaState(new ViewerSettings { IsReadOnly = true }),
                () => ChartComplianceZoneSource.FromDatasets([]),
                rig.Voyage.Traffic.Clock,
                static a => a(),
                static a => a(),
                rig.Voyage.Fleets,
                log: null,
                settings: null,
                options: new ComplianceOptions { DwellToRaise = TimeSpan.Zero, DwellToClear = TimeSpan.Zero },
                ukcSources: () => sources);
            using var service = new FleetAlertService(
                rig.Voyage.Fleets,
                rig.Voyage.Service,
                rig.Risks,
                new ViewerSettingsService(new ViewerSettings { IsReadOnly = true }),
                () => rig.Voyage.Traffic.Layer.Tracker,
                rig.Voyage.Traffic.Clock,
                static a => a(),
                start: false,
                compliance: compliance);

            var log = new List<string>();
            var shown = new List<string>();
            void Step(string name)
            {
                rig.Voyage.Traffic.Report(mmsi, new GeoPosition(47.62, -122.42), 0, 10, "FREE ROVER");
                compliance.EvaluateNow();
                service.EvaluateNow();
                log.AddRange(compliance.Current.Select(v => $"{name}: {v.ViolationKey} {v.Severity} {v.Summary}"));
                log.Add($"{name}: " + string.Join(" | ", service.Current.Alerts.Select(a => $"{a.Kind} {a.State} {a.Severity} {a.Summary}")));
                shown.AddRange(compliance.Current.Select(v => WatchComplianceText.Summary(v)!));
            }

            Step("raised");
            Step("repeated");
            foreach (var alert in service.Current.Alerts.ToArray())
                Assert.True(service.Dismiss(alert.AlertId));
            Step("dismissed");
            sources = new RouteCheckSources { Depth = new ConstantDepthSource(10.4), Charts = new LandAheadChartSource(Box(47.6215)) };
            rig.Voyage.Traffic.Clock.Advance(TimeSpan.FromSeconds(30));
            Step("new danger");
            sources = new RouteCheckSources { Depth = new ConstantDepthSource(30) };
            rig.Voyage.Traffic.Clock.Advance(TimeSpan.FromSeconds(30));
            Step("cleared");
            return (log, shown);
        }
        finally
        {
            (CultureInfo.CurrentCulture, Resources.Strings.Culture, CultureInfo.CurrentUICulture) = (culture, strings, uiCulture);
        }
    }

    [Fact]
    public void Live_ukc_and_grounding_ahead_raise_fleet_alerts_for_no_voyage_vessels_and_respect_settings()
    {
        const uint noVoyageMmsi = 366888999;
        var noVoyageKey = VesselKey.ForMmsi(noVoyageMmsi);
        _rig.Voyage.Fleets.AddOrUpdateVessel(_rig.Voyage.Fleet.Id, new VesselProfile
        {
            Key = noVoyageKey,
            BoundMmsi = noVoyageMmsi,
            Name = "FREE ROVER",
            Draft = Depth.FromMetres(10.0),
            RequiredUkc = Depth.FromMetres(1.0),
        });

        var vesselPos = new GeoPosition(47.62, -122.42);
        var landOutline = new GeoPosition[]
        {
            new(47.622, -122.425), new(47.626, -122.425),
            new(47.626, -122.415), new(47.622, -122.415),
            new(47.622, -122.425),
        };
        var sources = new RouteCheckSources
        {
            Depth = new ConstantDepthSource(10.4),
            Charts = new LandAheadChartSource(landOutline),
        };

        var areas = new WatchAreaState(new ViewerSettings { IsReadOnly = true });
        using var compliance = new WatchComplianceService(
            _rig.Voyage.Traffic.Session,
            areas,
            () => ChartComplianceZoneSource.FromDatasets([]),
            _rig.Voyage.Traffic.Clock,
            static a => a(),
            static a => a(),
            _rig.Voyage.Fleets,
            log: null,
            settings: null,
            options: new ComplianceOptions { DwellToRaise = TimeSpan.Zero, DwellToClear = TimeSpan.Zero },
            ukcSources: () => sources);

        using var serviceWithUkc = new FleetAlertService(
            _rig.Voyage.Fleets,
            _rig.Voyage.Service,
            _rig.Risks,
            _settings,
            () => _rig.Voyage.Traffic.Layer.Tracker,
            _rig.Voyage.Traffic.Clock,
            static a => a(),
            start: false,
            compliance: compliance);

        // No voyage is assigned to FREE ROVER, yet live UKC breach + land ahead raise both fleet alerts.
        Assert.Null(_rig.Voyage.Service.BindingOf(noVoyageKey));
        _rig.Voyage.Traffic.Report(noVoyageMmsi, vesselPos, 0, 10, "FREE ROVER");
        compliance.EvaluateNow();
        serviceWithUkc.EvaluateNow();

        var ukcAlert = Assert.Single(serviceWithUkc.Current.Alerts, a => a.Kind == FleetAlertKind.UkcBreach);
        Assert.Equal(noVoyageKey, ukcAlert.VesselKey);
        Assert.Equal(FleetAlertSeverity.Critical, ukcAlert.Severity);
        Assert.Equal(0.4, ukcAlert.ObservedUkc!.Value.TotalMetres, 2);

        var groundingAlert = Assert.Single(serviceWithUkc.Current.Alerts, a => a.Kind == FleetAlertKind.GroundingAhead);
        Assert.Equal(noVoyageKey, groundingAlert.VesselKey);
        Assert.Equal(FleetAlertSeverity.Critical, groundingAlert.Severity);

        // Toast renders localized titles for UkcBreach and GroundingAhead.
        Assert.Equal("UKC breach", FleetAlertToast.KindTitle(FleetAlertKind.UkcBreach));
        Assert.Equal("Grounding ahead", FleetAlertToast.KindTitle(FleetAlertKind.GroundingAhead));

        // Disabling individual toggles clears each alert cleanly.
        _settings.UpdateFleetAlerts(s => s with { UkcBreach = false });
        Assert.DoesNotContain(serviceWithUkc.Current.Alerts, a => a.Kind == FleetAlertKind.UkcBreach);
        Assert.Contains(serviceWithUkc.Current.Alerts, a => a.Kind == FleetAlertKind.GroundingAhead);

        _settings.UpdateFleetAlerts(s => s with { GroundingAhead = false });
        Assert.DoesNotContain(serviceWithUkc.Current.Alerts, a => a.Kind == FleetAlertKind.GroundingAhead);
    }

    private sealed class ConstantDepthSource(double depthMetres) : IChartedDepthSource
    {
        public ChartedDepth? Sample(GeoPosition position) =>
            new ChartedDepth(depthMetres, ChartedDepthKind.Bathymetry, VerticalDatum: 10);

        public ChartedDepth? SampleBathymetry(GeoPosition position) => Sample(position);

        public IReadOnlyList<ChartedDepth> SampleAll(GeoPosition position) => [Sample(position)!];

        public void Sample(WaterMaskGrid grid, Span<float> depthMeters) => depthMeters.Fill((float)depthMetres);

        public double? FinestGridSpacingMeters(Pipelines.BoundingBox extent) => null;
    }

    private sealed class LandAheadChartSource(GeoPosition[] outline) : IRouteChartSource
    {
        private readonly SyntheticCell _cell = new("101TEST");

        public IReadOnlyList<RouteChartCell> CellsNear(Pipelines.BoundingBox extent) => [_cell];

        public IReadOnlyList<RouteChartFeature> FeaturesInCorridor(
            IReadOnlyList<GeoPosition> corridor,
            Pipelines.BoundingBox extent,
            RouteChartQuery query) =>
        [
            new RouteChartFeature(
                RouteChartFeatureKind.Land,
                _cell,
                "LAND-FLEET",
                "LandArea",
                [new Features.SurfacePart(outline, [])],
                []),
        ];

        private sealed class SyntheticCell(string id) : RouteChartCell(id)
        {
            public override CellRank? Rank => null;

            public override bool Covers(GeoPosition position) => true;
        }
    }

    private static FleetAlert MakeAlert(
        string id,
        string vesselName,
        FleetAlertKind kind,
        FleetAlertSeverity severity,
        GeoPosition? position) => new()
        {
            AlertId = id,
            VesselKey = VesselKey.ForMmsi(366100100),
            VesselName = vesselName,
            Kind = kind,
            Severity = severity,
            State = FleetAlertState.New,
            Title = kind.ToString(),
            Summary = $"{vesselName} triggered {kind}",
            Position = position,
            RaisedAt = RouteTrafficFixture.T0,
            UpdatedAt = RouteTrafficFixture.T0,
        };

    private static T Value<T>(ToolResult<T> result)
        where T : class
    {
        Assert.True(result.TryGetValue(out var value), result.TryGetError(out var error) ? error?.Message : null);
        return value!;
    }

    private sealed class FakeFleetAlertService : IFleetAlertService
    {
        public FleetAlertSnapshot Current { get; private set; } = FleetAlertSnapshot.Empty;

        public event EventHandler<FleetAlertSnapshot>? Changed;

        public void Set(params FleetAlert[] alerts)
        {
            Current = new FleetAlertSnapshot(alerts, RouteTrafficFixture.T0);
            Changed?.Invoke(this, Current);
        }

        public bool Acknowledge(string alertId)
        {
            var found = false;
            var updated = Current.Alerts.Select(a =>
            {
                if (a.AlertId != alertId)
                    return a;
                found = a.State != FleetAlertState.Acknowledged;
                return WithState(a, FleetAlertState.Acknowledged);
            }).ToArray();
            if (found)
                Set(updated);
            return found;
        }

        public int AcknowledgeAll()
        {
            var count = Current.UnacknowledgedCount;
            if (count > 0)
                Set([.. Current.Alerts.Select(a => a.State == FleetAlertState.New ? WithState(a, FleetAlertState.Acknowledged) : a)]);
            return count;
        }

        public bool Mute(string alertId, TimeSpan? duration = null)
        {
            var found = false;
            var updated = Current.Alerts.Select(a =>
            {
                if (a.AlertId != alertId)
                    return a;
                found = true;
                return WithState(a, FleetAlertState.Muted);
            }).ToArray();
            if (found)
                Set(updated);
            return found;
        }

        public bool Unmute(string alertId) => false;

        public bool Dismiss(string alertId)
        {
            var remaining = Current.Alerts.Where(a => a.AlertId != alertId).ToArray();
            if (remaining.Length == Current.Alerts.Count)
                return false;
            Set(remaining);
            return true;
        }

        private static FleetAlert WithState(FleetAlert a, FleetAlertState state) => new()
        {
            AlertId = a.AlertId,
            VesselKey = a.VesselKey,
            VesselName = a.VesselName,
            FleetIds = a.FleetIds,
            Kind = a.Kind,
            SubjectKey = a.SubjectKey,
            Severity = a.Severity,
            State = state,
            Title = a.Title,
            Summary = a.Summary,
            Position = a.Position,
            RaisedAt = a.RaisedAt,
            UpdatedAt = a.UpdatedAt,
            AcknowledgedAt = state == FleetAlertState.Acknowledged ? RouteTrafficFixture.T0 : a.AcknowledgedAt,
            MutedUntil = state == FleetAlertState.Muted ? RouteTrafficFixture.T0.AddHours(1) : null,
        };
    }
}
