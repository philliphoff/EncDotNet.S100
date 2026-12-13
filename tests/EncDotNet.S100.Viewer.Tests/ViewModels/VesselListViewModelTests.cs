using System.Collections.Specialized;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Viewer.Services.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.ViewModels;
using static EncDotNet.S100.Viewer.Tests.VesselsPanelFixture;

namespace EncDotNet.S100.Viewer.Tests.ViewModels;

/// <summary>The Vessels panel's rows, order, selection, detail and footer.</summary>
public sealed class VesselListViewModelTests : IDisposable
{
    private const uint Isla = 200418301;
    private const uint Petrel = 200418306;
    private const uint Hollin = 200418320;

    private readonly VesselsPanelFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private static string[] Names(VesselListViewModel panel) => [.. panel.Vessels.Select(v => v.Name)];

    private static string? Value(VesselDetailViewModel detail, string label) =>
        detail.Sections.SelectMany(s => s.Rows).SingleOrDefault(r => r.Label == label)?.Value;

    // ── Rows ────────────────────────────────────────────────────────

    [Fact]
    public void A_row_says_what_and_where_a_vessel_is_and_how_close_it_comes()
    {
        var panel = _fixture.Create(Vessel(Isla, "ISLA MARROW", 1.9, closest: 0.34, minutes: 6, type: AisShipTypeClass.Passenger));

        var row = Assert.Single(panel.Vessels);
        Assert.Equal("ISLA MARROW", row.Name);
        Assert.Equal("Passenger · 1.9 NM · 000°", row.Summary);
        Assert.Equal("0.34 NM", row.ClosestText);
        Assert.Equal("in 6 min", row.TimeText);
        Assert.Null(row.NoteText);
    }

    [Theory]
    [InlineData(AisNavigationStatus.AtAnchor, 0.1, "At anchor")]
    [InlineData(AisNavigationStatus.Moored, null, "Moored")]
    [InlineData(AisNavigationStatus.UnderWayUsingEngine, null, "Moving away")]
    public void A_row_without_an_approach_says_why(AisNavigationStatus status, double? closest, string note)
    {
        var panel = _fixture.Create(Vessel(Hollin, "HOLLIN BANK", 1.5, closest, status: status));

        Assert.Equal(note, panel.Vessels[0].NoteText);
        Assert.Null(panel.Vessels[0].ClosestText);
    }

    [Fact]
    public void An_approach_past_the_prediction_horizon_has_no_distance()
    {
        var panel = _fixture.Create(Vessel(Isla, "ISLA MARROW", 9, closest: 3, minutes: 30));

        Assert.Null(panel.Vessels[0].ClosestText);
        Assert.Equal("Over 30 min", panel.Vessels[0].NoteText);
    }

    [Fact]
    public void A_vessel_without_a_name_goes_by_its_MMSI()
    {
        var panel = _fixture.Create(Vessel(Isla, null, 1));

        Assert.Equal("MMSI 200 418 301", panel.Vessels[0].Name);
    }

    [Fact]
    public void A_vessel_without_a_usable_position_is_left_out()
    {
        var panel = _fixture.Create(Vessel(Isla, "ISLA MARROW", double.NaN), Vessel(Petrel, "NORTHERN PETREL", 1));

        Assert.Equal(["NORTHERN PETREL"], Names(panel));
    }

    [Theory]
    [InlineData(TrafficAlertResponse.New, true, "Close approach")]
    [InlineData(TrafficAlertResponse.Acknowledged, true, "Close approach, acknowledged")]
    [InlineData(TrafficAlertResponse.Muted, false, "Close approach, muted")]
    public void An_alert_marks_its_row_by_what_the_user_did(object response, bool isUrgent, string mark)
    {
        _fixture.Alerts.Set(Alert(Isla, "ISLA MARROW", (TrafficAlertResponse)response));
        var panel = _fixture.Create(Vessel(Isla, "ISLA MARROW", 1.9, closest: 0.34));

        var row = panel.Vessels[0];
        Assert.True(row.HasAlert);
        Assert.Equal(isUrgent, row.IsUrgent);
        Assert.StartsWith(mark + " · 0.34 NM", row.HelpText, StringComparison.Ordinal);
    }

