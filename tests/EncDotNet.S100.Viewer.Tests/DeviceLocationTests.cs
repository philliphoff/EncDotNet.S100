using System.Runtime.CompilerServices;
using System.Xml.Linq;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Core;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Position;
using EncDotNet.S100.Nmea;
using EncDotNet.S100.Viewer.Services.DynamicSources.Position;
using EncDotNet.S100.Viewer.Services.DynamicSources.Position.DeviceLocation;
using EncDotNet.S100.Viewer.ViewModels;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.Viewer.Tests;

public sealed class DeviceLocationTests
{
    [Fact]
    public async Task LazyLifecycle_DoesNotStartOnConstructionOrSubscribe_StartsOnStart_StopsOnDispose()
    {
        var ct = TestContext.Current.CancellationToken;
        var backend = new FakePlatformLocationBackend();
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        var source = new DeviceLocationPositionSource(backend, time);

        Assert.Equal(0, backend.StartCount);
        Assert.Equal(0, backend.ActiveSessionCount);

        var subscription = source.Subscribe(PositionSubscriptionRequest.Default);
        Assert.Equal(0, backend.StartCount);

        PositionFix? received = null;
        subscription.FixReceived += (_, fix) => received = fix;
        subscription.Start();
        await backend.WaitForStartCountAsync(1, ct);

        Assert.Equal(1, backend.StartCount);
        Assert.Equal(1, backend.ActiveSessionCount);
        Assert.Equal(PositionConnectionState.AcquiringFix, subscription.ConnectionStatus.State);

        backend.EmitReading(new PlatformLocationReading
        {
            Latitude = 47.6062,
            Longitude = -122.3321,
            Timestamp = time.GetUtcNow(),
            HorizontalAccuracyMetres = 12.0,
        });

        Assert.NotNull(received);
        Assert.Equal(PositionConnectionState.Connected, subscription.ConnectionStatus.State);

        await subscription.DisposeAsync();

        Assert.Equal(1, backend.StopCount);
        Assert.Equal(0, backend.ActiveSessionCount);
        Assert.Equal(PositionConnectionState.Stopped, subscription.ConnectionStatus.State);

        // Late callbacks after disposal are ignored.
        received = null;
        backend.EmitReading(new PlatformLocationReading
        {
            Latitude = 48.0,
            Longitude = -123.0,
            Timestamp = time.GetUtcNow(),
            HorizontalAccuracyMetres = 5.0,
        });
        Assert.Null(received);
    }

