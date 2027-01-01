using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.Routes.V1;
using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.Addins.Routes;
using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Viewer.Routing;
using EncDotNet.S100.Viewer.Routing.Persistence;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Tests;

public sealed class RouteSyncServiceTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private readonly string _tempDir;

    public RouteSyncServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "s100-route-sync-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void Sync_adds_routes_without_stealing_active_and_skips_unchanged_updates()
    {
        var routes = new RoutesService(new StaticViewTime(Now));
        var owned = routes.Routes.CreateRoute("My Planned Route");
        owned.AppendWaypoint(new GeoPosition(47.5, -122.3));
        owned.AppendWaypoint(new GeoPosition(47.6, -122.4));
        Assert.Same(owned, routes.Routes.ActiveRoute);

        var feed = new FakeRouteFeed("catalog-1");
        using var sync = CreateSync(routes, feedFactory: _ => feed);
        sync.Start();
        sync.AddSource(new SavedRouteSource
        {
            Id = "src-1",
            DisplayName = "Puget Catalog",
            Kind = RouteProviderSourceKind.LocalAddin,
            AddinId = "sample.routes.catalog",
            Enabled = true,
        });

        var sample = SampleRoute("r1", "Northbound", edition: 1);
        var changedCount = 0;
        routes.Routes.Changed += (_, _) => changedCount++;

        feed.Publish(AddinRouteFeedState.Synced, [sample], Now);

        Assert.Same(owned, routes.Routes.ActiveRoute);
        Assert.Equal(2, routes.Routes.Routes.Count);
        Assert.Equal(1, changedCount);

        var synced = routes.Routes.FindById("provider:src-1:r1");
        Assert.NotNull(synced);
        Assert.True(synced.IsReadOnly);
        Assert.False(synced.Source!.IsStale);

        // Publishing the identical snapshot again does not fire Routes.Changed.
        changedCount = 0;
        feed.Publish(AddinRouteFeedState.Synced, [sample], Now);
        Assert.Equal(0, changedCount);
    }

    [Fact]
    public void Sync_preserves_local_check_settings_and_pin_across_updates_and_restarts()
    {
        var cachePath = Path.Combine(_tempDir, "route-sources-cache.json");
        var checkPath = Path.Combine(_tempDir, "check-settings.json");

        var routes1 = new RoutesService(new StaticViewTime(Now));
        var check1 = new CheckSettingsStore(checkPath);
        check1.Load();
        var cache1 = new RouteSourceCache(cachePath);
        var feed1 = new FakeRouteFeed("catalog-1");

        RouteSourcesSettings? savedSources = null;
        using (var sync1 = CreateSync(routes1, checkSettings: check1, cache: cache1, saveSettings: s => savedSources = s, feedFactory: _ => feed1))
        {
            sync1.Start();
            sync1.AddSource(new SavedRouteSource
            {
                Id = "src-1",
                DisplayName = "Puget Catalog",
                Kind = RouteProviderSourceKind.LocalAddin,
                AddinId = "sample.routes.catalog",
                Enabled = true,
            });

            feed1.Publish(AddinRouteFeedState.Synced, [SampleRoute("r1", "Northbound", edition: 1)], Now);

            var r1 = routes1.Routes.FindById("provider:src-1:r1")!;
            r1.SetCheckSetting(RoutePassageField.Draft, 9.5);
            r1.SetPinnedOnMap(true);

            // Provider updates edition -> local draft and pin survive in place.
            feed1.Publish(AddinRouteFeedState.Synced, [SampleRoute("r1", "Northbound Updated", edition: 2)], Now.AddMinutes(5));
            Assert.Equal("Northbound Updated", r1.Name);
            Assert.Equal(2, r1.Source!.Edition);
            Assert.Equal(9.5, r1.LocalCheckSettings.DraftMeters);
            Assert.Equal(9.5, r1.Passage.DraftMeters);
            Assert.True(r1.IsPinnedOnMap);
        }

        // Restart: new RoutesService, CheckSettingsStore, and RouteSourceCache hydrate cached route as stale with saved pin & draft.
        var routes2 = new RoutesService(new StaticViewTime(Now.AddHours(1)));
        var check2 = new CheckSettingsStore(checkPath);
        check2.Load();
        var cache2 = new RouteSourceCache(cachePath);
        var feed2 = new FakeRouteFeed("catalog-1");
        using var sync2 = CreateSync(
            routes2,
            checkSettings: check2,
            cache: cache2,
            loadSettings: () => savedSources,
            feedFactory: _ => feed2);
        sync2.Start();

        var cached = routes2.Routes.FindById("provider:src-1:r1");
        Assert.NotNull(cached);
        Assert.Equal("Northbound Updated", cached.Name);
        Assert.True(cached.Source!.IsStale);
        Assert.Equal(9.5, cached.LocalCheckSettings.DraftMeters);
        Assert.True(cached.IsPinnedOnMap);

        // Live sync clears stale state.
        feed2.Publish(AddinRouteFeedState.Synced, [SampleRoute("r1", "Northbound Updated", edition: 2)], Now.AddHours(1));
        Assert.False(cached.Source.IsStale);
    }

    [Fact]
    public void Waiting_marks_routes_stale_while_disable_and_remove_remove_routes_and_end_check()
    {
        var routes = new RoutesService(new StaticViewTime(Now));
        var feed = new FakeRouteFeed("catalog-1");
        using var sync = CreateSync(routes, feedFactory: _ => feed);
        sync.Start();
        sync.AddSource(new SavedRouteSource
        {
            Id = "src-1",
            DisplayName = "Puget Catalog",
            Kind = RouteProviderSourceKind.LocalAddin,
            AddinId = "sample.routes.catalog",
            Enabled = true,
        });

        feed.Publish(AddinRouteFeedState.Synced, [SampleRoute("r1", "Northbound", edition: 1)], Now);
        var route = routes.Routes.FindById("provider:src-1:r1")!;
        routes.Routes.SetActiveRoute(route);
        routes.IsCheckModeActive = true;

        // Error / Waiting marks route stale but keeps it in the collection.
        feed.Publish(AddinRouteFeedState.Waiting, [SampleRoute("r1", "Northbound", edition: 1)], Now, error: "Connection lost");
        Assert.True(route.Source!.IsStale);
        Assert.True(sync.HasAnyProblem);
        Assert.Single(routes.Routes.Routes);

        // Disabling removes the routes and ends Check passage.
        sync.SetEnabled("src-1", false);
        Assert.Empty(routes.Routes.Routes);
        Assert.False(routes.IsCheckModeActive);

        // Re-enabling re-hydrates from cache as stale.
        sync.SetEnabled("src-1", true);
        Assert.Single(routes.Routes.Routes);
        Assert.True(routes.Routes.Routes[0].Source!.IsStale);

        // Removing deletes routes and source.
        Assert.True(sync.RemoveSource("src-1"));
        Assert.Empty(routes.Routes.Routes);
        Assert.Empty(sync.Sources);
    }

    [Fact]
    public void Ephemeral_cache_reads_existing_cache_without_writing_back()
    {
        var cachePath = Path.Combine(_tempDir, "ephemeral-cache.json");
        var writerCache = new RouteSourceCache(cachePath, readOnly: false);
        writerCache.Set("src-1", "Puget Catalog", Now, [SampleRoute("r1", "Original", edition: 1)]);
        var initialText = File.ReadAllText(cachePath);

        var readOnlyCache = new RouteSourceCache(cachePath, readOnly: true);
        readOnlyCache.Load();
        Assert.Equal("Original", readOnlyCache.Get("src-1")!.Routes[0].Name);

        readOnlyCache.Set("src-1", "Puget Catalog", Now.AddHours(1), [SampleRoute("r1", "Mutated", edition: 2)]);
        Assert.Equal(initialText, File.ReadAllText(cachePath));
    }

    [Fact]
    public async Task RouteSourcesDialogViewModel_adds_tests_syncs_and_removes_remote_source()
    {
        var routes = new RoutesService(new StaticViewTime(Now));
        var feed = new FakeRouteFeed("remote-1");
        using var sync = CreateSync(routes, feedFactory: _ => feed);
        sync.Start();

        var manifest = new AddinManifest
        {
            Id = "remote.routes",
            DisplayName = "Fleet Route Server",
            ProtocolVersion = AddinCapabilities.CurrentProtocolVersion,
        };
        manifest.Capabilities.Add(AddinCapabilities.RouteProviderV1);

        using var dialog = new RouteSourcesDialogViewModel(
            sync,
            probe: (_, _) => Task.FromResult(new RouteEndpointProbeResult
            {
                Manifest = manifest,
                Capabilities = new RouteProviderCapabilities { ProviderName = "Fleet Route Server", IsSimulated = false, SupportsRefreshCommand = true },
            }),
            time: new FixedTimeProvider(Now),
            post: static a => a());

        dialog.AddRemoteCommand.Execute(null);
        Assert.True(dialog.IsEditing);
        Assert.True(dialog.IsRemoteEndpoint);

        dialog.EditorEndpointUrl = "https://routes.example.com:50051";
        await dialog.TestEndpointCommand.ExecuteAsync(null);
        Assert.True(dialog.HasTestResult);
        Assert.Equal("Fleet Route Server", dialog.EditorName);

        dialog.SaveCommand.Execute(null);
        Assert.False(dialog.IsEditing);
        Assert.Single(dialog.Sources);

        feed.Publish(AddinRouteFeedState.Synced, [SampleRoute("r1", "Passage 1", edition: 1)], Now);
        Assert.True(dialog.Sources[0].IsSynced);
        Assert.Contains("1 route", dialog.Sources[0].StatusText);

        await dialog.Sources[0].SyncNowCommand.ExecuteAsync(null);
        Assert.Equal(1, feed.RefreshRequests);

        dialog.Sources[0].RemoveCommand.Execute(null);
        Assert.Empty(dialog.Sources);
    }

    private RouteSyncService CreateSync(
        RoutesService routes,
        CheckSettingsStore? checkSettings = null,
        RouteSourceCache? cache = null,
        Func<RouteSourcesSettings?>? loadSettings = null,
        Action<RouteSourcesSettings>? saveSettings = null,
        Func<SavedRouteSource, IRouteFeed>? feedFactory = null)
    {
        var addinsDir = Path.Combine(_tempDir, "addins");
        Directory.CreateDirectory(addinsDir);
        var addins = new AddinHostManager(
            () => [addinsDir],
            new JsonAddinTrustStore(Path.Combine(_tempDir, "trust.json"), isReadOnly: true),
            UnverifiedAddinVerifier.Instance,
            timeProvider: new FixedTimeProvider(Now));
        return new RouteSyncService(
            routes,
            checkSettings ?? new CheckSettingsStore(),
            cache ?? new RouteSourceCache(path: null),
            addins,
            secrets: null,
            loadSettings ?? (() => null),
            saveSettings ?? (static _ => { }),
            new FixedTimeProvider(Now),
            static a => a(),
            addinsDirectory: Path.Combine(_tempDir, "addins"),
            feedFactory: feedFactory);
    }

    private static AddinContributedRoute SampleRoute(string id, string name, int edition) => new(
        routeId: id,
        name: name,
        edition: edition,
        group: "Puget Sound",
        waypoints:
        [
            new AddinRouteWaypoint(new GeoPosition(47.60, -122.34)),
            new AddinRouteWaypoint(new GeoPosition(47.72, -122.42)),
        ]);

    private sealed class FakeRouteFeed(string displayName) : IRouteFeed
    {
        public event EventHandler? Changed;
        public string DisplayName { get; } = displayName;
        public AddinRouteFeedState State { get; private set; } = AddinRouteFeedState.Stopped;
        public CodedError? Error { get; private set; }
        public AddinRouteCapabilities? Capabilities { get; private set; } = new("Puget Catalog", IsSimulated: false, SupportsRefreshCommand: true, RecommendedSyncInterval: null);
        public AddinRouteSnapshot Snapshot { get; private set; } = AddinRouteSnapshot.Empty;
        public int RefreshRequests { get; private set; }

        public void Start()
        {
            State = AddinRouteFeedState.Connecting;
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public Task StopAsync()
        {
            State = AddinRouteFeedState.Stopped;
            return Task.CompletedTask;
        }

        public Task<bool> RequestRefreshAsync(string? reason = null, CancellationToken cancellationToken = default)
        {
            RefreshRequests++;
            return Task.FromResult(true);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public void Publish(
            AddinRouteFeedState state,
            IReadOnlyList<AddinContributedRoute> routes,
            DateTimeOffset syncedAt,
            string? error = null)
        {
            State = state;
            Error = error is null ? null : new CodedError(ConnectionErrors.ReportedBySource).WithDetail(error);
            Snapshot = new AddinRouteSnapshot(routes, state, error, syncedAt);
            Changed?.Invoke(this, EventArgs.Empty);
        }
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
