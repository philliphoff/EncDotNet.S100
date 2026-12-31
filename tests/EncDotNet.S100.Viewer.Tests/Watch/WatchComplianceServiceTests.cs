using System.Text;
using Avalonia.Controls;
using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Watch;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Datasets.S122;
using EncDotNet.S100.Datasets.S124;
using EncDotNet.S100.Features;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Testing.Scenarios.Writers;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.McpTools.Groups;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Watch;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.Tests.Notifications;
using EncDotNet.S100.Viewer.Tests.RouteTraffic;
using EncDotNet.S100.Viewer.Tools;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.ViewModels.Activities;
using EncDotNet.S100.Viewer.ViewModels.Watch;
using EncDotNet.S100.Viewer.Views;
using static EncDotNet.S100.Testing.Scenarios.Writers.S101DocumentBuilder;

namespace EncDotNet.S100.Viewer.Tests.Watch;

/// <summary>
/// End-to-end tests for chart-driven Watch Compliance (#2220):
/// <see cref="WatchComplianceService"/>, <see cref="ChartComplianceZones"/>,
/// zero-drawing Watch panel tab unlock, scope filtering, <see cref="TrafficAlertService"/>,
/// <see cref="TrafficAlertToast"/>, <see cref="TrafficAlertBadge"/>,
/// <see cref="TrafficIndicatorViewModel"/>, <see cref="TrafficLog"/> CSV,
/// <see cref="WatchComplianceDrawing"/> map overlay, and <see cref="ComplianceSettings"/>.
/// </summary>
public sealed class WatchComplianceServiceTests : IAsyncDisposable
{
    private const uint VesselAlpha = 366100001;
    private const uint VesselBravo = 366100002;
    private const uint VesselFleet = 366100003;

    private readonly RouteTrafficFixture _fixture = new();
    private readonly WatchAreaState _areas;
    private readonly WatchEncounterService _encounters;
    private readonly WatchAnchorService _anchors;
    private readonly WatchReportingService _reporting;
    private readonly FleetState _fleets;
    private readonly VesselTagState _tags;
    private readonly ViewerSettingsService _settingsService;
    private readonly string _settingsPath;
    private ChartComplianceZoneSource _zoneSource = ChartComplianceZoneSource.FromDatasets([]);
    private WatchComplianceService? _compliance;
    private TrafficAlertService? _alerts;

    public WatchComplianceServiceTests()
    {
        _settingsPath = Path.Combine(Path.GetTempPath(), $"compliance-settings-{Guid.NewGuid():N}.json");
        var settings = new ViewerSettings { SettingsFilePath = _settingsPath };
        _settingsService = new ViewerSettingsService(settings);
        _areas = new WatchAreaState(new ViewerSettings { IsReadOnly = true });
        _encounters = new WatchEncounterService(_fixture.Session, _areas, _fixture.Clock);
        _anchors = new WatchAnchorService(
            _fixture.Session, _areas, () => ChartWatchFeatureSource.FromDatasets([]), _fixture.Clock, a => a(), a => a());
        _reporting = new WatchReportingService(_fixture.Session, _areas, _fixture.Clock, a => a());
        _fleets = new FleetState(new ViewerSettings { IsReadOnly = true }, _fixture.Clock);
        _tags = new VesselTagState(new ViewerSettings { IsReadOnly = true }, _fixture.Clock, TimeZoneInfo.Utc);
    }

    public ValueTask DisposeAsync()
    {
        _alerts?.Dispose();
        _compliance?.Dispose();
        _fleets.Dispose();
        _reporting.Dispose();
        _anchors.Dispose();
        _encounters.Dispose();
        try
        {
            if (File.Exists(_settingsPath))
                File.Delete(_settingsPath);
        }
        catch (IOException)
        {
        }

        return _fixture.DisposeAsync();
    }

    private (WatchComplianceService Compliance, TrafficAlertService Alerts) BuildServices(
        ComplianceOptions? options = null,
        Action<Action>? background = null,
        Func<RouteCheckSources>? ukcSources = null,
        Func<bool>? applyUndeclaredDatum = null)
    {
        _compliance = new WatchComplianceService(
            _fixture.Session,
            _areas,
            () => _zoneSource,
            _fixture.Clock,
            background ?? (static a => a()),
            static a => a(),
            _fleets,
            _reporting.Log,
            options is null ? _settingsService : null,
            options,
            ukcSources,
            applyUndeclaredDatum);
        _alerts = new TrafficAlertService(
            _fixture.Session,
            _fixture.Traffic,
            _fixture.Inputs,
            _encounters,
            _anchors,
            _fixture.Clock,
            static a => a(),
            _compliance);
        return (_compliance, _alerts);
    }

    [Fact]
    public void Extracts_S101_S122_and_S124_zones_in_background_and_evaluates_at_1Hz()
    {
        var s101 = BuildS101SpeedAndTssDataset();
        var s122 = BuildS122MpaDataset();
        var s124 = BuildS124WarningDataset();
        _zoneSource = ChartComplianceZoneSource.FromDatasets([s101, s122, s124]);

        var queued = new Queue<Action>();
        var (compliance, alerts) = BuildServices(
            new ComplianceOptions
            {
                DwellToRaise = TimeSpan.FromSeconds(5),
                DwellToClear = TimeSpan.FromSeconds(3),
                DefaultMpaSpeedLimit = Speed.FromKnots(10),
            },
            background: queued.Enqueue);

        // First 1 Hz tick queues background chart extraction without blocking.
        Advance(1);
        Assert.Single(queued);
        Assert.Empty(compliance.Zones.Zones);

        // Run the background extraction job.
        queued.Dequeue()();
        Assert.True(compliance.HasZones);
        Assert.Contains(compliance.Zones.Zones, z => z.Kind == ComplianceZoneKind.TssLane);
        Assert.Contains(compliance.Zones.Zones, z => z.Kind == ComplianceZoneKind.MarineProtectedArea);
        Assert.Contains(compliance.Zones.Zones, z => z.Kind == ComplianceZoneKind.NavigationalWarning);

        // Report vessel proceeding wrong-way (southbound in northbound 0° TSS lane) AND speeding in S-101 lane (15 kn > 10 kn limit).
        var tssSpot = new GeoPosition(47.62, -122.42);
        var mpaSpot = new GeoPosition(47.75, -122.42);
        var warnSpot = new GeoPosition(47.85, -122.42);

        _fixture.Report(VesselAlpha, tssSpot, 180, 15, "NORTH STAR");
        _fixture.Report(VesselBravo, mpaSpot, 90, 14, "PACIFIC WAVE");
        _fixture.Report(VesselFleet, warnSpot, 45, 10, "HARBOUR CREST");
        Advance(6);
        _fixture.Report(VesselAlpha, tssSpot, 180, 15, "NORTH STAR");
        _fixture.Report(VesselBravo, mpaSpot, 90, 14, "PACIFIC WAVE");
        _fixture.Report(VesselFleet, warnSpot, 45, 10, "HARBOUR CREST");
        Advance(1);

        Assert.Contains(compliance.Current, v => v.VesselId == TargetId.ForMmsi(VesselAlpha) && v.Rule == ComplianceRuleKind.TssWrongWay);
        Assert.Contains(compliance.Current, v => v.VesselId == TargetId.ForMmsi(VesselAlpha) && v.Rule == ComplianceRuleKind.SpeedLimit);
        Assert.Contains(compliance.Current, v => v.VesselId == TargetId.ForMmsi(VesselBravo) && v.Rule == ComplianceRuleKind.SpeedLimit);
        Assert.Contains(compliance.Current, v => v.VesselId == TargetId.ForMmsi(VesselFleet) && v.Rule == ComplianceRuleKind.NavigationalWarning);

        // TrafficAlertService surfaces all of them ordered by severity (Critical TSS wrong-way first).
        Assert.Equal(ComplianceRuleKind.TssWrongWay, alerts.ComplianceAlerts[0].Violation.Rule);
        Assert.Equal(ComplianceSeverity.Critical, alerts.ComplianceAlerts[0].Violation.Severity);
    }

