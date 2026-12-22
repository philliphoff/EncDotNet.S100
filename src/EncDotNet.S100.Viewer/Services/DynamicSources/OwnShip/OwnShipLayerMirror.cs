using EncDotNet.S100.Renderers.Mapsui.DynamicSources;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

/// <summary>
/// Makes Settings › Vessels › "Show simulated own-ship position" the one
/// gate for own ship (own-ship UX design P1). The Layer Stack's
/// <c>ownship</c> row mirrors the switch: turning the switch on or off shows
/// or hides the row, and toggling the row flips the switch.
/// </summary>
/// <remarks>
/// When the own-ship source is first registered the switch wins, so a row
/// state an older version saved can't turn own ship off.
/// </remarks>
internal sealed class OwnShipLayerMirror : IDisposable
{
    private readonly ViewerSettingsService _settings;
    private readonly IS100DynamicSourceRegistry _registry;
    private bool _registered;

    /// <summary>Starts mirroring.</summary>
    /// <param name="settings">Holds the switch.</param>
    /// <param name="registry">Holds the Layer Stack row.</param>
    public OwnShipLayerMirror(ViewerSettingsService settings, IS100DynamicSourceRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(registry);
        _settings = settings;
        _registry = registry;
        _settings.OwnShipOverlayEnabledChanged += OnSwitchChanged;
        _registry.SourcesChanged += OnRegistryChanged;
        OnRegistryChanged();
    }

    private void OnSwitchChanged(bool enabled)
    {
        if (IsRegistered() && _registry.GetVisible(OwnShipSource.FeatureId) != enabled)
            _registry.SetVisible(OwnShipSource.FeatureId, enabled);
    }

    private void OnRegistryChanged()
    {
        if (!IsRegistered())
        {
            _registered = false;
            return;
        }

        var visible = _registry.GetVisible(OwnShipSource.FeatureId);
        if (!_registered)
        {
            _registered = true;
            if (visible != _settings.OwnShipOverlayEnabled)
                _registry.SetVisible(OwnShipSource.FeatureId, _settings.OwnShipOverlayEnabled);
            return;
        }

        if (visible != _settings.OwnShipOverlayEnabled)
            _settings.OwnShipOverlayEnabled = visible;
    }

    private bool IsRegistered()
    {
        foreach (var info in _registry.Sources)
        {
            if (string.Equals(info.Id, OwnShipSource.FeatureId, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _settings.OwnShipOverlayEnabledChanged -= OnSwitchChanged;
        _registry.SourcesChanged -= OnRegistryChanged;
    }
}
