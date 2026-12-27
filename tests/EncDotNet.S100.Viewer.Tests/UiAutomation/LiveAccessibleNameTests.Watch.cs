using EncDotNet.S100.DataModel;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Services.Watch;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels.Watch;
using EncDotNet.S100.Viewer.Views;

namespace EncDotNet.S100.Viewer.Tests.UiAutomation;

public sealed partial class LiveAccessibleNameTests
{
    [AvaloniaFact]
    public async Task Watch_area_rows_have_real_names()
    {
        await using var rig = new WatchRig();
        GeoPosition[] Box(double s, double w, double n, double e) => [new(s, w), new(n, w), new(n, e), new(s, e), new(s, w)];
        var state = new WatchAreaState(new ViewerSettings { IsReadOnly = true });
        state.Put(
            new WatchArea("area-1", "Kestrel inner", Box(50.0, 0.0, 50.2, 0.3))
            {
                Sectors = [new WatchSector("sector-1", "West", Box(50.0, 0.0, 50.2, 0.15))],
                Limits = WatchAreaSettingsMapping.Limits(WatchLimitsPreset.Custom, 0.3, 8),
            },
            WatchAreaColour.Indigo);
        var panel = new WatchPanelViewModel(state, rig.Encounters, rig.Reports, rig.Anchored, new WatchPanelActions { Editor = new WatchAreaEditor(state) });
        using var host = ViewHost.Show(new WatchPanelView { DataContext = panel }, width: 420, height: 900);

        // The tabs are the panel's items; the areas are cards, not list rows.
        await AssertRealNamesAsync(host, minimumRows: 0);
    }

    [AvaloniaFact]
    public async Task Watch_encounter_rows_have_real_names()
    {
        await using var rig = new WatchRig();
        rig.PutHarbour("west");
        rig.ReportCrossing();
        rig.Run(8);
        rig.Selection.Select(WatchRig.Pair);
        using var host = ViewHost.Show(new WatchEncountersView { DataContext = rig.Encounters }, width: 420, height: 900);

        await AssertRealNamesAsync(host, minimumRows: 1);
    }

    [AvaloniaFact]
    public async Task Watch_report_rows_have_real_names()
    {
        await using var rig = new WatchRig();
        rig.PutHarbour("west");
        rig.PutGate();
        rig.CrossGate();
        using var host = ViewHost.Show(new WatchReportsView { DataContext = rig.Reports }, width: 420, height: 900);

        await AssertRealNamesAsync(host, minimumRows: 1);
    }

    [AvaloniaFact]
    public async Task Watch_anchored_rows_have_real_names()
    {
        await using var rig = new WatchRig();
        rig.PutHarbour("west");
        rig.Anchor(WatchRig.Sprite, WatchRig.AnchorSpot, "SEA SPRITE");
        rig.SelectedVessel.Select(WatchRig.Sprite);
        using var host = ViewHost.Show(new WatchAnchoredView { DataContext = rig.Anchored }, width: 420, height: 900);

        await AssertRealNamesAsync(host, minimumRows: 1);
    }

    [AvaloniaFact]
    public async Task Watch_line_settings_have_real_names()
    {
        await using var rig = new WatchRig();
        rig.PutHarbour();
        rig.PutGate();
        var panel = new WatchPanelViewModel(
            rig.Areas, rig.Encounters, rig.Reports, rig.Anchored, new WatchPanelActions { Editor = new WatchAreaEditor(rig.Areas) })
        {
            SelectedTab = WatchPanelViewModel.AreasTab,
        };
        var line = panel.Areas[0].Lines[0];
        line.IsForAll = false;
        line.IsEditing = true;
        using var host = ViewHost.Show(new WatchPanelView { DataContext = panel }, width: 420, height: 1200);

        await AssertRealNamesAsync(host, minimumRows: 0);
    }

    [AvaloniaFact]
    public async Task Watch_compliance_rows_have_real_names()
    {
        await using var rig = new WatchRig();
        var alerts = new EncDotNet.S100.Viewer.Tests.DynamicSources.Ais.FakeTrafficAlerts();
        var violation = new ComplianceViolation
        {
            ViolationKey = new ComplianceViolationKey(EncDotNet.S100.Tracking.TargetId.ForMmsi(WatchRig.Sprite), "zone-1", ComplianceRuleKind.SpeedLimit),
            VesselId = EncDotNet.S100.Tracking.TargetId.ForMmsi(WatchRig.Sprite),
            VesselName = "SEA SPRITE",
            ZoneId = "zone-1",
            ZoneName = "Harbour Speed Zone",
            ZoneKind = ComplianceZoneKind.SpeedZone,
            Rule = ComplianceRuleKind.SpeedLimit,
            Severity = ComplianceSeverity.Warning,
            Position = WatchRig.Middle,
            EnteredAt = rig.Fixture.Clock.GetUtcNow() - TimeSpan.FromMinutes(2),
            RaisedAt = rig.Fixture.Clock.GetUtcNow() - TimeSpan.FromMinutes(1),
            UpdatedAt = rig.Fixture.Clock.GetUtcNow(),
            ObservedSpeed = EncDotNet.S100.Quantities.Speed.FromKnots(14.2),
            SpeedLimit = EncDotNet.S100.Quantities.Speed.FromKnots(10.0),
        };
        alerts.SetCompliance(new EncDotNet.S100.Viewer.Services.DynamicSources.Ais.ComplianceAlert
        {
            Subject = EncDotNet.S100.Viewer.Services.DynamicSources.Ais.TrafficAlertSubject.ForCompliance(violation.ViolationKey),
            Violation = violation,
            Name = "SEA SPRITE",
            Since = violation.RaisedAt,
            Response = EncDotNet.S100.Viewer.Services.DynamicSources.Ais.TrafficAlertResponse.New,
        });

        using var compliance = new WatchComplianceService(
            rig.Fixture.Session,
            rig.Areas,
            static () => EncDotNet.S100.Datasets.Pipelines.Watch.ChartComplianceZoneSource.FromDatasets([]),
            rig.Fixture.Clock,
            static a => a(),
            static a => a());
        var selected = new SelectedComplianceViolation();
        selected.Select(violation.ViolationKey);
        var vm = new WatchComplianceViewModel(
            alerts,
            compliance,
            selected,
            new WatchComplianceServices
            {
                Areas = rig.Areas,
                Vessels = new WatchVessels(rig.Fixture.Session, rig.Tags),
                VesselSelection = rig.SelectedVessel,
                TimeFormat = new EncDotNet.S100.Viewer.Tests.RouteTraffic.RouteTrafficFixture.Utc(),
                Time = rig.Fixture.Clock,
                CenterOn = static _ => { },
            });
        using var host = ViewHost.Show(new WatchComplianceView { DataContext = vm }, width: 420, height: 900);

        await AssertRealNamesAsync(host, minimumRows: 1);
    }
}