    [Fact]
    public void Merges_fleet_vessel_profile_draft_and_membership_into_compliance_evaluation()
    {
        var s101 = BuildS101DraughtLimitDataset();
        _zoneSource = ChartComplianceZoneSource.FromDatasets([s101]);

        var fleet = _fleets.CreateFleet("Pacific Tankers", "PTK");
        _fleets.AddOrUpdateVessel(fleet.Id, new VesselProfile
        {
            Key = VesselKey.ForMmsi(VesselFleet),
            BoundMmsi = VesselFleet,
            Name = "PROFILE TANKER",
            Draft = EncDotNet.S100.Quantities.Depth.FromMetres(14.5),
            Length = Length.FromMetres(220),
            Beam = Length.FromMetres(36),
        });

        var (compliance, _) = BuildServices(new ComplianceOptions { DwellToRaise = TimeSpan.Zero });
        compliance.EvaluateNow();

        // Report position without AIS draught static data — FleetState profile draft (14.5 m > 12 m limit) triggers violation.
        _fixture.Report(VesselFleet, new GeoPosition(47.62, -122.42), 90, 8);
        compliance.EvaluateNow();

        var violation = Assert.Single(compliance.Current);
        Assert.Equal(ComplianceRuleKind.DimensionLimit, violation.Rule);
        Assert.Equal("PROFILE TANKER", violation.VesselName);
        Assert.Equal(14.5, violation.ObservedDraught!.Value.TotalMetres, 2);
        Assert.Contains(fleet.Id, violation.FleetIds);
    }

    [Fact]
    public void Scope_filtering_separates_all_traffic_watch_areas_and_managed_fleets()
    {
        _zoneSource = ChartComplianceZoneSource.FromDatasets([BuildS101SpeedAndTssDataset()]);

        var fleet = _fleets.CreateFleet("Coastal Express", "CEX");
        _fleets.AddOrUpdateVessel(fleet.Id, new VesselProfile
        {
            Key = VesselKey.ForMmsi(VesselFleet),
            BoundMmsi = VesselFleet,
            Name = "FLEET RUNNER",
        });

        // Watch area covers only the west half (-122.45..-122.42) and only the "west" sector is ticked.
        _areas.Put(
            new WatchArea("harbour", "Harbour", Box(47.58, -122.46, 47.66, -122.38))
            {
                Sectors =
                [
                    new WatchSector("west", "West", Box(47.58, -122.46, 47.66, -122.42)),
                    new WatchSector("east", "East", Box(47.58, -122.42, 47.66, -122.38)),
                ],
            },
            WatchAreaColour.Indigo);
        _areas.SetMine(new WatchSectorKey("harbour", "west"), true);

        var (compliance, alerts) = BuildServices(new ComplianceOptions { DwellToRaise = TimeSpan.Zero });
        compliance.EvaluateNow();

        // VesselAlpha is in West (operator's sector), VesselBravo is in East (other sector), VesselFleet is outside Watch Area (north) in same lane? Put Fleet in East.
        _fixture.Report(VesselAlpha, new GeoPosition(47.62, -122.44), 0, 15, "WEST VESSEL");
        _fixture.Report(VesselBravo, new GeoPosition(47.62, -122.40), 0, 15, "EAST VESSEL");
        _fixture.Report(VesselFleet, new GeoPosition(47.63, -122.40), 0, 15, "FLEET RUNNER");
        compliance.EvaluateNow();

        var vm = BuildComplianceViewModel(compliance, alerts, new SelectedComplianceViolation(), out _);

        // All traffic: 3 speed violations.
        Assert.Equal(3, vm.Violations.Count);

        // Watch areas & My sectors: only WEST VESSEL.
        vm.Scope = WatchComplianceScope.WatchAreas;
        var inSector = Assert.Single(vm.Violations);
        Assert.Equal("WEST VESSEL", inSector.Title);

        // Managed fleets: only FLEET RUNNER.
        vm.Scope = WatchComplianceScope.Fleets;
        var inFleet = Assert.Single(vm.Violations);
        Assert.Equal("FLEET RUNNER", inFleet.Title);
    }

