using EncDotNet.S100.Viewer.Services;

namespace EncDotNet.S100.Viewer.ViewModels.Activities;

/// <summary>
/// <see cref="ITabVisibilitySource"/> that shows the Own Ship tab only while
/// the own-ship overlay is enabled.
/// </summary>
internal sealed class OwnShipVisibilitySource : ITabVisibilitySource, IDisposable
{
    private readonly ViewerSettingsService _settings;

    public OwnShipVisibilitySource(ViewerSettingsService settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
        _settings.OwnShipOverlayEnabledChanged += OnChanged;
    }

    /// <inheritdoc />
    public bool IsVisible => _settings.OwnShipOverlayEnabled;

    /// <inheritdoc />
    public event Action<bool>? VisibilityChanged;

    private void OnChanged(bool enabled) => VisibilityChanged?.Invoke(enabled);

    public void Dispose() => _settings.OwnShipOverlayEnabledChanged -= OnChanged;
}
