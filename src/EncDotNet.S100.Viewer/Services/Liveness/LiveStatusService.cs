using EncDotNet.S100.Timing;
using EncDotNet.S100.Viewer.Services.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Services.Sonar;

namespace EncDotNet.S100.Viewer.Services.Liveness;

/// <summary>
/// Works out whether the situation shown is happening now, from the
/// operational clock and the kinds of the sources in use (#2236).
/// </summary>
/// <remarks>
/// Nothing sets this state: a feature that moves the clock or adds a simulated
/// input is reported without knowing about it. The Timeline's view time doesn't
/// count, since it's the time the user chose to look at.
/// </remarks>
internal sealed class LiveStatusService : IDisposable
{
    private readonly AdjustableTimeProvider _clock;
    private readonly IAisInputMonitor _ais;
    private readonly IOwnShipPositionProvider _ownShip;
    private readonly IOwnShipSourceController _ownShipSource;
    private readonly IOwnShipVesselLink _vesselLink;
    private readonly ViewerSettingsService _settings;
    private readonly SonarState _sonar;
    private readonly Lock _gate = new();
    private IReadOnlyList<LiveSource> _reported;

    /// <summary>Creates the service.</summary>
    /// <param name="clock">Operational time.</param>
    /// <param name="ais">The AIS inputs in use.</param>
    /// <param name="ownShip">Own ship's position.</param>
    /// <param name="ownShipSource">Which position input own ship follows.</param>
    /// <param name="vesselLink">The AIS vessel own ship shadows.</param>
    /// <param name="settings">Whether own ship is on.</param>
    /// <param name="sonar">The sonar's set-up.</param>
    public LiveStatusService(
        AdjustableTimeProvider clock,
        IAisInputMonitor ais,
        IOwnShipPositionProvider ownShip,
        IOwnShipSourceController ownShipSource,
        IOwnShipVesselLink vesselLink,
        ViewerSettingsService settings,
        SonarState sonar)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(ais);
        ArgumentNullException.ThrowIfNull(ownShip);
        ArgumentNullException.ThrowIfNull(ownShipSource);
        ArgumentNullException.ThrowIfNull(vesselLink);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(sonar);
        _clock = clock;
        _ais = ais;
        _ownShip = ownShip;
        _ownShipSource = ownShipSource;
        _vesselLink = vesselLink;
        _settings = settings;
        _sonar = sonar;

        _clock.Changed += OnClockChanged;
        _ais.Changed += OnSourcesChanged;
        _ownShip.Updated += OnOwnShipUpdated;
        _ownShipSource.SourceChanged += OnSourcesChanged;
        _vesselLink.Changed += OnSourcesChanged;
        _settings.OwnShipOverlayEnabledChanged += OnOwnShipSwitched;
        _sonar.InUseChanged += OnSourcesChanged;
        _reported = ReadSources();
    }

    /// <summary>The state now. Safe to read from any thread.</summary>
    public LiveStatus Current => new(
        new LiveClock(_clock.GetUtcNow(), _clock.IsPaused, _clock.Rate, _clock.Offset, _clock.IsRealTime),
        ReadSources());

    /// <summary>
    /// Raised, on any thread, after the clock was adjusted or the sources in
    /// use or their kinds changed. Time passing doesn't raise it.
    /// </summary>
    public event EventHandler? Changed;

    /// <inheritdoc />
    public void Dispose()
    {
        _clock.Changed -= OnClockChanged;
        _ais.Changed -= OnSourcesChanged;
        _ownShip.Updated -= OnOwnShipUpdated;
        _ownShipSource.SourceChanged -= OnSourcesChanged;
        _vesselLink.Changed -= OnSourcesChanged;
        _settings.OwnShipOverlayEnabledChanged -= OnOwnShipSwitched;
        _sonar.InUseChanged -= OnSourcesChanged;
    }

    private List<LiveSource> ReadSources()
    {
        var sources = new List<LiveSource>();
        foreach (var input in _ais.Inputs)
            sources.Add(new LiveSource(LiveSourceRole.Ais, input.DisplayName, input.Kind));

        // The sonar only runs with own ship on.
        if (!_settings.OwnShipOverlayEnabled)
            return sources;

        // Own ship that shadows a vessel is where AIS says it is, so the AIS
        // inputs above already answer for it.
        if (_ownShip.Current is not null && _vesselLink.Status is not { IsShadowing: true, IsWaiting: false })
        {
            var name = _ownShipSource.IsPositionInput
                ? _ownShipSource.ActiveProviderName ?? _ownShipSource.LastLiveFixProviderName
                : null;
            sources.Add(new LiveSource(LiveSourceRole.OwnShip, name, _ownShip.Kind));
        }

        if (_sonar.InUse is { IsOn: true } sonar)
        {
            foreach (var input in sonar.InputsOn)
                sources.Add(new LiveSource(LiveSourceRole.Sonar, input.DisplayName, input.SourceKind));
        }

        return sources;
    }

    private void OnClockChanged(object? sender, EventArgs e) => Changed?.Invoke(this, EventArgs.Empty);

    private void OnSourcesChanged(object? sender, EventArgs e) => CheckSources();

    private void OnOwnShipUpdated(object? sender, OwnShipPosition e) => CheckSources();

    private void OnOwnShipSwitched(bool isOn) => CheckSources();

    // Fixes and AIS statistics arrive all the time; only a different list matters.
    private void CheckSources()
    {
        var sources = ReadSources();
        lock (_gate)
        {
            if (sources.SequenceEqual(_reported))
                return;
            _reported = sources;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }
}