    [Fact]
    public void Without_the_alert_service_the_sources_flag_marks_a_row()
    {
        var dangerous = new Dictionary<string, object?> { [AisTargetAttributes.IsDangerous] = true };
        var panel = _fixture.Create(hasAlerts: false, Vessel(Isla, "ISLA MARROW", 1.9, closest: 0.34, more: dangerous));

        Assert.True(panel.Vessels[0].IsNew);
        Assert.Equal("Close 1", panel.CloseText);
        panel.SelectedRow = panel.Vessels[0];
        Assert.False(panel.Detail.CanAcknowledge);
        Assert.False(panel.Detail.CanMute);
    }

    [Fact]
    public void With_the_alert_service_the_sources_flag_is_ignored()
    {
        var dangerous = new Dictionary<string, object?> { [AisTargetAttributes.IsDangerous] = true };
        var panel = _fixture.Create(Vessel(Isla, "ISLA MARROW", 1.9, closest: 0.34, more: dangerous));

        Assert.False(panel.Vessels[0].HasAlert);
    }

    // ── Estimated, lost, gone ───────────────────────────────────────

    [Fact]
    public void A_coasting_vessel_shows_as_estimated_with_its_age()
    {
        var panel = _fixture.Create(
            Vessel(Isla, "SABLE WIND", 3, closest: 2.7, minutes: 5, state: TargetLifecycleState.Coasting, heardSecondsAgo: 70));

        Assert.Equal("Estimated · last heard 1 min ago", panel.Vessels[0].Summary);
        Assert.Equal("2.7 NM", panel.Vessels[0].ClosestText);
    }

    [Fact]
    public void A_lost_vessel_predicts_nothing()
    {
        var lost = Vessel(Isla, "ORRIN STAR", 3, closest: 0.2, state: TargetLifecycleState.Lost, heardSecondsAgo: 250);
        var panel = _fixture.Create(lost);

        var row = panel.Vessels[0];
        Assert.Equal("Signal lost · last heard 4 min ago", row.Summary);
        Assert.Null(row.ClosestText);
        Assert.Null(row.NoteText);

        _fixture.Alerts.Set(Alert(Isla, "ORRIN STAR", isSignalLost: true));
        _fixture.Refresh(panel);
        Assert.Equal("No prediction", row.NoteText);
    }

    [Fact]
    public void A_lost_vessel_with_an_alert_stays_until_the_alert_goes()
    {
        var panel = _fixture.Create(Vessel(Petrel, "NORTHERN PETREL", 2.9, closest: 0.2));
        _fixture.Alerts.Set(Alert(Petrel, "NORTHERN PETREL", isSignalLost: true));

        _fixture.Ais.SetFeatures([]);
        _fixture.Refresh(panel, TimeSpan.FromMinutes(5));

        var row = Assert.Single(panel.Vessels);
        Assert.Equal("Signal lost · last heard 5 min ago", row.Summary);
        Assert.True(row.IsNew);
        Assert.Equal("Close 1", panel.CloseText);

        _fixture.Alerts.Set();
        _fixture.Refresh(panel, TimeSpan.FromSeconds(5));
        Assert.Empty(panel.Vessels);
    }

    [Fact]
    public void An_alert_for_a_vessel_the_panel_never_saw_is_listed()
    {
        _fixture.Alerts.Set(Alert(Petrel, "200418306", isSignalLost: true), Alert(Isla, "ISLA MARROW", isSignalLost: true));
        var panel = _fixture.Create();

        Assert.Equal(["ISLA MARROW", "MMSI 200 418 306"], Names(panel).Order());
    }

    // ── Filter and search ───────────────────────────────────────────

    [Fact]
    public void Filters_count_and_list_their_vessels()
    {
        _fixture.Alerts.Set(Alert(Isla, "ISLA MARROW", TrafficAlertResponse.Muted));
        var panel = _fixture.Create(
            Vessel(Isla, "ISLA MARROW", 1, closest: 0.3),
            Vessel(Petrel, "NORTHERN PETREL", 2),
            Vessel(Hollin, "HOLLIN BANK", 3, status: AisNavigationStatus.AtAnchor));

        Assert.Equal(("All 3", "Under way 2", "Close 1"), (panel.AllText, panel.UnderWayText, panel.CloseText));

        panel.IsUnderWayChosen = true;
        Assert.Equal(["ISLA MARROW", "NORTHERN PETREL"], Names(panel));

        panel.IsCloseChosen = true;
        Assert.Equal(["ISLA MARROW"], Names(panel));
        Assert.Equal(
            "Standard limits: predicted within 0.5 NM in the next 15 min. Vessels at anchor, moored or stopped aren't included.",
            panel.CloseLimitsText);
    }

