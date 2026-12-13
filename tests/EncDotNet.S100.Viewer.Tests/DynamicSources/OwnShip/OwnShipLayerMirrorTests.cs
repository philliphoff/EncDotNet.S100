using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Renderers.Mapsui.DynamicSources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using Mapsui;

namespace EncDotNet.S100.Viewer.Tests.DynamicSources.OwnShip;

/// <summary>The Settings switch is the one own-ship gate; the Layer Stack row mirrors it (own-ship UX design P1).</summary>
public sealed class OwnShipLayerMirrorTests
{
    private sealed class FakeRegistry : IS100DynamicSourceRegistry
    {
        private readonly Dictionary<string, bool> _visible = new();
        private readonly List<DynamicSourceRegistrationInfo> _sources = [];

        public void Add(string id, bool visible)
        {
            _visible[id] = visible;
            _sources.Add(new DynamicSourceRegistrationInfo(id, id, null));
            SourcesChanged?.Invoke();
        }

        public IDisposable Register(IDynamicFeatureSource source) => throw new NotSupportedException();
        public IReadOnlyList<DynamicSourceRegistrationInfo> Sources => _sources;
        public bool GetVisible(string sourceId) => !_visible.TryGetValue(sourceId, out var v) || v;
        public IReadOnlyList<IDynamicFeatureSource> GetVisibleSourceInstances() => [];
        public IReadOnlyList<DynamicSourceHit> HitTest(MPoint mapPoint, double resolution) => [];

        public void SetVisible(string sourceId, bool visible)
        {
            if (_visible.TryGetValue(sourceId, out var was) && was == visible)
                return;
            _visible[sourceId] = visible;
            SourcesChanged?.Invoke();
        }

        public event Action? SourcesChanged;
    }

    private static ViewerSettingsService Settings(bool enabled)
        => new(new ViewerSettings { IsReadOnly = true, OwnShipOverlayEnabled = enabled });

    [Fact]
    public void WhenRegistered_TheSwitchWins()
    {
        var settings = Settings(enabled: true);
        var registry = new FakeRegistry();
        using var mirror = new OwnShipLayerMirror(settings, registry);

        registry.Add(OwnShipSource.FeatureId, visible: false);

        Assert.True(registry.GetVisible(OwnShipSource.FeatureId));
        Assert.True(settings.OwnShipOverlayEnabled);
    }

    [Fact]
    public void TurningTheSwitch_ShowsAndHidesTheRow()
    {
        var settings = Settings(enabled: false);
        var registry = new FakeRegistry();
        registry.Add(OwnShipSource.FeatureId, visible: false);
        using var mirror = new OwnShipLayerMirror(settings, registry);

        settings.OwnShipOverlayEnabled = true;
        Assert.True(registry.GetVisible(OwnShipSource.FeatureId));

        settings.OwnShipOverlayEnabled = false;
        Assert.False(registry.GetVisible(OwnShipSource.FeatureId));
    }

    [Fact]
    public void TogglingTheRow_FlipsTheSwitch()
    {
        var settings = Settings(enabled: true);
        var registry = new FakeRegistry();
        registry.Add(OwnShipSource.FeatureId, visible: true);
        using var mirror = new OwnShipLayerMirror(settings, registry);

        registry.SetVisible(OwnShipSource.FeatureId, false);
        Assert.False(settings.OwnShipOverlayEnabled);

        registry.SetVisible(OwnShipSource.FeatureId, true);
        Assert.True(settings.OwnShipOverlayEnabled);
    }

    [Fact]
    public void OtherRows_LeaveTheSwitchAlone()
    {
        var settings = Settings(enabled: true);
        var registry = new FakeRegistry();
        registry.Add(OwnShipSource.FeatureId, visible: true);
        registry.Add("tides", visible: true);
        using var mirror = new OwnShipLayerMirror(settings, registry);

        registry.SetVisible("tides", false);

        Assert.True(settings.OwnShipOverlayEnabled);
    }
}
