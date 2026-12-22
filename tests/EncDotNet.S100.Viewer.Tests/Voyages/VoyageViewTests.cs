using Avalonia.Controls;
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
