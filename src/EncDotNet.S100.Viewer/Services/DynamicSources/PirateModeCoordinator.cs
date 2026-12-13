namespace EncDotNet.S100.Viewer.Services.DynamicSources;

/// <summary>
/// Application-level glue for "Start from this vessel" (own ship copies a
/// live AIS vessel once, then dead-reckons). It wraps
/// <see cref="PirateModeController"/> with the side effects that belong
/// to the app rather than the controller: persisting the chosen
/// position source + MMSI to <see cref="ViewerSettings"/> and turning own
/// ship on through its one gate, the Settings switch (the Layer Stack row
/// mirrors it, see <c>OwnShipLayerMirror</c>).
/// </summary>
/// <remarks>
/// Kept separate from <see cref="PirateModeController"/> so the
/// controller stays focused on AIS→helm kinematics and remains testable
/// without settings/registry doubles. The overlay-enable side effect is
/// injected as a delegate so it can route through
/// <c>ViewerSettingsService.OwnShipOverlayEnabled</c> (which persists and
/// raises the wired change event) rather than poking the source directly.
/// </remarks>
internal sealed class PirateModeCoordinator
{
    private readonly PirateModeController _controller;
    private readonly ViewerSettings _settings;
    private readonly Action<bool> _setOverlayEnabled;
    private readonly TimeProvider _time;

    /// <summary>Creates the coordinator.</summary>
    /// <param name="controller">Copies the vessel into the helm.</param>
    /// <param name="settings">Where the source is saved.</param>
    /// <param name="setOverlayEnabled">Turns own ship on or off through the Settings switch.</param>
    /// <param name="time">The clock a restored follow is stamped with.</param>
    public PirateModeCoordinator(
        PirateModeController controller,
        ViewerSettings settings,
        Action<bool> setOverlayEnabled,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(setOverlayEnabled);
        ArgumentNullException.ThrowIfNull(time);

        _controller = controller;
        _settings = settings;
        _setOverlayEnabled = setOverlayEnabled;
        _time = time;
    }

    /// <summary>
    /// Starts own ship from <paramref name="mmsi"/>: persists the source
    /// selection, copies the vessel (or arms to copy its first report) and
    /// turns own ship on. Copying first means own ship is already at the
    /// vessel when it turns on, so it isn't placed at the view centre. Returns the controller's
    /// follow outcome (<see cref="PirateFollowOutcome.AppliedFix"/> when
    /// the target is already present, or
    /// <see cref="PirateFollowOutcome.ArmedWaiting"/> when the AIS source
    /// has not yet reported it — e.g. a zoom-gated source that is not
    /// active at the current viewport).
    /// </summary>
    public PirateFollowOutcome Engage(uint mmsi)
    {
        _settings.OwnShipPositionSource = OwnShipPositionSource.FollowAisTarget.ToString();
        _settings.OwnShipFollowMmsi = mmsi;
        TrySave();

        var outcome = _controller.Follow(mmsi);
        _setOverlayEnabled(true);
        return outcome;
    }

    /// <summary>
    /// Disengages pirate mode and reverts the persisted source to
    /// <see cref="OwnShipPositionSource.Simulated"/>. The helm is left at
    /// the last adopted fix (no teleport) so the steerable provider keeps
    /// dead-reckoning from there.
    /// </summary>
    public void Disengage()
    {
        _controller.Stop();
        _settings.OwnShipPositionSource = OwnShipPositionSource.Simulated.ToString();
        _settings.OwnShipFollowMmsi = null;
        TrySave();
    }

    /// <summary>
    /// Re-attaches at startup to the vessel own ship last started from, when
    /// own ship is on and the saved source is
    /// <see cref="OwnShipPositionSource.FollowAisTarget"/> with an MMSI. It
    /// doesn't copy the vessel again: own ship stays where it was restored,
    /// held (own-ship UX design Q2).
    /// </summary>
    /// <returns>Whether it re-attached.</returns>
    public bool RestoreFromSettings()
    {
        if (!_settings.OwnShipOverlayEnabled)
            return false;

        if (!string.Equals(
                _settings.OwnShipPositionSource,
                OwnShipPositionSource.FollowAisTarget.ToString(),
                StringComparison.Ordinal))
        {
            return false;
        }

        if (_settings.OwnShipFollowMmsi is not uint mmsi || mmsi == 0)
            return false;

        _controller.Reattach(mmsi, _time.GetUtcNow());
        return true;
    }

    private void TrySave()
    {
        try { _settings.Save(); }
        catch { /* best-effort; persistence failure must not break helm */ }
    }
}
