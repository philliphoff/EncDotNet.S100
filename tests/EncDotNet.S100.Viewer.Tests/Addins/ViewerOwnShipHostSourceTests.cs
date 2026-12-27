using EncDotNet.S100.Addins.Host.HostServices;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Position;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.Addins;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Tests.DynamicSources.OwnShip;

namespace EncDotNet.S100.Viewer.Tests.Addins;

/// <summary>What SoundCharts shares with add-ins as <c>host.ownship.v1</c> (#2176).</summary>
public sealed class ViewerOwnShipHostSourceTests
{
    private readonly StubOwnShipPositionProvider _position = new();
    private readonly FakeController _controller = new();
    private readonly FakeGeometry _geometry = new();
    private readonly ViewerSettingsService _settings = new(new ViewerSettings { OwnShipOverlayEnabled = true });

    [Fact]
    public void A_simulated_fix_and_the_vessel_are_shared()
    {
        var source = Create();
        _position.Kind = DynamicSourceKind.Simulated;
        _position.Push(new OwnShipPosition(47.6, -122.4, Angle.FromDegrees(90), Speed.FromKnots(6), DateTimeOffset.UnixEpoch));

        var ownShip = source.Read();

        var fix = Assert.IsType<HostOwnShipFix>(ownShip.Fix);
        Assert.Equal(47.6, fix.Latitude);
        Assert.Equal(90, fix.CourseOverGround?.TotalDegrees);
        Assert.Equal(DynamicSourceKind.Simulated, fix.Kind);
        Assert.Null(fix.SourceId);
        Assert.Equal(50, ownShip.Vessel?.Length?.TotalMetres);
        Assert.Equal(25, ownShip.Vessel?.BowOffset?.TotalMetres);
    }

    [Fact]
    public void A_fix_from_a_position_input_names_it_and_an_addins_names_the_addin()
    {
        var source = Create();
        _controller.IsPositionInput = true;
        _controller.IsLiveFixStale = true;
        _position.Push(new OwnShipPosition(1, 2, null, null, DateTimeOffset.UnixEpoch, ProviderId: "nmea-1", ProviderName: "Bridge GPS"));

        var fromReceiver = Assert.IsType<HostOwnShipFix>(source.Read().Fix);
        Assert.Equal(DynamicSourceKind.Live, fromReceiver.Kind);
        Assert.True(fromReceiver.IsStale);
        Assert.Equal(("nmea-1", "Bridge GPS"), (fromReceiver.SourceId, fromReceiver.SourceName));
        Assert.Null(fromReceiver.SourceAddinId);

        _position.Push(new OwnShipPosition(1, 2, null, null, DateTimeOffset.UnixEpoch, ProviderId: "acme.gps"));
        Assert.Equal("acme.gps", source.Read().Fix?.SourceAddinId);
    }

    [Theory]
    [InlineData(DynamicSourceKind.Simulated)]
    [InlineData(DynamicSourceKind.Replayed)]
    public void A_position_input_that_is_not_live_says_so(DynamicSourceKind kind)
    {
        var source = Create();
        _controller.IsPositionInput = true;
        _position.Kind = kind;
        _position.Push(new OwnShipPosition(1, 2, null, null, DateTimeOffset.UnixEpoch, ProviderId: "nmea-1"));

        Assert.Equal(kind, source.Read().Fix?.Kind);
    }

    [Fact]
    public void Own_ship_that_is_off_shares_no_fix()
    {
        var source = Create();
        _position.Push(new OwnShipPosition(1, 2, null, null, DateTimeOffset.UnixEpoch));

        _settings.OwnShipOverlayEnabled = false;

        Assert.Null(source.Read().Fix);
        Assert.NotNull(source.Read().Vessel);
    }

    [Fact]
    public void Changed_follows_fixes_dimensions_and_switching_own_ship_off()
    {
        var source = Create();
        var raised = 0;
        source.Changed += (_, _) => raised++;

        _position.Push(new OwnShipPosition(1, 2, null, null, DateTimeOffset.UnixEpoch));
        _geometry.Raise();
        _settings.OwnShipOverlayEnabled = false;

        Assert.Equal(3, raised);
    }

    private ViewerOwnShipHostSource Create() =>
        new(_position, _controller, _geometry, _settings, id => id == "acme.gps");

    private sealed class FakeGeometry : IOwnShipVesselGeometryProvider
    {
        public DynamicVesselGeometry? Current { get; } = new()
        {
            LengthMetres = 50,
            BeamMetres = 10,
            BowOffsetMetres = 25,
            PortOffsetMetres = 5,
        };

        public event EventHandler? Changed;

        public void Raise() => Changed?.Invoke(this, EventArgs.Empty);
    }

    private sealed class FakeController : IOwnShipSourceController
    {
        public bool IsPositionInput { get; set; }
        public bool IsLiveFixStale { get; set; }
        public bool HasConfiguredProviders => true;
        public PositionConnectionState ConnectionState => default;
        public string? ActiveProviderId => null;
        public string? ActiveProviderName => null;

        public DynamicSourceKind? LiveFixKind { get; set; }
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
}