    [Theory]
    [InlineData("petrel")]
    [InlineData("418306")]
    [InlineData("200 418 306")]
    public void Search_finds_a_name_or_an_MMSI(string search)
    {
        var panel = _fixture.Create(Vessel(Isla, "ISLA MARROW", 1), Vessel(Petrel, "NORTHERN PETREL", 2));

        panel.SearchText = search;

        Assert.Equal(["NORTHERN PETREL"], Names(panel));
        Assert.Equal("All 2", panel.AllText);

        panel.SearchText = "zebra";
        Assert.Equal("No vessels match", panel.EmptyTitle);
    }

    [Fact]
    public void An_empty_close_list_says_what_was_checked_or_why_nothing_was()
    {
        var panel = _fixture.Create(
            Vessel(Isla, "ISLA MARROW", 1),
            Vessel(Petrel, "NORTHERN PETREL", 2),
            Vessel(Hollin, "HOLLIN BANK", 3, status: AisNavigationStatus.AtAnchor));
        panel.Filter = VesselFilter.Close;

        Assert.True(panel.IsNothingClose);
        Assert.Equal("No close approaches predicted", panel.EmptyTitle);
        Assert.Equal(
            "None of the 2 vessels under way is predicted within 0.5 NM in the next 15 min. Only vessels that send AIS are checked.",
            panel.EmptyDescription);

        _fixture.Alerts.WatchState = TrafficWatchState.OwnShipOutsideArea;
        _fixture.Refresh(panel);
        Assert.False(panel.IsNothingClose);
        Assert.Equal("Close approaches aren't being watched", panel.EmptyTitle);
        Assert.Equal("The AIS inputs don't cover the water around own ship.", panel.EmptyDescription);
    }

    // ── Sort ────────────────────────────────────────────────────────

    [Fact]
    public void Closest_approach_puts_alerts_by_time_then_approaches_by_distance_then_the_rest_by_range()
    {
        _fixture.Alerts.Set(Alert(Isla, "A13"), Alert(Petrel, "A6"));
        var panel = _fixture.Create(
            Vessel(5, "away near", 0.5),
            Vessel(6, "away far", 4),
            Vessel(7, "approach 2.9", 1, closest: 2.9, minutes: 1),
            Vessel(8, "approach 2.7", 6, closest: 2.7, minutes: 20),
            Vessel(Isla, "alert 13 min", 1, closest: 0.1, minutes: 13),
            Vessel(Petrel, "alert 6 min", 5, closest: 0.4, minutes: 6));

        panel.IsSortedByClosestApproach = true;

        Assert.Equal(["alert 6 min", "alert 13 min", "approach 2.7", "approach 2.9", "away near", "away far"], Names(panel));
        Assert.Equal("Closest approach", panel.SortText);
    }

    [Fact]
    public void Name_order_puts_vessels_without_a_name_last()
    {
        var panel = _fixture.Create(Vessel(1, null, 1), Vessel(2, "zulu", 2), Vessel(3, "ALFA", 3));

        panel.IsSortedByName = true;

        Assert.Equal(["ALFA", "zulu", "MMSI 000 000 001"], Names(panel));
    }

    [Fact]
    public void While_own_ship_is_off_the_list_is_by_name_and_the_choice_comes_back()
    {
        var panel = _fixture.Create(Vessel(1, "ZULU", 1, closest: 0.5), Vessel(2, "ALFA", 2, status: AisNavigationStatus.AtAnchor));
        Assert.Equal(["ZULU", "ALFA"], Names(panel));

        _fixture.HideOwnShip();
        _fixture.Refresh(panel);

        Assert.Equal(["ALFA", "ZULU"], Names(panel));
        Assert.Equal("Name", panel.SortText);
        Assert.Equal("Close –", panel.CloseText);
        Assert.True(panel.ShowsOwnShipOff);
        Assert.Equal("Cargo · At anchor", panel.Vessels[0].Summary);
        Assert.Equal("Cargo · 290° · 13.8 kn", panel.Vessels[1].Summary);
        Assert.Null(panel.Vessels[1].ClosestText);
        panel.ShowOwnShipCommand.Execute(null);
        Assert.Equal(["own ship"], _fixture.Requests);

        _fixture.ShowOwnShip();
        _fixture.Refresh(panel);
        Assert.Equal(["ZULU", "ALFA"], Names(panel));
        Assert.False(panel.ShowsOwnShipOff);
    }