    [AvaloniaFact]
    public void Zero_drawing_unlocks_watch_tabs_and_drives_compliance_tab_actions_by_automation_id()
    {
        _zoneSource = ChartComplianceZoneSource.FromDatasets([BuildS101SpeedAndTssDataset()]);
        var (compliance, alerts) = BuildServices(new ComplianceOptions { DwellToRaise = TimeSpan.Zero });
        compliance.EvaluateNow();

        // WatchAreaState is completely empty — zero watch areas drawn!
        Assert.True(_areas.Current.IsEmpty);

        var selected = new SelectedComplianceViolation();
        var complianceVm = BuildComplianceViewModel(compliance, alerts, selected, out var centred);
        var vessels = new WatchVessels(_fixture.Session, _tags);
        var encountersVm = new WatchEncountersViewModel(alerts, _encounters, new SelectedEncounter(), new WatchEncountersServices
        {
            Vessels = vessels,
            TimeFormat = new RouteTrafficFixture.Utc(),
            Time = _fixture.Clock,
            Post = static a => a(),
            CenterOn = static _ => { },
        });
        var reportsVm = new WatchReportsViewModel(_reporting, new WatchReportsServices
        {
            Areas = _areas,
            Alerts = alerts,
            Vessels = vessels,
            Selection = new SelectedVessel(),
            TimeFormat = new RouteTrafficFixture.Utc(),
            Time = _fixture.Clock,
            CenterOn = static _ => { },
            PickExportFile = static _ => Task.FromResult<string?>(null),
        });
        var anchoredVm = new WatchAnchoredViewModel(alerts, _anchors, new WatchAnchoredServices
        {
            Areas = _areas,
            Vessels = vessels,
            Selection = new SelectedVessel(),
            TimeFormat = new RouteTrafficFixture.Utc(),
            Time = _fixture.Clock,
            CenterOn = static _ => { },
        });
        var panel = new WatchPanelViewModel(
            _areas,
            encountersVm,
            reportsVm,
            anchoredVm,
            new WatchPanelActions { Editor = new WatchAreaEditor(_areas) },
            post: static a => a(),
            compliance: complianceVm);

        // Trigger a speed violation with zero watch areas drawn.
        var pos = new GeoPosition(47.62, -122.42);
        _fixture.Report(VesselAlpha, pos, 0, 14.2, "FAST FERRY");
        compliance.EvaluateNow();

        using var host = ViewHost.Show(new WatchPanelView { DataContext = panel }, width: 380, height: 900);

        // Tabs are unlocked even with WatchAreaState.IsEmpty!
        Assert.True(host.Find<TabControl>("Watch.Tabs").IsEnabled);
        Assert.Equal(1, panel.Compliance.Count);

        // Switch to Compliance tab via automation id.
        host.Click(host.Find<TabItem>("Watch.Tab.Compliance"));
        Assert.Equal(WatchPanelViewModel.ComplianceTab, panel.SelectedTab);
        Assert.True(host.IsShown("Watch.Compliance"));
        Assert.True(host.IsShown("Watch.Compliance.List"));

        // Select the violation row -> highlights zone + shows detail actions.
        var row = Assert.Single(complianceVm.Violations);
        host.Click(host.Find<ListBoxItem>(i => ReferenceEquals(i.DataContext, row)));
        Assert.NotNull(selected.Key);
        Assert.True(host.IsShown("Watch.Compliance.Detail"));

        // Show on chart centres on vessel.
        host.Click(host.Find<Button>("Watch.Compliance.ShowOnChart"));
        Assert.Single(centred);
        Assert.Equal(pos.Latitude, centred[0].Latitude, 4);

        // Acknowledge records ComplianceAcknowledged in TrafficLog and updates badge count.
        host.Click(host.Find<Button>("Watch.Compliance.Acknowledge"));
        Assert.Equal(0, panel.Compliance.Count);
        Assert.Contains(_reporting.Log.Entries, e => e.Kind == TrafficLogEntryKind.ComplianceAcknowledged);

        // Scope filter switches to Managed fleets (0 fleet violations) -> shows empty state.
        host.Click(host.Find<RadioButton>("Watch.Compliance.Scope.Fleets"));
        Assert.True(host.IsShown("Watch.Compliance.Empty"));
    }

    [Fact]
    public void Integrates_with_toast_badge_traffic_indicator_traffic_log_and_map_overlay()
    {
        _zoneSource = ChartComplianceZoneSource.FromDatasets([BuildS101SpeedAndTssDataset()]);
        var (compliance, alerts) = BuildServices(new ComplianceOptions { DwellToRaise = TimeSpan.Zero, DwellToClear = TimeSpan.Zero });
        compliance.EvaluateNow();

        var notifications = TestNotifications.Create();
        var openedCompliance = 0;
        var shownCompliance = new List<ComplianceAlert>();
        using var toast = new TrafficAlertToast(
            alerts,
            notifications,
            _fixture.Clock,
            new TrafficAlertToastActions(
                static _ => { },
                static _ => { },
                static () => { },
                static () => { },
                static () => { },
                static () => false,
                shownCompliance.Add,
                () => openedCompliance++));

        var badge = TrafficAlertBadge.ForWatch(alerts, _reporting);
        var indicator = new TrafficIndicatorViewModel(
            alerts,
            _reporting,
            static () => { },
            static () => { },
            static () => { },
            static () => { },
            static () => { },
            static () => { },
            () => openedCompliance++);

        var selected = new SelectedComplianceViolation();
        using var drawing = new WatchComplianceDrawing(compliance, alerts, selected);

        // Trigger a speed violation (with zero watch areas drawn!).
        var pos = new GeoPosition(47.62, -122.42);
        _fixture.Report(VesselAlpha, pos, 0, 14.5, "SPEEDSTER");
        compliance.EvaluateNow();

        // 1. Toast opened with compliance alert and Show on chart action.
        var card = Assert.Single(notifications.Active);
        Assert.Contains("SPEEDSTER", card.Title, StringComparison.Ordinal);
        card.Actions.Single(a => a.Label == "Show on chart").Command.Execute(null);
        Assert.Single(shownCompliance);

        // 2. Watch badge counts the new compliance violation.
        Assert.Equal(1, badge.BadgeCount);
        Assert.Contains("compliance", badge.BadgeName, StringComparison.OrdinalIgnoreCase);

        // 3. TRAFFIC status bar cell shows compliance alert and routes click to Watch › Compliance.
        Assert.True(indicator.IsVisible);
        Assert.True(indicator.HasNew);
        Assert.Contains("compliance", indicator.Text, StringComparison.OrdinalIgnoreCase);
        indicator.OpenCommand.Execute(null);
        Assert.Equal(1, openedCompliance);

        // 4. Map overlay scene contains highlighted compliance zone polygon and vessel cue.
        selected.Select(alerts.ComplianceAlerts[0].Violation.ViolationKey);
        var scene = WatchAreaOverlayScene.Build(
            _areas.Current, null, new Dictionary<(string, string), WatchLineStatus>(), [], PaletteType.Day, drawing.Drawn);
        var sceneZone = Assert.Single(scene.ComplianceZones!);
        Assert.True(sceneZone.IsSelected);
        var sceneVessel = Assert.Single(scene.ComplianceVessels!);
        Assert.True(sceneVessel.IsSelected);

        // 5. Acknowledge logs to TrafficLog CSV, clears badge and toast.
        var subject = alerts.ComplianceAlerts[0].Subject;
        alerts.Acknowledge(subject);
        Assert.Equal(0, badge.BadgeCount);
        Assert.False(indicator.HasNew);
        Assert.Empty(notifications.Active);

        // 6. Mute and Unmute work through ITrafficAlertService.
        alerts.Mute(subject, TimeSpan.FromMinutes(30));
        Assert.Equal(TrafficAlertResponse.Muted, alerts.ComplianceAlerts[0].Response);
        Assert.NotNull(alerts.MutedUntil(subject));
        alerts.Unmute(subject);
        Assert.Null(alerts.MutedUntil(subject));

        // 7. Vessel slows down -> violation clears and logs ComplianceCleared in TrafficLog CSV.
        Advance(1);
        _fixture.Report(VesselAlpha, pos, 0, 8.0, "SPEEDSTER");
        compliance.EvaluateNow();
        Assert.Empty(alerts.ComplianceAlerts);

        var csv = _reporting.Log.ToCsv();
        Assert.Contains("compliance_entered", csv, StringComparison.Ordinal);
        Assert.Contains("compliance_acknowledged", csv, StringComparison.Ordinal);
        Assert.Contains("compliance_cleared", csv, StringComparison.Ordinal);
    }

