using EncDotNet.S100.Quantities;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.DynamicSources.Position.Tests;

public sealed class AggregatedPositionProviderTests
{
    [Theory]
    [InlineData(DynamicSourceKind.Live, PositionFixQuality.Autonomous, DynamicSourceKind.Live)]
    [InlineData(DynamicSourceKind.Live, PositionFixQuality.Simulated, DynamicSourceKind.Simulated)]
    [InlineData(DynamicSourceKind.Replayed, PositionFixQuality.Autonomous, DynamicSourceKind.Replayed)]
    [InlineData(DynamicSourceKind.Replayed, PositionFixQuality.Simulated, DynamicSourceKind.Replayed)]
    [InlineData(DynamicSourceKind.Simulated, PositionFixQuality.Autonomous, DynamicSourceKind.Simulated)]
    public async Task Status_SaysWhetherTheFixesAreReal(DynamicSourceKind declared, PositionFixQuality quality, DynamicSourceKind expected)
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero));
        var source = new FakePositionSource("Input")
        {
            Metadata = new PositionSourceMetadata { DisplayName = "Input", Kind = declared },
        };
        await using var aggregate = new AggregatedPositionProvider(
            [new PositionProviderEntry { ProviderId = "input", Source = source, Priority = 1 }], timeProvider: clock);
        Assert.Equal(declared, Assert.Single(aggregate.ProviderStatuses).Kind);

        source.EmitFix(MakeFix(50.8, -1.3, clock.GetUtcNow(), quality));

        Assert.Equal(expected, Assert.Single(aggregate.ProviderStatuses).Kind);
    }

    [Fact]
    public async Task HybridStandby_KeepsWakeOnFailoverDormantUntilPrimaryFailsThenReleasesAfterCooldown()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero));
        var primary = new FakePositionSource("NMEA");
        var backup = new FakePositionSource("DeviceLocation");

        var options = new AggregatedPositionOptions
        {
            StaleAfter = TimeSpan.FromSeconds(10),
            FailbackStabilityCount = 2,
            WakeReleaseCooldown = TimeSpan.FromSeconds(15),
            SweepInterval = TimeSpan.FromSeconds(1),
        };

        await using var agg = new AggregatedPositionProvider(
            [
                new PositionProviderEntry { ProviderId = "nmea", Source = primary, Priority = 20, StandbyMode = PositionStandbyMode.HotStandby },
                new PositionProviderEntry { ProviderId = "device", Source = backup, Priority = 10, StandbyMode = PositionStandbyMode.WakeOnFailover },
            ],
            options,
            timeProvider: clock);

        // Primary is subscribed (HotStandby in initial grace); WakeOnFailover backup stays dormant.
        Assert.Equal(1, primary.SubscribeCount);
        Assert.Equal(0, backup.SubscribeCount);

        // Primary emits a fix → becomes active; backup stays dormant.
        primary.EmitFix(MakeFix(50.8, -1.3, clock.GetUtcNow(), PositionFixQuality.Autonomous));
        Assert.Equal("nmea", agg.ActiveProviderId);
        Assert.False(agg.IsStale);
        Assert.Equal(0, backup.SubscribeCount);

        // Primary drops to NoFix → backup wakes immediately and takes over (even with coarse Network quality).
        primary.SetStatus(PositionConnectionStatus.NoFix);
        Assert.Equal(1, backup.SubscribeCount);
        Assert.True(agg.IsStale); // Until backup produces a fix

        backup.EmitFix(MakeFix(50.801, -1.301, clock.GetUtcNow(), PositionFixQuality.Network, accuracyMetres: 45));
        Assert.Equal("device", agg.ActiveProviderId);
        Assert.False(agg.IsStale);
        Assert.Equal(45, agg.CurrentFix!.HorizontalAccuracy!.Value.TotalMetres, 4);

        // Primary recovers: first valid fix does NOT fail back immediately due to FailbackStabilityCount = 2.
        primary.SetStatus(PositionConnectionStatus.Connected);
        primary.EmitFix(MakeFix(50.802, -1.302, clock.GetUtcNow(), PositionFixQuality.Autonomous));
        Assert.Equal("device", agg.ActiveProviderId);

        // Second consecutive valid fix fails back to primary.
        clock.Advance(TimeSpan.FromSeconds(1));
        primary.EmitFix(MakeFix(50.803, -1.303, clock.GetUtcNow(), PositionFixQuality.Autonomous));
        Assert.Equal("nmea", agg.ActiveProviderId);
        Assert.Equal(0, backup.DisposeCount); // Still within WakeReleaseCooldown

        // Keep primary fresh while advancing past WakeReleaseCooldown (15 s).
        for (var i = 0; i < 4; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(5));
            primary.EmitFix(MakeFix(50.803 + i * 0.001, -1.303, clock.GetUtcNow(), PositionFixQuality.Autonomous));
        }

        // Wait briefly for fire-and-forget async disposal of the released subscription.
        await backup.WaitForDisposeCountAsync(1);
        Assert.Equal(1, backup.DisposeCount);
        Assert.False(agg.ProviderStatuses.Single(s => s.ProviderId == "device").IsSubscribed);
    }

    [Fact]
    public async Task ProviderSubscriptionIsStartedAfterHandlersAreAttached()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero));
        var gps = new FakePositionSource("NMEA");

        await using var agg = new AggregatedPositionProvider(
            [new PositionProviderEntry { ProviderId = "gps", Source = gps, Priority = 10 }],
            timeProvider: clock);

        Assert.Equal(1, gps.SubscribeCount);
        Assert.True(gps.LatestStarted);
        Assert.True(gps.LatestHadFixHandlerAtStart);
    }

    [Fact]
    public async Task WakeOnFailover_WakesImmediatelyWhenHighestPriority()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero));
        var addin = new FakePositionSource("Signal K");

        await using var agg = new AggregatedPositionProvider(
            [new PositionProviderEntry { ProviderId = "sk", Source = addin, Priority = 10, StandbyMode = PositionStandbyMode.WakeOnFailover }],
            timeProvider: clock);

        Assert.Equal(1, addin.SubscribeCount);
    }

    [Fact]
    public async Task AllSourcesStale_FreezesLastFixAndSetsIsStale()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero));
        var primary = new FakePositionSource("NMEA");

        await using var agg = new AggregatedPositionProvider(
            [new PositionProviderEntry { ProviderId = "nmea", Source = primary, Priority = 10 }],
            new AggregatedPositionOptions { StaleAfter = TimeSpan.FromSeconds(5), SweepInterval = TimeSpan.FromSeconds(1) },
            timeProvider: clock);

        primary.EmitFix(MakeFix(50.8, -1.3, clock.GetUtcNow()));
        Assert.False(agg.IsStale);
        Assert.Equal("nmea", agg.ActiveProviderId);

        clock.Advance(TimeSpan.FromSeconds(6));
        agg.Evaluate();

        Assert.True(agg.IsStale);
        Assert.Null(agg.ActiveProviderId);
        Assert.NotNull(agg.CurrentFix); // Frozen at last known fix
        Assert.Equal(50.8, agg.CurrentFix.Latitude, 6);
    }

    [Fact]
    public async Task HeadingSupplement_FillsMissingHeadingAndRotFromCompassSource()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero));
        var gps = new FakePositionSource("USB GPS", providesPosition: true, providesHeading: false);
        var compass = new FakePositionSource("Gyro", providesPosition: false, providesHeading: true);

        await using var agg = new AggregatedPositionProvider(
            [
                new PositionProviderEntry { ProviderId = "gps", Source = gps, Priority = 20, StandbyMode = PositionStandbyMode.HotStandby },
                new PositionProviderEntry { ProviderId = "gyro", Source = compass, Priority = 10, StandbyMode = PositionStandbyMode.HotStandby },
            ],
            new AggregatedPositionOptions { HeadingSupplementMaxAge = TimeSpan.FromSeconds(3) },
            timeProvider: clock);

        compass.EmitHeading(new HeadingReading
        {
            Timestamp = clock.GetUtcNow(),
            ReceivedAt = clock.GetUtcNow(),
            Heading = Angle.FromDegrees(142.0),
            RateOfTurnDegPerMin = -4.5,
        });

        gps.EmitFix(MakeFix(50.8, -1.3, clock.GetUtcNow()));
        Assert.Equal(142.0, agg.CurrentFix!.Heading!.Value.TotalDegrees, 4);
        Assert.Equal(-4.5, agg.CurrentFix.RateOfTurnDegPerMin!.Value, 4);

        // Once heading ages past HeadingSupplementMaxAge, it is no longer merged.
        clock.Advance(TimeSpan.FromSeconds(5));
        gps.EmitFix(MakeFix(50.801, -1.301, clock.GetUtcNow()));
        Assert.Null(agg.CurrentFix!.Heading);
        Assert.Null(agg.CurrentFix.RateOfTurnDegPerMin);
    }

    [Fact]
    public async Task GetCurrentPositionAsync_FallsThroughToHighestPriorityCapableProvider()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero));
        var compassOnly = new FakePositionSource("Gyro", providesPosition: false, providesHeading: true);
        var unreachable = new FakePositionSource("Broken", oneShotResult: null);
        var backup = new FakePositionSource("Backup", oneShotResult: MakeFix(51.1, -1.4, clock.GetUtcNow()));

        await using var agg = new AggregatedPositionProvider(
            [
                new PositionProviderEntry { ProviderId = "gyro", Source = compassOnly, Priority = 30 },
                new PositionProviderEntry { ProviderId = "broken", Source = unreachable, Priority = 20 },
                new PositionProviderEntry { ProviderId = "backup", Source = backup, Priority = 10 },
            ],
            timeProvider: clock,
            deferStart: true);

        var fix = await agg.GetCurrentPositionAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(fix);
        Assert.Equal("backup", fix.ProviderId);
        Assert.Equal(51.1, fix.Latitude, 5);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_removed_provider_takes_the_last_fix_along_only_when_asked(bool forget)
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero));
        var gps = new FakePositionSource("GPS");
        var recording = new FakePositionSource("Recording");
        await using var agg = new AggregatedPositionProvider(
            [
                new PositionProviderEntry { ProviderId = "gps", Source = gps, Priority = 10, StandbyMode = PositionStandbyMode.HotStandby },
                new PositionProviderEntry { ProviderId = "recording", Source = recording, StandbyMode = PositionStandbyMode.HotStandby },
            ],
            timeProvider: clock);
        recording.EmitFix(MakeFix(51, -1, clock.GetUtcNow()));
        Assert.Equal("recording", agg.CurrentFix?.ProviderId);

        // It isn't the one that's removed.
        Assert.True(await agg.RemoveProviderAsync("gps", forget));
        Assert.Equal("recording", agg.CurrentFix?.ProviderId);

        Assert.True(await agg.RemoveProviderAsync("recording", forget));
        Assert.Equal(forget, agg.CurrentFix is null);
        Assert.True(agg.IsStale);
    }

    private static PositionFix MakeFix(
        double lat,
        double lon,
        DateTimeOffset now,
        PositionFixQuality quality = PositionFixQuality.Autonomous,
        double? accuracyMetres = null) =>
        new()
        {
            Latitude = lat,
            Longitude = lon,
            Timestamp = now,
            ReceivedAt = now,
            Quality = quality,
            HorizontalAccuracy = accuracyMetres is { } m ? Length.FromMetres(m) : null,
        };

    private sealed class FakePositionSource : IPositionSource
    {
        private readonly PositionFix? _oneShotResult;
        private readonly bool _hasOneShotOverride;
        private FakeSubscription? _latest;
        private int _subscribeCount;
        private int _disposeCount;
        private readonly SemaphoreSlim _disposedSignal = new(0);

        public FakePositionSource(
            string displayName,
            bool providesPosition = true,
            bool providesHeading = false)
        {
            Metadata = new PositionSourceMetadata
            {
                DisplayName = displayName,
                Kind = DynamicSourceKind.Live,
                ProvidesPosition = providesPosition,
                ProvidesHeading = providesHeading,
            };
        }

        public FakePositionSource(string displayName, PositionFix? oneShotResult)
            : this(displayName)
        {
            _oneShotResult = oneShotResult;
            _hasOneShotOverride = true;
        }

        public PositionSourceMetadata Metadata { get; init; }
        public int SubscribeCount => Volatile.Read(ref _subscribeCount);
        public int DisposeCount => Volatile.Read(ref _disposeCount);

        public IPositionSubscription Subscribe(PositionSubscriptionRequest request)
        {
            Interlocked.Increment(ref _subscribeCount);
            _latest = new FakeSubscription(this);
            return _latest;
        }

        public Task<PositionFix?> GetCurrentPositionAsync(
            PositionSubscriptionRequest? request = null,
            CancellationToken cancellationToken = default) =>
            _hasOneShotOverride
                ? Task.FromResult(_oneShotResult)
                : Task.FromResult<PositionFix?>(null);

        public bool LatestStarted => _latest?.Started ?? false;
        public bool LatestHadFixHandlerAtStart => _latest?.HadFixHandlerAtStart ?? false;

        public void EmitFix(PositionFix fix) => _latest?.EmitFix(fix);
        public void EmitHeading(HeadingReading heading) => _latest?.EmitHeading(heading);
        public void SetStatus(PositionConnectionStatus status) => _latest?.SetStatus(status);

        public async Task WaitForDisposeCountAsync(int expected)
        {
            while (Volatile.Read(ref _disposeCount) < expected)
            {
                await _disposedSignal.WaitAsync(TimeSpan.FromSeconds(5));
            }
        }

        internal void OnSubDisposed()
        {
            Interlocked.Increment(ref _disposeCount);
            _disposedSignal.Release();
        }

        private sealed class FakeSubscription(FakePositionSource owner) : IPositionSubscription
        {
            public PositionConnectionStatus ConnectionStatus { get; private set; } = PositionConnectionStatus.Connecting;
            public event EventHandler? ConnectionStatusChanged;
            public event EventHandler<PositionFix>? FixReceived;
            public event EventHandler<HeadingReading>? HeadingReceived;

            /// <summary>Whether <see cref="Start"/> has been called.</summary>
            public bool Started { get; private set; }

            /// <summary>Whether a fix handler was attached when <see cref="Start"/> was called.</summary>
            public bool HadFixHandlerAtStart { get; private set; }

            public void Start()
            {
                Started = true;
                HadFixHandlerAtStart = FixReceived is not null;
            }

            public void EmitFix(PositionFix fix)
            {
                SetStatus(PositionConnectionStatus.Connected);
                FixReceived?.Invoke(this, fix);
            }

            public void EmitHeading(HeadingReading heading) => HeadingReceived?.Invoke(this, heading);

            public void SetStatus(PositionConnectionStatus status)
            {
                ConnectionStatus = status;
                ConnectionStatusChanged?.Invoke(this, EventArgs.Empty);
            }

            public ValueTask DisposeAsync()
            {
                owner.OnSubDisposed();
                return ValueTask.CompletedTask;
            }
        }
    }
}