    // ── Held order ──────────────────────────────────────────────────

    [Fact]
    public void The_order_changes_at_most_every_five_seconds()
    {
        var panel = _fixture.Create(Vessel(1, "ONE", 1), Vessel(2, "TWO", 2));

        _fixture.Ais.SetFeatures([Vessel(1, "ONE", 3), Vessel(2, "TWO", 2)]);
        _fixture.Refresh(panel, TimeSpan.FromSeconds(4));
        Assert.Equal(["ONE", "TWO"], Names(panel));
        Assert.Equal("Cargo · 3.0 NM · 000°", panel.Vessels[0].Summary);

        _fixture.Refresh(panel, TimeSpan.FromSeconds(1));
        Assert.Equal(["TWO", "ONE"], Names(panel));
    }

    [Fact]
    public void A_held_order_keeps_rows_in_place_and_says_how_many_would_move()
    {
        var panel = _fixture.Create(Vessel(1, "ONE", 1), Vessel(2, "TWO", 2), Vessel(3, "THREE", 3), Vessel(4, "FOUR", 4));
        panel.IsOrderHeld = true;

        // ONE falls behind and THREE is gone.
        _fixture.Ais.SetFeatures([Vessel(1, "ONE", 5), Vessel(2, "TWO", 2), Vessel(4, "FOUR", 4)]);
        _fixture.Refresh(panel, TimeSpan.FromMinutes(1));

        Assert.Equal(["ONE", "TWO", "THREE", "FOUR"], Names(panel));
        Assert.Equal("Cargo · 5.0 NM · 000°", panel.Vessels[0].Summary);
        Assert.Equal("No longer tracked", panel.Vessels[2].Summary);
        Assert.Equal("2 vessels would move", panel.PendingMovesText);
        Assert.Equal("All 3", panel.AllText);

        panel.UpdateOrderCommand.Execute(null);
        Assert.Equal(["TWO", "FOUR", "ONE"], Names(panel));
        Assert.False(panel.HasPendingMoves);
    }

    [Fact]
    public void A_vessel_that_appears_while_the_order_is_held_goes_to_the_end()
    {
        var panel = _fixture.Create(Vessel(1, "ONE", 1), Vessel(2, "TWO", 2));
        panel.IsOrderHeld = true;

        _fixture.Ais.SetFeatures([Vessel(3, "NEAREST", 0.5), Vessel(1, "ONE", 1), Vessel(2, "TWO", 2)]);
        _fixture.Refresh(panel);

        Assert.Equal(["ONE", "TWO", "NEAREST"], Names(panel));
        Assert.Equal("1 vessel would move", panel.PendingMovesText);

        panel.IsOrderHeld = false;
        _fixture.Refresh(panel, TimeSpan.FromSeconds(5));
        Assert.Equal(["NEAREST", "ONE", "TWO"], Names(panel));
    }

    // ── Selection ───────────────────────────────────────────────────

    [Fact]
    public void The_selection_follows_the_vessel_when_the_order_changes()
    {
        var panel = _fixture.Create(Vessel(1, "ONE", 1), Vessel(2, "TWO", 2));
        panel.SelectedRow = panel.Vessels[0];
        Assert.Equal(1u, _fixture.Selection.Mmsi);

        _fixture.Ais.SetFeatures([Vessel(1, "ONE", 3), Vessel(2, "TWO", 2)]);
        _fixture.Refresh(panel, TimeSpan.FromSeconds(5));

        Assert.Same(panel.Vessels[1], panel.SelectedRow);
        Assert.Equal("ONE", panel.Detail.Name);
        Assert.Empty(_fixture.Map.CenterOnCalls);

        panel.CentreOnSelected();
        Assert.Equal(3.0 / 60, Assert.Single(_fixture.Map.CenterOnCalls).Latitude, 6);
    }