    [Fact]
    public void Unacknowledged_compliance_alert_is_retained_when_vessel_signal_is_lost_until_acknowledged()
    {
        _zoneSource = ChartComplianceZoneSource.FromDatasets([BuildS101SpeedAndTssDataset()]);
        var (compliance, alerts) = BuildServices(new ComplianceOptions
        {
            DwellToRaise = TimeSpan.Zero,
            DwellToClear = TimeSpan.Zero,
            RememberFor = TimeSpan.FromMinutes(1),
        });
        compliance.EvaluateNow();

        _fixture.Report(VesselAlpha, new GeoPosition(47.62, -122.42), 0, 15.0, "LOST RUNNER");
        compliance.EvaluateNow();
        var raised = Assert.Single(alerts.ComplianceAlerts);
        Assert.False(raised.IsSignalLost);

        // Advance past TargetTracker lost/expire timeout + ComplianceMonitor RememberFor so the vessel disappears from active reports.
        _fixture.Clock.Advance(TimeSpan.FromMinutes(15));
        _fixture.Layer.Sweep();
        Advance(2);
        compliance.EvaluateNow();

        var retained = Assert.Single(alerts.ComplianceAlerts);
        Assert.True(retained.IsSignalLost);
        Assert.Equal(TrafficAlertResponse.New, retained.Response);

        // Acknowledging clears the retained signal-lost alert.
        alerts.Acknowledge(retained.Subject);
        Assert.Empty(alerts.ComplianceAlerts);
    }

    [Fact]
    public void Settings_persist_and_toggles_update_compliance_monitor_live()
    {
        var page = new VesselsSettingsPageViewModel(_settingsService, _fixture.Traffic);

        // Verify defaults match ComplianceOptions.DefaultEnabledRules (EntryRestricted OFF by default).
        Assert.True(page.ComplianceEnabled);
        Assert.True(page.ComplianceTssWrongWay);
        Assert.True(page.ComplianceSpeedLimit);
        Assert.False(page.ComplianceEntryRestricted);
        Assert.Equal(0.5m, page.ComplianceSpeedMarginKnots);
        Assert.False(page.ComplianceUseDefaultMpaSpeed);
        Assert.True(page.ComplianceAlertCautionWarnings);
        Assert.True(page.ComplianceExemptServiceCraft);

        // Toggle settings and wire live service.
        var (compliance, _) = BuildServices();
        page.ComplianceEntryRestricted = true;
        page.ComplianceSpeedMarginKnots = 1.5m;
        page.ComplianceUseDefaultMpaSpeed = true;
        page.ComplianceDefaultMpaSpeedKnots = 9.0m;
        page.ComplianceTssWrongWay = false;

        Assert.True(compliance.Options.EnabledRules.HasFlag(ComplianceRuleKind.EntryRestricted));
        Assert.False(compliance.Options.EnabledRules.HasFlag(ComplianceRuleKind.TssWrongWay));
        Assert.Equal(1.5, compliance.Options.SpeedLimitMargin.TotalKnots, 3);
        Assert.Equal(9.0, compliance.Options.DefaultMpaSpeedLimit!.Value.TotalKnots, 3);

        // Reload from disk and verify persistence round-trip.
        var reloaded = ViewerSettings.Load(_settingsPath);
        Assert.NotNull(reloaded.WatchCompliance);
        Assert.True(reloaded.WatchCompliance.EntryRestricted);
        Assert.False(reloaded.WatchCompliance.TssWrongWay);
        Assert.Equal(1.5, reloaded.WatchCompliance.SpeedLimitMarginKnots, 3);
        Assert.Equal(9.0, reloaded.WatchCompliance.DefaultMpaSpeedLimitKnots!.Value, 3);

        // Disabling master toggle sets EnabledRules to None and updates IsEnabled.
        page.ComplianceEnabled = false;
        Assert.False(compliance.IsEnabled);
        Assert.Equal(ComplianceRuleKind.None, compliance.Options.EnabledRules);
    }

    [Fact]
    public async Task ViewerComplianceHost_shares_live_service_and_persists_rule_updates()
    {
        var s101 = BuildS101SpeedAndTssDataset();
        _zoneSource = ChartComplianceZoneSource.FromDatasets([s101]);
        var (compliance, _) = BuildServices();

        var host = new ViewerComplianceHost(
            new TestCatalog([s101]),
            _fixture.Session,
            _fleets,
            _areas,
            _fixture.Clock,
            compliance,
            _settingsService,
            invoke: static action =>
            {
                action();
                return Task.CompletedTask;
            });

        // Feed a speeding vessel, start the dwell timer, and advance past the default dwell.
        var spot = new GeoPosition(47.62, -122.42);
        _fixture.Report(VesselAlpha, spot, 0, 15, "NORTH STAR");
        compliance.EvaluateNow();
        Advance(35);
        _fixture.Report(VesselAlpha, spot, 0, 15, "NORTH STAR");
        compliance.EvaluateNow();

        var ct = TestContext.Current.CancellationToken;
        var snapshot = await host.ReadAsync(ct);
        Assert.True(snapshot.Enabled);
        Assert.Contains(snapshot.Violations, v => v.VesselId == TargetId.ForMmsi(VesselAlpha) && v.Rule == ComplianceRuleKind.SpeedLimit);
        Assert.Equal("NORTH STAR", snapshot.VesselNames[TargetId.ForMmsi(VesselAlpha)]);

        // Updating rules via MCP persists to ViewerSettingsService and updates the live service.
        var updatedOptions = compliance.Options with
        {
            EnabledRules = compliance.Options.EnabledRules & ~ComplianceRuleKind.SpeedLimit,
            SpeedLimitMargin = Speed.FromKnots(2.0),
            DefaultMpaSpeedLimit = Speed.FromKnots(8.5),
        };
        var updated = await host.SetRulesAsync(enabled: true, updatedOptions, ct);
        Assert.True(updated.Enabled);
        Assert.False(updated.Options.EnabledRules.HasFlag(ComplianceRuleKind.SpeedLimit));
        Assert.False(compliance.Options.EnabledRules.HasFlag(ComplianceRuleKind.SpeedLimit));
        Assert.Equal(2.0, compliance.Options.SpeedLimitMargin.TotalKnots, 3);
        Assert.Equal(8.5, compliance.Options.DefaultMpaSpeedLimit!.Value.TotalKnots, 3);

        var reloaded = ViewerSettings.Load(_settingsPath);
        Assert.NotNull(reloaded.WatchCompliance);
        Assert.False(reloaded.WatchCompliance.SpeedLimit);
        Assert.Equal(2.0, reloaded.WatchCompliance.SpeedLimitMarginKnots, 3);
        Assert.Equal(8.5, reloaded.WatchCompliance.DefaultMpaSpeedLimitKnots!.Value, 3);

        // After DwellToClear elapses, the disabled SpeedLimit violation clears from the live service.
        Advance(20);
        _fixture.Report(VesselAlpha, spot, 0, 15, "NORTH STAR");
        compliance.EvaluateNow();

        var afterUpdate = await host.ReadAsync(ct);
        Assert.DoesNotContain(afterUpdate.Violations, v => v.Rule == ComplianceRuleKind.SpeedLimit);

        // Disabling compliance altogether persists and immediately reports Enabled = false.
        var disabled = await host.SetRulesAsync(enabled: false, updatedOptions, ct);
        Assert.False(disabled.Enabled);
        Assert.False(compliance.IsEnabled);
        Assert.Empty((await host.ReadAsync(ct)).Violations);
    }

