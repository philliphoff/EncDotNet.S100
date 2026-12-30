using Avalonia.Controls;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.S421;
using EncDotNet.S100.Viewer.McpTools;
using EncDotNet.S100.Viewer.Routing;
using EncDotNet.S100.Viewer.Routing.Persistence;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.Tools;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// Route map visibility (Active + Pinned): overlay filtering, S-421 dataset
/// composition, persistence, Routes panel eye toggles, and MCP tools.
/// </summary>
public sealed class RouteVisibilityTests : IDisposable
{
    private readonly string _temp = Directory.CreateTempSubdirectory("s100-route-vis-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_temp, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static string S421Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "TestData", "S421", name);

    private sealed class InlineInvoker : IRouteEditInvoker
    {
        public Task<T> InvokeAsync<T>(Func<T> action) => Task.FromResult(action());
    }

    private static Route AddTwoPointRoute(RouteCollection routes, string name, double lat, string? id = null)
    {
        var route = routes.CreateRoute(name, id);
        route.AppendWaypoint(new GeoPosition(lat, -122.3));
        route.AppendWaypoint(new GeoPosition(lat, -122.5));
        return route;
    }

    [Fact]
    public void Pin_defaults_to_false_and_works_on_read_only_routes_without_history()
    {
        var route = new Route("r1", "Standard");
        route.AppendWaypoint(new GeoPosition(47.6, -122.3));
        route.AppendWaypoint(new GeoPosition(47.6, -122.5));
        route.MarkReceived(new RouteSource(RouteSourceFormats.Rtz, "1.2", "/tmp/std.rtz", null, null, null), RouteDisplayMode.Planning);

        var changes = 0;
        route.Changed += (_, _) => changes++;

        Assert.False(route.IsPinnedOnMap);
        Assert.False(route.SetPinnedOnMap(false));
        Assert.Equal(0, changes);

        Assert.True(route.SetPinnedOnMap(true));
        Assert.True(route.IsPinnedOnMap);
        Assert.Equal(1, changes);
        Assert.False(route.History.CanUndo);

        Assert.True(route.SetPinnedOnMap(false));
        Assert.False(route.IsPinnedOnMap);
        Assert.Equal(2, changes);
    }

    [Fact]
    public void Overlay_draws_only_active_route_unless_pinned_highlighted_or_followed()
    {
        var routes = new RouteCollection();
        var first = AddTwoPointRoute(routes, "First", 47.5);
        var second = AddTwoPointRoute(routes, "Second", 47.6);
        var third = AddTwoPointRoute(routes, "Third", 47.7);
        // Third is active; First and Second are inactive and unpinned.

        var activeOnly = RouteOverlayScene.Build(routes, null, null, false, MeasureOverlayAppearance.Default);
        var drawn = Assert.Single(activeOnly.Routes);
        Assert.True(drawn.IsActive);
        Assert.Equal(47.7, drawn.Waypoints[0].Latitude);

        // Switching active route hides Third and shows First.
        routes.SetActiveRoute(first);
        var switched = RouteOverlayScene.Build(routes, null, null, false, MeasureOverlayAppearance.Default);
        Assert.Single(switched.Routes);
        Assert.Equal(47.5, switched.ActiveRoute!.Waypoints[0].Latitude);

        // Pinning Second keeps it on the map alongside active First.
        second.SetPinnedOnMap(true);
        var withPin = RouteOverlayScene.Build(routes, null, null, false, MeasureOverlayAppearance.Default);
        Assert.Equal(2, withPin.Routes.Count);
        Assert.Contains(withPin.Routes, r => r.IsActive && r.Waypoints[0].Latitude == 47.5);
        Assert.Contains(withPin.Routes, r => !r.IsActive && r.Waypoints[0].Latitude == 47.6);

        // Highlighted fleet vessel's route draws even when inactive, unpinned, and Native.
        var withHighlight = RouteOverlayScene.Build(
            routes, null, null, false, MeasureOverlayAppearance.Default,
            draws: r => !ReferenceEquals(r, third),
            highlighted: third);
        Assert.Equal(3, withHighlight.Routes.Count);
        Assert.Contains(withHighlight.Routes, r => r.IsHighlighted && r.Waypoints[0].Latitude == 47.7);

        // Own ship's followed route draws when inactive and unpinned, without double-drawing a Native active route.
        var withFollowed = RouteOverlayScene.Build(
            routes, null, null, false, MeasureOverlayAppearance.Default,
            draws: r => !ReferenceEquals(r, first),
            followed: third);
        Assert.Equal(2, withFollowed.Routes.Count);
        Assert.Contains(withFollowed.Routes, r => r.Waypoints[0].Latitude == 47.6); // pinned
        Assert.Contains(withFollowed.Routes, r => r.Waypoints[0].Latitude == 47.7); // followed

        var nativeFollowedActive = RouteOverlayScene.Build(
            routes, null, null, false, MeasureOverlayAppearance.Default,
            draws: r => !ReferenceEquals(r, first),
            followed: first);
        Assert.Single(nativeFollowedActive.Routes); // only pinned Second; active Native First uses its dataset
    }

    [Fact]
    public void RouteStore_round_trips_pinned_state_and_defaults_legacy_files_to_unpinned()
    {
        var path = Path.Combine(_temp, "routes.json");
        var source = new RouteCollection();
        var pinned = AddTwoPointRoute(source, "Pinned", 47.6, "pinned-id");
        pinned.SetPinnedOnMap(true);
        AddTwoPointRoute(source, "Unpinned", 47.7, "unpinned-id");

        RouteStore.Save(source, path);

        // Unpinned routes omit IsPinnedOnMap from JSON; pinned ones write it.
        var json = File.ReadAllText(path);
        Assert.Contains("\"IsPinnedOnMap\": true", json, StringComparison.Ordinal);

        var loaded = new RouteCollection();
        Assert.True(RouteStore.Load(loaded, path));
        Assert.True(loaded.FindById("pinned-id")!.IsPinnedOnMap);
        Assert.False(loaded.FindById("unpinned-id")!.IsPinnedOnMap);

        // Legacy file without IsPinnedOnMap loads unpinned.
        var legacyPath = Path.Combine(_temp, "legacy.json");
        File.WriteAllText(legacyPath, "{ \"SchemaVersion\": 1, \"Routes\": [ { \"Id\": \"old\", \"Waypoints\": [] } ] }");
        var legacy = new RouteCollection();
        Assert.True(RouteStore.Load(legacy, legacyPath));
        Assert.False(legacy.FindById("old")!.IsPinnedOnMap);
    }

    [Fact]
    public void CheckSettingsStore_persists_pinned_keys_independently_of_check_settings()
    {
        var path = Path.Combine(_temp, "check-settings.json");
        var store = new CheckSettingsStore(path);
        Assert.False(store.IsPinned("BASIC.00001|1"));
        Assert.True(store.SetPinned("BASIC.00001|1", true));
        Assert.False(store.SetPinned("BASIC.00001|1", true));
        store.Save();

        var reloaded = new CheckSettingsStore(path);
        reloaded.Load();
        Assert.True(reloaded.IsPinned("BASIC.00001|1"));
        Assert.Null(reloaded.Get("BASIC.00001|1"));

        Assert.True(reloaded.SetPinned("BASIC.00001|1", false));
        reloaded.Save();
        var afterUnpin = new CheckSettingsStore(path);
        afterUnpin.Load();
        Assert.False(afterUnpin.IsPinned("BASIC.00001|1"));
    }

    [Fact]
    public void Inactive_S421_route_hides_its_dataset_unless_pinned_and_dataset_eye_pins_or_unpins()
    {
        var storePath = Path.Combine(_temp, "s421-check-settings.json");
        var store = new CheckSettingsStore(storePath);
        var loader = new FakeDatasetLoaderService();
        var routes = new RoutesService(new ClockViewTime(TimeProvider.System));
        var received = new ReceivedRoutesService(loader, routes, store, closeDataset: null, notifications: null, follow: null, read: e => S421Dataset.Open(e.FilePath));

        var basicEntry = new DatasetEntry(S421Fixture("RTE-TEST-GBASIC.s421.gml"), "S-421");
        loader.RaiseLoaded(basicEntry);
        var (basicRoute, _) = received.Open(basicEntry);
        Assert.NotNull(basicRoute);
        Assert.True(basicEntry.IsVisibleAnywhere);

        // Opening a second route makes basic inactive and unpinned -> its S-421 dataset hides.
        var owned = AddTwoPointRoute(routes.Routes, "Mine", 47.6);
        Assert.Same(owned, routes.Routes.ActiveRoute);
        Assert.False(basicEntry.IsVisibleAnywhere);

        // Turning on the inactive S-421 dataset's eye pins the route in Native mode.
        basicEntry.SetVisible(true);
        Assert.True(basicRoute!.IsPinnedOnMap);
        Assert.Equal(RouteDisplayMode.Native, basicRoute.DisplayMode);
        Assert.True(basicEntry.IsVisibleAnywhere);

        // Turning off the inactive S-421 dataset's eye unpins the route and keeps Native mode.
        basicEntry.SetVisible(false);
        Assert.False(basicRoute.IsPinnedOnMap);
        Assert.Equal(RouteDisplayMode.Native, basicRoute.DisplayMode);
        Assert.False(basicEntry.IsVisibleAnywhere);

        // Pinning via the route brings the S-421 dataset back and persists in CheckSettingsStore.
        basicRoute.SetPinnedOnMap(true);
        Assert.True(basicEntry.IsVisibleAnywhere);
        Assert.True(store.IsPinned(basicRoute.Source!.CheckSettingsKey));

        // Reopening restores pinned state from the saved store.
        routes.Routes.Remove(basicRoute);
        var store2 = new CheckSettingsStore(storePath);
        store2.Load();
        var routes2 = new RoutesService(new ClockViewTime(TimeProvider.System));
        var received2 = new ReceivedRoutesService(new FakeDatasetLoaderService(), routes2, store2, closeDataset: null, notifications: null, follow: null, read: e => S421Dataset.Open(e.FilePath));
        var reopenedEntry = new DatasetEntry(S421Fixture("RTE-TEST-GBASIC.s421.gml"), "S-421");
        var (reopened, _) = received2.Open(reopenedEntry);
        Assert.True(reopened!.IsPinnedOnMap);
    }

    [AvaloniaFact]
    public void Routes_panel_row_and_toolbar_pin_buttons_toggle_IsPinnedOnMap()
    {
        var service = new RoutesService(new ClockViewTime(TimeProvider.System));
        var first = AddTwoPointRoute(service.Routes, "First", 47.5);
        var second = AddTwoPointRoute(service.Routes, "Second", 47.6);
        var panel = TestRoutesPanel.Create(service);
        using var host = ViewHost.Show(new RoutesView { DataContext = panel }, width: 420, height: 800);

        var rowPins = host.FindAll<Button>("Routes.Row.Pin");
        Assert.Equal(2, rowPins.Count);
        Assert.False(first.IsPinnedOnMap);
        Assert.False(second.IsPinnedOnMap);

        // Pin the inactive first route from its row eye button.
        host.Click(rowPins[0]);
        Assert.True(first.IsPinnedOnMap);
        Assert.Same(second, service.Routes.ActiveRoute); // clicking pin doesn't steal active route

        // Pin and unpin the active second route from the detail toolbar button.
        var activePin = host.Find<Button>("Routes.Active.Pin");
        host.Click(activePin);
        Assert.True(second.IsPinnedOnMap);
        host.Click(activePin);
        Assert.False(second.IsPinnedOnMap);
    }

    [Fact]
    public async Task Mcp_set_route_pinned_and_list_routes_report_pin_state()
    {
        var routes = new RoutesService(new ClockViewTime(TimeProvider.System));
        var invoker = new InlineInvoker();
        var ct = TestContext.Current.CancellationToken;

        var first = AddTwoPointRoute(routes.Routes, "First", 47.5, "r1");
        var second = AddTwoPointRoute(routes.Routes, "Second", 47.6, "r2");
        second.MarkReceived(new RouteSource(RouteSourceFormats.Rtz, "1.2", "/tmp/r2.rtz", null, null, null), RouteDisplayMode.Planning);

        var pinTool = new SetRoutePinnedTool(routes, invoker);
        var listTool = new ListRoutesTool(routes, invoker);

        // Pin an inactive owned route by id.
        Assert.True((await pinTool.InvokeAsync(new SetRoutePinnedRequest(true, "r1"), ct)).TryGetValue(out var r1Detail));
        Assert.True(r1Detail!.IsPinnedOnMap);
        Assert.True(first.IsPinnedOnMap);

        // Pin the active read-only route (omitting routeId).
        Assert.True((await pinTool.InvokeAsync(new SetRoutePinnedRequest(true), ct)).TryGetValue(out var r2Detail));
        Assert.True(r2Detail!.IsPinnedOnMap);
        Assert.True(second.IsPinnedOnMap);

        // list_routes reflects IsPinnedOnMap on both.
        Assert.True((await listTool.InvokeAsync(new ListRoutesRequest(), ct)).TryGetValue(out var listed));
        Assert.All(listed!.Routes, s => Assert.True(s.IsPinnedOnMap));

        // Unpin r1.
        Assert.True((await pinTool.InvokeAsync(new SetRoutePinnedRequest(false, "r1"), ct)).TryGetValue(out var unpinned));
        Assert.False(unpinned!.IsPinnedOnMap);
        Assert.False(first.IsPinnedOnMap);
    }
}
