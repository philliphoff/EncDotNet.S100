using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.DynamicSources;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Portrayals.Application;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Viewer.Services.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Tests.DynamicSources;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.Tests.RouteTraffic;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;
using static EncDotNet.S100.Viewer.Tests.VesselsPanelFixture;

namespace EncDotNet.S100.Viewer.Tests.Vessels;

/// <summary>
/// Managed fleets in the Vessels panel (#2149): scope switching, silent and
/// unheard fleet rows, zoom to fleet, dim other traffic, tag-filter fleet
/// options, profile editor, draught discrepancy and MMSI re-binding cues.
/// </summary>
public sealed class FleetVesselsPanelTests : IDisposable
{
    private static readonly ImoNumber ImoAlpha = new(9074729);
    private static readonly ImoNumber ImoBeta = new(9305582);
    private static readonly ImoNumber ImoGamma = new(9454436);

    private readonly VesselsPanelFixture _fixture = new();

    public void Dispose()
    {
        _fixture.Fleets?.Dispose();
        _fixture.Dispose();
    }

    [Fact]
    public void Scope_switching_shows_live_silent_and_unheard_fleet_rows_and_all_fleets()
    {
        var fleets = CreateFleets();
        var fleetA = fleets.CreateFleet("Pacific Tankers", "PAC", VesselMarkColour.Blue);
        var fleetB = fleets.CreateFleet("Harbour Tugs", "TUG", VesselMarkColour.Olive);

        // Live member in fleetA
        fleets.AddOrUpdateVessel(fleetA.Id, new VesselProfile
        {
            Key = VesselKey.ForImo(ImoAlpha),
            Imo = ImoAlpha,
            BoundMmsi = 366100100,
            Name = "PACIFIC ONE",
            Draft = Depth.FromMetres(10.0),
        });
        // Silent member in fleetA (persisted last-known fix, not in AIS feed)
        fleets.AddOrUpdateVessel(fleetA.Id, new VesselProfile
        {
            Key = VesselKey.ForImo(ImoBeta),
            Imo = ImoBeta,
            BoundMmsi = 366200200,
            Name = "PACIFIC TWO",
        });
        fleets.RecordLastKnown(new VesselLastKnownState
        {
            Key = VesselKey.ForImo(ImoBeta),
            BoundMmsi = 366200200,
            Position = new GeoPosition(47.61, -122.34),
            ObservedAt = Start.AddHours(-2),
        });
        // Unheard IMO-only member in fleetA
        fleets.AddOrUpdateVessel(fleetA.Id, new VesselProfile
        {
            Key = VesselKey.ForImo(ImoGamma),
            Imo = ImoGamma,
            Name = "PACIFIC THREE",
        });
        // Member in fleetB
        fleets.AddOrUpdateVessel(fleetB.Id, new VesselProfile
        {
            Key = VesselKey.ForMmsi(366900900),
            BoundMmsi = 366900900,
            Name = "HARBOUR HAWK",
        });

        var panel = _fixture.Create(
            Vessel(366100100, "PACIFIC ONE", 1.5),
            Vessel(366999999, "PASSERBY", 2.0));

        // All traffic shows the live AIS targets, with fleet chip on PACIFIC ONE.
        Assert.False(panel.IsFleetScopeActive);
        Assert.Equal(["PACIFIC ONE", "PASSERBY"], panel.Vessels.Select(v => v.Name).Order());
        Assert.Contains(panel.Vessels.Single(v => v.Name == "PACIFIC ONE").Chips, c => c.Text == "PAC");

        // Switch to Pacific Tankers: live + silent + unheard rows appear, passerby disappears.
        panel.SetFleetScope(fleetA.Id);
        Assert.True(panel.IsFleetScopeActive);
        Assert.Equal("Pacific Tankers (3)", panel.ScopeText);
        Assert.Equal("1 live · 1 silent · 1 waiting", panel.FleetStatusText);
        Assert.Equal(3, panel.Vessels.Count);

        var silentRow = panel.Vessels.Single(v => v.Name == "PACIFIC TWO");
        Assert.True(silentRow.IsSilent);
        Assert.True(silentRow.IsMutedRow);
        Assert.Contains("Silent", silentRow.Summary, StringComparison.Ordinal);
        Assert.Contains("47.61°N 122.34°W", silentRow.Summary, StringComparison.Ordinal);

        // Selecting and centering the silent vessel centers on its last-known fix and shows detail.
        panel.SelectedRow = silentRow;
        panel.CentreOnSelected();
        Assert.Single(_fixture.Map.CenterOnCalls);
        Assert.Equal(47.61, _fixture.Map.CenterOnCalls[0].Latitude, 3);
        Assert.Equal(-122.34, _fixture.Map.CenterOnCalls[0].Longitude, 3);
        Assert.Contains(panel.Detail.Sections, s => s.Heading == "Last known");

        // Unheard row shows "Waiting for IMO binding" and is selectable in VesselDetailView.
        var unheardRow = panel.Vessels.Single(v => v.Name == "PACIFIC THREE");
        Assert.True(unheardRow.IsUnheard);
        Assert.Equal("Waiting for IMO binding", unheardRow.Summary);
        panel.SelectedRow = unheardRow;
        Assert.Equal("Waiting for IMO binding", panel.Detail.Subtitle);

        // Switch to All fleets: includes fleetA (3) + fleetB (1) = 4 vessels.
        panel.SetFleetScope(FleetState.AllFleetsScopeId);
        Assert.Equal("All fleets (4)", panel.ScopeText);
        Assert.Equal(4, panel.Vessels.Count);

        // Switch back to All traffic.
        panel.SetFleetScope(null);
        Assert.False(panel.IsFleetScopeActive);
        Assert.Equal("All traffic", panel.ScopeText);
        Assert.Equal(2, panel.Vessels.Count);
    }

