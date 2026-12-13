namespace EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

/// <summary>
/// Write side of own-ship kinematics — the "helm". Lets the map
/// gestures, the helm panel, the MCP <c>set_own_ship</c> tool, and the
/// pirate-mode controller steer the simulated own ship. The read side
/// stays <see cref="IOwnShipPositionProvider"/>; a single
/// <see cref="SteerableOwnShipPositionProvider"/> implements both so a
/// command issued here surfaces as the next published fix.
/// </summary>
/// <remarks>
/// <para>
/// Every method is a fire-and-forget mutation that takes effect
/// immediately: the implementation applies it, re-bases its
/// dead-reckoning clock so the following tick advances from the moment
/// of the correction (not blindly by the timer period), and publishes a
/// fresh fix through <see cref="IOwnShipPositionProvider.Updated"/>.
/// </para>
/// <para>
/// Implementations must be safe to call from any thread — commands
/// originate on the UI thread (helm panel / gestures), the MCP server
/// thread, and the pirate-mode controller's AIS callback thread.
/// </para>
/// <para>
/// Course and speed commands set <em>ordered</em> values (own-ship UX
/// design P5): an ordered speed takes effect at once, and the vessel turns
/// toward an ordered course at its turn rate. <see cref="SetState"/> is the
/// exception: it places the vessel, so its course applies at once.
/// </para>
/// <para>
/// Angles are degrees true in [0, 360); the implementation normalises
/// out-of-range inputs. Speeds are metres per second and are clamped to
/// be non-negative.
/// </para>
/// </remarks>
internal interface IOwnShipHelm
{
    /// <summary>
    /// Applies an absolute correction. Any non-<see langword="null"/>
    /// component replaces the corresponding state; <see langword="null"/>
    /// components are left unchanged. Used for teleport / placement
    /// (position only) and for pirate-mode AIS corrections (all
    /// components). A course sets both the ordered and the actual course; a
    /// speed is ordered and ends a hold. Passing <paramref name="headingDeg"/> as
    /// <see langword="null"/> leaves heading mirroring course; pass a
    /// value to set an independent gyro heading.
    /// </summary>
    /// <param name="latitude">WGS-84 latitude in decimal degrees.</param>
    /// <param name="longitude">WGS-84 longitude in decimal degrees.</param>
    /// <param name="courseOverGroundDeg">
    /// New course over ground (degrees true), or <see langword="null"/>
    /// to keep the current course.
    /// </param>
    /// <param name="speedOverGroundMs">
    /// New speed over ground (metres per second), or
    /// <see langword="null"/> to keep the current speed.
    /// </param>
    /// <param name="headingDeg">
    /// New gyro heading (degrees true), or <see langword="null"/> to
    /// keep heading mirroring course.
    /// </param>
    void SetState(
        double latitude,
        double longitude,
        double? courseOverGroundDeg = null,
        double? speedOverGroundMs = null,
        double? headingDeg = null);

    /// <summary>Orders a course over ground (degrees true); the vessel
    /// turns toward it at its turn rate.</summary>
    void SetCourse(double courseDeg);

    /// <summary>Changes the ordered course by a relative delta
    /// (degrees; negative is to port).</summary>
    void NudgeCourse(double deltaDeg);

    /// <summary>Orders a speed over ground (metres per second; clamped
    /// to be non-negative). Ends a hold.</summary>
    void SetSpeed(double speedMs);

    /// <summary>Changes the ordered speed by a relative delta
    /// (metres per second; the result is clamped to be
    /// non-negative). Ends a hold.</summary>
    void NudgeSpeed(double deltaMs);

    /// <summary>
    /// Sets how fast the vessel turns toward an ordered course, in degrees
    /// per second. The sign is ignored, the rate is clamped to [0.1, 30],
    /// and zero or a non-finite rate means the default, 3.
    /// </summary>
    void SetTurnRate(double degreesPerSecond);

    /// <summary>
    /// Orders the initial great-circle bearing from the current position
    /// toward the supplied point as the course. Does not alter speed.
    /// </summary>
    /// <param name="latitude">Target WGS-84 latitude in decimal degrees.</param>
    /// <param name="longitude">Target WGS-84 longitude in decimal degrees.</param>
    void SteerToward(double latitude, double longitude);

    /// <summary>
    /// Holds the vessel: orders speed 0, remembering the last speed so
    /// <see cref="Resume"/> can restore it. A no-op when already held.
    /// </summary>
    void Hold();

    /// <summary>
    /// Ends a hold, ordering the speed it remembered. A no-op when the
    /// vessel isn't held.
    /// </summary>
    void Resume();
}