    [Fact]
    public async Task PositionInputService_DoesNotWakeDeviceLocationAtStartup()
    {
        var dir = Directory.CreateTempSubdirectory("device-loc-startup-");
        try
        {
            var settingsPath = Path.Combine(dir.FullName, "settings.json");
            var settings = new ViewerSettings
            {
                SettingsFilePath = settingsPath,
                PositionInputs =
                [
                    new PositionInputSettings
                    {
                        Id = PositionInputService.DeviceLocationId,
                        Kind = PositionInputKind.DeviceLocation,
                        IsOn = true,
                    },
                ],
            };

            var backend = new FakePlatformLocationBackend();
            var time = new FakeTimeProvider(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
            using var hub = new NmeaLineHub(customSourceFactory: (_, _) => new IdleNmeaLineSource());
            var registry = new PositionProviderRegistry();
            await using var aggregate = new AggregatedPositionProvider(timeProvider: time, deferStart: true);
            await using var addinManager = CreateAddinManager(dir.FullName);

            await using var service = new PositionInputService(
                settings,
                registry,
                aggregate,
                hub,
                addinManager,
                deviceLocationFactory: () => new DeviceLocationPositionSource(backend, time),
                timeProvider: time,
                addinsDirectory: dir.FullName);

            service.Start();
            await service.WhenIdleAsync();

            Assert.Single(service.Inputs);
            Assert.Equal(PositionInputState.Inactive, service.Inputs[0].State);
            Assert.Equal(0, backend.StartCount);
            Assert.Equal(0, backend.ActiveSessionCount);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task WakeOnFailover_StaysAsleepWhilePrimaryHealthy_WakesOnFailover_ReleasesAfterCooldown()
    {
        var ct = TestContext.Current.CancellationToken;
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        var primary = new FakePrimaryPositionSource();
        var deviceBackend = new FakePlatformLocationBackend();
        var deviceSource = new DeviceLocationPositionSource(deviceBackend, time);

        var options = new AggregatedPositionOptions
        {
            StaleAfter = TimeSpan.FromSeconds(10),
            FailbackStabilityCount = 2,
            WakeReleaseCooldown = TimeSpan.FromSeconds(15),
            SweepInterval = TimeSpan.FromHours(1),
        };

        await using var aggregate = new AggregatedPositionProvider(
            providers:
            [
                new PositionProviderEntry
                {
                    ProviderId = "nmea-1",
                    Source = primary,
                    Priority = 100,
                    StandbyMode = PositionStandbyMode.HotStandby,
                },
                new PositionProviderEntry
                {
                    ProviderId = PositionInputService.DeviceLocationId,
                    Source = deviceSource,
                    Priority = 10,
                    StandbyMode = PositionStandbyMode.WakeOnFailover,
                },
            ],
            options: options,
            timeProvider: time,
            deferStart: true);

        aggregate.Start();

        // Primary emits healthy fix; DeviceLocation remains dormant.
        primary.Emit(new PositionFix
        {
            Latitude = 47.61,
            Longitude = -122.34,
            Timestamp = time.GetUtcNow(),
            ReceivedAt = time.GetUtcNow(),
            Quality = PositionFixQuality.Autonomous,
        });

        Assert.Equal("nmea-1", aggregate.ActiveProviderId);
        Assert.Equal(0, deviceBackend.StartCount);
        Assert.Equal(0, deviceBackend.ActiveSessionCount);

        // Primary goes stale -> DeviceLocation wakes on failover.
        time.Advance(TimeSpan.FromSeconds(11));
        aggregate.Evaluate();
        await deviceBackend.WaitForStartCountAsync(1, ct);

        Assert.Equal(1, deviceBackend.StartCount);
        Assert.Equal(1, deviceBackend.ActiveSessionCount);

        deviceBackend.EmitReading(new PlatformLocationReading
        {
            Latitude = 47.6062,
            Longitude = -122.3321,
            Timestamp = time.GetUtcNow(),
            HorizontalAccuracyMetres = 80.0,
        });

        Assert.Equal(PositionInputService.DeviceLocationId, aggregate.ActiveProviderId);
        Assert.NotNull(aggregate.CurrentFix);
        Assert.Equal(PositionFixQuality.Network, aggregate.CurrentFix!.Quality);
        Assert.Equal(80.0, aggregate.CurrentFix.HorizontalAccuracy!.Value.TotalMetres, 2);

        // Primary recovers (2 consecutive valid fixes to satisfy failback hysteresis).
        primary.Emit(new PositionFix
        {
            Latitude = 47.62,
            Longitude = -122.35,
            Timestamp = time.GetUtcNow(),
            ReceivedAt = time.GetUtcNow(),
            Quality = PositionFixQuality.Differential,
        });
        Assert.Equal(PositionInputService.DeviceLocationId, aggregate.ActiveProviderId);

        time.Advance(TimeSpan.FromSeconds(1));
        primary.Emit(new PositionFix
        {
            Latitude = 47.6205,
            Longitude = -122.3505,
            Timestamp = time.GetUtcNow(),
            ReceivedAt = time.GetUtcNow(),
            Quality = PositionFixQuality.Differential,
        });
        Assert.Equal("nmea-1", aggregate.ActiveProviderId);

        // During cooldown, device location stays warm.
        time.Advance(TimeSpan.FromSeconds(5));
        primary.Emit(new PositionFix
        {
            Latitude = 47.621,
            Longitude = -122.351,
            Timestamp = time.GetUtcNow(),
            ReceivedAt = time.GetUtcNow(),
            Quality = PositionFixQuality.Differential,
        });
        Assert.Equal(1, deviceBackend.ActiveSessionCount);

        // After cooldown elapses (keeping primary fresh), device location releases.
        time.Advance(TimeSpan.FromSeconds(5));
        primary.Emit(new PositionFix
        {
            Latitude = 47.6215,
            Longitude = -122.3515,
            Timestamp = time.GetUtcNow(),
            ReceivedAt = time.GetUtcNow(),
            Quality = PositionFixQuality.Differential,
        });
        time.Advance(TimeSpan.FromSeconds(6));
        aggregate.Evaluate();
        await deviceBackend.WaitForStopCountAsync(1, ct);

        Assert.Equal(1, deviceBackend.StopCount);
        Assert.Equal(0, deviceBackend.ActiveSessionCount);
    }

    [Fact]
    public async Task GetCurrentPositionAsync_WakesBriefly_ReturnsFix_AndStopsBackend()
    {
        var ct = TestContext.Current.CancellationToken;
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        var backend = new FakePlatformLocationBackend();
        var source = new DeviceLocationPositionSource(backend, time);

        var queryTask = source.GetCurrentPositionAsync(PositionSubscriptionRequest.Default, ct);
        await backend.WaitForStartCountAsync(1, ct);

        // Invalid reading (negative accuracy) should be ignored until a valid fix arrives.
        backend.EmitReading(new PlatformLocationReading
        {
            Latitude = 0.0,
            Longitude = 0.0,
            Timestamp = time.GetUtcNow(),
            HorizontalAccuracyMetres = -1.0,
        });
        Assert.False(queryTask.IsCompleted);

        backend.EmitReading(new PlatformLocationReading
        {
            Latitude = 37.7749,
            Longitude = -122.4194,
            Timestamp = time.GetUtcNow().AddSeconds(-1),
            HorizontalAccuracyMetres = 14.5,
            AltitudeMetres = 22.0,
            VerticalAccuracyMetres = 6.0,
            CourseDegrees = 275.0,
            SpeedMetresPerSecond = 4.2,
            HeadingDegrees = 278.0,
        });

        var fix = await queryTask;
        Assert.NotNull(fix);
        Assert.Equal(37.7749, fix!.Latitude, 4);
        Assert.Equal(-122.4194, fix.Longitude, 4);
        Assert.Equal(PositionFixQuality.Autonomous, fix.Quality);
        Assert.Equal(14.5, fix.HorizontalAccuracy!.Value.TotalMetres, 2);
        Assert.Equal(22.0, fix.Altitude!.Value.TotalMetres, 2);
        Assert.Equal(6.0, fix.VerticalAccuracy!.Value.TotalMetres, 2);
        Assert.Equal(275.0, fix.CourseOverGround!.Value.TotalDegrees, 2);
        Assert.Equal(4.2, fix.SpeedOverGround!.Value.TotalMetresPerSecond, 2);
        Assert.Equal(278.0, fix.Heading!.Value.TotalDegrees, 2);
        Assert.Equal(time.GetUtcNow(), fix.ReceivedAt);

        Assert.Equal(1, backend.StartCount);
        Assert.Equal(1, backend.StopCount);
        Assert.Equal(0, backend.ActiveSessionCount);
    }

    [Theory]
    [InlineData(nameof(PlatformLocationStatus.PermissionDenied))]
    [InlineData(nameof(PlatformLocationStatus.Unavailable))]
    public async Task GetCurrentPositionAsync_ReturnsNullAndStopsBackend_WhenDeniedOrUnavailable(string failureStatusName)
    {
        var failureStatus = Enum.Parse<PlatformLocationStatus>(failureStatusName);
        var ct = TestContext.Current.CancellationToken;
        var backend = new FakePlatformLocationBackend();
        var source = new DeviceLocationPositionSource(backend);

        var queryTask = source.GetCurrentPositionAsync(PositionSubscriptionRequest.Default, ct);
        await backend.WaitForStartCountAsync(1, ct);

        backend.EmitStatus(failureStatus);

        var fix = await queryTask;
        Assert.Null(fix);
        Assert.Equal(1, backend.StartCount);
        Assert.Equal(1, backend.StopCount);
        Assert.Equal(0, backend.ActiveSessionCount);
    }

    [Fact]
    public async Task StatusMapping_MapsPermissionDeniedUnavailableAndAcquiring_WithOsGuidance()
    {
        var ct = TestContext.Current.CancellationToken;
        var backend = new FakePlatformLocationBackend();
        var source = new DeviceLocationPositionSource(
            backend,
            guidanceProvider: status => DeviceLocationGuidance.ForPlatform(status, isMacOs: true, isWindows: false, isLinux: false));

        await using var sub = source.Subscribe(PositionSubscriptionRequest.Default);
        sub.Start();
        await backend.WaitForStartCountAsync(1, ct);

        Assert.Equal(PositionConnectionState.AcquiringFix, sub.ConnectionStatus.State);

        backend.EmitStatus(PlatformLocationStatus.PermissionDenied);
        Assert.Equal(PositionConnectionState.PermissionDenied, sub.ConnectionStatus.State);
        Assert.Equal(ConnectionErrors.NoPermission, sub.ConnectionStatus.Failure?.Code);
        Assert.Contains("System Settings", sub.ConnectionStatus.Error, StringComparison.Ordinal);

        backend.EmitStatus(PlatformLocationStatus.Unavailable);
        Assert.Equal(PositionConnectionState.Unavailable, sub.ConnectionStatus.State);
        Assert.Equal(ConnectionErrors.Unavailable, sub.ConnectionStatus.Failure?.Code);
        Assert.Contains("Location Services", sub.ConnectionStatus.Error, StringComparison.Ordinal);

        backend.EmitStatus(PlatformLocationStatus.Acquiring);
        Assert.Equal(PositionConnectionState.AcquiringFix, sub.ConnectionStatus.State);
    }

    [Fact]
    public void Guidance_ProvidesDistinctOsSpecificInstructions()
    {
        var macDenied = DeviceLocationGuidance.ForPlatform(PlatformLocationStatus.PermissionDenied, isMacOs: true, isWindows: false, isLinux: false);
        var winDenied = DeviceLocationGuidance.ForPlatform(PlatformLocationStatus.PermissionDenied, isMacOs: false, isWindows: true, isLinux: false);
        var linuxDenied = DeviceLocationGuidance.ForPlatform(PlatformLocationStatus.PermissionDenied, isMacOs: false, isWindows: false, isLinux: true);

        Assert.Contains("System Settings", macDenied, StringComparison.Ordinal);
        Assert.Contains("Privacy & security", winDenied, StringComparison.Ordinal);
        Assert.Contains("GeoClue2", linuxDenied, StringComparison.Ordinal);

        var linuxUnavailable = DeviceLocationGuidance.ForPlatform(PlatformLocationStatus.Unavailable, isMacOs: false, isWindows: false, isLinux: true);
        Assert.Contains("GeoClue2", linuxUnavailable, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadingMapping_ClassifiesCoarseVsAutonomous_AndClampsNegativeCourseSpeedAndAccuracy()
    {
        var receivedAt = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

        // High-accuracy satellite fix (< 50 m) -> Autonomous; negative course/speed -> null.
        Assert.True(DeviceLocationPositionSource.TryMapReading(
            new PlatformLocationReading
            {
                Latitude = 47.6,
                Longitude = -122.3,
                Timestamp = receivedAt,
                HorizontalAccuracyMetres = 8.5,
                AltitudeMetres = 15.0,
                VerticalAccuracyMetres = -1.0,
                CourseDegrees = -1.0,
                SpeedMetresPerSecond = -1.0,
                HeadingDegrees = -5.0,
            },
            receivedAt,
            out var gnssFix));

        Assert.NotNull(gnssFix);
        Assert.Equal(PositionFixQuality.Autonomous, gnssFix!.Quality);
        Assert.Equal(8.5, gnssFix.HorizontalAccuracy!.Value.TotalMetres, 2);
        Assert.Null(gnssFix.CourseOverGround);
        Assert.Null(gnssFix.SpeedOverGround);
        Assert.Null(gnssFix.Heading);
        Assert.Null(gnssFix.Altitude);
        Assert.Null(gnssFix.VerticalAccuracy);

        // Coarse accuracy (>= 50 m) -> Network.
        Assert.True(DeviceLocationPositionSource.TryMapReading(
            new PlatformLocationReading
            {
                Latitude = 47.6,
                Longitude = -122.3,
                Timestamp = receivedAt,
                HorizontalAccuracyMetres = 50.0,
            },
            receivedAt,
            out var coarseFix));

        Assert.NotNull(coarseFix);
        Assert.Equal(PositionFixQuality.Network, coarseFix!.Quality);
        Assert.Equal(50.0, coarseFix.HorizontalAccuracy!.Value.TotalMetres, 2);

        // Explicitly network-derived even with tight accuracy -> Network.
        Assert.True(DeviceLocationPositionSource.TryMapReading(
            new PlatformLocationReading
            {
                Latitude = 47.6,
                Longitude = -122.3,
                Timestamp = receivedAt,
                HorizontalAccuracyMetres = 20.0,
                IsNetworkDerived = true,
            },
            receivedAt,
            out var wifiFix));

        Assert.NotNull(wifiFix);
        Assert.Equal(PositionFixQuality.Network, wifiFix!.Quality);

        // Negative horizontal accuracy -> invalid / rejected.
        Assert.False(DeviceLocationPositionSource.TryMapReading(
            new PlatformLocationReading
            {
                Latitude = 47.6,
                Longitude = -122.3,
                Timestamp = receivedAt,
                HorizontalAccuracyMetres = -1.0,
            },
            receivedAt,
            out var invalidFix));
        Assert.Null(invalidFix);
    }

    [Fact]
    public void PlatformBackendHelpers_MapNativeStatusesAndSentinelsAccurately()
    {
        // Calling pure static mapping helpers on OS-attributed backend types for cross-platform unit testing.
#pragma warning disable CA1416
        Assert.Equal(PlatformLocationStatus.PermissionDenied, MacCoreLocationBackend.MapAuthorizationStatus(1));
        Assert.Equal(PlatformLocationStatus.PermissionDenied, MacCoreLocationBackend.MapAuthorizationStatus(2));
        Assert.Equal(PlatformLocationStatus.Acquiring, MacCoreLocationBackend.MapAuthorizationStatus(3));
        Assert.Equal(PlatformLocationStatus.Acquiring, MacCoreLocationBackend.MapAuthorizationStatus(4));
        Assert.Equal(PlatformLocationStatus.PermissionDenied, MacCoreLocationBackend.MapCoreLocationError(1));
        Assert.Equal(PlatformLocationStatus.Acquiring, MacCoreLocationBackend.MapCoreLocationError(0));

        Assert.Null(MacCoreLocationBackend.CreateReading(47.6, -122.3, -1.0, 10.0, 5.0, 90.0, 5.0, 1_700_000_000));
        var macCoarse = MacCoreLocationBackend.CreateReading(47.6, -122.3, 65.0, 10.0, 5.0, -1.0, -1.0, 1_700_000_000);
        Assert.NotNull(macCoarse);
        Assert.True(macCoarse!.IsNetworkDerived);
        Assert.Null(macCoarse.CourseDegrees);
        Assert.Null(macCoarse.SpeedMetresPerSecond);

        Assert.Equal(PlatformLocationStatus.PermissionDenied, WindowsLocationBackend.MapReportStatus(WindowsLocationBackend.ReportAccessDenied));
        Assert.Equal(PlatformLocationStatus.Unavailable, WindowsLocationBackend.MapReportStatus(WindowsLocationBackend.ReportNotSupported));
        Assert.Equal(PlatformLocationStatus.Acquiring, WindowsLocationBackend.MapReportStatus(WindowsLocationBackend.ReportInitializing));
        Assert.Equal(PlatformLocationStatus.Ready, WindowsLocationBackend.MapReportStatus(WindowsLocationBackend.ReportRunning));

        Assert.Equal(PlatformLocationStatus.PermissionDenied, LinuxGeoClue2Backend.MapDBusError("org.freedesktop.DBus.Error.AccessDenied"));
        Assert.Equal(PlatformLocationStatus.Unavailable, LinuxGeoClue2Backend.MapDBusError("org.freedesktop.DBus.Error.ServiceUnknown"));
        Assert.Equal(PlatformLocationStatus.Unavailable, LinuxGeoClue2Backend.MapDBusError("org.freedesktop.DBus.Error.NameHasNoOwner"));

        var geoClueReading = LinuxGeoClue2Backend.CreateReading(47.6, -122.3, 25.0, -double.MaxValue, -1.0, -1.0, 1_700_000_000UL, 500_000UL);
        Assert.NotNull(geoClueReading);
        Assert.Null(geoClueReading!.AltitudeMetres);
        Assert.Null(geoClueReading.SpeedMetresPerSecond);
        Assert.Null(geoClueReading.HeadingDegrees);
        Assert.Equal(25.0, geoClueReading.HorizontalAccuracyMetres);
#pragma warning restore CA1416
    }

    [Fact]
    public async Task PositionInputsViewModel_AddsThisDevice_PreventsDuplicates_AndSurfacesPermissionGuidance()
    {
        var ct = TestContext.Current.CancellationToken;
        var dir = Directory.CreateTempSubdirectory("pos-vm-device-");
        try
        {
            var settings = new ViewerSettings { SettingsFilePath = Path.Combine(dir.FullName, "settings.json") };
            var backend = new FakePlatformLocationBackend();
            var time = new FakeTimeProvider(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
            using var hub = new NmeaLineHub(customSourceFactory: (_, _) => new IdleNmeaLineSource());
            var registry = new PositionProviderRegistry();
            await using var aggregate = new AggregatedPositionProvider(timeProvider: time, deferStart: true);
            await using var addinManager = CreateAddinManager(dir.FullName);

            await using var service = new PositionInputService(
                settings,
                registry,
                aggregate,
                hub,
                addinManager,
                deviceLocationFactory: () => new DeviceLocationPositionSource(backend, time),
                timeProvider: time,
                addinsDirectory: dir.FullName);
            service.Start();

            using var vm = new PositionInputsViewModel(service, reviewShell: null, dispatch: action => action());

            Assert.True(vm.CanAddDeviceLocation);
            Assert.True(vm.AddDeviceLocationCommand.CanExecute(null));

            vm.AddDeviceLocationCommand.Execute(null);
            await service.WhenIdleAsync();

            Assert.Single(vm.Items);
            Assert.Equal(PositionInputService.DeviceLocationId, vm.Items[0].Id);
            Assert.Equal(PositionInputKind.DeviceLocation, vm.Items[0].Input.Kind);
            Assert.True(vm.Items[0].IsOn);
            Assert.False(vm.CanAddDeviceLocation);
            Assert.False(vm.AddDeviceLocationCommand.CanExecute(null));

            // Executing again does not create a duplicate.
            vm.AddDeviceLocationCommand.Execute(null);
            Assert.Single(vm.Items);

            // Start aggregation and simulate PermissionDenied -> row surfaces guidance and allows Retry.
            aggregate.Start();
            await backend.WaitForStartCountAsync(1, ct);
            backend.EmitStatus(PlatformLocationStatus.PermissionDenied);
            service.Refresh();

            Assert.Equal(PositionInputState.PermissionDenied, vm.Items[0].Input.State);
            Assert.True(vm.Items[0].HasError);
            Assert.False(string.IsNullOrWhiteSpace(vm.Items[0].ErrorText));
            Assert.True(vm.Items[0].CanRetry);

            // Removing "This device" re-enables AddDeviceLocationCommand.
            vm.Items[0].RemoveCommand.Execute(null);
            await service.WhenIdleAsync();

            Assert.Empty(vm.Items);
            Assert.True(vm.CanAddDeviceLocation);
            Assert.True(vm.AddDeviceLocationCommand.CanExecute(null));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void InfoPlist_ContainsLocationUsageDescriptions()
    {
        var plistPath = LibraryTestContext.RepoFile("src", "EncDotNet.S100.Viewer", "Info.plist");
        var doc = XDocument.Load(plistPath);
        var dict = doc.Root?.Element("dict");
        Assert.NotNull(dict);

        var entries = new Dictionary<string, string>(StringComparer.Ordinal);
        var children = dict!.Elements().ToList();
        for (var i = 0; i + 1 < children.Count; i++)
        {
            if (children[i].Name == "key")
            {
                entries[children[i].Value] = children[i + 1].Value;
            }
        }

        Assert.True(entries.TryGetValue("NSLocationUsageDescription", out var usageDesc));
        Assert.False(string.IsNullOrWhiteSpace(usageDesc));
        Assert.True(entries.TryGetValue("NSLocationWhenInUseUsageDescription", out var whenInUseDesc));
        Assert.False(string.IsNullOrWhiteSpace(whenInUseDesc));
    }

    private static AddinHostManager CreateAddinManager(string dir) =>
        new(
            () => [dir],
            new JsonAddinTrustStore(Path.Combine(dir, "trust.json")),
            UnverifiedAddinVerifier.Instance,
            OutOfProcAddinOptions.Default);

    private sealed class FakePlatformLocationBackend : IPlatformLocationBackend
    {
        private readonly Lock _gate = new();
        private readonly List<Session> _activeSessions = [];
        private readonly List<(int Target, TaskCompletionSource Tcs)> _startWaiters = [];
        private readonly List<(int Target, TaskCompletionSource Tcs)> _stopWaiters = [];
        private int _startCount;
        private int _stopCount;

        public string DisplayName => "Fake OS Location";

        public int StartCount => Volatile.Read(ref _startCount);

        public int StopCount => Volatile.Read(ref _stopCount);

        public int ActiveSessionCount
        {
            get
            {
                lock (_gate)
                {
                    return _activeSessions.Count;
                }
            }
        }

        public ValueTask<IAsyncDisposable> StartAsync(
            PositionSubscriptionRequest request,
            Action<PlatformLocationReading> onReading,
            Action<PlatformLocationStatus, string?> onStatus,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var session = new Session(this, onReading, onStatus);
            List<TaskCompletionSource>? toSignal = null;
            lock (_gate)
            {
                _startCount++;
                _activeSessions.Add(session);
                for (var i = _startWaiters.Count - 1; i >= 0; i--)
                {
                    if (_startCount >= _startWaiters[i].Target)
                    {
                        toSignal ??= [];
                        toSignal.Add(_startWaiters[i].Tcs);
                        _startWaiters.RemoveAt(i);
                    }
                }
            }

            if (toSignal is not null)
            {
                foreach (var tcs in toSignal)
                {
                    tcs.TrySetResult();
                }
            }

            return ValueTask.FromResult<IAsyncDisposable>(session);
        }

        public void EmitReading(PlatformLocationReading reading)
        {
            Session[] snapshot;
            lock (_gate)
            {
                snapshot = [.. _activeSessions];
            }

            foreach (var session in snapshot)
            {
                session.OnReading(reading);
            }
        }

        public void EmitStatus(PlatformLocationStatus status, string? detail = null)
        {
            Session[] snapshot;
            lock (_gate)
            {
                snapshot = [.. _activeSessions];
            }

            foreach (var session in snapshot)
            {
                session.OnStatus(status, detail);
            }
        }

        public Task WaitForStartCountAsync(int target, CancellationToken ct)
        {
            lock (_gate)
            {
                if (_startCount >= target)
                {
                    return Task.CompletedTask;
                }

                var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _startWaiters.Add((target, tcs));
                return tcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            }
        }

        public Task WaitForStopCountAsync(int target, CancellationToken ct)
        {
            lock (_gate)
            {
                if (_stopCount >= target)
                {
                    return Task.CompletedTask;
                }

                var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _stopWaiters.Add((target, tcs));
                return tcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            }
        }

        private void OnSessionDisposed(Session session)
        {
            List<TaskCompletionSource>? toSignal = null;
            lock (_gate)
            {
                if (!_activeSessions.Remove(session))
                {
                    return;
                }

                _stopCount++;
                for (var i = _stopWaiters.Count - 1; i >= 0; i--)
                {
                    if (_stopCount >= _stopWaiters[i].Target)
                    {
                        toSignal ??= [];
                        toSignal.Add(_stopWaiters[i].Tcs);
                        _stopWaiters.RemoveAt(i);
                    }
                }
            }

            if (toSignal is not null)
            {
                foreach (var tcs in toSignal)
                {
                    tcs.TrySetResult();
                }
            }
        }

        private sealed class Session(
            FakePlatformLocationBackend owner,
            Action<PlatformLocationReading> onReading,
            Action<PlatformLocationStatus, string?> onStatus) : IAsyncDisposable
        {
            public Action<PlatformLocationReading> OnReading => onReading;

            public Action<PlatformLocationStatus, string?> OnStatus => onStatus;

            public ValueTask DisposeAsync()
            {
                owner.OnSessionDisposed(this);
                return ValueTask.CompletedTask;
            }
        }
    }

    private sealed class FakePrimaryPositionSource : IPositionSource
    {
        private readonly List<FakeSubscription> _subs = [];

        public PositionSourceMetadata Metadata { get; } = new()
        {
            Kind = DynamicSourceKind.Live,
            DisplayName = "Primary NMEA",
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

    private sealed class IdleNmeaLineSource : INmeaLineSource
    {
        public string Description => "idle-nmea";

        public bool IsLive => true;

        public async IAsyncEnumerable<string> ReadLinesAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            yield break;
        }
    }
}