    [Fact]
    public void Multi_vessel_live_ukc_and_grounding_ahead_integrate_with_watch_alerts_log_and_corridor_drawing()
    {
        var shallowSpot = new GeoPosition(47.62, -122.42);
        var deepSpot = new GeoPosition(47.70, -122.42);
        var approachSpot = new GeoPosition(47.64, -122.42);
        var landBox = Box(47.643, -122.425, 47.648, -122.415);

        // Synthetic depth: shallow 9.5 m around shallowSpot, deep 25 m elsewhere; S-104 +0.0 m with matching datum (LAT = 10).
        var depthSource = new SyntheticDepthSource(pos =>
            Math.Abs(pos.Latitude - shallowSpot.Latitude) < 0.001
                ? new ChartedDepth(9.5, ChartedDepthKind.Bathymetry, VerticalDatum: 10, DatasetId: "102SHOAL")
                : new ChartedDepth(25.0, ChartedDepthKind.Bathymetry, VerticalDatum: 10, DatasetId: "102DEEP"));
        var waterSource = new SyntheticWaterLevelSource(0.0, verticalDatum: 10);
        var chartSource = new SyntheticChartSource(landBox, "101LAND");
        var sources = new RouteCheckSources
        {
            Depth = depthSource,
            WaterLevel = waterSource,
            Charts = chartSource,
        };

        var fleet = _fleets.CreateFleet("Sound Tankers", "STK");
        _fleets.AddOrUpdateVessel(fleet.Id, new VesselProfile
        {
            Key = VesselKey.ForMmsi(VesselFleet),
            BoundMmsi = VesselFleet,
            Name = "SHOAL TANKER",
            Draft = Quantities.Depth.FromMetres(9.0),
            RequiredUkc = Quantities.Depth.FromMetres(1.0),
        });

        _areas.Put(new WatchArea("channel", "Channel", Box(47.60, -122.45, 47.66, -122.39)), WatchAreaColour.Indigo);

        var (compliance, alerts) = BuildServices(
            new ComplianceOptions { DwellToRaise = TimeSpan.Zero, DwellToClear = TimeSpan.Zero },
            ukcSources: () => sources);

        // VesselFleet: shallow water under-hull UKC 0.5 m < 1.0 m required -> UnderKeelClearance breach.
        // VesselAlpha: deep water heading north at 10 kn toward landBox -> GroundingAhead with corridor!
        // VesselBravo: deep water heading south -> Clear (no violation, live assessment present).
        _fixture.Report(VesselFleet, shallowSpot, 0, 4, "SHOAL TANKER");
        _fixture.Report(VesselAlpha, approachSpot, 0, 10, "HEADING NORTH", draughtMetres: 6.0);
        _fixture.Report(VesselBravo, deepSpot, 180, 8, "DEEP RUNNER", draughtMetres: 8.0);
        compliance.EvaluateNow();

        Assert.True(compliance.HasLiveUkcSources);
        Assert.Equal(3, compliance.LiveUkcAssessments.Count);

        var fleetAssessment = compliance.GetLiveUkc(TargetId.ForMmsi(VesselFleet));
        Assert.NotNull(fleetAssessment);
        Assert.Equal(ClearanceBand.Below, fleetAssessment.UnderHull.Band);
        Assert.Equal(LiveUkcBasis.Adjusted, fleetAssessment.UnderHull.Basis);

        var bravoAssessment = compliance.GetLiveUkc(TargetId.ForMmsi(VesselBravo));
        Assert.NotNull(bravoAssessment);
        Assert.Equal(ClearanceBand.Meets, bravoAssessment.UnderHull.Band);

        var ukcViolation = Assert.Single(compliance.Current, v => v.Rule == ComplianceRuleKind.UnderKeelClearance);
        Assert.Equal(TargetId.ForMmsi(VesselFleet), ukcViolation.VesselId);
        Assert.Equal(ComplianceSeverity.Critical, ukcViolation.Severity);
        Assert.Equal(0.5, ukcViolation.ObservedUkc!.Value.TotalMetres, 2);
        Assert.Equal(1.0, ukcViolation.RequiredUkc!.Value.TotalMetres, 2);
        Assert.Equal(9.5, ukcViolation.ObservedWaterDepth!.Value.TotalMetres, 2);
        Assert.Equal("adjusted", ukcViolation.DepthBasis);
        Assert.Contains(fleet.Id, ukcViolation.FleetIds);
        Assert.NotNull(ukcViolation.Location);
        Assert.Contains("0.5", WatchComplianceText.Metric(ukcViolation), StringComparison.Ordinal);

        var groundingViolation = Assert.Single(compliance.Current, v => v.Rule == ComplianceRuleKind.GroundingAhead);
        Assert.Equal(TargetId.ForMmsi(VesselAlpha), groundingViolation.VesselId);
        Assert.Equal(ComplianceSeverity.Critical, groundingViolation.Severity);
        Assert.NotNull(groundingViolation.TimeToReach);
        Assert.NotNull(groundingViolation.DistanceAhead);

        // WatchComplianceViewModel scope filtering works on UKC and grounding violations!
        var selected = new SelectedComplianceViolation();
        var vm = BuildComplianceViewModel(compliance, alerts, selected, out _);
        Assert.Equal(2, vm.Violations.Count);
        vm.Scope = WatchComplianceScope.Fleets;
        Assert.Equal(TargetId.ForMmsi(VesselFleet), Assert.Single(vm.Violations).Violation.VesselId);
        vm.Scope = WatchComplianceScope.All;

        // Selecting the grounding violation draws its look-ahead corridor and hazard point on the map overlay!
        using var drawing = new WatchComplianceDrawing(compliance, alerts, selected);
        selected.Select(groundingViolation.ViolationKey);
        var drawnCorridor = Assert.Single(drawing.Drawn.Corridors!);
        Assert.Equal(groundingViolation.ViolationKey, drawnCorridor.Key);
        Assert.True(drawnCorridor.Outline.Count >= 3);
        Assert.NotNull(drawnCorridor.HazardPosition);

        var scene = WatchAreaOverlayScene.Build(
            _areas.Current, null, new Dictionary<(string, string), WatchLineStatus>(), [], PaletteType.Day, drawing.Drawn);
        var sceneCorridor = Assert.Single(scene.ComplianceCorridors!);
        Assert.NotNull(sceneCorridor.HazardPosition);

        // Acknowledge UKC violation -> logged in TrafficLog CSV with under_keel_clearance.
        var ukcAlert = alerts.ComplianceAlerts.Single(a => a.Violation.Rule == ComplianceRuleKind.UnderKeelClearance);
        alerts.Acknowledge(ukcAlert.Subject);

        // Move VesselFleet smoothly into deep water -> UKC violation clears and logs compliance_cleared.
        Advance(30);
        _fixture.Report(VesselFleet, new GeoPosition(47.622, -122.42), 0, 8, "SHOAL TANKER");
        compliance.EvaluateNow();
        Assert.DoesNotContain(compliance.Current, v => v.Rule == ComplianceRuleKind.UnderKeelClearance);

        var csv = _reporting.Log.ToCsv();
        Assert.Contains("under_keel_clearance", csv, StringComparison.Ordinal);
        Assert.Contains("grounding_ahead", csv, StringComparison.Ordinal);
        Assert.Contains("compliance_entered", csv, StringComparison.Ordinal);
        Assert.Contains("compliance_acknowledged", csv, StringComparison.Ordinal);
        Assert.Contains("compliance_cleared", csv, StringComparison.Ordinal);
    }

