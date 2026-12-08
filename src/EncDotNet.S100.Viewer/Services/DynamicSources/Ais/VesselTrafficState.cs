namespace EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

/// <summary>
/// The current <see cref="VesselTrafficSettings"/>: the Vessel display flyout,
/// Settings › Vessels, the alerts and the map read and change them here, so
/// they always agree.
/// </summary>
internal sealed class VesselTrafficState
{
    private readonly ViewerSettings _settings;
    private volatile VesselTrafficSettings _current;

    /// <summary>Creates the state from the saved settings.</summary>
    /// <param name="settings">SoundCharts' settings.</param>
    public VesselTrafficState(ViewerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
        _current = settings.VesselTraffic ?? new VesselTrafficSettings();
    }

    /// <summary>The settings now. Don't change the instance: pass a copy to <see cref="Update"/>.</summary>
    public VesselTrafficSettings Current => _current;

    /// <summary>Raised after <see cref="Current"/> changes, on the thread that changed it.</summary>
    public event EventHandler? Changed;

    /// <summary>Changes the settings and saves them. Call it on the UI thread.</summary>
    /// <param name="change">Returns the changed copy, e.g. <c>s => s with { IncludeStationary = true }</c>.</param>
    public void Update(Func<VesselTrafficSettings, VesselTrafficSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var next = change(_current);
        if (next == _current)
            return;
        _current = next;
        _settings.VesselTraffic = next;
        try
        {
            _settings.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The change still applies to this session.
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }
}