    [Fact]
    public void Zoom_to_fleet_fits_live_and_last_known_fleet_positions()
    {
        var fleets = CreateFleets();
        var fleet = fleets.CreateFleet("Pacific", "PAC", VesselMarkColour.Blue);
        fleets.AddOrUpdateVessel(fleet.Id, new VesselProfile
        {
            Key = VesselKey.ForMmsi(366100100),
            BoundMmsi = 366100100,
            Name = "LIVE ONE",
        });
        fleets.AddOrUpdateVessel(fleet.Id, new VesselProfile
        {
            Key = VesselKey.ForMmsi(366200200),
            BoundMmsi = 366200200,
            Name = "SILENT TWO",
        });
        fleets.RecordLastKnown(new VesselLastKnownState
        {
            Key = VesselKey.ForMmsi(366200200),
            BoundMmsi = 366200200,
            Position = new GeoPosition(47.80, -122.50),
            ObservedAt = Start.AddHours(-1),
        });

        var panel = _fixture.Create(Vessel(366100100, "LIVE ONE", 1.0));
        panel.SetFleetScope(fleet.Id);

        Assert.True(panel.ZoomToFleetCommand.CanExecute(null));
        panel.ZoomToFleetCommand.Execute(null);

        var extent = Assert.Single(_fixture.Map.ZoomToExtentCalls);
        Assert.True(extent.Width > 0);
        Assert.True(extent.Height > 0);

        // A fleet with only unheard vessels disables Zoom to fleet.
        var emptyFleet = fleets.CreateFleet("Waiting Only", "WT", VesselMarkColour.Slate);
        fleets.AddOrUpdateVessel(emptyFleet.Id, new VesselProfile
        {
            Key = VesselKey.ForImo(ImoGamma),
            Imo = ImoGamma,
            Name = "GHOST",
        });
        panel.SetFleetScope(emptyFleet.Id);
        Assert.False(panel.ZoomToFleetCommand.CanExecute(null));
    }

