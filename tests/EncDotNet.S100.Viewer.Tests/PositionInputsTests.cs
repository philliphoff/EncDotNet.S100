using System.Runtime.CompilerServices;
using Avalonia.Controls;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Position;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Position;
using EncDotNet.S100.Nmea;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Addins;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Services.DynamicSources.Position;
using EncDotNet.S100.Viewer.Services.Secrets;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;

namespace EncDotNet.S100.Viewer.Tests;

public sealed class PositionInputsTests
{
    [Fact]
    public async Task Coordinator_SwitchesBetweenSimulatedAndPositionInput_SeedsHelmWithoutTeleport()
    {
        var ct = TestContext.Current.CancellationToken;
        var path = Path.Combine(Path.GetTempPath(), $"pos-coord-{Path.GetRandomFileName()}.json");
        try
        {
            var settings = new ViewerSettings { SettingsFilePath = path, OwnShipOverlayEnabled = false };
            var overlayEnabled = false;
            using var simulated = SteerableOwnShipPositionProvider.CreateManual(
                new OwnShipPosition(50.8, -1.3, Angle.FromDegrees(90), Speed.FromMetresPerSecond(5), DateTimeOffset.UtcNow));
            await using var aggregate = new AggregatedPositionProvider(deferStart: true);
            var fakeSource = new FakePositionSource("GPS-1");
            aggregate.AddProvider(new PositionProviderEntry
            {
                ProviderId = "gps-1",
                Source = fakeSource,
                Priority = 10,
                StandbyMode = PositionStandbyMode.HotStandby,
            });

            using var coordinator = new OwnShipPositionCoordinator(
                simulated,
                aggregate,
                settings,
                () => overlayEnabled,
                enabled => overlayEnabled = enabled);

            Assert.True(coordinator.IsSimulated);
            Assert.False(coordinator.IsPositionInput);
            Assert.False(aggregate.IsStarted);

            OwnShipPosition? received = null;
            coordinator.Updated += (_, pos) => received = pos;

            coordinator.UsePositionInput();

            Assert.False(coordinator.IsSimulated);
            Assert.True(coordinator.IsPositionInput);
            Assert.True(overlayEnabled);
            Assert.True(aggregate.IsStarted);

            // Until the first fix own ship is still where the helm left it.
            Assert.Equal(DynamicSourceKind.Simulated, coordinator.Kind);
            Assert.Equal("PositionInput", settings.OwnShipPositionSource);

            var liveFix = new PositionFix
            {
                Latitude = 47.6062,
                Longitude = -122.3321,
                CourseOverGround = Angle.FromDegrees(185),
                SpeedOverGround = Speed.FromKnots(8.5),
                Heading = Angle.FromDegrees(182),
                Quality = PositionFixQuality.Differential,
                HorizontalAccuracy = Length.FromMetres(2.4),
                SatellitesInUse = 11,
                Hdop = 0.8,
                RateOfTurnDegPerMin = -4.5,
                Timestamp = DateTimeOffset.UtcNow,
                ProviderId = "gps-1",
            };
            fakeSource.Emit(liveFix);

            Assert.NotNull(received);
            Assert.Equal(47.6062, received!.Latitude, 4);
            Assert.Equal(-122.3321, received.Longitude, 4);
            Assert.Equal(PositionFixQuality.Differential, received.Quality);
            Assert.Equal(2.4, received.HorizontalAccuracy!.Value.TotalMetres, 2);
            Assert.Equal(11, received.SatellitesInUse);
            Assert.Equal("gps-1", received.ProviderId);
            Assert.False(received.IsStale);
            Assert.Equal(fakeSource.Metadata.Kind, coordinator.Kind);

            coordinator.UseSimulated();

            Assert.True(coordinator.IsSimulated);
            Assert.False(coordinator.IsPositionInput);
            Assert.Equal("Simulated", settings.OwnShipPositionSource);
            Assert.Equal(47.6062, simulated.Current!.Latitude, 4);
            Assert.Equal(-122.3321, simulated.Current.Longitude, 4);

            // Overlay toggle controls aggregate lifecycle while in PositionInput mode.
            overlayEnabled = false;
            coordinator.RestoreFromSettings();
            Assert.False(coordinator.IsPositionInput);

            settings.OwnShipPositionSource = OwnShipPositionSource.PositionInput.ToString();
            Assert.True(coordinator.RestoreFromSettings());
            Assert.True(coordinator.IsPositionInput);
            Assert.False(aggregate.IsStarted);

            overlayEnabled = true;
            coordinator.OnOverlayEnabledChanged(true);
            Assert.True(aggregate.IsStarted);

            overlayEnabled = false;
            coordinator.OnOverlayEnabledChanged(false);
            await Task.Delay(50, ct);
            Assert.False(aggregate.IsStarted);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public async Task PositionInputService_SharesNmeaLineHub_AndManagesOrderAndHttpsAndSecrets()
    {
        var dir = Directory.CreateTempSubdirectory("pos-inputs-test-");
        try
        {
            var ct = TestContext.Current.CancellationToken;
            var settingsPath = Path.Combine(dir.FullName, "settings.json");
            var settings = new ViewerSettings { SettingsFilePath = settingsPath };
            var readStarts = 0;
            using var hub = new NmeaLineHub(customSourceFactory: (_, _) =>
                new FakeNmeaLineSource(() => Interlocked.Increment(ref readStarts)));
            var registry = new PositionProviderRegistry();
            await using var aggregate = new AggregatedPositionProvider(deferStart: true);
            await using var addinManager = CreateAddinManager(dir.FullName);
            var secrets = new InMemorySecretStore();

            await using var service = new PositionInputService(
                settings,
                registry,
                aggregate,
                hub,
                addinManager,
                secrets,
                addinsDirectory: dir.FullName);
            service.Start();

            // Two features requesting the same NMEA spec share a single underlying bus when reading.
            var otherConsumer = hub.GetOrCreate("udp:10110");
            Assert.NotNull(otherConsumer);
            using var otherCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var otherReadTask = Task.Run(async () =>
            {
                await foreach (var _ in otherConsumer!.ReadLinesAsync(otherCts.Token))
                {
                }
            }, ct);

            service.Save(new PositionInputSettings
            {
                Id = service.NewId(PositionInputKind.NmeaReceiver),
                Kind = PositionInputKind.NmeaReceiver,
                Name = "Boat NMEA",
                Address = "udp://0.0.0.0:10110",
                IsOn = true,
            });
            await service.WhenIdleAsync();

            Assert.Single(service.Inputs);
            Assert.Equal("Boat NMEA", service.Inputs[0].Name);
            Assert.Equal(PositionInputState.Inactive, service.Inputs[0].State);

            // Start aggregation so PositionInputService also subscribes to the hub; only 1 bus & 1 reader open.
            aggregate.Start();
            await Task.Delay(50, ct);
            Assert.Equal(1, hub.ActiveBusCount);
            Assert.Equal(1, Volatile.Read(ref readStarts));
            await aggregate.StopAsync();
            await otherCts.CancelAsync();
            try
            {
                await otherReadTask;
            }
            catch (OperationCanceledException)
            {
            }

            // Non-loopback HTTP remote endpoint is rejected with NeedsHttps.
            var badRemoteId = service.NewId(PositionInputKind.Remote);
            service.Save(new PositionInputSettings
            {
                Id = badRemoteId,
                Kind = PositionInputKind.Remote,
                Address = "http://example.com:50051",
                IsOn = true,
            });
            await service.WhenIdleAsync();
            Assert.Equal(PositionInputState.NeedsHttps, service.Inputs.Single(i => i.Id == badRemoteId).State);

            // Reordering persists priority order.
            service.Move(badRemoteId, 0);
            Assert.Equal(badRemoteId, service.Inputs[0].Id);

            // Secret option is moved to ISecretStore and saved as a sc-secret: reference.
            var goodRemoteId = service.NewId(PositionInputKind.Remote);
            service.Save(
                new PositionInputSettings
                {
                    Id = goodRemoteId,
                    Kind = PositionInputKind.Remote,
                    Address = "https://gps.example.com:50051",
                    IsOn = false,
                    Options = new Dictionary<string, string> { ["apiKey"] = "super-secret-token" },
                },
                [new SourceOptionField("apiKey", "API key", null, SourceOptionKind.Secret, Required: true, EnvironmentVariable: null, Choices: [])]);
            await service.WhenIdleAsync();

            var loaded = ViewerSettings.Load(settingsPath);
            var savedRemote = loaded.PositionInputs!.Single(i => i.Id == goodRemoteId);
            var secretKey = SecretReference.NameOf(savedRemote.Options!["apiKey"]);
            Assert.NotNull(secretKey);
            Assert.Equal("super-secret-token", secrets.Read(secretKey!));

            // Removing deletes its secret.
            service.Remove(goodRemoteId);
            await service.WhenIdleAsync();
            Assert.Null(secrets.Read(secretKey!));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("localhost", true, "localhost", 2947)]
    [InlineData("localhost:2947", true, "localhost", 2947)]
    [InlineData("tcp://openplotter.local:2948", true, "openplotter.local", 2948)]
    [InlineData("", false, "", 2947)]
    [InlineData("http://localhost:2947", false, "", 2947)]
    public void TryParseGpsdAddress_ParsesExpectedForms(string input, bool expectedOk, string expectedHost, int expectedPort)
    {
        var ok = PositionInputService.TryParseGpsdAddress(input, out var host, out var port);
        Assert.Equal(expectedOk, ok);
        if (expectedOk)
        {
            Assert.Equal(expectedHost, host);
            Assert.Equal(expectedPort, port);
        }
    }

    [Fact]
    public async Task PositionInputsViewModel_ValidatesAndAddsInputs_AndProbesRemote()
    {
        var dir = Directory.CreateTempSubdirectory("pos-vm-test-");
        try
        {
            var settings = new ViewerSettings { SettingsFilePath = Path.Combine(dir.FullName, "settings.json") };
            using var hub = new NmeaLineHub(customSourceFactory: (_, _) => new FakeNmeaLineSource());
            var registry = new PositionProviderRegistry();
            await using var aggregate = new AggregatedPositionProvider(deferStart: true);
            await using var addinManager = CreateAddinManager(dir.FullName);

            await using var service = new PositionInputService(
                settings,
                registry,
                aggregate,
                hub,
                addinManager,
                addinsDirectory: dir.FullName);
            service.Start();

            // Saving an input reconnects it on a background task, which raises
            // the service's Changed on a thread-pool thread. The viewer posts that
            // to its UI thread; UiThread stands in for it, so the view model's
            // updates and this test's edits and checks run one at a time.
            var ui = new UiThread();
            using var vm = new PositionInputsViewModel(
                service,
                reviewShell: null,
                dispatch: ui.Post,
                probe: (uri, _) => Task.FromResult(new PositionEndpointProbeResult
                {
                    Manifest = new AddinManifest
                    {
                        Id = "remote.gps",
                        DisplayName = "Remote Ship GPS",
                    },
                }));

            ui.Run(() =>
            {
                vm.BeginAddGpsdCommand.Execute(null);
                Assert.True(vm.IsEditing);
                Assert.Equal("localhost:2947", vm.EditorAddress);
                vm.EditorName = "Pi gpsd";
                vm.SaveEditorCommand.Execute(null);

                Assert.False(vm.IsEditing);
                Assert.Single(vm.Items);
                Assert.Equal("Pi gpsd", vm.Items[0].Name);

                vm.BeginAddRemoteCommand.Execute(null);
                vm.EditorAddress = "https://gps.example.com:50051";
            });

            // The probe completes synchronously, so the whole command runs under
            // the UI lock.
            await ui.Run(() => vm.TestEndpointCommand.ExecuteAsync(null));

            ui.Run(() =>
            {
                Assert.Equal("Remote Ship GPS", vm.EditorName);
                Assert.True(vm.HasProbeMessage);
                vm.SaveEditorCommand.Execute(null);

                Assert.Equal(2, vm.Items.Count);
                vm.Items[1].MoveUpCommand.Execute(null);
                Assert.Equal("Remote Ship GPS", vm.Items[0].Name);
            });
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void AddinCapabilityLabels_FormatsPositionProviderV1()
    {
        var described = AddinCapabilityLabels.Describe(AddinCapabilities.PositionProviderV1);
        Assert.Contains(AddinCapabilities.PositionProviderV1, described, StringComparison.Ordinal);

        var summary = AddinCapabilityLabels.Summarize([AddinCapabilities.AisProviderV1, AddinCapabilities.PositionProviderV1]);
        Assert.Contains(",", summary, StringComparison.Ordinal);
        Assert.DoesNotContain(AddinCapabilities.PositionProviderV1, summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AddEphemeralInput_RegistersAtHighestPriority_WithoutPersistingToSettings()
    {
        var dir = Directory.CreateTempSubdirectory("pos-ephemeral-test-");
        try
        {
            var settingsPath = Path.Combine(dir.FullName, "settings.json");
            var settings = new ViewerSettings { SettingsFilePath = settingsPath };
            using var hub = new NmeaLineHub(customSourceFactory: (_, _) => new FakeNmeaLineSource());
            var registry = new PositionProviderRegistry();
            await using var aggregate = new AggregatedPositionProvider(deferStart: true);
            await using var addinManager = CreateAddinManager(dir.FullName);

            await using var service = new PositionInputService(
                settings,
                registry,
                aggregate,
                hub,
                addinManager,
                addinsDirectory: dir.FullName);
            service.Start();

            Assert.True(PositionInputService.TryParseStartupSpec("gpsd:localhost:2947", out var runtime, out _));
            service.AddEphemeralInput(runtime!);
            await service.WhenIdleAsync();

            Assert.Single(service.Inputs);
            Assert.Equal(PositionInputService.RuntimeInputId, service.Inputs[0].Id);
            Assert.False(File.Exists(settingsPath));

            // Saving a regular input persists only the regular input, never the ephemeral CLI/env one.
            var persistedId = service.NewId(PositionInputKind.NmeaReceiver);
            service.Save(new PositionInputSettings
            {
                Id = persistedId,
                Kind = PositionInputKind.NmeaReceiver,
                Address = "udp://0.0.0.0:10110",
                IsOn = true,
            });
            await service.WhenIdleAsync();

            Assert.Equal(2, service.Inputs.Count);
            Assert.Equal(PositionInputService.RuntimeInputId, service.Inputs[0].Id);

            var reloaded = ViewerSettings.Load(settingsPath);
            var saved = Assert.Single(reloaded.PositionInputs!);
            Assert.Equal(persistedId, saved.Id);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_recording_says_so_in_its_row_and_a_receiver_doesnt(bool on)
    {
        var dir = Directory.CreateTempSubdirectory("pos-kind-test-");
        try
        {
            var recording = Path.Combine(dir.FullName, "track.nmea");
            File.WriteAllText(recording, NmeaSentence.Format("GPGGA,120000.00,4736.0000,N,12220.0000,W,1,12,0.8,5.0,M,0.0,M,,") + "\r\n");
            var settings = new ViewerSettings
            {
                SettingsFilePath = Path.Combine(dir.FullName, "settings.json"),
                PositionInputs =
                [
                    new PositionInputSettings { Id = "tape", Kind = PositionInputKind.NmeaReceiver, Address = new Uri(recording).AbsoluteUri, IsOn = on },
                    new PositionInputSettings { Id = "boat", Kind = PositionInputKind.NmeaReceiver, Address = "tcp://127.0.0.1:1", IsOn = on },
                ],
            };
            using var hub = new NmeaLineHub();
            await using var aggregate = new AggregatedPositionProvider();
            await using var addinManager = CreateAddinManager(dir.FullName);
            await using var service = new PositionInputService(
                settings, new PositionProviderRegistry(), aggregate, hub, addinManager, addinsDirectory: dir.FullName);
            service.Start();
            await service.WhenIdleAsync();
            using var list = new PositionInputsViewModel(service, reviewShell: null, dispatch: action => Avalonia.Threading.Dispatcher.UIThread.Invoke(action));
            using var host = ViewHost.Show(new PositionInputsView { DataContext = list }, width: 340, height: 640);

            Assert.Equal([DynamicSourceKind.Replayed, DynamicSourceKind.Live], service.Inputs.Select(i => i.Status.Kind));
            var shown = Assert.Single(host.FindAll<TextBlock>("PositionInputs.Row.NotLive"));
            Assert.Equal(Strings.PositionInputs_ReplayedText, shown.Text);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task A_receiver_that_reports_simulated_fixes_is_shown_and_reported_as_simulated()
    {
        var ct = TestContext.Current.CancellationToken;
        var dir = Directory.CreateTempSubdirectory("pos-simulated-test-");
        using var simulator = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        try
        {
            simulator.Start();
            var settings = new ViewerSettings
            {
                SettingsFilePath = Path.Combine(dir.FullName, "settings.json"),
                PositionInputs =
                [
                    new PositionInputSettings
                    {
                        Id = "gnss",
                        Kind = PositionInputKind.NmeaReceiver,
                        Address = $"tcp://127.0.0.1:{((System.Net.IPEndPoint)simulator.LocalEndpoint).Port}",
                        IsOn = true,
                    },
                ],
            };
            using var hub = new NmeaLineHub();
            await using var aggregate = new AggregatedPositionProvider(deferStart: true);
            await using var addinManager = CreateAddinManager(dir.FullName);
            await using var service = new PositionInputService(
                settings, new PositionProviderRegistry(), aggregate, hub, addinManager, addinsDirectory: dir.FullName);
            using var simulated = SteerableOwnShipPositionProvider.CreateManual(
                new OwnShipPosition(50.8, -1.3, Angle.FromDegrees(90), Speed.FromMetresPerSecond(5), DateTimeOffset.UtcNow));
            using var coordinator = new OwnShipPositionCoordinator(simulated, aggregate, settings, () => true, _ => { });
            service.Start();
            await service.WhenIdleAsync();
            using var list = new PositionInputsViewModel(service, reviewShell: null, dispatch: action => Avalonia.Threading.Dispatcher.UIThread.Post(action));
            using var host = ViewHost.Show(new PositionInputsView { DataContext = list }, width: 340, height: 640);
            Assert.False(host.IsShown("PositionInputs.Row.NotLive"));
            Assert.Null(coordinator.LiveFixKind);

            // 8 is GGA's quality for a simulator.
            var firstFix = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            aggregate.FixReceived += (_, _) => firstFix.TrySetResult();
            coordinator.UsePositionInput();
            using var client = await simulator.AcceptTcpClientAsync(ct);
            var gga = NmeaSentence.Format("GPGGA,120000.00,4736.0000,N,12220.0000,W,8,12,0.8,5.0,M,0.0,M,,");
            await client.GetStream().WriteAsync(System.Text.Encoding.ASCII.GetBytes(gga + "\r\n"), ct);
            await firstFix.Task.WaitAsync(TimeSpan.FromSeconds(20), ct);
            service.Refresh();
            host.Settle();

            Assert.Equal(DynamicSourceKind.Simulated, coordinator.LiveFixKind);
            Assert.Equal(Strings.PositionInputs_SimulatedText, Assert.Single(host.FindAll<TextBlock>("PositionInputs.Row.NotLive")).Text);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    private static AddinHostManager CreateAddinManager(string dir) =>
        new(
            () => [dir],
            new JsonAddinTrustStore(Path.Combine(dir, "trust.json")),
            UnverifiedAddinVerifier.Instance,
            OutOfProcAddinOptions.Default);

    private sealed class FakePositionSource(string displayName) : IPositionSource
    {
        private readonly List<FakeSubscription> _subs = [];

        public PositionSourceMetadata Metadata { get; } = new()
        {
            Kind = DynamicSourceKind.Live,
            DisplayName = displayName,
            ProvidesPosition = true,
            ProvidesHeading = true,
        };

        public IPositionSubscription Subscribe(PositionSubscriptionRequest request)
        {
            var sub = new FakeSubscription();
            _subs.Add(sub);
            return sub;
        }

        public void Emit(PositionFix fix)
        {
            foreach (var sub in _subs)
            {
                sub.Emit(fix);
            }
        }

        private sealed class FakeSubscription : IPositionSubscription
        {
            public PositionConnectionStatus ConnectionStatus { get; private set; } = PositionConnectionStatus.Connected;

            public event EventHandler<PositionFix>? FixReceived;

            public event EventHandler<HeadingReading>? HeadingReceived
            {
                add { }
                remove { }
            }

            public event EventHandler? ConnectionStatusChanged;

            public void Start()
            {
            }

            public void Emit(PositionFix fix)
            {
                ConnectionStatus = PositionConnectionStatus.Connected;
                ConnectionStatusChanged?.Invoke(this, EventArgs.Empty);
                FixReceived?.Invoke(this, fix);
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class FakeNmeaLineSource(Action? onReadStart = null) : INmeaLineSource
    {
        public string Description => "fake-nmea";

        public bool IsLive => true;

        public async IAsyncEnumerable<string> ReadLinesAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            onReadStart?.Invoke();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            yield break;
        }
    }

    /// <summary>
    /// Stands in for the UI thread the viewer posts to: the view model's posted
    /// updates and the test's own edits run one at a time, never alongside each
    /// other on the thread pool.
    /// </summary>
    private sealed class UiThread
    {
        private readonly Lock _lock = new();

        public void Post(Action action)
        {
            lock (_lock)
            {
                action();
            }
        }

        public void Run(Action action) => Post(action);

        public T Run<T>(Func<T> action)
        {
            lock (_lock)
            {
                return action();
            }
        }
    }
}
