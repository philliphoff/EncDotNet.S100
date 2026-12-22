namespace EncDotNet.S100.Viewer;

/// <summary>
/// Selects which driver supplies the own-ship position.
/// </summary>
/// <remarks>
/// Persisted (as its string name) in
/// <see cref="ViewerSettings.OwnShipPositionSource"/>. Absent / legacy
/// settings default to <see cref="Simulated"/>, preserving the original
/// dead-reckoned behaviour.
/// </remarks>
internal enum OwnShipPositionSource
{
    /// <summary>
    /// The steerable dead-reckoning simulator — the user (or an agent
    /// over MCP/CLI) drives it via the helm. The default.
    /// </summary>
    Simulated,

    /// <summary>
    /// Own ship started from an AIS vessel: it copied the vessel's
    /// position, course, speed and size once and is steered from there
    /// (own-ship UX design P7). See
    /// <see cref="ViewerSettings.OwnShipFollowMmsi"/> for the vessel.
    /// </summary>
    FollowAisTarget,

    /// <summary>
    /// Own ship shadows an AIS vessel: it takes each of the vessel's
    /// reports and dead-reckons while the vessel is lost (own-ship UX
    /// design P7). See <see cref="ViewerSettings.OwnShipFollowMmsi"/> for
    /// the vessel.
    /// </summary>
    ShadowAisTarget,

    /// <summary>
    /// Live own-ship positioning from prioritized external or local position
    /// inputs (NMEA 0183, <c>gpsd</c>, remote gRPC endpoints, out-of-proc
    /// <c>position.provider.v1</c> add-ins, or OS device location).
    /// </summary>
    PositionInput,
}
