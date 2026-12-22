using Avalonia.Controls;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;
using static EncDotNet.S100.Viewer.Tests.VesselsPanelFixture;

namespace EncDotNet.S100.Viewer.Tests.Voyages;

/// <summary>
/// The voyage UI (#2151) driven through its automation ids: the Voyage card in
/// the Vessels panel and Assign to fleet vessel in the Routes panel.
/// </summary>
public sealed class VoyageViewTests
{
    [AvaloniaFact]
    public async Task The_voyage_card_assigns_shows_and_unassigns_a_route()
    {
        await using var rig = new VoyageRig();
        using var fixture = new VesselsPanelFixture { Fleets = rig.Fleets, Voyages = rig.Service };
        var panel = fixture.Create(Vessel(VoyageRig.AuroraMmsi, "MV AURORA", 1.5));
        using var host = ViewHost.Show(new VesselListView { DataContext = panel }, width: 360, height: 900);

        host.Click(host.Find<ListBoxItem>(r => r.DataContext is VesselListItem { Name: "MV AURORA" }));
        Assert.True(host.IsShown("Vessels.Voyage"));
        Assert.False(host.IsShown("Vessels.Voyage.Unassign"));

        host.Click(host.Find<Button>("Vessels.Voyage.AssignRoute"));
        host.Click(host.Find<Button>("Vessels.Voyage.RouteChoice"));

        Assert.Same(rig.Route, rig.Service.RouteOf(VoyageRig.Aurora));
        host.Settle();
        Assert.Equal("Outer passage", host.Find<TextBlock>("Vessels.Voyage.Route").Text);
        Assert.True(host.IsShown("Vessels.Voyage.Unassign"));

        host.Click(host.Find<Button>("Vessels.Voyage.ShowRoute"));
        Assert.Equal([rig.Route], fixture.ShownRoutes);

        host.Click(host.Find<Button>("Vessels.Voyage.Unassign"));
        Assert.Null(rig.Service.BindingOf(VoyageRig.Aurora));
    }

    [AvaloniaFact]
    public async Task What_lies_ahead_shows_on_the_row_and_the_card_and_opens_the_findings()
    {
        await using var rig = new VoyageRiskRig(UiThread.RunOrPost);
        rig.AddWarning("1/26", VoyageRiskRig.OnSecondLeg(6));
        await rig.ReportAsync(TimeSpan.FromSeconds(5), VoyageRiskRig.OnSecondLeg(2), 90);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        using var fixture = new VesselsPanelFixture { Fleets = rig.Voyage.Fleets, Voyages = rig.Voyage.Service, VoyageRisks = rig.Risks };
        var panel = fixture.Create(Vessel(VoyageRig.AuroraMmsi, "MV AURORA", 1.5));
        using var host = ViewHost.Show(new VesselListView { DataContext = panel }, width: 360, height: 900);
        using var routes = ViewHost.Show(
            new RoutesView { DataContext = TestRoutesPanel.Create(rig.Routes, rig.Check, rig.Findings, voyages: rig.Voyage.Service) }, width: 360, height: 900);

        var row = host.Find<ListBoxItem>(r => r.DataContext is VesselListItem { Name: "MV AURORA" });
        Assert.EndsWith(" on leg 2", host.Find<TextBlock>("Vessels.Row.Risk").Text, StringComparison.Ordinal);
        Assert.Contains(" on leg 2", ((VesselListItem)row.DataContext!).HelpText, StringComparison.Ordinal);
        host.Click(row);
        Assert.Equal(rig.Summary, host.Find<TextBlock>("Vessels.Voyage.Risk").Text);

        host.Click(host.Find<Button>("Vessels.Voyage.ReviewFindings"));
        await rig.Check.WhenIdle();
        routes.Settle();

        var remaining = routes.Find<TextBlock>("Routes.Check.Remaining").Text;
        Assert.StartsWith("Remaining passage of MV AURORA from ", remaining, StringComparison.Ordinal);
        Assert.EndsWith("starting on leg 2 → 3", remaining, StringComparison.Ordinal);
        Assert.Equal(1, routes.Find<TabControl>("Routes.Check.Tabs").SelectedIndex);
        Assert.Contains(rig.Findings.Findings, f => f.LegIndex == 1);

        routes.Click(routes.Find<Button>("Routes.Check.WholeRoute"));
        await rig.Check.WhenIdle();
        routes.Settle();
        Assert.Null(rig.Check.Remaining);
        Assert.False(routes.IsShown("Routes.Check.WholeRoute"));
    }

    [AvaloniaFact]
    public async Task A_route_is_assigned_to_a_fleet_vessel_from_its_row_menu()
    {
        await using var rig = new VoyageRig();
        var panel = TestRoutesPanel.Create(rig.Traffic.Routes, voyages: rig.Service);
        using var host = ViewHost.Show(new RoutesView { DataContext = panel }, width: 360, height: 700);

        host.Click(host.Find<Button>("Routes.Row.Menu"));
        var assign = host.Find<MenuItem>("Routes.RowMenu.AssignToFleetVessel");
        Assert.True(assign.IsVisible);
        Assert.True(assign.IsEnabled);
        assign.Open();
        host.Settle();
        host.Click(host.Find<MenuItem>("Routes.RowMenu.FleetVessel"));

        Assert.Same(rig.Route, rig.Service.RouteOf(VoyageRig.Aurora));
        Assert.Equal("MV AURORA", Assert.Single(panel.Routes, r => r.Route == rig.Route).VesselsText);
    }
}
