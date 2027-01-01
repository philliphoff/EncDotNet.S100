using EncDotNet.S100.Addins.Fleet;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.Fleet.V1;
using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.Addins;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Voyages;
using EncDotNet.S100.Viewer.ViewModels;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.Viewer.Tests.Voyages;

/// <summary>
/// Covers provider-owned read-only fleet sync, stale offline caching,
/// provider-pushed voyage bindings, <see cref="FleetSyncService"/>,
/// <see cref="FleetSourcesDialogViewModel"/>, and Vessels panel badges (#2226).
/// </summary>
public sealed class FleetSyncServiceTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);
    private static readonly ImoNumber AuroraImo = new(9074729);
    private static readonly VesselKey AuroraKey = VesselKey.ForImo(AuroraImo);
    private static readonly VesselKey BorealisKey = VesselKey.ForMmsi(366999111);

    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"s100-fleet-sync-{Guid.NewGuid():N}");

    public FleetSyncServiceTests()
    {
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void SyncProviderFleets_enforces_read_only_isolates_providers_and_persists_stale_cache_across_restart()
    {
        var clock = new FakeTimeProvider(T0);
        var settingsPath = Path.Combine(_tempDir, "settings.json");
        var settings = new ViewerSettings { SettingsFilePath = settingsPath };

        string syncedFleetId;
        using (var fleets = new FleetState(settings, clock, lastKnownSaveDelayMs: 0))
        {
            var userFleet = fleets.CreateFleet("My Coastal Vessels", "MCV");
            Assert.False(userFleet.IsReadOnly);
            Assert.Null(fleets.GetProviderInfo(userFleet.Id));

            var synced = fleets.SyncProviderFleets(
                "erp-1",
                "Veson IMOS",
                [
                    new FleetDefinition
                    {
                        Id = "tankers",
                        Name = "Managed Tankers",
                        ShortLabel = "TNK",
                        IsReadOnly = false, // Host must force read-only.
                        Vessels =
                        [
                            new VesselProfile
                            {
                                Key = AuroraKey,
                                Imo = AuroraImo,
                                BoundMmsi = 257123456,
                                Name = "MV Aurora",
                                Draft = Depth.FromMetres(8.5),
                            },
                        ],
                    },
                ],
                T0);

            var fleet = Assert.Single(synced);
            syncedFleetId = fleet.Id;
            Assert.True(fleet.IsReadOnly);

            var meta = fleets.GetProviderInfo(fleet.Id);
            Assert.NotNull(meta);
            Assert.Equal("erp-1", meta.ProviderId);
            Assert.Equal("Veson IMOS", meta.ProviderName);
            Assert.Equal(T0, meta.LastSyncedAt);
            Assert.False(meta.IsStale);

            // A second provider using the same raw fleet id must not clobber erp-1 or the user's fleet.
            var otherSynced = fleets.SyncProviderFleets(
                "erp-2",
                "MariApps",
                [
                    new FleetDefinition
                    {
                        Id = "tankers",
                        Name = "Other Tankers",
                        Vessels = [new VesselProfile { Key = BorealisKey, BoundMmsi = 366999111, Name = "MV Borealis" }],
                    },
                ],
                T0.AddMinutes(1));
            var otherFleet = Assert.Single(otherSynced);
            Assert.NotEqual(fleet.Id, otherFleet.Id);
            Assert.Equal(3, fleets.Fleets.Count);

            // Marking erp-1 stale preserves its cached fleet.
            Assert.True(fleets.MarkProviderStale("erp-1"));
            Assert.True(fleets.GetProviderInfo(fleet.Id)!.IsStale);
            Assert.False(fleets.GetProviderInfo(otherFleet.Id)!.IsStale);
            Assert.NotNull(fleets.Monitor.GetFleet(fleet.Id));

            // Removing erp-2 drops only erp-2's fleet.
            Assert.Equal(1, fleets.RemoveProviderFleets("erp-2"));
            Assert.Equal(2, fleets.Fleets.Count);
            Assert.NotNull(fleets.Monitor.GetFleet(userFleet.Id));
            Assert.NotNull(fleets.Monitor.GetFleet(fleet.Id));
        }

        // Reloading settings after restart restores the provider fleet as read-only and stale until reconnect.
        var reloadedSettings = ViewerSettings.Load(settingsPath);
        using var reloadedFleets = new FleetState(reloadedSettings, clock, lastKnownSaveDelayMs: 0);
        var restored = reloadedFleets.Monitor.GetFleet(syncedFleetId);
        Assert.NotNull(restored);
        Assert.True(restored.IsReadOnly);
        Assert.Single(restored.Vessels);
        var restoredMeta = reloadedFleets.GetProviderInfo(syncedFleetId);
        Assert.NotNull(restoredMeta);
        Assert.Equal("erp-1", restoredMeta.ProviderId);
        Assert.True(restoredMeta.IsStale);
    }

    [Fact]
    public async Task FleetSyncService_syncs_fleets_and_voyages_refreshes_and_marks_stale_on_disconnect()
    {
        var clock = new FakeTimeProvider(T0);
        var settings = new ViewerSettings { SettingsFilePath = Path.Combine(_tempDir, "sync-settings.json") };
        using var fleets = new FleetState(settings, clock, lastKnownSaveDelayMs: 0);
        var routes = new RoutesService(new ClockViewTime(clock));
        using var voyages = new VoyageBindingService(
            routes,
            fleets,
            static () => null,
            saved: null,
            persist: static _ => { },
            time: clock,
            post: static a => a(),
            start: false);

        await using var addins = CreateEmptyAddinHostManager(clock);
        FakeFleetFeed? createdFeed = null;

        using var sync = new FleetSyncService(
            fleets,
            voyages,
            addins,
            secrets: null,
            clock,
            static a => a(),
            _tempDir,
            source =>
            {
                createdFeed = new FakeFleetFeed(source.DisplayName ?? source.Id);
                return createdFeed;
            });

        sync.Start();
        var saved = sync.AddSource(new SavedFleetSource
        {
            DisplayName = "Veson Feed",
            Kind = FleetSourceKind.RemoteEndpoint,
            EndpointUrl = "https://fleets.example.com",
            Enabled = true,
        });

        Assert.NotNull(createdFeed);
        Assert.True(createdFeed.Started);

        var managedFleet = new FleetDefinition
        {
            Id = "north-sea",
            Name = "North Sea Fleet",
            ShortLabel = "NSF",
            Vessels =
            [
                new VesselProfile
                {
                    Key = AuroraKey,
                    Imo = AuroraImo,
                    BoundMmsi = 257123456,
                    Name = "MV Aurora",
                },
            ],
        };
        var managedVoyage = new AddinFleetVoyage(
            AuroraKey,
            "voy-1",
            "Stavanger to Bergen",
            [
                new AddinFleetWaypoint(new GeoPosition(58.97, 5.73), "Stavanger", PlannedSpeed: Speed.FromKnots(12)),
                new AddinFleetWaypoint(new GeoPosition(60.39, 5.32), "Bergen", PlannedSpeed: Speed.FromKnots(12)),
            ]);

        createdFeed.Capabilities = new AddinFleetCapabilities(
            "Veson Feed",
            IsSimulated: false,
            SupportsVoyageRoutes: true,
            SupportsRefreshCommand: true,
            RecommendedSyncInterval: TimeSpan.FromSeconds(60));
        createdFeed.Emit(new AddinFleetSnapshot(
            [managedFleet],
            [managedVoyage],
            AddinFleetFeedState.Synced,
            statusMessage: null,
            lastSyncedAt: T0.AddSeconds(10)));

        var syncedFleet = Assert.Single(fleets.Fleets);
        Assert.True(syncedFleet.IsReadOnly);
        Assert.False(fleets.GetProviderInfo(syncedFleet.Id)!.IsStale);

        var binding = Assert.Single(voyages.Bindings);
        Assert.Equal(AuroraKey, binding.Vessel);
        Assert.Equal("Stavanger to Bergen", binding.RouteName);

        var status = sync.GetStatus(saved.Id);
        Assert.Equal(FleetSourceState.Synced, status.State);
        Assert.Equal(1, status.FleetCount);
        Assert.Equal(1, status.VesselCount);
        Assert.True(status.SupportsRefresh);

        // Refresh forwards to the active feed.
        Assert.True(await sync.RefreshSourceAsync(saved.Id, TestContext.Current.CancellationToken));
        Assert.Equal(1, createdFeed.RefreshCount);

        // Disconnect/error marks cached fleets stale without deleting them or the synced voyage.
        createdFeed.Error = new CodedError(ConnectionErrors.ReportedBySource).WithDetail("Upstream timeout");
        createdFeed.Emit(new AddinFleetSnapshot(
            [managedFleet],
            [managedVoyage],
            AddinFleetFeedState.Waiting,
            statusMessage: "Upstream timeout",
            lastSyncedAt: T0.AddSeconds(10)));

        Assert.Equal(FleetSourceState.Error, sync.GetStatus(saved.Id).State);
        Assert.Single(fleets.Fleets);
        Assert.True(fleets.GetProviderInfo(syncedFleet.Id)!.IsStale);
        Assert.Single(voyages.Bindings);

        // Explicit source removal deletes the provider's fleets and voyages.
        Assert.True(sync.RemoveSource(saved.Id));
        Assert.Empty(fleets.Fleets);
        Assert.Empty(voyages.Bindings);
    }

    [Fact]
    public async Task FleetSourcesDialogViewModel_manages_remote_source_and_Vessels_panel_shows_sync_badge()
    {
        var clock = new FakeTimeProvider(T0);
        var settings = new ViewerSettings { SettingsFilePath = Path.Combine(_tempDir, "dialog-settings.json") };
        using var fleets = new FleetState(settings, clock, lastKnownSaveDelayMs: 0);
        await using var addins = CreateEmptyAddinHostManager(clock);
        FakeFleetFeed? feed = null;

        using var sync = new FleetSyncService(
            fleets,
            voyages: null,
            addins,
            secrets: null,
            clock,
            static a => a(),
            _tempDir,
            source =>
            {
                feed = new FakeFleetFeed(source.DisplayName ?? source.Id);
                return feed;
            });
        sync.Start();

        using var dialog = new FleetSourcesDialogViewModel(
            sync,
            probe: (_, _) => Task.FromResult(new FleetEndpointProbeResult
            {
                Manifest = new AddinManifest
                {
                    Id = "acme.remote.fleet",
                    DisplayName = "Acme ERP",
                    Version = "1.0.0",
                    Capabilities = { AddinCapabilities.FleetProviderV1 },
                },
                Capabilities = new FleetProviderCapabilities
                {
                    ProviderName = "Acme ERP",
                    SupportsRefreshCommand = true,
                },
            }),
            time: clock,
            post: static a => a());

        dialog.AddRemoteCommand.Execute(null);
        Assert.True(dialog.IsEditing);
        Assert.True(dialog.IsRemoteEndpoint);

        dialog.EditorEndpointUrl = "https://fleet.acme.example";
        await dialog.TestEndpointCommand.ExecuteAsync(null);
        Assert.True(dialog.HasTestResult);
        Assert.Equal("Acme ERP", dialog.EditorName);

        dialog.SaveCommand.Execute(null);
        Assert.False(dialog.IsEditing);
        var row = Assert.Single(dialog.Sources);
        Assert.Equal("Acme ERP", row.DisplayName);

        Assert.NotNull(feed);
        feed.Emit(new AddinFleetSnapshot(
            [
                new FleetDefinition
                {
                    Id = "acme-1",
                    Name = "Acme Tankers",
                    Vessels = [new VesselProfile { Key = AuroraKey, Imo = AuroraImo, BoundMmsi = 257123456, Name = "MV Aurora" }],
                },
            ],
            [],
            AddinFleetFeedState.Synced,
            statusMessage: null,
            lastSyncedAt: T0));

        var syncedFleet = Assert.Single(fleets.Fleets);
        fleets.ActiveScopeFleetId = syncedFleet.Id;

        var panel = new VesselListViewModel(
            [],
            new NullViewportAccessor(),
            new VesselListServices
            {
                Fleets = fleets,
                Time = clock,
                ManageFleetSources = static () => { },
            });

        Assert.True(panel.CanManageFleetSources);
        Assert.False(panel.CanManageActiveFleet);
        Assert.True(panel.HasActiveFleetSyncBadge);
        Assert.False(panel.IsActiveFleetStale);
        Assert.Equal(Strings.Fleet_Badge_Synced, panel.ActiveFleetSyncBadgeText);

        fleets.MarkProviderStale(row.Id);
        panel.Refresh();
        Assert.True(panel.IsActiveFleetStale);
        Assert.Equal(Strings.Fleet_Badge_Stale, panel.ActiveFleetSyncBadgeText);

        // Toggle off & remove via dialog row commands.
        row.Enabled = false;
        Assert.False(sync.Sources[0].Enabled);

        row.RemoveCommand.Execute(null);
        Assert.Empty(dialog.Sources);
        Assert.Empty(fleets.Fleets);
    }

    [Fact]
    public void AddinCapabilityLabels_describes_fleet_provider_v1()
    {
        Assert.Equal($"{Strings.Addins_Capability_FleetProviderV1} ({AddinCapabilities.FleetProviderV1})", AddinCapabilityLabels.Describe(AddinCapabilities.FleetProviderV1));
        Assert.Equal(Strings.Addins_Capability_FleetProviderV1, AddinCapabilityLabels.Summarize([AddinCapabilities.FleetProviderV1]));
    }

    private AddinHostManager CreateEmptyAddinHostManager(TimeProvider clock)
    {
        var addinsDir = Path.Combine(_tempDir, "addins");
        Directory.CreateDirectory(addinsDir);
        var trust = new JsonAddinTrustStore(Path.Combine(_tempDir, "trust.json"), isReadOnly: true);
        return new AddinHostManager(
            () => [addinsDir],
            trust,
            UnverifiedAddinVerifier.Instance,
            timeProvider: clock);
    }

    private sealed class FakeFleetFeed(string displayName) : IFleetFeed
    {
        public event EventHandler? Changed;

        public string DisplayName { get; } = displayName;

        public AddinFleetFeedState State { get; private set; } = AddinFleetFeedState.Stopped;

        public CodedError? Error { get; set; }

        public AddinFleetCapabilities? Capabilities { get; set; }

        public AddinFleetSnapshot Snapshot { get; private set; } = AddinFleetSnapshot.Empty;

        public bool Started { get; private set; }

        public int RefreshCount { get; private set; }

        public void Start()
        {
            Started = true;
            State = AddinFleetFeedState.Connecting;
        }

        public Task StopAsync()
        {
            Started = false;
            State = AddinFleetFeedState.Stopped;
            return Task.CompletedTask;
        }

        public Task<bool> RequestRefreshAsync(string? reason = null, CancellationToken cancellationToken = default)
        {
            RefreshCount++;
            return Task.FromResult(true);
        }

        public void Emit(AddinFleetSnapshot snapshot)
        {
            Snapshot = snapshot;
            State = snapshot.State;
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public ValueTask DisposeAsync()
        {
            Started = false;
            State = AddinFleetFeedState.Stopped;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class NullViewportAccessor : ICapabilityAccessor<IMapViewportController>
    {
        public IMapViewportController? Current => null;

        public event EventHandler<IMapViewportController?>? CurrentChanged
        {
            add { }
            remove { }
        }
    }
}