    [Fact]
    public void A_selected_vessel_that_leaves_the_list_keeps_its_detail_and_says_why()
    {
        var panel = _fixture.Create(Vessel(1, "ONE", 1), Vessel(2, "TWO", 2));
        panel.SelectedRow = panel.Vessels[0];

        panel.Filter = VesselFilter.Close;
        Assert.Null(panel.SelectedRow);
        Assert.True(panel.HasDetail);
        Assert.Equal("Not in this filter", panel.Detail.Notice);

        panel.Filter = VesselFilter.All;
        Assert.Null(panel.Detail.Notice);
        Assert.Equal("ONE", panel.SelectedRow?.Name);

        _fixture.Ais.SetFeatures([Vessel(2, "TWO", 2)]);
        _fixture.Refresh(panel, TimeSpan.FromSeconds(5));
        Assert.Equal(["TWO"], Names(panel));
        Assert.Equal("No longer tracked", panel.Detail.Notice);
        Assert.False(panel.Detail.CanMute);

        // It's the same vessel when it comes back.
        _fixture.Ais.SetFeatures([Vessel(1, "ONE", 1), Vessel(2, "TWO", 2)]);
        _fixture.Refresh(panel, TimeSpan.FromSeconds(5));
        Assert.Equal("ONE", panel.SelectedRow?.Name);
        Assert.Null(panel.Detail.Notice);
    }

    [Fact]
    public void A_selection_made_elsewhere_shows_in_the_panel()
    {
        var panel = _fixture.Create(Vessel(1, "ONE", 1), Vessel(2, "TWO", 2));

        _fixture.Selection.Select(2);
        Assert.Equal("TWO", panel.SelectedRow?.Name);

        _fixture.Selection.Select(null);
        Assert.False(panel.HasDetail);
    }

    [Fact]
    public void A_selection_made_elsewhere_of_a_vessel_not_read_yet_replaces_the_old_one()
    {
        var panel = _fixture.Create(Vessel(1, "ONE", 1));
        panel.SelectedRow = panel.Vessels[0];
        _fixture.Ais.SetFeatures([Vessel(1, "ONE", 1), Vessel(2, "TWO", 2)]);

        _fixture.Selection.Select(2);

        Assert.Equal(2u, _fixture.Selection.Mmsi);
        Assert.Equal("TWO", panel.Selected?.Name);
    }

    [Fact]
    public void A_selection_made_elsewhere_stays_when_the_panel_has_no_such_vessel()
    {
        var panel = _fixture.Create(Vessel(1, "ONE", 1));
        panel.SelectedRow = panel.Vessels[0];

        _fixture.Selection.Select(3);

        Assert.Equal(3u, _fixture.Selection.Mmsi);
        Assert.Null(panel.Selected);
    }

    [Fact]
    public void Showing_a_vessel_opens_the_panel_and_clears_what_hides_it()
    {
        var panel = _fixture.Create(Vessel(1, "ONE", 1), Vessel(2, "TWO", 2));
        panel.SearchText = "two";
        var scrolls = 0;
        panel.ScrollToSelectedRequested += (_, _) => scrolls++;

        panel.ShowVessel(1);

        Assert.Equal("ONE", panel.SelectedRow?.Name);
        Assert.Equal(string.Empty, panel.SearchText);
        Assert.Equal(["panel"], _fixture.Requests);
        Assert.Equal(1, scrolls);

        panel.ShowCloseApproaches();
        Assert.True(panel.IsCloseChosen);
    }

    [Fact]
    public void Removing_the_AIS_layer_empties_the_panel()
    {
        var panel = _fixture.Create(Vessel(1, "ONE", 1));
        panel.SelectedRow = panel.Vessels[0];

        panel.SetAisSource(null, null);
        panel.RefreshIfNeeded();

        Assert.Empty(panel.Vessels);
        Assert.Equal("AIS targets aren't added", panel.EmptyTitle);
        Assert.Null(_fixture.Selection.Mmsi);
        Assert.False(panel.HasDetail);
    }

    // ── Own ship and the helm ───────────────────────────────────────