    [Fact]
    public async Task Dim_others_updates_portrayal_link_emphasize_and_extra_tracks()
    {
        await using var f = new RouteTrafficFixture();
        using var fleets = new FleetState(new ViewerSettings { IsReadOnly = true }, f.Clock, lastKnownSaveDelayMs: 0);
        var fleet = fleets.CreateFleet("Tankers", "TNK", VesselMarkColour.Blue);
        fleets.AddOrUpdateVessel(fleet.Id, new VesselProfile
        {
            Key = VesselKey.ForMmsi(366100100),
            BoundMmsi = 366100100,
            Name = "FLEET ONE",
        });

        using var link = new VesselPortrayalLink(f.Traffic, new(), f.Clock, fleets: fleets);
        using var layer = new DynamicSourceProcessor(
            new FakeDynamicFeatureSource("ais", new DynamicSourceMetadata { DisplayName = "AIS" }),
            VesselPortrayal.Ais,
            new SpecRef(SpecName.Ais, default),
            timeProvider: f.Clock);
        using var attached = link.Attach(layer);

        Assert.Null(Assert.IsType<VesselPortrayal>(layer.Portrayal).Options.Emphasize);
        Assert.Null(Assert.IsType<VesselPortrayal>(layer.Portrayal).Options.ExtraTrackFeatureIds);

        fleets.ActiveScopeFleetId = fleet.Id;
        var activeOptions = Assert.IsType<VesselPortrayal>(layer.Portrayal).Options;
        Assert.Null(activeOptions.Emphasize);
        Assert.NotNull(activeOptions.ExtraTrackFeatureIds);
        Assert.Contains("ais:366100100", activeOptions.ExtraTrackFeatureIds);

        fleets.DimOtherTraffic = true;
        var dimmedOptions = Assert.IsType<VesselPortrayal>(layer.Portrayal).Options;
        Assert.NotNull(dimmedOptions.Emphasize);
        Assert.True(dimmedOptions.Emphasize(Vessel(366100100, "FLEET ONE", 1)));
        Assert.False(dimmedOptions.Emphasize(Vessel(366999999, "OTHER", 2)));
    }

    [Fact]
    public void Tag_filter_includes_fleet_options_that_filter_all_traffic()
    {
        var fleets = CreateFleets();
        var fleet = fleets.CreateFleet("Pacific Tankers", "PAC", VesselMarkColour.Blue);
        fleets.AddOrUpdateVessel(fleet.Id, new VesselProfile
        {
            Key = VesselKey.ForMmsi(366100100),
            BoundMmsi = 366100100,
            Name = "PACIFIC ONE",
        });

        var panel = _fixture.Create(
            Vessel(366100100, "PACIFIC ONE", 1.0),
            Vessel(366200200, "OTHER CARGO", 2.0));

        var filter = Assert.IsType<VesselTagFilterViewModel>(panel.TagFilter);
        var fleetOption = Assert.Single(filter.Options, o => o.FleetId == fleet.Id);
        fleetOption.ChooseCommand.Execute(null);

        Assert.Equal("Fleet: Pacific Tankers", filter.Text);
        Assert.True(filter.IsActive);
        Assert.Equal(["PACIFIC ONE"], panel.Vessels.Select(v => v.Name));

        filter.Clear();
        Assert.Equal(2, panel.Vessels.Count);
    }

    [Fact]
    public void Detail_shows_draft_discrepancy_and_mmsi_rebinding_notices_and_saves_profile_edits()
    {
        var fleets = CreateFleets();
        var fleet = fleets.CreateFleet("Tankers", "TNK", VesselMarkColour.Blue);
        fleets.AddOrUpdateVessel(fleet.Id, new VesselProfile
        {
            Key = VesselKey.ForImo(ImoAlpha),
            Imo = ImoAlpha,
            BoundMmsi = 211000111,
            Name = "NORDIC STAR",
            Draft = Depth.FromMetres(11.2),
        });

        // Simulate reflagging: same IMO reports under a new MMSI and a differing draught (10.5 m).
        var reflaggedFeature = Vessel(
            636019876,
            "NORDIC STAR",
            1.5,
            more: new Dictionary<string, object?>
            {
                ["imoNumber"] = (uint)ImoAlpha.Value,
                [AisTargetAttributes.DraughtMetres] = 10.5,
            });

        var panel = _fixture.Create(reflaggedFeature);
        panel.SetFleetScope(fleet.Id);
        var row = Assert.Single(panel.Vessels);
        panel.SelectedRow = row;

        Assert.Equal("Profile 11.2 m · AIS reports 10.5 m", panel.Detail.DraftDiscrepancyText);
        Assert.Equal("MMSI changed 211 000 111 → 636 019 876", panel.Detail.BindingChangeText);
        Assert.Equal("Fleet profile…", panel.Detail.EditFleetProfileText);

        // Open profile editor and update draft so discrepancy resolves, and add notes.
        panel.Detail.EditFleetProfileCommand.Execute(null);
        var editor = Assert.IsType<FleetProfileEditorViewModel>(panel.Detail.FleetProfileEditor);
        editor.DraftText = "10.5";
        editor.MaxWindText = "32";
        editor.Notes = "Updated after bunkering.";
        var closed = false;
        panel.Detail.FleetProfileEditorClosed += (_, _) => closed = true;
        editor.SaveCommand.Execute(null);

        Assert.True(closed);
        Assert.Null(panel.Detail.DraftDiscrepancyText);
        var saved = fleets.FindProfile(VesselKey.ForImo(ImoAlpha));
        Assert.NotNull(saved);
        Assert.Equal(10.5, saved.Draft!.Value.TotalMetres, 2);
        Assert.Equal(32.0, saved.MaxWindSpeed!.Value.TotalKnots, 1);
        Assert.Equal("Updated after bunkering.", saved.Notes);
    }

