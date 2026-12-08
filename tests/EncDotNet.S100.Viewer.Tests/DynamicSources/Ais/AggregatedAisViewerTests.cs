using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.ViewModels;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.Viewer.Tests.DynamicSources.Ais;

public sealed class AggregatedAisViewerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task AisSource_aggregates_registered_providers_into_a_single_layer_and_hot_plugs_new_ones()
    {
        var clock = new FakeTimeProvider(T0);
        var registry = new AisProviderRegistry();
        var providerA = new TestAisMessageSource("Provider A");
        var providerB = new TestAisMessageSource("Provider B");
        registry.RegisterProvider(new AisProviderEntry
        {
            ProviderId = "prov-a",
            MessageSource = providerA,
            Priority = 100,
        });

        var settings = new ViewerSettings
        {
            SettingsFilePath = Path.Combine(Path.GetTempPath(), $"settings-{Guid.NewGuid():N}.json"),
        };
        var registration = AisSource.Registration(settings, registry);
        var processor = registration.Create(new SourceCreationContext { TimeProvider = clock });
        try
        {
            var excluding = AisSource.SourceOf(processor);
            Assert.NotNull(excluding);
            var aggregate = Assert.IsType<AggregatedAisFeatureSource>(excluding!.Inner);

            var ownShip = new StubOwnShipProvider();
            var loaded = false;
            var hostExt = new AisHostExtension(
                pirateMode: null,
                vesselList: () => null,
                aisLoadedChanged: v => loaded = v,
                providerRegistry: registry,
                ownShip: ownShip,
                timeProvider: clock);

            var entry = DatasetEntry.ForSource(registration);
            using var attachment = hostExt.Attach(entry, processor);
            Assert.True(loaded);

            excluding.Start();
            Assert.Single(providerA.Subscriptions);

            // Hot-plug provider B after the layer is already running!
            registry.RegisterProvider(new AisProviderEntry
            {
                ProviderId = "prov-b",
                MessageSource = providerB,
                Priority = 10,
            });
            Assert.Single(providerB.Subscriptions);

            // Emit a vessel from provider A on a head-on course toward own-ship.
            var ownPos = new GeoPosition(47.60, -122.40);
            var targetPos = Wgs84Geodesy.GeodesicDestination(ownPos, 0.0, Length.FromNauticalMiles(1.5).TotalMetres);

            providerA.Subscriptions[0].EmitPosition(new AisPositionReport
            {
                Mmsi = 366111111,
                Timestamp = T0,
                Latitude = targetPos.Latitude,
                Longitude = targetPos.Longitude,
                CourseOverGround = Angle.FromDegrees(180),
                Heading = Angle.FromDegrees(180),
                SpeedOverGround = Speed.FromKnots(12),
            });

            // Feed own-ship fix -> triggers live EncounterAnalyzer evaluation.
            ownShip.Emit(new OwnShipPosition(
                ownPos.Latitude,
                ownPos.Longitude,
                Angle.FromDegrees(0),
                Speed.FromKnots(12),
                T0,
                Angle.FromDegrees(0)));

            // The alert is confirmed once the approach has lasted the 5 second dwell.
            Assert.False((bool)Assert.Single(excluding.CurrentFeatures).Attributes["isDangerous"]!);
            clock.Advance(TimeSpan.FromSeconds(5));
            aggregate.Sweep();

            var feature = Assert.Single(excluding.CurrentFeatures);
            Assert.Equal("ais:366111111", feature.Id);
            Assert.True((bool)feature.Attributes["isDangerous"]!);
            Assert.True(feature.Attributes.ContainsKey("cpaMetres"));

            // ExcludingAisFeatureSource forwards time-dependent dead reckoning while honoring exclusion!
            var future = excluding.FeaturesAt(T0 + TimeSpan.FromMinutes(2));
            var futureFeature = Assert.Single(future);
            Assert.True(futureFeature.Coordinates[0].Latitude < targetPos.Latitude);

            excluding.ExcludedId = "ais:366111111";
            Assert.Empty(excluding.FeaturesAt(T0 + TimeSpan.FromMinutes(2)));
        }
        finally
        {
            if (processor is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }
    }

    [Fact]
    public async Task AisAddinLoader_registers_remote_endpoints_into_provider_registry_and_cleans_up_on_dispose()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"s100-viewer-addins-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var paths = new ViewerDataPaths(baseDirectory: tempDir);
            var settings = new ViewerSettings
            {
                SettingsFilePath = paths.SettingsFilePath,
                AisOverlay = new AisOverlaySettings
                {
                    RemoteGrpcEndpoints =
                    [
                        new AisRemoteEndpointSettings
                        {
                            Id = "remote.boat-pi",
                            DisplayName = "Boat Pi AIS",
                            Endpoint = "http://127.0.0.1:50051",
                            Priority = 90,
                        },
                        new AisRemoteEndpointSettings
                        {
                            Id = "invalid.missing-url",
                            Endpoint = "not-a-uri",
                        },
                    ],
                },
            };

            var registry = new AisProviderRegistry();
            await using var loader = new AisAddinLoader(paths, settings, registry);

            var started = await loader.StartAsync(TestContext.Current.CancellationToken);
            var entry = Assert.Single(started);
            Assert.Equal("remote.boat-pi", entry.ProviderId);
            Assert.Equal(90, entry.Priority);
            Assert.Single(registry.Providers);

            // Idempotent second call does not duplicate providers.
            var second = await loader.StartAsync(TestContext.Current.CancellationToken);
            Assert.Single(second);
            Assert.Single(registry.Providers);

            await loader.DisposeAsync();
            Assert.Empty(registry.Providers);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private sealed class StubOwnShipProvider : IOwnShipPositionProvider
    {
        public OwnShipPosition? Current { get; private set; }
        public event EventHandler<OwnShipPosition>? Updated;

        public void Emit(OwnShipPosition fix)
        {
            Current = fix;
            Updated?.Invoke(this, fix);
        }
    }

    private sealed class TestAisMessageSource(string name) : IAisMessageSource
    {
        public AisSourceMetadata Metadata { get; } = new() { DisplayName = name };
        public List<TestAisSubscription> Subscriptions { get; } = [];

        public IAisSubscription Subscribe(AisSubscriptionRequest request)
        {
            var sub = new TestAisSubscription(request);
            Subscriptions.Add(sub);
            return sub;
        }
    }

    private sealed class TestAisSubscription(AisSubscriptionRequest request) : IAisSubscription
    {
        public AisSubscriptionRequest ActiveRequest { get; private set; } = request;
        public AisConnectionStatus ConnectionStatus { get; private set; } = AisConnectionStatus.Connected;

        public event EventHandler? ConnectionStatusChanged;

        public void SetConnectionStatus(AisConnectionStatus status)
        {
            ConnectionStatus = status;
            ConnectionStatusChanged?.Invoke(this, EventArgs.Empty);
        }

        public event EventHandler<AisPositionReport>? PositionReportReceived;
        public event EventHandler<AisStaticVoyageData>? StaticVoyageDataReceived;
        public event EventHandler<AisTargetLost>? TargetLost;

        public bool TryUpdateAreas(IReadOnlyList<BoundingBox>? areas)
        {
            ActiveRequest = ActiveRequest with { Areas = areas };
            return true;
        }

        public void EmitPosition(AisPositionReport report) => PositionReportReceived?.Invoke(this, report);

        public void EmitStatic(AisStaticVoyageData data) => StaticVoyageDataReceived?.Invoke(this, data);

        public void EmitTargetLost(AisTargetLost lost) => TargetLost?.Invoke(this, lost);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
