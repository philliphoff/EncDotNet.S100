using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Tests.Notifications;

namespace EncDotNet.S100.Viewer.Tests.DynamicSources.OwnShip;

/// <summary>Own ship turned on out of view is placed at the view centre, held (own-ship UX design P1).</summary>
public sealed class OwnShipPlacementTests
{
    private static readonly MapViewportSnapshot Seattle = new()
    {
        MinLatitude = 47.5,
        MinLongitude = -122.5,
        MaxLatitude = 47.7,
        MaxLongitude = -122.2,
    };

    private static SteerableOwnShipPositionProvider Solent()
        => SteerableOwnShipPositionProvider.CreateManual(new OwnShipPosition(
            50.8, -1.3, Angle.FromDegrees(90.0), Speed.FromKnots(6.0), DateTimeOffset.UnixEpoch));

    private static OwnShipPlacement Placement(
        SteerableOwnShipPositionProvider provider,
        MapViewportSnapshot? view,
        Services.Notifications.NotificationService notifications,
        Action? open = null)
        => new(provider, provider, provider, () => view, notifications, open ?? (() => { }));

    [Fact]
    public void OutOfView_PlacesAtTheCentre_Held_OnCourse000_AndSaysSo()
    {
        using var provider = Solent();
        var notifications = TestNotifications.Create();

        Assert.True(Placement(provider, Seattle, notifications).PlaceInView());

        var fix = provider.Current!;
        Assert.Equal(47.6, fix.Latitude, 9);
        Assert.Equal(-122.35, fix.Longitude, 9);
        Assert.Equal(0.0, fix.CourseOverGround!.Value.TotalDegrees, 9);
        Assert.Equal(0.0, provider.OrderedCourseDeg, 9);
        Assert.True(provider.IsHeld);
        Assert.Equal(6.0, Speed.FromMetresPerSecond(provider.ResumeSpeedMs).TotalKnots, 6);

        var card = Assert.Single(notifications.Active);
        Assert.Equal(Strings.OwnShip_PlacedMessage, card.Message);
        Assert.Equal(
            [Strings.OwnShip_PlacedOpen, Strings.OwnShip_PlacedUndo],
            card.Actions.Select(a => a.Label));
    }

    [Fact]
    public void InView_LeavesItAlone()
    {
        using var provider = Solent();
        provider.SetState(47.6, -122.3);
        var notifications = TestNotifications.Create();

        Assert.False(Placement(provider, Seattle, notifications).PlaceInView());

        Assert.False(provider.IsHeld);
        Assert.Empty(notifications.Active);
    }

    [Fact]
    public void WithNoView_LeavesItAlone()
    {
        using var provider = Solent();

        Assert.False(Placement(provider, null, TestNotifications.Create()).PlaceInView());
        Assert.Equal(50.8, provider.Current!.Latitude, 9);
    }

    [Fact]
    public void Undo_PutsItBackUnderWay()
    {
        using var provider = Solent();
        var notifications = TestNotifications.Create();
        Placement(provider, Seattle, notifications).PlaceInView();

        var undo = Assert.Single(notifications.Active).Actions.Single(a => a.Label == Strings.OwnShip_PlacedUndo);
        undo.Command.Execute(null);

        Assert.Equal(50.8, provider.Current!.Latitude, 9);
        Assert.Equal(-1.3, provider.Current!.Longitude, 9);
        Assert.Equal(90.0, provider.OrderedCourseDeg, 9);
        Assert.False(provider.IsHeld);
        Assert.Equal(6.0, Speed.FromMetresPerSecond(provider.OrderedSpeedMs).TotalKnots, 6);
    }

    [Fact]
    public void OpenOwnShip_OpensThePanel()
    {
        using var provider = Solent();
        var notifications = TestNotifications.Create();
        var opened = false;
        Placement(provider, Seattle, notifications, () => opened = true).PlaceInView();

        Assert.Single(notifications.Active).Actions.Single(a => a.Label == Strings.OwnShip_PlacedOpen).Command.Execute(null);

        Assert.True(opened);
    }

    [Theory]
    [InlineData(179.0, 190.0, -175.0, true)]  // across the antimeridian
    [InlineData(179.0, 190.0, 170.0, false)]
    [InlineData(-10.0, 10.0, 0.0, true)]
    public void Contains_AllowsForLongitudesPast180(double minLon, double maxLon, double lon, bool expected)
    {
        var view = new MapViewportSnapshot { MinLatitude = -1, MaxLatitude = 1, MinLongitude = minLon, MaxLongitude = maxLon };

        Assert.Equal(expected, OwnShipPlacement.Contains(view, 0.0, lon));
    }

    [Fact]
    public void Centre_WrapsLongitude()
    {
        var view = new MapViewportSnapshot { MinLatitude = 0, MaxLatitude = 2, MinLongitude = 178.0, MaxLongitude = 186.0 };

        Assert.Equal((1.0, -178.0), OwnShipPlacement.Centre(view));
    }
}