    [Fact]
    public void Live_ukc_prefers_profile_draft_over_ais_draught_and_skips_vessels_without_explicit_draught()
    {
        var spot = new GeoPosition(47.62, -122.42);
        var sources = new RouteCheckSources
        {
            Depth = new SyntheticDepthSource(_ => new ChartedDepth(12.5, ChartedDepthKind.Bathymetry, VerticalDatum: 10)),
        };

        var fleet = _fleets.CreateFleet("Draft Priority", "DPR");
        // VesselFleet has Profile.Draft = 12.0 m (breach over 12.5 m) AND AIS Type 5 draught = 5.0 m (would be clear).
        _fleets.AddOrUpdateVessel(fleet.Id, new VesselProfile
        {
            Key = VesselKey.ForMmsi(VesselFleet),
            BoundMmsi = VesselFleet,
            Name = "PROFILE WINS",
            Draft = Quantities.Depth.FromMetres(12.0),
        });

        var (compliance, _) = BuildServices(
            new ComplianceOptions { DwellToRaise = TimeSpan.Zero },
            ukcSources: () => sources);

        // VesselFleet: profile draft 12.0 m > AIS draught 5.0 m -> uses 12.0 m -> UKC 0.5 m < 1.2 m (10% of 12 m) -> breach!
        _fixture.Report(VesselFleet, spot, 0, 2, "PROFILE WINS", draughtMetres: 5.0);
        // VesselAlpha: no profile, AIS draught 11.8 m -> UKC 0.7 m < 1.18 m -> breach!
        _fixture.Report(VesselAlpha, spot, 0, 2, "AIS DRAUGHT", draughtMetres: 11.8);
        // VesselBravo: no profile draft and no AIS draught -> MUST be skipped!
        _fixture.Report(VesselBravo, spot, 0, 2, "NO DRAUGHT");
        compliance.EvaluateNow();

        var fleetUkc = compliance.GetLiveUkc(TargetId.ForMmsi(VesselFleet));
        Assert.NotNull(fleetUkc);
        Assert.Equal(12.0, fleetUkc.Draft.TotalMetres, 2);

        var alphaUkc = compliance.GetLiveUkc(TargetId.ForMmsi(VesselAlpha));
        Assert.NotNull(alphaUkc);
        Assert.Equal(11.8, alphaUkc.Draft.TotalMetres, 2);

        Assert.Null(compliance.GetLiveUkc(TargetId.ForMmsi(VesselBravo)));
        Assert.DoesNotContain(compliance.Current, v => v.VesselId == TargetId.ForMmsi(VesselBravo));
        Assert.Equal(2, compliance.Current.Count(v => v.Rule == ComplianceRuleKind.UnderKeelClearance));
    }

    [Fact]
    public void Live_ukc_settings_persist_and_drive_vessels_panel_readouts()
    {
        var page = new VesselsSettingsPageViewModel(_settingsService, _fixture.Traffic);
        Assert.True(page.ComplianceUnderKeelClearance);
        Assert.True(page.ComplianceGroundingAhead);
        Assert.Equal(1.0m, page.ComplianceRequiredUkcMetres);
        Assert.Equal(10m, page.ComplianceRequiredUkcDraftPercent);
        Assert.Equal(5.0m, page.ComplianceLookAheadMinutes);
        Assert.False(page.ComplianceUseSquatEstimate);
        Assert.Equal(0.70m, page.ComplianceSquatBlockCoefficient);
        Assert.False(page.ComplianceSquatConfinedWaterway);

        var shallowSpot = new GeoPosition(47.62, -122.42);
        var tightSpot = new GeoPosition(47.65, -122.42);
        var deepSpot = new GeoPosition(47.68, -122.42);
        var sources = new RouteCheckSources
        {
            Depth = new SyntheticDepthSource(pos =>
                Math.Abs(pos.Latitude - shallowSpot.Latitude) < 0.005
                    ? new ChartedDepth(10.5, ChartedDepthKind.Bathymetry, VerticalDatum: 10)
                    : Math.Abs(pos.Latitude - tightSpot.Latitude) < 0.005
                        ? new ChartedDepth(11.3, ChartedDepthKind.Bathymetry, VerticalDatum: 10)
                        : new ChartedDepth(18.0, ChartedDepthKind.Bathymetry, VerticalDatum: 10)),
        };

        var (compliance, alerts) = BuildServices(ukcSources: () => sources);

        // Update UKC & squat settings and verify persistence round-trip.
        page.ComplianceRequiredUkcMetres = 1.5m;
        page.ComplianceRequiredUkcDraftPercent = 15m;
        page.ComplianceLookAheadMinutes = 8.0m;
        page.ComplianceUseSquatEstimate = true;
        page.ComplianceSquatBlockCoefficient = 0.75m;
        page.ComplianceSquatConfinedWaterway = true;

        var reloaded = ViewerSettings.Load(_settingsPath);
        Assert.NotNull(reloaded.WatchCompliance);
        Assert.Equal(1.5, reloaded.WatchCompliance.RequiredUkcMetres, 2);
        Assert.Equal(15.0, reloaded.WatchCompliance.RequiredUkcDraftPercent, 2);
        Assert.Equal(8.0, reloaded.WatchCompliance.LookAheadMinutes, 2);
        Assert.True(reloaded.WatchCompliance.UseSquatEstimate);
        Assert.Equal(0.75, reloaded.WatchCompliance.SquatBlockCoefficient, 2);
        Assert.True(reloaded.WatchCompliance.SquatConfinedWaterway);

        // Reset to simple 1.0 m / 10% no-squat for clear Vessels panel band check (Below, Tight, Meets).
        page.ComplianceRequiredUkcMetres = 1.0m;
        page.ComplianceRequiredUkcDraftPercent = 10m;
        page.ComplianceUseSquatEstimate = false;

        _fixture.Report(VesselAlpha, shallowSpot, 0, 0, "BREACH VESSEL", draughtMetres: 10.0); // UKC 0.5 m < 1.0 m -> Below
        _fixture.Report(VesselBravo, tightSpot, 0, 0, "TIGHT VESSEL", draughtMetres: 10.0); // UKC 1.3 m in [1.0, 1.5) -> Tight
        _fixture.Report(VesselFleet, deepSpot, 0, 0, "CLEAR VESSEL", draughtMetres: 10.0); // UKC 8.0 m -> Meets
        compliance.EvaluateNow();

        var panel = new VesselListViewModel(
            [_fixture.Layer],
            new StaticCapabilityAccessor<IMapViewportController>(new RouteFindingsTests.RecordingViewport()),
            new VesselListServices
            {
                Alerts = alerts,
                Traffic = _fixture.Traffic,
                Compliance = compliance,
                Time = _fixture.Clock,
                TimeFormat = new RouteTrafficFixture.Utc(),
            });
        panel.IsShown = true;
        panel.Refresh();

        var breachRow = Assert.Single(panel.Vessels, v => v.Vessel.Mmsi == VesselAlpha);
        Assert.NotNull(breachRow.UkcText);
        Assert.Contains("0.5", breachRow.UkcText, StringComparison.Ordinal);
        Assert.True(breachRow.IsUkcWarning);
        Assert.False(breachRow.IsUkcCaution);
        Assert.Contains("Charted only", breachRow.UkcTooltip, StringComparison.Ordinal);

        var tightRow = Assert.Single(panel.Vessels, v => v.Vessel.Mmsi == VesselBravo);
        Assert.NotNull(tightRow.UkcText);
        Assert.Contains("1.3", tightRow.UkcText, StringComparison.Ordinal);
        Assert.True(tightRow.IsUkcCaution);
        Assert.False(tightRow.IsUkcWarning);

        var clearRow = Assert.Single(panel.Vessels, v => v.Vessel.Mmsi == VesselFleet);
        Assert.NotNull(clearRow.UkcText);
        Assert.False(clearRow.IsUkcCaution);
        Assert.False(clearRow.IsUkcWarning);

        // Selecting a row populates live UKC pill and detail rows on VesselDetailViewModel.
        panel.SelectedRow = breachRow;
        Assert.Equal(breachRow.UkcText, panel.Detail.UkcText);
        Assert.True(panel.Detail.IsUkcWarning);
        Assert.Contains(panel.Detail.Sections, s => s.Heading == Resources.Strings.Vessels_LiveUkc_DetailSection);
    }