    [Fact]
    public void Own_ship_shows_apart_from_the_list()
    {
        var panel = _fixture.Create(Vessel(1, "ONE", 1));
        Assert.Equal("Simulated · 040° · 11.0 kn", panel.OwnShipText);

        panel.SelectedRow = panel.Vessels[0];
        panel.SelectOwnShipCommand.Execute(null);

        Assert.True(panel.IsOwnShipSelected);
        Assert.Null(panel.SelectedRow);
        Assert.Null(_fixture.Selection.Mmsi);
        Assert.Equal("Own ship", panel.Detail.Name);
        Assert.False(panel.Detail.CanTakeHelm);
        Assert.Single(_fixture.Map.CenterOnCalls);

        panel.SelectedRow = panel.Vessels[0];
        Assert.False(panel.IsOwnShipSelected);
    }

    [Fact]
    public void Taking_the_helm_selects_own_ship_which_can_release_it()
    {
        var panel = _fixture.Create(Vessel(1, "ONE", 1), Vessel(2, "TWO", 2));
        panel.SetAisSource(_fixture.Ais, _fixture.Ais);
        VesselHelmRequest? taken = null;
        var released = false;
        panel.HelmRequested += (_, request) => taken = request;
        panel.ReleaseHelmRequested += (_, _) => released = true;
        panel.SelectedRow = panel.Vessels[0];
        var card = panel.CreateCard(1);

        Assert.True(panel.Detail.CanTakeHelm);
        panel.Detail.TakeHelmCommand.Execute(null);
        Assert.Equal(new VesselHelmRequest(1, HelmVesselMode.StartFrom), taken);

        // The layer hides the vessel own ship follows.
        var all = new DynamicSources.FakeDynamicFeatureSource("raw", _fixture.Ais.Metadata);
        all.SetFeatures(_fixture.Ais.CurrentFeatures);
        _fixture.Ais.SetFeatures([Vessel(2, "TWO", 2)]);
        panel.SetAisSource(_fixture.Ais, all);
        _fixture.Helm.FollowedMmsi = 1;
        panel.HandleHelmEngaged();

        Assert.Equal(["TWO"], Names(panel));
        Assert.True(panel.IsOwnShipSelected);
        Assert.Equal("Waiting for ONE", panel.Detail.Subtitle);
        Assert.Equal("Own ship", card?.Name);
        Assert.True(panel.Detail.CanReleaseHelm);

        _fixture.Helm.LastFixUtc = Start;
        _fixture.Refresh(panel);
        Assert.Equal("Started from ONE", panel.Detail.Subtitle);
        panel.Detail.ReleaseHelmCommand.Execute(null);
        Assert.True(released);
    }

    [Fact]
    public void Shadowing_a_vessel_says_so_and_when_it_is_lost()
    {
        var panel = _fixture.Create(Vessel(1, "ONE", 1), Vessel(2, "TWO", 2));
        panel.SetAisSource(_fixture.Ais, _fixture.Ais);
        VesselHelmRequest? taken = null;
        var released = false;
        panel.HelmRequested += (_, request) => taken = request;
        panel.ReleaseHelmRequested += (_, _) => released = true;
        panel.SelectedRow = panel.Vessels[0];

        Assert.True(panel.Detail.CanShadow);
        panel.Detail.ShadowCommand.Execute(null);
        Assert.Equal(new VesselHelmRequest(1, HelmVesselMode.Shadow), taken);

        var all = new DynamicSources.FakeDynamicFeatureSource("raw", _fixture.Ais.Metadata);
        all.SetFeatures(_fixture.Ais.CurrentFeatures);
        _fixture.Ais.SetFeatures([Vessel(2, "TWO", 2)]);
        panel.SetAisSource(_fixture.Ais, all);
        _fixture.Helm.FollowedMmsi = 1;
        _fixture.Helm.Mode = HelmVesselMode.Shadow;
        _fixture.Helm.LastFixUtc = Start;
        panel.HandleHelmEngaged();

        Assert.Equal(["TWO"], Names(panel));
        Assert.Equal("Shadowing ONE", panel.Detail.Subtitle);
        Assert.False(panel.Detail.CanShadow);

        _fixture.Helm.LostFor = TimeSpan.FromMinutes(3);
        _fixture.Refresh(panel);
        Assert.Equal("Shadowing ONE · Lost 3 min ago, dead-reckoning", panel.Detail.Subtitle);

        // Release from the Vessels panel's own ship.
        panel.Detail.ReleaseHelmCommand.Execute(null);
        Assert.True(released);
    }

    // ── Detail ──────────────────────────────────────────────────────

