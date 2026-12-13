using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Routing;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.Viewer.Tests.DynamicSources.OwnShip;

/// <summary>
/// Track steering survives a restart (#2032, own-ship UX design P2, P6): the
/// steer-by mode and the followed route are saved, own ship comes back held in
/// Track on that route, Resume sets off along it, and a removed or late route
/// is handled without fuss.
/// </summary>
public sealed class OwnShipTrackRestoreTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"viewer-settings-{Path.GetRandomFileName()}.json");
    private readonly RoutesService _routes = new(new ClockViewTime(TimeProvider.System));
    private int _panelOpened;

    public void Dispose()
    {
        if (File.Exists(_path))
            File.Delete(_path);
    }

    private static SteerableOwnShipPositionProvider Seed(double latitude = 50.8, double longitude = -1.3)
        => SteerableOwnShipPositionProvider.CreateManual(new OwnShipPosition(
            latitude, longitude, Angle.FromDegrees(90.0), Speed.FromKnots(6.0), DateTimeOffset.UnixEpoch));

    private OwnShipRouteFollower Follower(SteerableOwnShipPositionProvider ship)
        => new(_routes, ship, ship, ship, () => true, _ => { }, () => _panelOpened++);

    private static Route NewRoute(string id) =>
        WithWaypoints(new Route(id, "Approach"), new GeoPosition(50.801, -1.35), new GeoPosition(50.801, -1.2));

    private static Route WithWaypoints(Route route, params GeoPosition[] waypoints)
    {
        foreach (var waypoint in waypoints)
            route.AppendWaypoint(waypoint);
        return route;
    }

    /// <summary>Follows <paramref name="route"/> by Track and saves, as the last session did before it closed.</summary>
    private ViewerSettings SaveFollowing(Route route)
    {
        var settings = ViewerSettings.Load(_path);
        using var ship = Seed();
        using var follower = Follower(ship);
        using var persistence = new OwnShipStatePersistence(
            ship, settings, new FakeTimeProvider(), post: a => a(), OwnShipStatePersistence.DefaultSaveInterval,
            () => follower.RestoringRouteId);
        follower.Follow(route, OwnShipTrackJoin.NearestPoint);
        ship.Tick(TimeSpan.FromSeconds(10));
        persistence.Flush();
        return ViewerSettings.Load(_path);
    }

    /// <summary>Launches again: the saved helm state and then the saved Track.</summary>
    private static bool Relaunch(SteerableOwnShipPositionProvider ship, OwnShipRouteFollower follower, ViewerSettings settings)
    {
        Assert.True(OwnShipStatePersistence.Restore(ship, settings));
        return OwnShipStatePersistence.SavedTrackRouteId(settings) is { } routeId && follower.RestoreTrack(routeId);
    }

    [Fact]
    public void Settings_round_trip_keeps_track_and_the_route()
    {
        var route = NewRoute("approach-1");
        _routes.Routes.Add(route);

        var reloaded = SaveFollowing(route);

        Assert.Equal("Track", reloaded.OwnShipState!.SteerBy);
        Assert.Equal("approach-1", reloaded.OwnShipState.RouteId);
        Assert.Equal("approach-1", OwnShipStatePersistence.SavedTrackRouteId(reloaded));
    }

    [Fact]
    public void Steering_by_heading_saves_heading_and_no_route()
    {
        var settings = ViewerSettings.Load(_path);
        using (var ship = Seed())
        using (var persistence = new OwnShipStatePersistence(
            ship, settings, new FakeTimeProvider(), post: a => a(), OwnShipStatePersistence.DefaultSaveInterval, () => null))
        {
            ship.SetCourse(45.0);
            persistence.Flush();
        }

        var reloaded = ViewerSettings.Load(_path);
        Assert.Equal("Heading", reloaded.OwnShipState!.SteerBy);
        Assert.Null(reloaded.OwnShipState.RouteId);
        Assert.Null(OwnShipStatePersistence.SavedTrackRouteId(reloaded));
    }

    [Fact]
    public void Settings_saved_before_track_was_saved_restore_by_heading()
    {
        var settings = ViewerSettings.Load(_path);
        settings.OwnShipState = new OwnShipStateSettings { Latitude = 50.8, Longitude = -1.3, RouteId = "approach-1" };

        Assert.Null(OwnShipStatePersistence.SavedTrackRouteId(settings));
    }

    [Fact]
    public void Restore_with_the_route_comes_back_held_in_track_and_resume_sets_off_along_it()
    {
        var route = NewRoute("approach-1");
        _routes.Routes.Add(route);
        var settings = SaveFollowing(route);

        using var ship = Seed();
        using var follower = Follower(ship);
        Assert.True(Relaunch(ship, follower, settings));

        Assert.True(ship.IsHeld);
        Assert.Equal(OwnShipSteerBy.Track, ship.SteerBy);
        var status = Assert.IsType<OwnShipTrackStatus>(ship.Track);
        Assert.Equal("approach-1", status.RouteId);
        Assert.Null(follower.RestoringRouteId);

        // Held: it stays where it was until Resume.
        var before = ship.Current!;
        ship.Tick(TimeSpan.FromSeconds(30));
        Assert.Equal(before.Latitude, ship.Current!.Latitude, 9);
        Assert.Equal(before.Longitude, ship.Current.Longitude, 9);

        follower.Resume();

        Assert.False(ship.IsHeld);
        Assert.Equal(OwnShipSteerBy.Track, ship.SteerBy);
        Assert.Null(follower.Pending);
        ship.Tick(TimeSpan.FromSeconds(30));
        Assert.True(ship.Current!.Longitude > before.Longitude);
    }

    [Fact]
    public void Restore_with_a_removed_route_falls_back_to_heading()
    {
        var route = NewRoute("approach-1");
        _routes.Routes.Add(route);
        var settings = SaveFollowing(route);
        _routes.Routes.Remove(route);

        using var ship = Seed();
        using var follower = Follower(ship);
        Assert.False(Relaunch(ship, follower, settings));

        Assert.True(ship.IsHeld);
        Assert.Equal(OwnShipSteerBy.Heading, ship.SteerBy);
        Assert.Null(ship.Track);
        Assert.Null(follower.Pending);
        Assert.Equal(0, _panelOpened);

        // Any order ends the wait, and the next save forgets the route.
        follower.Resume();
        Assert.Equal(OwnShipSteerBy.Heading, ship.SteerBy);
        Assert.False(ship.IsHeld);
        Assert.Null(follower.RestoringRouteId);
    }

    [Fact]
    public void A_route_that_loads_after_own_ship_is_followed_when_it_arrives()
    {
        var settings = SaveFollowing(WithRoute(NewRoute("dataset-route")));
        _routes.Routes.Remove(_routes.Routes.FindById("dataset-route")!);

        using var ship = Seed();
        using var follower = Follower(ship);
        Assert.False(Relaunch(ship, follower, settings));
        Assert.Equal("dataset-route", follower.RestoringRouteId);

        // A save while waiting keeps the route for the next launch.
        var resaved = ViewerSettings.Load(_path);
        using (var persistence = new OwnShipStatePersistence(
            ship, resaved, new FakeTimeProvider(), post: a => a(), OwnShipStatePersistence.DefaultSaveInterval,
            () => follower.RestoringRouteId))
        {
            persistence.Flush();
        }
        Assert.Equal("dataset-route", OwnShipStatePersistence.SavedTrackRouteId(ViewerSettings.Load(_path)));

        _routes.Routes.Add(NewRoute("dataset-route"));

        Assert.True(ship.IsHeld);
        Assert.Equal(OwnShipSteerBy.Track, ship.SteerBy);
        Assert.Equal("dataset-route", ship.Track!.RouteId);
        Assert.Null(follower.RestoringRouteId);
    }

    [Fact]
    public void A_late_route_is_not_followed_once_own_ship_has_been_given_an_order()
    {
        var settings = SaveFollowing(WithRoute(NewRoute("dataset-route")));
        _routes.Routes.Remove(_routes.Routes.FindById("dataset-route")!);

        using var ship = Seed();
        using var follower = Follower(ship);
        Relaunch(ship, follower, settings);
        ship.SetCourse(180.0);
        ship.Resume();

        _routes.Routes.Add(NewRoute("dataset-route"));

        Assert.Equal(OwnShipSteerBy.Heading, ship.SteerBy);
        Assert.Null(follower.RestoringRouteId);
    }

    [Fact]
    public void Resume_off_the_route_asks_how_to_join()
    {
        var route = NewRoute("approach-1");
        _routes.Routes.Add(route);
        var settings = SaveFollowing(route);

        using var ship = Seed();
        using var follower = Follower(ship);
        Relaunch(ship, follower, settings);
        // Own ship was dragged well off the route while held; Track keeps.
        ship.SetState(50.7, -1.3);
        Assert.Equal(OwnShipSteerBy.Track, ship.SteerBy);

        follower.Resume();

        Assert.NotNull(follower.Pending);
        Assert.True(ship.IsHeld);
        Assert.Equal(1, _panelOpened);

        follower.Join(OwnShipTrackJoin.NearestPoint);

        Assert.Null(follower.Pending);
        Assert.False(ship.IsHeld);
        Assert.Equal(OwnShipSteerBy.Track, ship.SteerBy);
    }

    private Route WithRoute(Route route)
    {
        _routes.Routes.Add(route);
        return route;
    }
}
