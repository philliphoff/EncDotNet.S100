namespace EncDotNet.S100.Viewer.Services.DynamicSources;

/// <summary>
/// Application-level glue for own ship's link to an AIS vessel (own-ship UX
/// design P7): Start from this vessel, Shadow this vessel and Release. It
/// wraps <see cref="PirateModeController"/> with the side effects that
/// belong to the app rather than the controller: persisting the chosen
/// position source + MMSI to <see cref="ViewerSettings"/> and turning own
/// ship on through its one gate, the Settings switch (the Layer Stack row
/// mirrors it, see <c>OwnShipLayerMirror</c>).
/// </summary>
/// <remarks>
/// Every Release (Own ship panel, Object information, Vessels panel, map
/// context menu) and every Start from / Shadow goes through this one
/// <see cref="IOwnShipVesselLink"/>. The overlay-enable side effect is
/// injected as a delegate so it can route through
/// <c>ViewerSettingsService.OwnShipOverlayEnabled</c> (which persists and
/// raises the wired change event) rather than poking the source directly.
/// </remarks>
internal sealed class PirateModeCoordinator : IOwnShipVesselLink
{
    private readonly PirateModeController _controller;
    private readonly ViewerSettings _settings;
    private readonly Action<bool> _setOverlayEnabled;
    private readonly TimeProvider _time;
    private readonly Action? _onBeforeEngage;

    /// <summary>Creates the coordinator.</summary>
    /// <param name="controller">Takes the vessel's reports into the helm.</param>
    /// <param name="settings">Where the source is saved.</param>
    /// <param name="setOverlayEnabled">Turns own ship on or off through the Settings switch.</param>
    /// <param name="time">The clock a restored link is stamped with.</param>
    /// <param name="onBeforeEngage">Optional hook invoked before engaging an AIS vessel (e.g. to detach a live position input).</param>
    public PirateModeCoordinator(
        PirateModeController controller,
        ViewerSettings settings,
        Action<bool> setOverlayEnabled,
        TimeProvider time,
        Action? onBeforeEngage = null)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(setOverlayEnabled);
        ArgumentNullException.ThrowIfNull(time);

        _controller = controller;
        _settings = settings;
        _setOverlayEnabled = setOverlayEnabled;
        _time = time;
        _onBeforeEngage = onBeforeEngage;
        _controller.StatusChanged += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc />
    public HelmVesselStatus? Status => _controller.Status;

    /// <inheritdoc />
    public event EventHandler? Changed;

    /// <summary>
    /// Starts from or shadows <paramref name="mmsi"/>: persists the source
    /// selection, takes the vessel's report (or arms to take its first one)
    /// and turns own ship on. Taking the report first means own ship is
    /// already at the vessel when it turns on, so it isn't placed at the
    /// view centre.
    /// </summary>
    /// <param name="mmsi">The vessel.</param>
    /// <param name="mode">Start from it once, or shadow it.</param>
    /// <returns>
    /// <see cref="PirateFollowOutcome.AppliedFix"/> when the vessel is
    /// already present, or <see cref="PirateFollowOutcome.ArmedWaiting"/>
    /// when the AIS source has not yet reported it — e.g. a zoom-gated
    /// source that is not active at the current viewport.
    /// </returns>
    public PirateFollowOutcome Engage(uint mmsi, HelmVesselMode mode)
    {
        _onBeforeEngage?.Invoke();
        _settings.OwnShipPositionSource = SourceOf(mode).ToString();
        _settings.OwnShipFollowMmsi = mmsi;
        TrySave();

        var outcome = _controller.Follow(mmsi, mode);
        _setOverlayEnabled(true);
        return outcome;
    }

    /// <summary>
    /// Releases the vessel and reverts the persisted source to
    /// <see cref="OwnShipPositionSource.Simulated"/>. Own ship stays at its
    /// current position, course and speed (no teleport) and the steerable
    /// provider keeps dead-reckoning from there.
    /// </summary>
    public void Release()
    {
        _controller.Stop();
        _settings.OwnShipPositionSource = OwnShipPositionSource.Simulated.ToString();
        _settings.OwnShipFollowMmsi = null;
        TrySave();
    }

    /// <summary>
    /// Re-attaches at startup to the vessel own ship last started from or
    /// shadowed, when own ship is on and the saved source is
    /// <see cref="OwnShipPositionSource.FollowAisTarget"/> or
    /// <see cref="OwnShipPositionSource.ShadowAisTarget"/> with an MMSI.
    /// Own ship stays where it was restored, held (own-ship UX design Q2); a
    /// shadowed vessel's next report moves it onto the vessel.
    /// </summary>
    /// <returns>Whether it re-attached.</returns>
    public bool RestoreFromSettings()
    {
        if (!_settings.OwnShipOverlayEnabled)
            return false;

        HelmVesselMode mode;
        if (string.Equals(_settings.OwnShipPositionSource, OwnShipPositionSource.FollowAisTarget.ToString(), StringComparison.Ordinal))
            mode = HelmVesselMode.StartFrom;
        else if (string.Equals(_settings.OwnShipPositionSource, OwnShipPositionSource.ShadowAisTarget.ToString(), StringComparison.Ordinal))
            mode = HelmVesselMode.Shadow;
        else
            return false;

        if (_settings.OwnShipFollowMmsi is not uint mmsi || mmsi == 0)
            return false;

        _controller.Reattach(mmsi, mode, _time.GetUtcNow());
        return true;
    }

    private static OwnShipPositionSource SourceOf(HelmVesselMode mode) => mode == HelmVesselMode.Shadow
        ? OwnShipPositionSource.ShadowAisTarget
        : OwnShipPositionSource.FollowAisTarget;

    private void TrySave()
    {
        try { _settings.Save(); }
        catch { /* best-effort; persistence failure must not break helm */ }
    }
}
