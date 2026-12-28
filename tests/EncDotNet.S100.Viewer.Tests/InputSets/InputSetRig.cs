using System.Runtime.CompilerServices;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.DynamicSources.Position;
using EncDotNet.S100.DynamicSources.Sonar;
using EncDotNet.S100.DynamicSources.Sonar.Transport;
using EncDotNet.S100.Nmea;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Services.DynamicSources.Position;
using EncDotNet.S100.Viewer.Services.InputSets;
using EncDotNet.S100.Viewer.Tests.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Tests.Sonar;
using Microsoft.Extensions.Logging.Abstractions;

namespace EncDotNet.S100.Viewer.Tests.InputSets;

/// <summary>
/// The user's inputs of every kind, with AIS targets on the map and the sonar
/// on: AIS receiver "vhf", position receiver "gps" and sonar "bow" are on,
/// "spare" of each kind is off.
/// </summary>
internal sealed class InputSetRig : IAsyncDisposable
{
    private readonly NmeaLineHub _hub = new();
    private readonly AddinHostManager _addins;
    private readonly SteerableOwnShipPositionProvider _helm = SteerableOwnShipPositionProvider.CreateManual(
        new OwnShipPosition(10, 20, Angle.Zero, Speed.FromMetresPerSecond(0), DateTimeOffset.UtcNow));

    public InputSetRig(IInputSetHost? last = null)
    {
        Ais.SetInputs(AisInputsTestContext.Receiver("vhf", on: true), AisInputsTestContext.Receiver("spare"));
        Ais.Settings.PositionInputs =
        [
            new PositionInputSettings { Id = "gps", Kind = PositionInputKind.NmeaReceiver, Address = AisInputsTestContext.Receiver("gps").Address, IsOn = true },
            new PositionInputSettings { Id = "spare", Kind = PositionInputKind.NmeaReceiver, Address = AisInputsTestContext.Receiver("gps").Address, IsOn = false },
        ];
        _addins = new AddinHostManager(
            () => [Ais.Paths.AddinsDirectory],
            new JsonAddinTrustStore(Ais.Paths.AddinTrustFilePath),
            UnverifiedAddinVerifier.Instance,
            OutOfProcAddinOptions.Default);
        Position = new PositionInputService(
            Ais.Settings, new PositionProviderRegistry(), Fixes, _hub, _addins, addinsDirectory: Ais.Paths.AddinsDirectory);
        OwnShip = new OwnShipPositionCoordinator(_helm, Fixes, Ais.Settings, () => true, _ => { });
        Sonar = new SonarRig(c => c.WithInput(SonarRig.Sonar("bow")).WithInput(SonarRig.Sonar("spare") with { IsOn = false }))
        {
            OpenSource = input => UserSonars[input.Id] = new FakeSonar(input.Id, DynamicSourceKind.Live),
        };
        Sonar.State.Update(static c => c with { IsOn = true });
        IInputSetHost[] hosts = [Ais.Service, Position, Sonar.Service];
        Sets = new InputSetService(last is null ? hosts : [.. hosts, last], NullLogger<InputSetService>.Instance);
        Monitor = new AisInputMonitor(Ais.Service);
    }

    public AisInputsTestContext Ais { get; } = new();

    public AggregatedPositionProvider Fixes { get; } = new(deferStart: true);

    public PositionInputService Position { get; }

    public OwnShipPositionCoordinator OwnShip { get; }

    public SonarRig Sonar { get; }

    public Dictionary<string, FakeSonar> UserSonars { get; } = [];

    public InputSetService Sets { get; }

    public AisInputMonitor Monitor { get; }

    public AggregatedAisFeatureSource Layer { get; private set; } = null!;

    /// <summary>Which sources are connected, over all kinds.</summary>
    public string[] Connected =>
    [
        .. Layer.ProviderStatuses.Select(static s => "ais " + s.ProviderId).Order(StringComparer.Ordinal),
        .. Fixes.ProviderStatuses.Select(static s => "position " + s.ProviderId).Order(StringComparer.Ordinal),
        .. Sonar.State.InUse.InputsOn.Select(static i => "sonar " + i.Id).Order(StringComparer.Ordinal),
    ];

    public static async Task<InputSetRig> StartAsync(IInputSetHost? last = null)
    {
        var rig = new InputSetRig(last);
        rig.Layer = rig.Ais.LoadLayer();
        rig.Ais.Start();
        rig.Position.Start();
        rig.OwnShip.UsePositionInput();
        rig.Sonar.ReportPosition();
        rig.Sonar.Run(1);
        await rig.IdleAsync();
        return rig;
    }

