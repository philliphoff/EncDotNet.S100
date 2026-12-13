namespace EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

/// <summary>
/// Read side of the control state held by an <see cref="IOwnShipHelm"/> —
/// the bits of helm state that are <em>not</em> part of a navigational
/// fix (<see cref="OwnShipPosition"/>) and therefore cannot be recovered
/// from <see cref="IOwnShipPositionProvider.Current"/> alone.
/// </summary>
/// <remarks>
/// <para>
/// The helm panel binds to this so it shows a single source of truth even
/// when another actor (the MCP <c>set_own_ship</c> tool, a map gesture, or
/// the pirate-mode controller) drives the helm. The same singleton that
/// implements <see cref="IOwnShipHelm"/> and
/// <see cref="IOwnShipPositionProvider"/> implements this, and every helm
/// mutation publishes a fresh fix through
/// <see cref="IOwnShipPositionProvider.Updated"/> — so consumers refresh
/// this state on that event rather than needing a second notification
/// channel.
/// </para>
/// <para>All members are safe to read from any thread.</para>
/// </remarks>
internal interface IOwnShipHelmState
{
    /// <summary>
    /// <see langword="true"/> while the vessel is held: stopped by
    /// <see cref="IOwnShipHelm.Hold"/> with <see cref="ResumeSpeedMs"/>
    /// remembered for <see cref="IOwnShipHelm.Resume"/>. Ordering a speed
    /// ends the hold.
    /// </summary>
    bool IsHeld { get; }

    /// <summary>
    /// The ordered course over ground in degrees true [0, 360). The actual
    /// course in <see cref="IOwnShipPositionProvider.Current"/> turns
    /// toward it at <see cref="TurnRateDegPerSec"/>, so the two differ
    /// during a turn.
    /// </summary>
    double OrderedCourseDeg { get; }

    /// <summary>
    /// The ordered speed over ground in metres per second: the speed of
    /// <see cref="EngineOrder"/> plus <see cref="TrimKnots"/>, zero while
    /// <see cref="IsHeld"/>. The actual speed in
    /// <see cref="IOwnShipPositionProvider.Current"/> ramps toward it.
    /// </summary>
    double OrderedSpeedMs { get; }

    /// <summary>
    /// The speed <see cref="IOwnShipHelm.Resume"/> restores, in metres per
    /// second: the speed of <see cref="ResumeEngineOrder"/> and its trim.
    /// </summary>
    double ResumeSpeedMs { get; }

    /// <summary>The engine telegraph's order; <see cref="EngineOrder.Stop"/> while held.</summary>
    EngineOrder EngineOrder { get; }

    /// <summary>The trim on <see cref="EngineOrder"/>, in knots (zero at a detent).</summary>
    double TrimKnots { get; }

    /// <summary>The order <see cref="IOwnShipHelm.Resume"/> returns to.</summary>
    EngineOrder ResumeEngineOrder { get; }

    /// <summary>The speed of each engine order.</summary>
    EngineOrderSpeeds EngineOrderSpeeds { get; }

    /// <summary>
    /// The rate of turn now, in degrees per minute: positive to starboard,
    /// negative to port, zero on the ordered course.
    /// </summary>
    double RateOfTurnDegPerMin { get; }

    /// <summary>
    /// How fast the vessel turns toward <see cref="OrderedCourseDeg"/>, in
    /// degrees per second (always positive).
    /// </summary>
    double TurnRateDegPerSec { get; }

    /// <summary>Whether the vessel steers by Heading or along a route by Track.</summary>
    OwnShipSteerBy SteerBy { get; }

    /// <summary>
    /// Progress along the followed route while steering by Track, or
    /// <see langword="null"/> when steering by Heading.
    /// </summary>
    OwnShipTrackStatus? Track { get; }
}