    private sealed class SyntheticDepthSource(Func<GeoPosition, ChartedDepth?> sample) : IChartedDepthSource
    {
        public ChartedDepth? Sample(GeoPosition position) => sample(position);

        public ChartedDepth? SampleBathymetry(GeoPosition position) => sample(position);

        public IReadOnlyList<ChartedDepth> SampleAll(GeoPosition position) =>
            sample(position) is { } depth ? [depth] : [];

        public void Sample(WaterMaskGrid grid, Span<float> depthMeters) => depthMeters.Fill(float.NaN);

        public double? FinestGridSpacingMeters(BoundingBox extent) => null;
    }

    private sealed class SyntheticWaterLevelSource(double heightMetres, int? verticalDatum) : IWaterLevelSource
    {
        private readonly WaterLevelSourceInfo _info = new("104TEST", WaterLevelSourceKind.Grid, verticalDatum);

        public IReadOnlyList<WaterLevelSourceInfo> Datasets => [_info];

        public IReadOnlyList<CoverageArea> Footprint => [];

        public IReadOnlyList<IWaterLevelSeries> Locate(GeoPosition position) => [new SyntheticWaterLevelSeries(_info, heightMetres)];

        private sealed class SyntheticWaterLevelSeries(WaterLevelSourceInfo source, double heightMetres) : IWaterLevelSeries
        {
            public WaterLevelSourceInfo Source => source;

            public DateTime Start => RouteTrafficFixture.T0.AddHours(-1).UtcDateTime;

            public DateTime End => RouteTrafficFixture.T0.AddHours(6).UtcDateTime;

            public IReadOnlyList<DateTime> StepsWithin(DateTime start, DateTime end) => [Start, End];

            public WaterLevelReading? ValueAt(DateTime utc) => new WaterLevelReading(heightMetres, utc);
        }
    }

    private sealed class SyntheticChartSource(GeoPosition[] landOutline, string datasetId) : IRouteChartSource
    {
        private readonly SyntheticCell _cell = new(datasetId);

        public IReadOnlyList<RouteChartCell> CellsNear(BoundingBox extent) => [_cell];

        public IReadOnlyList<RouteChartFeature> FeaturesInCorridor(
            IReadOnlyList<GeoPosition> corridor,
            BoundingBox extent,
            RouteChartQuery query) =>
        [
            new RouteChartFeature(
                RouteChartFeatureKind.Land,
                _cell,
                "LAND-1",
                "LandArea",
                [new SurfacePart(landOutline, [])],
                []),
        ];

        private sealed class SyntheticCell(string id) : RouteChartCell(id)
        {
            public override CellRank? Rank => null;

            public override bool Covers(GeoPosition position) => true;
        }
    }

    private sealed class TestCatalog(IReadOnlyList<LoadedDataset> datasets) : IDatasetCatalog
    {
        public IReadOnlyList<LoadedDataset> Datasets => datasets;

        public event EventHandler<DatasetCatalogChangedEventArgs>? Changed
        {
            add { }
            remove { }
        }
    }

    private WatchComplianceViewModel BuildComplianceViewModel(
        IWatchCompliance compliance,
        ITrafficAlertService alerts,
        SelectedComplianceViolation selected,
        out List<GeoPosition> centred)
    {
        var list = new List<GeoPosition>();
        centred = list;
        return new WatchComplianceViewModel(
            alerts,
            compliance,
            selected,
            new WatchComplianceServices
            {
                Areas = _areas,
                Vessels = new WatchVessels(_fixture.Session, _tags),
                VesselSelection = new SelectedVessel(),
                TimeFormat = new RouteTrafficFixture.Utc(),
                Time = _fixture.Clock,
                CenterOn = list.Add,
            });
    }

    private void Advance(int seconds)
    {
        for (var i = 0; i < seconds; i++)
            _fixture.Clock.Advance(TimeSpan.FromSeconds(1));
    }

