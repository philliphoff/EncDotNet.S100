using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Position;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.ChartReference;
using EncDotNet.S100.Viewer.Services.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.Tools;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;

namespace EncDotNet.S100.Viewer.Tests.DynamicSources.OwnShip;

/// <summary>
/// Own ship's map context menu items in each state, the right rail's Own ship
/// button and popover, and the selection overlay (own-ship UX design P1, P3, P8).
/// </summary>
public sealed class OwnShipMapViewTests
{
    private static readonly GeoPosition Here = new(50.81, -1.29);

    private static (ViewHost Host, ContextMenu Menu) Open(OwnShipMapEditor editor, bool onOwnShip)
    {
        var target = new Border { Width = 200, Height = 200, Background = Avalonia.Media.Brushes.Transparent };
        var host = ViewHost.Show(target, 400, 400);
        var menu = MapReferenceMenu.CreateMenu();
        foreach (var item in OwnShipMapMenu.Build(editor, Here, onOwnShip))
            menu.Items.Add(item);
        menu.Open(target);
        host.Settle();
        return (host, menu);
    }

    private static string[] Ids(ContextMenu menu) =>
        menu.Items.OfType<MenuItem>().Select(AutomationProperties.GetAutomationId).OfType<string>().ToArray();

    [AvaloniaFact]
    public void OnTheChart_PutHere_MovesOwnShip_KeepingCourseAndSpeed()
    {
        using var map = new OwnShipMapHarness();
        var (host, menu) = Open(map.Editor, onOwnShip: false);
        using var _ = host;

        Assert.Equal([OwnShipMapMenu.PutHereId, OwnShipMapMenu.SteerTowardId], Ids(menu));
        host.Click(host.Find<MenuItem>(OwnShipMapMenu.PutHereId));

        Assert.Equal(Here.Latitude, map.Provider.Current!.Latitude, 9);
        Assert.Equal(Here.Longitude, map.Provider.Current!.Longitude, 9);
        Assert.Equal(90.0, map.Provider.OrderedCourseDeg, 6);
        Assert.Equal(6.0, Speed.FromMetresPerSecond(map.Provider.OrderedSpeedMs).TotalKnots, 6);
        Assert.True(map.Editor.CanUndo);
    }

    [AvaloniaFact]
    public void OnTheChart_SteerTowardHere_OrdersTheBearing()
    {
        using var map = new OwnShipMapHarness();
        var (host, _) = Open(map.Editor, onOwnShip: false);
        using var __ = host;

        host.Click(host.Find<MenuItem>(OwnShipMapMenu.SteerTowardId));

        var expected = SteerableOwnShipPositionProvider.InitialBearing(
            OwnShipMapHarness.Latitude, OwnShipMapHarness.Longitude, Here.Latitude, Here.Longitude);
        Assert.Equal(expected, map.Provider.OrderedCourseDeg, 6);
        Assert.Equal(OwnShipMapHarness.Latitude, map.Provider.Current!.Latitude, 9);
    }

    [AvaloniaFact]
    public void WithOwnShipOff_ShowHere_TurnsItOnThere_Held()
    {
        using var map = new OwnShipMapHarness(shown: false);
        var (host, menu) = Open(map.Editor, onOwnShip: false);
        using var _ = host;

        Assert.Equal([OwnShipMapMenu.ShowHereId], Ids(menu));
        host.Click(host.Find<MenuItem>(OwnShipMapMenu.ShowHereId));

        Assert.True(map.Shown);
        Assert.True(map.Provider.IsHeld);
        Assert.Equal(Here.Latitude, map.Provider.Current!.Latitude, 9);
        Assert.True(map.Editor.IsSelected);
    }

