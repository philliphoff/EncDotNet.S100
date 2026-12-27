using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.DynamicSources.Position;
using EncDotNet.S100.Timing;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Services.Liveness;
using EncDotNet.S100.Viewer.Services.Sonar;
using EncDotNet.S100.Viewer.Tests.DynamicSources;
using EncDotNet.S100.Viewer.Tests.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.ViewModels;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>A <see cref="LiveStatusService"/> over a clock and sources a test sets. Live at first: real time, own ship off and no AIS.</summary>
internal sealed class TestLiveStatus
{
    public static readonly DateTimeOffset Start = new(2026, 12, 27, 8, 0, 0, TimeSpan.Zero);

    public TestLiveStatus()
    {
        Clock = new AdjustableTimeProvider(Real);
        Sonar = new SonarState(new ViewerSettings { IsReadOnly = true });
        Settings = new ViewerSettingsService(new ViewerSettings { IsReadOnly = true, OwnShipOverlayEnabled = false });
        Service = new LiveStatusService(Clock, Ais, OwnShip, OwnShipSource, VesselLink, Settings, Sonar);
        ViewModel = new NotLiveIndicatorViewModel(Service, new Utc(), static action => action());
    }

    public FakeTimeProvider Real { get; } = new(Start);
    public AdjustableTimeProvider Clock { get; }
    public FakeAis Ais { get; } = new();
    public StubOwnShipPositionProvider OwnShip { get; } = new();
    public FakeSource OwnShipSource { get; } = new();
    public FakeVesselLink VesselLink { get; } = new();
    public ViewerSettingsService Settings { get; }
    public SonarState Sonar { get; }
    public LiveStatusService Service { get; }
    public NotLiveIndicatorViewModel ViewModel { get; }

    /// <summary>The label of a viewer in which everything is live.</summary>
    public static NotLiveIndicatorViewModel Live() => new TestLiveStatus().ViewModel;

    /// <summary>Turns own ship on at a position of the given kind.</summary>
    public void ShowOwnShip(DynamicSourceKind kind)
    {
        OwnShip.Kind = kind;
        OwnShip.Push(new OwnShipPosition(47.6, -122.4, null, null, Start));
        Settings.OwnShipOverlayEnabled = true;
    }

    internal sealed class FakeAis : IAisInputMonitor
    {
        public IReadOnlyList<AisProviderStatus> Inputs { get; private set; } = [];
        public int ReceivingCount => 0;
        public AisProviderStatus? Failing => null;
        public event EventHandler? Changed;

        public void Set(params (string Name, DynamicSourceKind Kind)[] inputs)
        {
            Inputs = [.. inputs.Select(i => VesselsPanelFixture.Input(i.Name, i.Name) with { Kind = i.Kind })];
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public void Tick() => Changed?.Invoke(this, EventArgs.Empty);
    }

    internal sealed class FakeSource : IOwnShipSourceController
    {
        public bool IsPositionInput { get; set; }
        public bool IsLiveFixStale => false;
        public bool HasConfiguredProviders => true;
        public PositionConnectionState ConnectionState => PositionConnectionState.Connected;
        public string? ActiveProviderId => ActiveProviderName;
        public string? ActiveProviderName { get; set; }
        public DynamicSourceKind? LiveFixKind => null;
        public PositionFix? LastLiveFix => null;
        public string? LastLiveFixProviderName => null;
        public DateTimeOffset? LastLiveFixReceivedAt => null;
        public event EventHandler? SourceChanged { add { } remove { } }
        public void UseSimulated() => IsPositionInput = false;
        public void UsePositionInput(bool persist = true) => IsPositionInput = true;
        public bool RestoreFromSettings() => false;
        public void OnOverlayEnabledChanged(bool enabled) { }
        public Task<PositionFix?> GetCurrentPositionAsync(CancellationToken cancellationToken = default) => Task.FromResult<PositionFix?>(null);
    }

    private sealed class Utc : ITimeFormatProvider
    {
        public TimeFormat Current => TimeFormat.Utc;
        public event Action<TimeFormat>? TimeFormatChanged { add { } remove { } }
    }
}