    private static LoadedDataset BuildS101SpeedAndTssDataset()
    {
        var builder = new S101DocumentBuilder(agency: 550, subdivision: 1);
        builder.AddSurface(
            "TrafficSeparationSchemeLanePart",
            Box(47.58, -122.46, 47.66, -122.38),
            [],
            FeatureAttribute.FeatureName("Northbound TSS"),
            FeatureAttribute.Number("orientationValue", 0),
            new FeatureAttribute("vesselSpeedLimit", "",
                [new FeatureAttribute("speedLimit", "10"), new FeatureAttribute("speedUnits", "4")]));
        var document = builder.Build(new S101DatasetIdentification
        {
            DatasetName = "101COMP01.000",
            DatasetTitle = "Synthetic compliance cell. Not for navigation.",
            ProductSpecification = "INT.IHO.S-101.2.0",
            ProductSpecificationEdition = "2.0.0",
        });
        return new LoadedDataset(
            new DatasetId("s101-comp"),
            SpecRef.Parse("S-101/2.0.0"),
            new BoundingBox(47.58, -122.46, 47.66, -122.38),
            null,
            new S101DatasetData(S101Dataset.FromDocument(document)));
    }

    private static LoadedDataset BuildS101DraughtLimitDataset()
    {
        var builder = new S101DocumentBuilder(agency: 550, subdivision: 2);
        builder.AddSurface(
            "Fairway",
            Box(47.58, -122.46, 47.66, -122.38),
            [],
            FeatureAttribute.FeatureName("Shallow Channel"),
            FeatureAttribute.Number("maximumPermittedDraught", 12.0));
        var document = builder.Build(new S101DatasetIdentification
        {
            DatasetName = "101COMP02.000",
            DatasetTitle = "Synthetic draught limit cell. Not for navigation.",
            ProductSpecification = "INT.IHO.S-101.2.0",
            ProductSpecificationEdition = "2.0.0",
        });
        return new LoadedDataset(
            new DatasetId("s101-draught"),
            SpecRef.Parse("S-101/2.0.0"),
            new BoundingBox(47.58, -122.46, 47.66, -122.38),
            null,
            new S101DatasetData(S101Dataset.FromDocument(document)));
    }

    private static LoadedDataset BuildS122MpaDataset()
    {
        const string gml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <S122:Dataset gml:id="DS_MPA_COMP"
                xmlns:S122="http://www.iho.int/S122/1.0"
                xmlns:S100="http://www.iho.int/s100gml/5.0"
                xmlns:gml="http://www.opengis.net/gml/3.2">
                <gml:boundedBy>
                    <gml:Envelope srsName="EPSG:4326">
                        <gml:lowerCorner>47.70 -122.46</gml:lowerCorner>
                        <gml:upperCorner>47.80 -122.38</gml:upperCorner>
                    </gml:Envelope>
                </gml:boundedBy>
                <S122:members>
                    <S122:MarineProtectedArea gml:id="MPA_COMP_1">
                        <S122:featureName>
                            <S122:language>eng</S122:language>
                            <S122:name>Sound Whale Sanctuary</S122:name>
                            <S122:nameUsage>1</S122:nameUsage>
                        </S122:featureName>
                        <S122:restriction>27</S122:restriction>
                        <S122:geometry>
                            <S100:surfaceProperty>
                                <gml:Polygon srsName="EPSG:4326">
                                    <gml:exterior>
                                        <gml:LinearRing>
                                            <gml:posList>47.70 -122.46 47.70 -122.38 47.80 -122.38 47.80 -122.46 47.70 -122.46</gml:posList>
                                        </gml:LinearRing>
                                    </gml:exterior>
                                </gml:Polygon>
                            </S100:surfaceProperty>
                        </S122:geometry>
                    </S122:MarineProtectedArea>
                </S122:members>
            </S122:Dataset>
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(gml));
        return new LoadedDataset(
            new DatasetId("s122-comp"),
            SpecRef.Parse("S-122/2.0.0"),
            new BoundingBox(47.70, -122.46, 47.80, -122.38),
            null,
            new S122DatasetData(S122Dataset.Open(stream)));
    }

    private static LoadedDataset BuildS124WarningDataset()
    {
        const string gml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <S124:Dataset gml:id="DS_WARN_COMP"
                xmlns:S124="http://www.iho.int/S124/2.0"
                xmlns:S100="http://www.iho.int/s100gml/5.0"
                xmlns:gml="http://www.opengis.net/gml/3.2">
                <gml:boundedBy>
                    <gml:Envelope srsName="EPSG:4326">
                        <gml:lowerCorner>47.82 -122.46</gml:lowerCorner>
                        <gml:upperCorner>47.88 -122.38</gml:upperCorner>
                    </gml:Envelope>
                </gml:boundedBy>
                <S124:imembers>
                    <S124:NavwarnPreamble gml:id="PRE_COMP">
                        <S124:messageSeriesIdentifier>
                            <S124:agencyResponsibleForProduction>USCG</S124:agencyResponsibleForProduction>
                            <S124:nameOfSeries>NAVAREA XII</S124:nameOfSeries>
                            <S124:warningNumber>42</S124:warningNumber>
                            <S124:warningType code="4">NAVAREA Navigational Warning</S124:warningType>
                            <S124:year>2026</S124:year>
                        </S124:messageSeriesIdentifier>
                        <S124:publicationTime>2026-01-01T00:00:00Z</S124:publicationTime>
                    </S124:NavwarnPreamble>
                </S124:imembers>
                <S124:members>
                    <S124:NavwarnPart gml:id="PART_COMP">
                        <S124:fixedDateRange>
                            <S124:dateStart><S100:date>2026-01-01</S100:date></S124:dateStart>
                            <S124:dateEnd><S100:date>2026-12-31</S100:date></S124:dateEnd>
                        </S124:fixedDateRange>
                        <S124:warningInformation>
                            <S124:information>
                                <S124:language>eng</S124:language>
                                <S124:text>Live firing exercise area closed.</S124:text>
                            </S124:information>
                            <S124:navwarnTypeDetails code="120">Firing Exercise</S124:navwarnTypeDetails>
                        </S124:warningInformation>
                        <S124:geometry>
                            <S100:surfaceProperty>
                                <gml:Polygon srsName="EPSG:4326">
                                    <gml:exterior>
                                        <gml:LinearRing>
                                            <gml:posList>47.82 -122.46 47.82 -122.38 47.88 -122.38 47.88 -122.46 47.82 -122.46</gml:posList>
                                        </gml:LinearRing>
                                    </gml:exterior>
                                </gml:Polygon>
                            </S100:surfaceProperty>
                        </S124:geometry>
                    </S124:NavwarnPart>
                </S124:members>
            </S124:Dataset>
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(gml));
        return new LoadedDataset(
            new DatasetId("s124-comp"),
            SpecRef.Parse("S-124/2.0.0"),
            new BoundingBox(47.82, -122.46, 47.88, -122.38),
            null,
            new S124DatasetData(S124Dataset.Open(stream)));
    }

    private static GeoPosition[] Box(double south, double west, double north, double east) =>
        [new(south, west), new(north, west), new(north, east), new(south, east), new(south, west)];
}
