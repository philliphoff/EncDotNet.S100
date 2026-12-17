using System.Globalization;
using Avalonia.Controls;
using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Watch;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Testing.Scenarios.Writers;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Watch;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.Tests.RouteTraffic;
using EncDotNet.S100.Viewer.Tools;
using EncDotNet.S100.Viewer.ViewModels.Watch;
using EncDotNet.S100.Viewer.Views;
using static EncDotNet.S100.Testing.Scenarios.Writers.S101DocumentBuilder;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>The shore watch's anchored vessels (#2048): the alerts, the Anchored tab and the map.</summary>
public sealed class WatchAnchorTests : IAsyncLifetime
{
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;
    private readonly WatchRig _rig = new();

    public ValueTask InitializeAsync()
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        CultureInfo.CurrentCulture = _culture;
        return _rig.DisposeAsync();
    }

    private static GeoPosition[] Box(double south, double west, double north, double east) =>
        [new(south, west), new(north, west), new(north, east), new(south, east), new(south, west)];

    private static ChartWatchFeatureSource Charts(string type, string? name, GeoPosition[] ring)
    {
        var builder = new S101DocumentBuilder(agency: 550, subdivision: 1);
        builder.AddSurface(type, ring, [], name is null ? [] : [FeatureAttribute.FeatureName(name)]);
        var document = builder.Build(new S101DatasetIdentification
        {
            DatasetName = "101AA00ANCHOR.000",
            DatasetTitle = "SYNTHETIC anchor cell. Not for navigation.",
            ProductSpecification = "INT.IHO.S-101.2.0",
            ProductSpecificationEdition = "2.0.0",
        });
        return ChartWatchFeatureSource.FromDatasets(
        [
            new LoadedDataset(
                new DatasetId("cell"),
                SpecRef.Parse("S-101/2.0.0"),
                new BoundingBox(47.5, -122.6, 47.7, -122.2),
                null,
                new S101DatasetData(S101Dataset.FromDocument(document))),
        ]);
    }

    [Fact]
    public void A_vessel_at_anchor_is_listed_with_its_circle_and_no_alert()
    {
        _rig.PutHarbour();
        Assert.Equal("No vessels at anchor", _rig.Anchored.EmptyTitle);
        _rig.Anchor(WatchRig.Sprite, WatchRig.AnchorSpot, "SEA SPRITE");
        _rig.Run(120);
        _rig.SelectedVessel.Select(WatchRig.Sprite);

        var row = Assert.Single(_rig.Anchored.Mine);
        Assert.Equal(("SEA SPRITE", "At anchor", "West", "2 min"), (row.Title, row.StateText, row.Detail, row.Time));
        Assert.Same(row, _rig.Anchored.Selected);
        Assert.Equal("0.10 NM · length not sent", _rig.Anchored.CircleText);
        Assert.Equal("None charted in this area", _rig.Anchored.AnchorageText);
        Assert.Null(_rig.Anchored.OutsideText);
        Assert.Empty(_rig.Alerts.AnchorAlerts);
    }

    [Fact]
    public void A_dragging_vessel_alerts_until_acknowledged_and_again_when_it_drags_again()
    {
        _rig.PutHarbour("west");
        _rig.Drag();

        var alert = Assert.Single(_rig.Alerts.AnchorAlerts);
        Assert.Equal((AnchorAlertKind.Dragging, TrafficAlertResponse.New), (alert.Kind, alert.Response));
        var row = Assert.Single(_rig.Anchored.Mine);
        Assert.Equal(("Dragging", "0.40 NM out · West", "1 min"), (row.StateText, row.Detail, row.Time));
        Assert.Equal(1, _rig.Anchored.NewCount);

        _rig.SelectedVessel.Select(WatchRig.Sprite);
        Assert.Equal("0.40 NM, for 1 min", _rig.Anchored.OutsideText);
        _rig.Anchored.AcknowledgeCommand.Execute(null);
        Assert.True(row.IsAcknowledged);
        Assert.Equal(0, _rig.Anchored.NewCount);
        _rig.Run(30);
        Assert.False(_rig.Anchored.CanAcknowledge);

        _rig.Anchored.MoveCircleCommand.Execute(null);
        Assert.Empty(_rig.Alerts.AnchorAlerts);
        var east = RouteTrafficFixture.At(WatchRig.AnchorSpot, 90, 0.8);
        _rig.Anchor(WatchRig.Sprite, east);
        _rig.Run(60);
        _rig.Anchor(WatchRig.Sprite, east);
        Assert.Equal(TrafficAlertResponse.New, Assert.Single(_rig.Alerts.AnchorAlerts).Response);
    }

    [Fact]
    public void A_wider_circle_ends_the_drag_until_it_is_set_back()
    {
        _rig.PutHarbour();
        _rig.Drag();
        _rig.SelectedVessel.Select(WatchRig.Sprite);

        _rig.Anchored.RadiusNauticalMiles = 0.6m;
        Assert.Empty(_rig.Alerts.AnchorAlerts);
        Assert.Equal("0.60 NM · set by you", _rig.Anchored.CircleText);
        Assert.True(_rig.Anchored.CanResetRadius);

        _rig.Anchored.ResetRadiusCommand.Execute(null);
        Assert.Equal(0.1m, _rig.Anchored.RadiusNauticalMiles);
        Assert.False(_rig.Anchored.CanResetRadius);

        _rig.Anchored.RadiusNauticalMiles = 0.1m;
        Assert.False(_rig.Anchored.CanResetRadius);
    }

    [Fact]
    public void Other_operators_anchors_never_count()
    {
        _rig.PutHarbour("east");
        _rig.Drag();

        Assert.Empty(_rig.Alerts.AnchorAlerts);
        Assert.Single(_rig.Alerts.OtherSectorAnchorAlerts);
        Assert.False(_rig.Anchored.HasMine);
        Assert.False(Assert.Single(_rig.Anchored.Others).IsUrgent);
        Assert.Equal(0, _rig.Anchored.NewCount);
    }

    [Fact]
    public void A_fairway_alerts_and_dragging_comes_before_it()
    {
        _rig.Charts = Charts("Fairway", "North channel", Box(47.55, -122.50, 47.65, -122.40));
        _rig.PutHarbour();
        _rig.Anchor(WatchRig.Sprite, WatchRig.AnchorSpot, "SEA SPRITE");

        Assert.Equal(AnchorAlertKind.InFairway, Assert.Single(_rig.Alerts.AnchorAlerts).Kind);
        Assert.Equal(("Alert", "In a fairway · North channel"), (_rig.Anchored.Mine[0].StateText, _rig.Anchored.Mine[0].Detail));

        _rig.Drag();
        var dragging = Assert.Single(_rig.Alerts.AnchorAlerts);
        Assert.Equal(AnchorAlertKind.Dragging, dragging.Kind);

        // Acknowledging the drag says the fairway was seen too.
        _rig.Alerts.Acknowledge(dragging.Subject);
        _rig.AnchorWatch.MoveCircleToVessel(WatchRig.Pair.First);
        var inFairway = Assert.Single(_rig.Alerts.AnchorAlerts);
        Assert.Equal((AnchorAlertKind.InFairway, TrafficAlertResponse.Acknowledged), (inFairway.Kind, inFairway.Response));
    }

    [Fact]
    public void Outside_every_charted_anchorage_is_a_notice_not_an_alert()
    {
        _rig.PutHarbour();
        _rig.Anchor(WatchRig.Sprite, WatchRig.AnchorSpot, "SEA SPRITE");
        Assert.False(_rig.Anchored.Mine[0].IsNotice);

        // Charts opened later are read without drawing the area again.
        _rig.Charts = Charts("AnchorageArea", "Anchorage B", Box(47.56, -122.45, 47.58, -122.42));
        _rig.Run(2);
        Assert.Equal(("Notice", "Outside an anchorage · West"), (_rig.Anchored.Mine[0].StateText, _rig.Anchored.Mine[0].Detail));
        Assert.Empty(_rig.Alerts.AnchorAlerts);

        _rig.Charts = Charts("AnchorageArea", "Anchorage A", Box(47.58, -122.48, 47.62, -122.44));
        _rig.Run(2);
        Assert.Equal(("At anchor", "Anchorage A"), (_rig.Anchored.Mine[0].StateText, _rig.Anchored.Mine[0].Detail));
    }

    [Fact]
    public void A_dragging_vessel_that_goes_silent_stays_until_acknowledged()
    {
        _rig.PutHarbour();
        _rig.Drag();
        _rig.Fixture.Clock.Advance(TimeSpan.FromHours(1));
        _rig.Fixture.Layer.Sweep();
        _rig.Run(2);

        var alert = Assert.Single(_rig.Alerts.AnchorAlerts);
        Assert.True(alert.IsSignalLost);
        Assert.Equal("Stopped reporting", Assert.Single(_rig.Anchored.Mine).StateText);

        _rig.Alerts.Acknowledge(alert.Subject);
        Assert.Empty(_rig.Alerts.AnchorAlerts);
        Assert.False(_rig.Anchored.HasMine);
    }

    [Fact]
    public void The_map_draws_the_circles_or_only_the_selected_and_dragging_ones()
    {
        _rig.PutHarbour();
        _rig.Anchor(WatchRig.Star, new GeoPosition(47.57, -122.42), "NORDIC STAR");
        _rig.Drag();
        Assert.Equal(2, _rig.AnchorDrawing.Drawn.Count);

        _rig.Anchored.ShowSwingCircles = false;
        var dragging = Assert.Single(_rig.AnchorDrawing.Drawn);
        Assert.Equal((true, "Dragging · 0.40 NM out"), (dragging.IsDragging, dragging.Label));

        _rig.SelectedVessel.Select(WatchRig.Star);
        Assert.Equal(2, _rig.AnchorDrawing.Drawn.Count);
        var changes = 0;
        _rig.AnchorDrawing.Changed += (_, _) => changes++;
        _rig.Run(5);
        Assert.Equal(0, changes);

        var scene = WatchAreaOverlayScene.Build(
            _rig.Areas.Current, null, new Dictionary<(string, string), WatchLineStatus>(), _rig.AnchorDrawing.Drawn, PaletteType.Day);
        var red = Assert.Single(scene.Anchors, a => a.Vessel is not null);
        Assert.Equal(WatchAreaColours.Overdue(PaletteType.Day), red.Colour);
        Assert.Equal(WatchAreaColours.Other(PaletteType.Day), Assert.Single(scene.Anchors, a => a.Vessel is null).Colour);
    }

    [Fact]
    public void Turning_the_circles_off_is_kept()
    {
        var settings = new ViewerSettings { IsReadOnly = true };
        new WatchAreaState(settings).SetShowSwingCircles(false);

        Assert.False(new WatchAreaState(settings).Current.ShowSwingCircles);
    }

    [AvaloniaFact]
    public void The_anchored_tab_lists_edits_and_acknowledges()
    {
        _rig.PutHarbour();
        var panel = new WatchPanelViewModel(
            _rig.Areas, _rig.Encounters, _rig.Reports, _rig.Anchored, new WatchPanelActions { Editor = new WatchAreaEditor(_rig.Areas) })
        {
            SelectedTab = WatchPanelViewModel.AnchoredTab,
        };
        using var host = ViewHost.Show(new WatchPanelView { DataContext = panel }, width: 420, height: 900);
        Assert.True(host.IsShown("Watch.Anchored.Empty"));

        _rig.Drag();
        host.Settle();
        Assert.Equal(1, panel.Anchored.Count);
        Assert.False(host.IsShown("Watch.Anchor"));
        host.Find<ListBox>("Watch.Anchored.Mine").SelectedIndex = 0;
        host.Settle();
        Assert.Equal(WatchRig.Sprite, _rig.SelectedVessel.Mmsi);
        Assert.True(host.IsShown("Watch.Anchor"));

        host.Click(host.Find<Button>("Watch.Anchor.ShowOnChart"));
        Assert.Single(_rig.Centred);
        host.Click(host.Find<Button>("Watch.Anchor.Acknowledge"));
        Assert.Equal(0, panel.Anchored.Count);
        Assert.False(host.IsShown("Watch.Anchor.Acknowledge"));

        host.Click(host.Find<Button>("Watch.Anchor.EditCircle"));
        host.Find<NumericUpDown>("Watch.Anchor.Radius").Value = 0.6m;
        host.Settle();
        Assert.Empty(_rig.Alerts.AnchorAlerts);
        Assert.Equal("0.60 NM · set by you", _rig.Anchored.CircleText);
        host.Click(host.Find<Button>("Watch.Anchor.ResetRadius"));
        _rig.Run(61);
        _rig.Anchor(WatchRig.Sprite, RouteTrafficFixture.At(WatchRig.AnchorSpot, 90, 0.5), knots: 0.8);
        Assert.Single(_rig.Alerts.AnchorAlerts);
        host.Settle();
        host.Click(host.Find<Button>("Watch.Anchor.MoveCircle"));
        Assert.Empty(_rig.Alerts.AnchorAlerts);
        host.Find<CheckBox>("Watch.Anchored.ShowCircles").IsChecked = false;
        Assert.False(_rig.Areas.Current.ShowSwingCircles);
    }

    // 324 is the left dock's content width at its default size.
    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Every_tab_has_room_for_its_count(int selected)
    {
        _rig.PutHarbour();
        var panel = new WatchPanelViewModel(
            _rig.Areas, _rig.Encounters, _rig.Reports, _rig.Anchored, new WatchPanelActions { Editor = new WatchAreaEditor(_rig.Areas) })
        {
            SelectedTab = selected,
        };
        panel.Encounters.Count = panel.Reports.Count = panel.Anchored.Count = 2;
        using var host = ViewHost.Show(new WatchPanelView { DataContext = panel }, width: 324, height: 900);

        foreach (var id in new[] { "Encounters", "Reports", "Anchored", "Areas" })
        {
            var tab = host.Find<TabItem>("Watch.Tab." + id);
            var header = Assert.IsType<StackPanel>(tab.Header);
            var texts = header.Children.Where(c => c.IsVisible).Sum(c => c.DesiredSize.Width);
            Assert.True(texts <= tab.Bounds.Width, $"{id}: {texts} in {tab.Bounds.Width}");
            var right = Avalonia.VisualExtensions.TranslatePoint(header, new Avalonia.Point(header.Bounds.Width, 0), tab)?.X;
            Assert.True(right <= tab.Bounds.Width, $"{id} ends at {right} of {tab.Bounds.Width}");
        }

        var tabs = host.Find<TabControl>("Watch.Tabs");
        var last = host.Find<TabItem>("Watch.Tab.Areas");
        Assert.True(Avalonia.VisualExtensions.TranslatePoint(last, new Avalonia.Point(last.Bounds.Width, 0), tabs)?.X <= tabs.Bounds.Width);
    }
}
