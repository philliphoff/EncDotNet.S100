using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Routes;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Viewer.McpTools;
using EncDotNet.S100.Viewer.Routing;
using EncDotNet.S100.Viewer.Routing.Exchange;
using EncDotNet.S100.Viewer.Routing.Persistence;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.Addins;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Voyages;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Tests;

public sealed class RoutesPanelProvidersTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Panel_groups_by_source_supports_collapse_and_filters_by_chip_fleet_and_search()
    {
        var routes = new RoutesService(new StaticViewTime(Now));
        var owned = routes.Routes.CreateRoute("My Harbor Plan");
        owned.AppendWaypoint(new GeoPosition(47.60, -122.34));
        owned.AppendWaypoint(new GeoPosition(47.65, -122.38));

        using var fleets = new FleetState(new ViewerSettings { IsReadOnly = true }, new FixedTimeProvider(Now), lastKnownSaveDelayMs: 0);
        var ferryFleet = fleets.CreateFleet("Puget Ferries", "PF");
        using var voyages = new VoyageBindingService(
            routes,
            fleets,
            tracker: () => null,
            saved: null,
            persist: static _ => { },
            time: new FixedTimeProvider(Now),
            post: static a => a(),
            start: false);

        var panel = TestRoutesPanel.Create(routes, voyages: voyages, time: new FixedTimeProvider(Now));

        // Before provider routes arrive, ListItems is flat (no section headers, no filter bar).
        Assert.False(panel.ShowFilterBar);
        Assert.Single(panel.ListItems);
        Assert.IsType<RouteRowViewModel>(panel.ListItems[0]);

        // Add two provider routes (one linked to ferryFleet and pinned).
        var r1 = ProviderRouteDecoder.Decode(
            "src-1",
            "Company Catalog",
            new AddinContributedRoute(
                "ferry-run",
                "Seattle – Bainbridge",
                edition: 2,
                group: "Ferries",
                tags: ["winter"],
                fleetIds: [ferryFleet.Id],
                isBidirectional: true,
                waypoints:
                [
                    new AddinRouteWaypoint(new GeoPosition(47.60, -122.34)),
                    new AddinRouteWaypoint(new GeoPosition(47.62, -122.51)),
                ]),
            Now)!;
        var r2 = ProviderRouteDecoder.Decode(
            "src-1",
            "Company Catalog",
            new AddinContributedRoute(
                "cargo-run",
                "Tacoma Approach",
                edition: 1,
                group: "Cargo",
                tags: ["deep-draft"],
                waypoints:
                [
                    new AddinRouteWaypoint(new GeoPosition(47.30, -122.45)),
                    new AddinRouteWaypoint(new GeoPosition(47.45, -122.42)),
                ]),
            Now,
            isStale: true)!;
        r1.SetPinnedOnMap(true);
        routes.Routes.SyncProviderRoutes("src-1", [r1, r2]);

        Assert.True(panel.ShowFilterBar);
        Assert.Contains(panel.ListItems.OfType<RouteSectionHeaderViewModel>(), h => h.Key == "mine");
        Assert.Contains(panel.ListItems.OfType<RouteSectionHeaderViewModel>(), h => h.Key == "provider:src-1" && h.Title == "Company Catalog" && h.Count == 2);

        // Collapsing provider section hides its rows while keeping SelectedRoute intact.
        panel.ToggleSection("provider:src-1");
        Assert.Single(panel.ListItems.OfType<RouteRowViewModel>());
        Assert.Same(owned, panel.SelectedRoute?.Route);
        panel.ToggleSection("provider:src-1");
        Assert.Equal(3, panel.ListItems.OfType<RouteRowViewModel>().Count());

        // Filter: On map shows active (owned) + pinned (r1), hiding unpinned r2.
        panel.SelectFilter(RoutesPanelViewModel.FilterOnMapKey);
        var onMap = panel.ListItems.OfType<RouteRowViewModel>().Select(r => r.Route).ToArray();
        Assert.Equal(2, onMap.Length);
        Assert.Contains(owned, onMap);
        Assert.Contains(r1, onMap);

        // Filter: My routes shows only owned.
        panel.SelectFilter(RoutesPanelViewModel.FilterMineKey);
        Assert.Single(panel.ListItems.OfType<RouteRowViewModel>(), r => ReferenceEquals(r.Route, owned));

        // Filter: Fleet chip shows only r1.
        var fleetChipKey = RoutesPanelViewModel.FilterFleetPrefix + ferryFleet.Id;
        Assert.Contains(panel.FilterChips, c => c.Key == fleetChipKey && c.Label == "Puget Ferries");
        panel.SelectFilter(fleetChipKey);
        Assert.Single(panel.ListItems.OfType<RouteRowViewModel>(), r => ReferenceEquals(r.Route, r1));

        // Search by tag matches even across sections.
        panel.SelectFilter(RoutesPanelViewModel.FilterAllKey);
        panel.SearchText = "deep-draft";
        Assert.Single(panel.ListItems.OfType<RouteRowViewModel>(), r => ReferenceEquals(r.Route, r2));

        // Search with no match shows empty filter notice.
        panel.SearchText = "nonexistent-route-xyz";
        Assert.True(panel.ShowEmptyFilterNotice);

        // Provider routes cannot be removed via RemoveRouteCommand.
        panel.SearchText = string.Empty;
        var providerRow = panel.Routes.First(r => ReferenceEquals(r.Route, r1));
        Assert.True(providerRow.IsProviderRoute);
        Assert.True(providerRow.IsBidirectional);
        Assert.False(providerRow.IsFileReceived);
        panel.RemoveRouteCommand.Execute(providerRow);
        Assert.Contains(r1, routes.Routes.Routes);

        // Active stale provider route exposes stale notice and never shows S-421 Native/Planning toggle.
        routes.Routes.SetActiveRoute(r2);
        Assert.True(panel.IsActiveStale);
        Assert.False(string.IsNullOrWhiteSpace(panel.ActiveStaleNoticeText));
        Assert.False(panel.ShowDisplayMode);
        Assert.Equal(["deep-draft"], panel.ActiveTags);
    }

    [Fact]
    public void Copy_reversed_creates_reversed_owned_copy_and_detects_newer_provider_edition()
    {
        var routes = new RoutesService(new StaticViewTime(Now));
        var receivedService = new ReceivedRoutesService(
            new FakeDatasetLoaderService(),
            routes,
            new CheckSettingsStore(),
            closeDataset: null,
            notifications: null,
            follow: null,
            read: ReceivedRoutesService.ReadDataset);
        var exchange = new RouteExchangeService(routes, receivedService, RouteFormatRegistry.Default, openDataset: null, findDataset: null);

        var providerRoute = ProviderRouteDecoder.Decode(
            "src-1",
            "Ferries",
            new AddinContributedRoute(
                "bi-1",
                "Seattle – Bainbridge",
                edition: 2,
                isBidirectional: true,
                waypoints:
                [
                    new AddinRouteWaypoint(new GeoPosition(47.60, -122.34), Name: "Seattle"),
                    new AddinRouteWaypoint(new GeoPosition(47.62, -122.51), Name: "Bainbridge"),
                ]),
            Now)!;
        routes.Routes.SyncProviderRoutes("src-1", [providerRoute]);

        var reversed = exchange.Copy(providerRoute, reverse: true);

        Assert.False(reversed.IsReadOnly);
        Assert.Contains("reversed", reversed.Name!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Bainbridge", reversed.Waypoints[0].Name);
        Assert.Equal("Seattle", reversed.Waypoints[1].Name);
        Assert.NotNull(reversed.Origin);
        Assert.Equal(RouteSourceKind.Provider, reversed.Origin.Kind);
        Assert.Equal(2, reversed.Origin.Edition);
        Assert.Null(exchange.NewerSourceEdition(reversed));

        // Provider publishes edition 3 -> copy surfaces newer edition notice.
        var updated = ProviderRouteDecoder.Decode(
            "src-1",
            "Ferries",
            new AddinContributedRoute(
                "bi-1",
                "Seattle – Bainbridge",
                edition: 3,
                isBidirectional: true,
                waypoints:
                [
                    new AddinRouteWaypoint(new GeoPosition(47.60, -122.34), Name: "Seattle"),
                    new AddinRouteWaypoint(new GeoPosition(47.62, -122.51), Name: "Bainbridge"),
                ]),
            Now.AddMinutes(5))!;
        routes.Routes.SyncProviderRoutes("src-1", [updated]);

        Assert.Equal(3, exchange.NewerSourceEdition(reversed));
    }

    [Fact]
    public async Task Mcp_delete_route_rejects_provider_route_and_dtos_include_provider_fields()
    {
        var routes = new RoutesService(new StaticViewTime(Now));
        var providerRoute = ProviderRouteDecoder.Decode(
            "src-1",
            "Ops Catalog",
            new AddinContributedRoute(
                "ps-1",
                "Puget Run",
                edition: 2,
                group: "Standard",
                category: AddinRouteCategory.Corridor,
                tags: ["night"],
                fleetIds: ["fleet-1"],
                isBidirectional: true,
                waypoints:
                [
                    new AddinRouteWaypoint(new GeoPosition(47.60, -122.34)),
                    new AddinRouteWaypoint(new GeoPosition(47.70, -122.40)),
                ]),
            Now,
            isStale: true)!;
        routes.Routes.SyncProviderRoutes("src-1", [providerRoute]);

        var detail = RouteProjection.Detail(providerRoute, routes);
        Assert.NotNull(detail.Source);
        Assert.Equal("provider", detail.Source.Kind);
        Assert.Equal("src-1", detail.Source.ProviderId);
        Assert.Equal("Ops Catalog", detail.Source.ProviderName);
        Assert.Equal("Standard", detail.Source.Group);
        Assert.Equal("Corridor", detail.Source.Category);
        Assert.Equal(["night"], detail.Source.Tags);
        Assert.Equal(["fleet-1"], detail.Source.FleetIds);
        Assert.True(detail.Source.IsBidirectional);
        Assert.True(detail.Source.IsStale);

        var deleteTool = new DeleteRouteTool(routes, new InlineRouteEditInvoker());
        var result = await deleteTool.InvokeAsync(new DeleteRouteRequest(providerRoute.Id), TestContext.Current.CancellationToken);
        Assert.True(result.TryGetError(out var error));
        Assert.IsType<RouteReadOnly>(error);
        Assert.Single(routes.Routes.Routes);
    }

    [Fact]
    public void AddinCapabilityLabels_formats_route_provider_capability()
    {
        var formatted = AddinCapabilityLabels.Describe(AddinCapabilities.RouteProviderV1);
        Assert.Contains("routes.provider.v1", formatted, StringComparison.Ordinal);
        Assert.Contains("Route catalog", formatted, StringComparison.Ordinal);
    }

    private sealed class InlineRouteEditInvoker : IRouteEditInvoker
    {
        public Task<T> InvokeAsync<T>(Func<T> action) => Task.FromResult(action());
    }

    private sealed class StaticViewTime(DateTimeOffset current) : IViewTime
    {
        public DateTime? Time => current.UtcDateTime;
        public DateTimeOffset Current => current;
        public event EventHandler? Changed { add { } remove { } }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
