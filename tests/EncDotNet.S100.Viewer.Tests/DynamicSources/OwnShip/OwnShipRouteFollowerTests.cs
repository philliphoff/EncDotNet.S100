using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Routing;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

namespace EncDotNet.S100.Viewer.Tests.DynamicSources.OwnShip;

/// <summary>
/// Starting and keeping own ship on a route by Track (own-ship UX design P6):
/// joining inside or outside the cross-track limit, the route made active,
/// edits followed, and a removed route handing back to Heading.
/// </summary>
public sealed class OwnShipRouteFollowerTests : IDisposable
{
    private readonly RoutesService _routes = new(new ClockViewTime(TimeProvider.System));
    private readonly SteerableOwnShipPositionProvider _ship = SteerableOwnShipPositionProvider.CreateManual(new OwnShipPosition(
        50.8, -1.3, Angle.FromDegrees(90.0), Speed.FromKnots(6.0), DateTimeOffset.UnixEpoch));
    private readonly OwnShipRouteFollower _follower;
    private bool _shown = true;
    private int _panelOpened;

    public OwnShipRouteFollowerTests()
    {
        _follower = new OwnShipRouteFollower(
            _routes, _ship, _ship, _ship, () => _shown, shown => _shown = shown, () => _panelOpened++);
    }

    public void Dispose()
    {
        _follower.Dispose();
        _ship.Dispose();
    }

    private Route AddRoute(string name, params GeoPosition[] waypoints)
    {
        var route = _routes.Routes.CreateRoute(name);
        foreach (var waypoint in waypoints)
            route.AppendWaypoint(waypoint);
        return route;
    }

    [Fact]
    public void Inside_the_limit_it_joins_and_makes_the_route_active()
    {
        var route = AddRoute("Approach", new GeoPosition(50.801, -1.35), new GeoPosition(50.801, -1.2));
        AddRoute("Other", new GeoPosition(50.0, -1.0), new GeoPosition(50.1, -1.0));

        _follower.Follow(route);

        Assert.Same(route, _routes.Routes.ActiveRoute);
        Assert.Null(_follower.Pending);
        Assert.Equal(OwnShipSteerBy.Track, _ship.SteerBy);
        Assert.Equal(route.Id, _ship.Track!.RouteId);
        Assert.Equal(0, _panelOpened);
    }

    [Fact]
    public void Outside_the_limit_it_asks_and_opens_the_panel()
    {
        var route = AddRoute("Approach", new GeoPosition(50.5, -1.5), new GeoPosition(50.5, -1.1));

        _follower.Follow(route);

        var pending = Assert.IsType<OwnShipJoinPrompt>(_follower.Pending);
        Assert.InRange(Length.FromMetres(pending.OffTrackMetres).TotalNauticalMiles, 17.9, 18.1);
        Assert.Equal(OwnShipSteerBy.Heading, _ship.SteerBy);
        Assert.Equal(1, _panelOpened);

        _follower.Join(OwnShipTrackJoin.FirstWaypoint);

        Assert.Null(_follower.Pending);
        Assert.Equal(OwnShipSteerBy.Track, _ship.SteerBy);
        Assert.Equal(50.5, _ship.Current!.Latitude, 9);
    }

    [Fact]
    public void Own_ship_off_is_turned_on_first()
    {
        _shown = false;
        var route = AddRoute("Approach", new GeoPosition(50.8, -1.35), new GeoPosition(50.8, -1.2));

        _follower.Follow(route);

        Assert.True(_shown);
        Assert.Equal(OwnShipSteerBy.Track, _ship.SteerBy);
    }

    [Fact]
    public void An_edit_to_the_route_is_followed_and_removing_it_hands_back_to_heading()
    {
        var route = AddRoute("Approach", new GeoPosition(50.8, -1.35), new GeoPosition(50.8, -1.2));
        _follower.Follow(route);
        Assert.Equal(EngineOrder.Slow, _ship.EngineOrder);

        route.SetPassageValue(RoutePassageField.Speed, 12.0);

        Assert.Equal(OwnShipSteerBy.Track, _ship.SteerBy);
        Assert.Equal(EngineOrder.Full, _ship.EngineOrder);

        _routes.Routes.Remove(route);

        Assert.Equal(OwnShipSteerBy.Heading, _ship.SteerBy);
        Assert.Equal(EngineOrder.Full, _ship.EngineOrder);
    }

    [Fact]
    public void The_routes_menu_makes_own_ship_follow_the_row_route()
    {
        var route = AddRoute("Approach", new GeoPosition(50.8, -1.35), new GeoPosition(50.8, -1.2));
        Route? followed = null;
        var panel = TestRoutesPanel.Create(_routes, ownShipFollows: r => followed = r);
        var row = panel.Routes.Single();

        panel.OwnShipFollowsRouteCommand.Execute(row);

        Assert.Same(route, followed);
    }
}