    [AvaloniaFact]
    public void OnOwnShip_OffersHoldCentreFollowFollowRouteAndOpen()
    {
        using var map = new OwnShipMapHarness();
        var (host, menu) = Open(map.Editor, onOwnShip: true);
        using var _ = host;

        Assert.Equal(
            [OwnShipMapMenu.HoldResumeId, OwnShipMapMenu.CentreId, OwnShipMapMenu.FollowId, OwnShipMapMenu.FollowRouteId, OwnShipMapMenu.OpenId],
            Ids(menu));
        Assert.Equal(Strings.Map_OwnShip_Hold, host.Find<MenuItem>(OwnShipMapMenu.HoldResumeId).Header);
        Assert.False(host.Find<MenuItem>(OwnShipMapMenu.FollowRouteId).IsEnabled);

        host.Click(host.Find<MenuItem>(OwnShipMapMenu.HoldResumeId));
        Assert.True(map.Provider.IsHeld);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhileShadowing_OwnShipOffersCentreFollowReleaseAndOpen_AndTheChartNothing(bool lost)
    {
        using var map = new OwnShipMapHarness { CanFollowRoute = true };
        var link = new FakeVesselLink
        {
            Status = new HelmVesselStatus(
                123, "NORTHERN PETREL", HelmVesselMode.Shadow, DateTimeOffset.UnixEpoch, lost ? TimeSpan.FromMinutes(3) : null),
        };
        map.Editor.VesselLink = link;

        Assert.Empty(OwnShipMapMenu.Build(map.Editor, Here, onOwnShip: false));

        var (host, menu) = Open(map.Editor, onOwnShip: true);
        using var _ = host;
        Assert.Equal(
            [OwnShipMapMenu.CentreId, OwnShipMapMenu.FollowId, OwnShipMapMenu.ReleaseId, OwnShipMapMenu.OpenId],
            Ids(menu));
        Assert.Equal("Release NORTHERN PETREL", host.Find<MenuItem>(OwnShipMapMenu.ReleaseId).Header);

        host.Click(host.Find<MenuItem>(OwnShipMapMenu.ReleaseId));
        Assert.Equal(1, link.Releases);
    }

    [AvaloniaFact]
    public void AfterStartingFromAVessel_OwnShipOffersTheUsualItemsAndRelease()
    {
        using var map = new OwnShipMapHarness();
        map.Editor.VesselLink = new FakeVesselLink
        {
            Status = new HelmVesselStatus(123, "NORTHERN PETREL", HelmVesselMode.StartFrom, DateTimeOffset.UnixEpoch, null),
        };

        Assert.Equal(2, OwnShipMapMenu.Build(map.Editor, Here, onOwnShip: false).Count);
        var (host, menu) = Open(map.Editor, onOwnShip: true);
        using var _ = host;
        Assert.Equal(
            [OwnShipMapMenu.HoldResumeId, OwnShipMapMenu.CentreId, OwnShipMapMenu.FollowId, OwnShipMapMenu.FollowRouteId, OwnShipMapMenu.ReleaseId, OwnShipMapMenu.OpenId],
            Ids(menu));
    }

    [AvaloniaFact]
    public void WhileShadowing_ThePopoverHidesHold_AndSaysWhichVessel()
    {
        using var map = new OwnShipMapHarness();
        using var vm = new OwnShipMapViewModel(map.Editor, map.Provider, map.Provider);
        Assert.True(vm.CanHold);

        map.Editor.VesselLink = new FakeVesselLink
        {
            Status = new HelmVesselStatus(123, "NORTHERN PETREL", HelmVesselMode.Shadow, DateTimeOffset.UnixEpoch, null),
        };

        Assert.False(vm.CanHold);
        Assert.Equal("Shadowing NORTHERN PETREL", vm.SteerByText);
    }

    [AvaloniaFact]
    public void OnOwnShip_Centre_Follow_AndOpen()
    {
        using var map = new OwnShipMapHarness();
        {
            var (host, _) = Open(map.Editor, onOwnShip: true);
            using var __ = host;
            host.Click(host.Find<MenuItem>(OwnShipMapMenu.CentreId));
            Assert.Single(map.Viewport.Centred);
        }
        {
            var (host, _) = Open(map.Editor, onOwnShip: true);
            using var __ = host;
            Assert.False(host.Find<MenuItem>(OwnShipMapMenu.FollowId).IsChecked);
            host.Click(host.Find<MenuItem>(OwnShipMapMenu.FollowId));
            Assert.True(map.Editor.IsFollowing);
        }
        {
            var (host, _) = Open(map.Editor, onOwnShip: true);
            using var __ = host;
            Assert.True(host.Find<MenuItem>(OwnShipMapMenu.FollowId).IsChecked);
            Assert.Equal(Strings.Map_OwnShip_Hold, host.Find<MenuItem>(OwnShipMapMenu.HoldResumeId).Header);
            host.Click(host.Find<MenuItem>(OwnShipMapMenu.OpenId));
            Assert.Equal(1, map.Opened);
        }
    }

    [AvaloniaFact]
    public void HeldOwnShip_OffersResume()
    {
        using var map = new OwnShipMapHarness();
        map.Provider.Hold();
        var (host, _) = Open(map.Editor, onOwnShip: true);
        using var __ = host;

        var item = host.Find<MenuItem>(OwnShipMapMenu.HoldResumeId);
        Assert.Equal(Strings.Map_OwnShip_Resume, item.Header);
        host.Click(item);
        Assert.False(map.Provider.IsHeld);
    }

    [AvaloniaFact]
    public void RailButton_TogglesOwnShip_AndThePopoverCentresFollowsOpensAndHides()
    {
        using var map = new OwnShipMapHarness(shown: false);
        using var vm = new OwnShipMapViewModel(map.Editor, map.Provider, map.Provider);
        var rail = new OwnShipRailView
        {
            DataContext = vm,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
            Margin = new Avalonia.Thickness(0, 12, 12, 0),
        };
        using var host = ViewHost.Show(rail, 400, 500);

        var button = host.Find<Button>("Map.OwnShip");
        host.Click(button);
        map.Editor.NotifyShownChanged(true); // the settings service's change event
        host.Settle();
        Assert.True(map.Shown);
        Assert.True(vm.IsShown);
        Assert.Contains("ownShipActive", button.Classes);

        host.Click(host.Find<Button>("Map.OwnShip.More"));
        Assert.True(host.IsShown("OwnShipPopover.Simulated"));
        Assert.Equal("090° · 6.0 kn", host.Find<TextBlock>("OwnShipPopover.Order").Text);

        host.Click(host.Find<Button>("OwnShipPopover.Centre"));
        Assert.Single(map.Viewport.Centred);

        host.Click(host.Find<ToggleButton>("OwnShipPopover.Follow"));
        Assert.True(map.Editor.IsFollowing);

        host.Click(host.Find<Button>("OwnShipPopover.HoldResume"));
        Assert.True(map.Provider.IsHeld);
        Assert.Contains("resumes SLOW", host.Find<TextBlock>("OwnShipPopover.Order").Text);

        host.Click(host.Find<Button>("OwnShipPopover.Open"));
        Assert.Equal(1, map.Opened);

        host.Click(host.Find<Button>("OwnShipPopover.Hide"));
        Assert.False(map.Shown);
    }

    [AvaloniaFact]
    public void SelectionOverlay_DrawsOnlyWhileSelected_WithTheSimTagAndDragLabel()
    {
        using var map = new OwnShipMapHarness();
        var appearance = MeasureOverlayAppearance.Default;
        Assert.Empty(OwnShipSelectionOverlayLayer.Build(map.Editor, map.Gestures.MetresPerPixel, appearance));

        map.Click(map.Hull);
        var features = OwnShipSelectionOverlayLayer.Build(map.Editor, map.Gestures.MetresPerPixel, appearance);
        var labels = features.SelectMany(f => f.Styles.OfType<Mapsui.Styles.LabelStyle>().Select(l => l.GetLabelText(f) ?? string.Empty)).ToArray();
        Assert.Equal([Strings.OwnShipMap_SimTag], labels);

        map.Gestures.Pressed(map.Tip);
        map.Gestures.Moved(new Avalonia.Point(map.Tip.X + 30, map.Tip.Y), snap: true);
        features = OwnShipSelectionOverlayLayer.Build(map.Editor, map.Gestures.MetresPerPixel, appearance);
        labels = features.SelectMany(f => f.Styles.OfType<Mapsui.Styles.LabelStyle>().Select(l => l.GetLabelText(f) ?? string.Empty)).ToArray();
        Assert.Contains(map.Editor.DragLabel, labels);
    }

    private static OwnShipTrack EastboundTrack() => new(
        "route-1",
        "Approach",
        [new OwnShipTrackLeg(
            new GeoPosition(OwnShipMapHarness.Latitude, OwnShipMapHarness.Longitude - 0.05),
            new GeoPosition(OwnShipMapHarness.Latitude, OwnShipMapHarness.Longitude + 0.1),
            IsGreatCircle: false,
            463.0,
            463.0,
            9.0)],
        ["WP 1", "WP 2"]);

    [AvaloniaFact]
    public void OnOwnShip_FollowRoute_IsOfferedWithAnActiveRoute()
    {
        using var map = new OwnShipMapHarness { CanFollowRoute = true };
        var (host, _) = Open(map.Editor, onOwnShip: true);
        using var __ = host;

        var item = host.Find<MenuItem>(OwnShipMapMenu.FollowRouteId);
        Assert.True(item.IsEnabled);
        host.Click(item);

        Assert.Equal(1, map.FollowedRoute);
    }

    [AvaloniaFact]
    public void InTrack_SteerByHeading_TakesThePlaceOfHoldAndFollowRoute_AndSteerTowardIsNotOffered()
    {
        using var map = new OwnShipMapHarness { CanFollowRoute = true };
        map.Provider.FollowTrack(EastboundTrack(), OwnShipTrackJoin.NearestPoint);

        var (chart, chartMenu) = Open(map.Editor, onOwnShip: false);
        using (chart)
            Assert.Equal([OwnShipMapMenu.PutHereId], Ids(chartMenu));

        var (host, menu) = Open(map.Editor, onOwnShip: true);
        using var _ = host;
        Assert.Equal(
            [OwnShipMapMenu.SteerByHeadingId, OwnShipMapMenu.CentreId, OwnShipMapMenu.FollowId, OwnShipMapMenu.OpenId],
            Ids(menu));

        host.Click(host.Find<MenuItem>(OwnShipMapMenu.SteerByHeadingId));
        Assert.Equal(OwnShipSteerBy.Heading, map.Provider.SteerBy);
    }

    [AvaloniaFact]
    public async Task InPositionInputMode_MapLocksDragAndSteer_KeepsCentreAndFollow_AndSupportsCentreOnMyLocation()
    {
        var ct = TestContext.Current.CancellationToken;
        using var map = new OwnShipMapHarness();
        var warnings = new List<(string Title, string Message)>();
        var controller = new FakeMapSourceController
        {
            HasConfiguredProviders = true,
            ActiveProviderName = "Boat NMEA",
            LastLiveFix = new PositionFix
            {
                Latitude = 48.25,
                Longitude = -123.5,
                CourseOverGround = Angle.FromDegrees(270),
                SpeedOverGround = Speed.FromKnots(7.0),
                Timestamp = DateTimeOffset.UtcNow,
            },
            OneShotFix = new PositionFix
            {
                Latitude = 49.0,
                Longitude = -124.0,
                Timestamp = DateTimeOffset.UtcNow,
            },
        };
        map.Editor.SourceController = controller;
        map.Editor.NotifyWarning = (title, message) => warnings.Add((title, message));

        // Simulated mode with configured providers offers Centre on my location without switching to PositionInput.
        var (chartSim, chartSimMenu) = Open(map.Editor, onOwnShip: false);
        using (chartSim)
            Assert.Contains(OwnShipMapMenu.CentreOnMyLocationId, Ids(chartSimMenu));

        Assert.True(await map.Editor.CentreOnMyLocationAsync(ct));
        Assert.False(controller.IsPositionInput);
        Assert.Contains(new GeoPosition(49.0, -124.0), map.Viewport.Centred);
        Assert.Empty(warnings);

        // When one-shot returns null, NotifyWarning fires cleanly.
        controller.OneShotFix = null;
        Assert.False(await map.Editor.CentreOnMyLocationAsync(ct));
        Assert.Single(warnings);

        // Engage live PositionInput mode: drag/steer/put/hold lock; Centre and Follow remain active.
        controller.IsPositionInput = true;
        controller.RaiseChanged();

        Assert.True(map.Editor.IsSteeringLocked);
        Assert.Null(map.Editor.VectorTip(map.Gestures.MetresPerPixel));
        map.Editor.Select();
        Assert.False(map.Editor.BeginDrag(OwnShipHandle.Hull, Here));
        var before = map.Provider.Current!;
        map.Editor.PutHere(Here);
        Assert.Equal(before.Latitude, map.Provider.Current!.Latitude, 9);

        var (chartLive, chartLiveMenu) = Open(map.Editor, onOwnShip: false);
        using (chartLive)
            Assert.Equal([OwnShipMapMenu.CentreOnMyLocationId], Ids(chartLiveMenu));

        var (shipLive, shipLiveMenu) = Open(map.Editor, onOwnShip: true);
        using (shipLive)
            Assert.Equal([OwnShipMapMenu.CentreId, OwnShipMapMenu.FollowId, OwnShipMapMenu.OpenId], Ids(shipLiveMenu));

        // Selection overlay uses GPS tag and omits the move handle.
        var appearance = new MeasureOverlayAppearance((227, 128, 57), IsDarkTheme: false);
        var overlayFeatures = OwnShipSelectionOverlayLayer.Build(map.Editor, map.Gestures.MetresPerPixel, appearance);
        var labels = overlayFeatures.SelectMany(f => f.Styles.OfType<Mapsui.Styles.LabelStyle>().Select(l => l.GetLabelText(f) ?? string.Empty)).ToArray();
        Assert.Contains("GPS", labels);
        Assert.DoesNotContain("SIM", labels);

        // Popover shows GPS badge, source name, My location button, and hides Hold.
        using var popoverVm = new OwnShipMapViewModel(map.Editor, map.Provider, map.Provider);
        Assert.Equal("GPS", popoverVm.SourceBadgeText);
        Assert.Equal("From Boat NMEA", popoverVm.SteerByText);
        Assert.False(popoverVm.CanHold);
        Assert.True(popoverVm.CanCentreOnMyLocation);
    }

    private sealed class FakeMapSourceController : IOwnShipSourceController
    {
        public bool IsPositionInput { get; set; }
        public bool IsLiveFixStale { get; set; }
        public bool HasConfiguredProviders { get; set; }
        public PositionConnectionState ConnectionState { get; set; } = PositionConnectionState.Connected;
        public string? ActiveProviderId { get; set; } = "nmea-pos";
        public string? ActiveProviderName { get; set; }

        public DynamicSourceKind? LiveFixKind { get; set; }
        public PositionFix? LastLiveFix { get; set; }
        public string? LastLiveFixProviderName => ActiveProviderName;
        public DateTimeOffset? LastLiveFixReceivedAt { get; set; }
        public PositionFix? OneShotFix { get; set; }
        public event EventHandler? SourceChanged;
        public void UseSimulated() { IsPositionInput = false; RaiseChanged(); }
        public void UsePositionInput(bool persist = true) { IsPositionInput = true; RaiseChanged(); }
        public bool RestoreFromSettings() => false;
        public void OnOverlayEnabledChanged(bool enabled) { }
        public Task<PositionFix?> GetCurrentPositionAsync(CancellationToken cancellationToken = default) => Task.FromResult(OneShotFix);
        public void RaiseChanged() => SourceChanged?.Invoke(this, EventArgs.Empty);
    }
}