    [AvaloniaFact]
    public void Fleet_controls_are_driven_through_automation_ids()
    {
        var fleets = CreateFleets();
        var panel = _fixture.Create(Vessel(366100100, "MV PACIFIC", 1.2));
        using var host = ViewHost.Show(new VesselListView { DataContext = panel }, width: 360, height: 900);

        // 1. Open scope flyout and create a new fleet via automation IDs.
        Assert.True(host.IsShown("Vessels.Fleet.Scope"));
        host.Click(host.Find<Button>("Vessels.Fleet.Scope"));
        host.Click(host.Find<Button>("Vessels.Fleet.New"));

        var nameBox = host.Find<TextBox>("Vessels.Fleet.Editor.Name");
        nameBox.Text = "Pacific Tankers";
        var labelBox = host.Find<TextBox>("Vessels.Fleet.Editor.ShortLabel");
        labelBox.Text = "PAC";
        host.Click(host.Find<Button>("Vessels.Fleet.Editor.Save"));

        Assert.True(panel.IsFleetScopeActive);
        Assert.Equal("Pacific Tankers (0)", panel.ScopeText);

        // 2. Add a vessel via the + Add vessel flyout.
        host.Click(host.Find<Button>("Vessels.Fleet.AddVessel"));
        host.Find<TextBox>("Vessels.Fleet.AddVessel.Imo").Text = ImoAlpha.ToString();
        host.Find<TextBox>("Vessels.Fleet.AddVessel.Mmsi").Text = "366100100";
        host.Find<TextBox>("Vessels.Fleet.AddVessel.Name").Text = "MV PACIFIC";
        host.Find<TextBox>("Vessels.Fleet.AddVessel.Draft").Text = "11.5";
        host.Click(host.Find<Button>("Vessels.Fleet.AddVessel.Save"));

        Assert.Single(panel.Vessels);
        Assert.Equal("1 live", host.Find<TextBlock>("Vessels.Fleet.Status").Text);

        // 3. Toggle Dim others and click Zoom to fleet.
        var dimToggle = host.Find<ToggleButton>("Vessels.Fleet.DimOthers");
        host.Click(dimToggle);
        Assert.True(fleets.DimOtherTraffic);

        host.Click(host.Find<Button>("Vessels.Fleet.Zoom"));
        Assert.Single(_fixture.Map.ZoomToExtentCalls);

        // 4. Select row and edit profile via Vessels.EditFleetProfile.
        host.Click(host.Find<ListBoxItem>(r => r.DataContext is VesselListItem { Name: "MV PACIFIC" }));
        host.Click(host.Find<Button>("Vessels.EditFleetProfile"));
        host.Find<TextBox>("Fleet.Profile.Notes").Text = "Bridge watch active.";
        host.Click(host.Find<Button>("Fleet.Profile.Save"));

        Assert.Equal("Bridge watch active.", fleets.FindProfile(VesselKey.ForImo(ImoAlpha))?.Notes);
    }

    private FleetState CreateFleets()
    {
        var fleets = new FleetState(new ViewerSettings { IsReadOnly = true }, _fixture.Clock, lastKnownSaveDelayMs: 0);
        _fixture.Fleets = fleets;
        return fleets;
    }
}