    [Fact]
    public void The_detail_explains_the_encounter_in_plain_words()
    {
        _fixture.Alerts.Set(Alert(Petrel, "NORTHERN PETREL"));
        var panel = _fixture.Create(Vessel(Petrel, "NORTHERN PETREL", 2.9, closest: 0.2, minutes: 8, more: new Dictionary<string, object?>
        {
            [AisTargetAttributes.BowCrossingMetres] = -0.31 * 1852,
            [AisTargetAttributes.SourceReports] = new AisTargetSourceReport[]
            {
                new() { ProviderId = "aisstream", LastReceivedAt = Start.AddSeconds(-11), IsUsed = false },
                new() { ProviderId = "local", LastReceivedAt = Start.AddSeconds(-4), IsUsed = true },
                new() { ProviderId = "gone", LastReceivedAt = Start.AddMinutes(-2), IsUsed = false },
            },
        }));
        panel.SelectedRow = panel.Vessels[0];
        var detail = panel.Detail;

        Assert.Equal("Cargo · Under way (engine)", detail.Subtitle);
        Assert.Equal(["Encounter", "Motion", "Heard from", "Identity"], detail.Sections.Select(s => s.Heading));
        Assert.Equal("Predicted 0.20 NM", Value(detail, "Closest approach"));
        Assert.True(detail.Sections[0].Rows[0].IsUrgent);
        Assert.Equal("in 8 min (14:28 UTC)", Value(detail, "Time"));
        Assert.Equal("0.31 NM astern", Value(detail, "Passes"));
        Assert.Equal("Crossing from starboard", Value(detail, "Geometry"));
        Assert.Equal("2.9 NM @ 000°T", Value(detail, "Range, bearing"));
        Assert.Equal("290° · 13.8 kn", Value(detail, "Course, speed"));
        Assert.Equal(
            [("Local receiver", "4 s ago · used"), ("aisstream.io", "11 s ago"), ("gone", "2 min ago")],
            detail.Sections[2].Rows.Select(r => (r.Label, r.Value)));
        Assert.Equal("200 418 306", Value(detail, "MMSI"));
        Assert.Equal("Assumes both vessels hold course and speed. Own ship is simulated.", detail.Note);
    }

    [Theory]
    [InlineData(ColregsEncounterKind.HeadOn, "Head-on")]
    [InlineData(ColregsEncounterKind.CrossingGiveWay, "Crossing from starboard")]
    [InlineData(ColregsEncounterKind.CrossingStandOn, "Crossing from port")]
    [InlineData(ColregsEncounterKind.Overtaking, "Own ship is overtaking")]
    [InlineData(ColregsEncounterKind.BeingOvertaken, "Overtaking own ship")]
    [InlineData(ColregsEncounterKind.None, null)]
    public void Geometry_never_says_who_gives_way(ColregsEncounterKind kind, string? text) =>
        Assert.Equal(text, VesselText.Geometry(kind));

    [Fact]
    public void Detail_rows_are_kept_while_their_values_change()
    {
        var panel = _fixture.Create(Vessel(1, "ONE", 3, closest: 1.5));
        panel.SelectedRow = panel.Vessels[0];
        var sections = panel.Detail.Sections;

        _fixture.Ais.SetFeatures([Vessel(1, "ONE", 2, closest: 1.5)]);
        _fixture.Refresh(panel);

        Assert.Same(sections, panel.Detail.Sections);
        Assert.Equal("2.0 NM @ 000°T", Value(panel.Detail, "Range, bearing"));
    }

    [Fact]
    public void Acknowledge_and_mute_go_to_the_alert_service()
    {
        _fixture.Alerts.Set(Alert(1, "ONE"));
        var panel = _fixture.Create(Vessel(1, "ONE", 1, closest: 0.2));
        panel.IsShown = true;
        panel.SelectedRow = panel.Vessels[0];
        var detail = panel.Detail;
        Assert.True(detail.CanAcknowledge);

        detail.AcknowledgeCommand.Execute(null);
        Assert.True(panel.Vessels[0].IsAcknowledged);
        Assert.False(detail.CanAcknowledge);
        Assert.Equal("Acknowledged. No more messages unless the predicted distance halves.", detail.ResponseText);

        detail.MuteCommand.Execute(30);
        Assert.True(panel.Vessels[0].IsMuted);
        Assert.True(detail.CanUnmute);
        Assert.False(detail.CanMute);
        Assert.Equal("Muted until 14:50 UTC. Still counted and marked on the chart.", detail.ResponseText);

        detail.UnmuteCommand.Execute(null);
        Assert.True(panel.Vessels[0].IsNew);
    }