    public async Task IdleAsync()
    {
        await Ais.Service.WhenIdleAsync();
        await Position.WhenIdleAsync();
    }

    public async ValueTask DisposeAsync()
    {
        Monitor.Dispose();
        Sonar.Dispose();
        OwnShip.Dispose();
        await Position.DisposeAsync();
        await Fixes.DisposeAsync();
        await _addins.DisposeAsync();
        _hub.Dispose();
        _helm.Dispose();
        await Ais.DisposeAsync();
    }
}

/// <summary>AIS that a test sends.</summary>
internal sealed class FakeAis(DynamicSourceKind kind) : IAisMessageSource
{
    private Subscription? _latest;

    public AisSourceMetadata Metadata { get; } = new() { DisplayName = "Fake", Kind = kind };

    public bool IsConnected => _latest is not null;

    public void Report(uint mmsi, DateTimeOffset at) => _latest?.Report(new AisPositionReport { Mmsi = mmsi, Timestamp = at, Latitude = 47, Longitude = -122 });

    public IAisSubscription Subscribe(AisSubscriptionRequest request) => _latest = new Subscription(this, request);

    private sealed class Subscription(FakeAis owner, AisSubscriptionRequest request) : IAisSubscription
    {
        public AisSubscriptionRequest ActiveRequest => request;

        public AisConnectionStatus ConnectionStatus => AisConnectionStatus.Connected;

        public event EventHandler? ConnectionStatusChanged { add { } remove { } }

        public event EventHandler<AisPositionReport>? PositionReportReceived;

        public event EventHandler<AisStaticVoyageData>? StaticVoyageDataReceived { add { } remove { } }

        public event EventHandler<AisTargetLost>? TargetLost { add { } remove { } }

        public void Report(AisPositionReport report) => PositionReportReceived?.Invoke(this, report);

        public void Start()
        {
        }

        public bool TryUpdateAreas(IReadOnlyList<BoundingBox>? areas) => true;

        public bool TryUpdateMmsis(IReadOnlyCollection<uint>? mmsis) => true;

        public ValueTask DisposeAsync()
        {
            owner._latest = null;
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>A position that a test sends.</summary>
internal sealed class FakePosition(DynamicSourceKind kind) : IPositionSource
{
    private Subscription? _latest;

    public PositionSourceMetadata Metadata { get; } = new() { DisplayName = "Fake", Kind = kind, ProvidesPosition = true };

    public bool IsConnected => _latest is not null;

    public void Report(double latitude, double longitude) => _latest?.Report(new PositionFix
    {
        Latitude = latitude,
        Longitude = longitude,
        Timestamp = DateTimeOffset.UtcNow,
        ReceivedAt = DateTimeOffset.UtcNow,
        Quality = PositionFixQuality.Autonomous,
    });

    public IPositionSubscription Subscribe(PositionSubscriptionRequest request) => _latest = new Subscription(this);

    private sealed class Subscription(FakePosition owner) : IPositionSubscription
    {
        public PositionConnectionStatus ConnectionStatus => PositionConnectionStatus.Connected;

        public event EventHandler<PositionFix>? FixReceived;

        public event EventHandler<HeadingReading>? HeadingReceived { add { } remove { } }

        public event EventHandler? ConnectionStatusChanged { add { } remove { } }

        public void Report(PositionFix fix) => FixReceived?.Invoke(this, fix);

        public void Start()
        {
        }

        public ValueTask DisposeAsync()
        {
            owner._latest = null;
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>A sonar that sends nothing until it's stopped.</summary>
internal sealed class FakeSonar(string id, DynamicSourceKind kind) : ISonarSource
{
    private int _readers;

    public SonarSourceMetadata Metadata { get; } = new() { Id = id, DisplayName = id, Kind = kind };

    public bool IsConnected => Volatile.Read(ref _readers) > 0;

    /// <summary>
    /// Waits until it's read. The app starts reading a sonar in the background
    /// and nothing completes when it has, unlike when it stops.
    /// </summary>
    public async Task WaitUntilConnectedAsync()
    {
        for (var i = 0; i < 1000 && !IsConnected; i++)
            await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.True(IsConnected, $"The sonar '{Metadata.Id}' isn't read.");
    }

    public ISonarSubscription Subscribe() => new Subscription(this);

    private sealed class Subscription(FakeSonar owner) : ISonarSubscription
    {
        public SonarSourceStatus Status { get; } = new(SonarConnectionState.Connected);

        public event EventHandler? StatusChanged { add { } remove { } }

        public async IAsyncEnumerable<DecodedSonarPing> ReadPingsAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref owner._readers);
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            finally
            {
                Interlocked.Decrement(ref owner._readers);
            }

            yield break;
        }
    }
}
