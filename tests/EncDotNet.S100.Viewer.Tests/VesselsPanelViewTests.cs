using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;
using static EncDotNet.S100.Viewer.Tests.VesselsPanelFixture;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>The Vessels panel, the Vessel display flyout and a picked vessel, as the user works them.</summary>
public sealed class VesselsPanelViewTests : IDisposable
{
    private readonly VesselsPanelFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private static ViewHost Show(VesselListViewModel panel) =>
        ViewHost.Show(new VesselListView { DataContext = panel }, width: 320, height: 800);

    private static ListBoxItem Row(ViewHost host, string name) =>
        host.Find<ListBoxItem>(r => r.DataContext is VesselListItem item && item.Name == name);

    private static void MovePointerTo(ViewHost host, Control control)
    {
        var centre = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), host.Window);
        host.Window.MouseMove(centre ?? default);
        host.Settle();
    }

    [AvaloniaFact]
    public void Arrow_keys_select_and_Enter_or_a_click_centres_the_map()
    {
        var panel = _fixture.Create(Vessel(1, "ONE", 1), Vessel(2, "TWO", 2), Vessel(3, "THREE", 3));
        using var host = Show(panel);
        Assert.False(host.IsShown("Vessels.Detail"));

        host.Click(Row(host, "ONE"));
        Assert.Single(_fixture.Map.CenterOnCalls);
        Assert.True(host.IsShown("Vessels.Detail"));

        host.Press(PhysicalKey.ArrowDown);
        host.Press(PhysicalKey.ArrowDown);
        Assert.Equal("THREE", panel.SelectedRow?.Name);
        Assert.Equal(3u, _fixture.Selection.Mmsi);
        Assert.Single(_fixture.Map.CenterOnCalls);

        host.Press(PhysicalKey.Enter);
        Assert.Equal(3.0 / 60, _fixture.Map.CenterOnCalls[^1].Latitude, 6);
        Assert.Equal(2, _fixture.Map.CenterOnCalls.Count);
    }

    [AvaloniaFact]
    public void The_order_is_held_while_the_pointer_is_in_the_list()
    {
        var panel = _fixture.Create(Vessel(1, "ONE", 1), Vessel(2, "TWO", 2));
        using var host = Show(panel);
        Assert.False(host.IsShown("Vessels.OrderHeld"));

        MovePointerTo(host, Row(host, "ONE"));
        Assert.True(host.IsShown("Vessels.OrderHeld"));
        Assert.False(host.IsShown("Vessels.UpdateOrder"));

        _fixture.Ais.SetFeatures([Vessel(1, "ONE", 3), Vessel(2, "TWO", 2)]);
        _fixture.Refresh(panel, TimeSpan.FromMinutes(1));
        host.Settle();
        Assert.Equal("ONE", panel.Vessels[0].Name);

        host.Click(host.Find<Button>("Vessels.UpdateOrder"));
        Assert.Equal("TWO", panel.Vessels[0].Name);
        Assert.False(host.IsShown("Vessels.UpdateOrder"));

        MovePointerTo(host, host.Find<TextBox>("Vessels.Search"));
        Assert.False(panel.IsOrderHeld);
        Assert.False(host.IsShown("Vessels.OrderHeld"));
    }

    [AvaloniaFact]
    public void The_order_is_held_while_the_keyboard_focus_is_in_the_list()
    {
        var panel = _fixture.Create(Vessel(1, "ONE", 1), Vessel(2, "TWO", 2));
        using var host = Show(panel);
        Row(host, "ONE").Focus();
        host.Settle();
        Assert.True(panel.IsOrderHeld);

        _fixture.Ais.SetFeatures([Vessel(1, "ONE", 3), Vessel(2, "TWO", 2)]);
        _fixture.Refresh(panel, TimeSpan.FromMinutes(1));
        host.Settle();
        host.Find<Button>("Vessels.UpdateOrder").Focus();
        host.Press(PhysicalKey.Enter);

        // The button is gone, so the focus goes on in the list.
        Assert.Equal("TWO", panel.Vessels[0].Name);
        Assert.True(Row(host, "TWO").IsFocused);
        Assert.True(panel.IsOrderHeld);

        host.Find<TextBox>("Vessels.Search").Focus();
        host.Settle();
        Assert.False(panel.IsOrderHeld);
    }

    [AvaloniaFact]
    public void The_list_shows_the_selection_after_the_order_changes()
    {
        var panel = _fixture.Create(Vessel(1, "ONE", 1), Vessel(2, "TWO", 2));
        using var host = Show(panel);
        panel.SelectedRow = panel.Vessels[0];

        _fixture.Ais.SetFeatures([Vessel(1, "ONE", 3), Vessel(2, "TWO", 2)]);
        _fixture.Refresh(panel, TimeSpan.FromSeconds(5));
        host.Settle();

        Assert.Equal(1, host.Find<ListBox>("Vessels.List").SelectedIndex);
        Assert.Equal(1u, _fixture.Selection.Mmsi);
        Assert.True(Row(host, "ONE").IsSelected);
    }

    [AvaloniaFact]
    public void Rows_are_virtualized_and_50_pixels_high()
    {
        var panel = _fixture.Create([.. Enumerable.Range(1, 3000).Select(i => Vessel((uint)i, $"VESSEL {i}", i))]);
        using var host = Show(panel);

        var rows = host.All<ListBoxItem>().ToList();
        Assert.InRange(rows.Count, 5, 40);
        Assert.All(rows, r => Assert.Equal(50, r.Bounds.Height));

        panel.ShowVessel(2000);
        host.Settle();
        Assert.True(Row(host, "VESSEL 2000").IsSelected);
    }

    [AvaloniaFact]
    public void Search_filters_and_sort_work_from_the_header()
    {
        _fixture.Alerts.Set(Alert(2, "ALFA"));
        var panel = _fixture.Create(Vessel(1, "ZULU", 1), Vessel(2, "ALFA", 2, closest: 0.2));
        using var host = Show(panel);

        host.Click(host.Find<Button>("Vessels.Sort"));
        host.Click(host.Find<MenuItem>("Vessels.Sort.Name"));
        Assert.Equal(["ALFA", "ZULU"], panel.Vessels.Select(v => v.Name));

        host.Click(host.Find<RadioButton>("Vessels.Filter.Close"));
        Assert.Single(panel.Vessels);
        Assert.True(host.IsShown("Vessels.CloseLimits"));

        host.Click(host.Find<RadioButton>("Vessels.Filter.All"));
        host.Click(host.Find<TextBox>("Vessels.Search"));
        host.Type("zul");
        Assert.Equal(["ZULU"], panel.Vessels.Select(v => v.Name));
    }

    [AvaloniaFact]
    public void Own_ship_off_and_the_inputs_offer_what_to_do()
    {
        var panel = _fixture.Create(Vessel(1, "ONE", 1));
        using var host = Show(panel);
        Assert.True(host.IsShown("Vessels.OwnShip"));
        Assert.False(host.IsShown("Vessels.OwnShipOff"));

        _fixture.HideOwnShip();
        _fixture.Refresh(panel);
        host.Settle();

        Assert.False(host.IsShown("Vessels.OwnShip"));
        host.Click(host.Find<Button>("Vessels.ShowOwnShip"));
        host.Click(host.Find<Button>("Vessels.Inputs.Show"));
        Assert.Equal(["own ship", "inputs"], _fixture.Requests);
    }

    [AvaloniaFact]
    public void An_alert_is_acknowledged_and_muted_from_the_detail()
    {
        _fixture.Alerts.Set(Alert(1, "ONE"));
        var panel = _fixture.Create(Vessel(1, "ONE", 1, closest: 0.2));
        using var host = Show(panel);
        host.Click(Row(host, "ONE"));

        host.Click(host.Find<Button>("Vessels.Acknowledge"));
        Assert.True(panel.Vessels[0].IsAcknowledged);
        Assert.False(host.IsShown("Vessels.Acknowledge"));

        host.Click(host.Find<Button>("Vessels.Mute"));
        host.Click(host.Find<MenuItem>("Vessels.Mute.120"));
        Assert.Equal(Start.AddHours(2), _fixture.Alerts.MutedUntil(1));
        Assert.True(host.IsShown("Vessels.Unmute"));
    }

    [AvaloniaFact]
    public void The_Vessel_display_flyout_changes_the_shared_settings_and_follows_them()
    {
        var panel = _fixture.Create(Vessel(1, "ONE", 1));
        using var host = Show(panel);
        host.Click(host.Find<Button>("Vessels.Display"));

        host.Click(host.Find<RadioButton>("Vessels.Display.CourseVectors.30"));
        host.Click(host.Find<RadioButton>("Vessels.Display.TrackLength.6"));
        host.Click(host.Find<RadioButton>("Vessels.Display.Limits.Harbour"));
        host.Find<ComboBox>("Vessels.Display.PastTracks").SelectedIndex = 1;
        host.Settle();

        Assert.Equal(
            new VesselTrafficSettings
            {
                CourseVectorMinutes = 30,
                PastTrackMinutes = 6,
                PastTracks = PastTrackVessels.None,
                Preset = CloseApproachPreset.Harbour,
            },
            _fixture.Traffic.Current);
        Assert.Equal("Within 0.2 NM in the next 6 min", host.Find<TextBlock>("Vessels.Display.LimitsText").Text);
        Assert.False(host.Find<RadioButton>("Vessels.Display.Limits.Standard").IsChecked);

        // Custom shows only while Settings has it in use.
        Assert.False(host.IsShown("Vessels.Display.Limits.Custom"));
        _fixture.Traffic.Update(s => s with { Preset = CloseApproachPreset.Custom, CustomDistanceNauticalMiles = 0.35, CustomTimeMinutes = 9 });
        host.Settle();
        Assert.True(host.Find<RadioButton>("Vessels.Display.Limits.Custom").IsChecked);
        Assert.Equal("Within 0.35 NM in the next 9 min", host.Find<TextBlock>("Vessels.Display.LimitsText").Text);

        host.Click(host.Find<Button>("Vessels.Display.EditLimits"));
        Assert.Equal(["limits"], _fixture.Requests);
    }

    [AvaloniaFact]
    public void A_picked_vessel_shows_the_panels_detail_and_no_raw_attributes()
    {
        var panel = _fixture.Create(Vessel(1, "ONE", 2.9, closest: 0.2, minutes: 8));
        PickSectionPresenters.Default.RegisterVesselCard(panel);
        try
        {
            var report = TestPickReport.Create();
            report.SetPicks(
            [
                new PickHit
                {
                    FeatureType = "vessel.ais",
                    FeatureRef = "ais:1",
                    Sections = [new VesselSection("ONE", "000000001", 290, 290, 13.8, null, null)],
                    Actions = [new PickAction(TakeHelmPickAction.Id, "Take the helm", _ => true)],
                    Attributes = [new PickAttribute { Code = "cpaMetres", Name = "cpaMetres", RawValue = "370.4" }],
                },
            ]);
            using var host = ViewHost.Show(new PickReportView { DataContext = report }, width: 420, height: 900);

            var texts = host.All<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
            Assert.Contains("ONE", texts);
            Assert.Contains("Predicted 0.20 NM", texts);
            Assert.Contains(Strings.Vessels_PickHeader, texts);
            Assert.DoesNotContain("cpaMetres", texts);
            Assert.False(host.IsShown("PickReport.CopyIdentity"));
            Assert.False(host.IsShown("PickReport.Actions"));
            Assert.True(host.IsShown("PickReport.Vessel.TakeHelm"));

            // It follows the vessel until the pick is replaced.
            _fixture.Ais.SetFeatures([Vessel(1, "ONE", 2, closest: 0.2, minutes: 5)]);
            panel.RefreshIfNeeded();
            Assert.StartsWith("2.0 NM", report.VesselCard?.Sections[0].Rows[^1].Value, StringComparison.Ordinal);

            host.Click(host.Find<Button>("PickReport.Vessel.ShowInVessels"));
            Assert.Equal("ONE", panel.SelectedRow?.Name);
            Assert.Equal(["panel"], _fixture.Requests);

            report.SetPicks([]);
            Assert.False(report.HasVesselCard);
            _fixture.Ais.SetFeatures([]);
            panel.RefreshIfNeeded();
            Assert.Equal("All 1", panel.AllText);
        }
        finally
        {
            // The presenters are the app's; leave the kind as it was.
            PickSectionPresenters.Default.Register(VesselSection.KindName, _ => null);
        }
    }
}