    // ── Inputs ──────────────────────────────────────────────────────

    [Fact]
    public void The_footer_counts_the_inputs_or_names_the_one_that_fails()
    {
        var panel = _fixture.Create();
        Assert.Equal("2 inputs receiving", panel.InputsText);
        Assert.False(panel.HasInputProblem);

        var failed = new AisConnectionStatus { State = AisConnectionState.WaitingToRetry, Error = "No route to host" };
        _fixture.Inputs.Inputs = [.. _fixture.Inputs.Inputs, Input("pi", "Boat Pi", failed)];
        _fixture.Refresh(panel);
        Assert.Equal("Boat Pi isn't connecting. 2 of 3 inputs receiving", panel.InputsText);
        Assert.True(panel.HasInputProblem);

        _fixture.Inputs.Inputs = [];
        _fixture.Refresh(panel);
        Assert.Equal("No AIS input is on", panel.InputsText);

        panel.ShowInputsCommand.Execute(null);
        Assert.Equal(["inputs"], _fixture.Requests);
    }

    // ── Work ────────────────────────────────────────────────────────

    [Fact]
    public void Thousands_of_reports_cost_one_collection_change()
    {
        const int count = 3000;
        var panel = _fixture.Create(Fleet(0));
        panel.IsShown = true;
        Assert.Equal(count, panel.Vessels.Count);
        var changes = new List<NotifyCollectionChangedAction>();
        panel.Vessels.CollectionChanged += (_, e) => changes.Add(e.Action);

        // Reports don't reach the rows until the panel updates.
        var rowChanges = 0;
        foreach (var row in panel.Vessels)
            row.PropertyChanged += (_, _) => rowChanges++;
        for (var i = 0; i < count; i++)
            _fixture.Ais.RaiseChanged(new DynamicFeaturesChanged { Kind = DynamicSourceChangeKind.Updated, ChangedIds = [$"ais:{i + 1}"] });
        Assert.Equal(0, rowChanges);

        // Nothing changed, so nothing is raised.
        _fixture.Refresh(panel, TimeSpan.FromSeconds(5));
        Assert.Empty(changes);
        Assert.Equal(0, rowChanges);

        // Every vessel moved and the order turned around: one change, however many moved.
        _fixture.Ais.SetFeatures(Fleet(1));
        _fixture.Refresh(panel, TimeSpan.FromSeconds(5));
        Assert.Equal([NotifyCollectionChangedAction.Reset], changes);
        Assert.InRange(rowChanges, 1, count * 2); // the second line and the help text

        // Held, rows stay and those that are new come in one change.
        changes.Clear();
        panel.IsOrderHeld = true;
        _fixture.Ais.SetFeatures([.. Fleet(0), .. Fleet(0).Take(500).Select((_, i) => Vessel((uint)(10_000 + i), "NEW", 1))]);
        _fixture.Refresh(panel, TimeSpan.FromSeconds(5));
        Assert.Equal([NotifyCollectionChangedAction.Add], changes);

        static DynamicFeature[] Fleet(int turn) =>
        [
            .. Enumerable.Range(0, count).Select(i => Vessel((uint)(i + 1), $"VESSEL {i}", 1 + ((turn == 0 ? i : count - i) * 0.1))),
        ];
    }

    [Fact]
    public void A_panel_nobody_looks_at_does_nothing_unless_there_is_an_alert()
    {
        var panel = _fixture.Create(Vessel(1, "ONE", 1));
        _fixture.Ais.SetFeatures([Vessel(1, "ONE", 1), Vessel(2, "TWO", 2)]);

        panel.RefreshIfNeeded();
        Assert.Equal("All 1", panel.AllText);

        _fixture.Alerts.Set(Alert(2, "TWO"));
        Assert.Equal("All 2", panel.AllText);

        _fixture.Alerts.Set();
        _fixture.Ais.SetFeatures([]);
        panel.IsShown = true;
        Assert.Empty(panel.Vessels);
    }
}
