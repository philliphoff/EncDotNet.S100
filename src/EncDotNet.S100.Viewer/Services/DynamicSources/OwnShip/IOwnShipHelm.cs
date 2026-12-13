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
/// design P5, P5a): the vessel's speed ramps toward an ordered speed and it
/// turns toward an ordered course at its turn rate. An ordered speed is an
/// <see cref="EngineOrder"/> and a trim. <see cref="SetState"/> is the
/// exception: it places the vessel, so its course and speed apply at once.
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
    /// to be non-negative): the nearest engine order and a trim. A positive
    /// speed ends a hold; zero is <see cref="EngineOrder.Stop"/>.</summary>
    void SetSpeed(double speedMs);

    /// <summary>Changes the ordered speed by a relative delta
    /// (metres per second; the result is clamped to be
    /// non-negative), as <see cref="SetSpeed"/> does.</summary>
    void NudgeSpeed(double deltaMs);

    /// <summary>
    /// Puts the engine telegraph to <paramref name="order"/> with no trim.
    /// <see cref="EngineOrder.Stop"/> is <see cref="Hold"/>.
    /// </summary>
    void SetEngineOrder(EngineOrder order);

    /// <summary>
    /// Moves the telegraph <paramref name="detents"/> detents (positive is
    /// faster), stopping at <see cref="EngineOrder.Stop"/> and
    /// <see cref="EngineOrder.Full"/>.
    /// </summary>
    void StepEngineOrder(int detents);

    /// <summary>
    /// Trims the ordered speed by <paramref name="deltaKnots"/> (the panel's
    /// −/+ buttons trim by 0.5 kn), as <see cref="SetSpeed"/> does with the
    /// result.
    /// </summary>
    void TrimSpeed(double deltaKnots);

    /// <summary>
    /// Sets the speed of each engine order, the vessel's (own-ship UX design
    /// Q7). The current order and trim keep, so its speed changes with them.
    /// </summary>
    void SetEngineOrderSpeeds(EngineOrderSpeeds speeds);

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
    /// Holds the vessel: orders <see cref="EngineOrder.Stop"/>, remembering
    /// the order and trim left so <see cref="Resume"/> can restore them. A
    /// no-op when already held.
    /// </summary>
    void Hold();

    /// <summary>
    /// Ends a hold, returning to the order and trim it remembered
    /// (<see cref="EngineOrder.DeadSlow"/> when there is none). A no-op when
    /// the vessel isn't held. Held in Track (<see cref="FollowTrackHeld"/>),
    /// it gets under way along the track from the nearest point ahead, at the
    /// leg's speed; otherwise it steers by Heading.
    /// </summary>
    void Resume();

    /// <summary>
    /// Steers by Track along <paramref name="track"/> (own-ship UX design P6):
    /// the course follows the legs, the speed is each leg's passage speed
    /// (else the speed ordered now, or the speed Resume would give when held),
    /// the vessel turns at waypoints at its turn rate and stops, held, at the
    /// last one, steering by Heading again.
    /// </summary>
    /// <param name="track">The route to follow.</param>
    /// <param name="join">
    /// Where to join it: the nearest point ahead, or the first waypoint, where
    /// the vessel is put on the first leg's course.
    /// </param>
    void FollowTrack(OwnShipTrack track, OwnShipTrackJoin join);

    /// <summary>
    /// Steers by Track along <paramref name="track"/> from the nearest point
    /// ahead without getting under way (own-ship UX design P2, #2032): a held
    /// vessel stays held where it is, on its course, with the lever locked and
    /// the cross-track readout showing, and <see cref="Resume"/> sets off
    /// along the track. Restoring a saved Track on launch comes here.
    /// </summary>
    /// <param name="track">The route to follow.</param>
    void FollowTrackHeld(OwnShipTrack track);

    /// <summary>
    /// Replaces the track being followed with an edited copy of the same
    /// route, rejoining it at the nearest point ahead. A no-op when steering
    /// by Heading.
    /// </summary>
    /// <param name="track">The edited route.</param>
    void UpdateTrack(OwnShipTrack track);

    /// <summary>
    /// Steers by Heading again, taking control at the current heading and the
    /// speed ordered now (decision Q8). A no-op when already steering by
    /// Heading.
    /// </summary>
    /// <remarks>
    /// Ordering a course or speed (<see cref="SetCourse"/>,
    /// <see cref="NudgeCourse"/>, <see cref="SteerToward"/>,
    /// <see cref="SetSpeed"/>, <see cref="NudgeSpeed"/>,
    /// <see cref="SetEngineOrder"/>, <see cref="StepEngineOrder"/>,
    /// <see cref="TrimSpeed"/>, <see cref="Hold"/>, <see cref="Resume"/> when
    /// not held in Track, or
    /// <see cref="SetState"/> with a course or speed) does this first, so a
    /// caller outside the panel (MCP, start from an AIS vessel) always takes
    /// the helm. The panel and the map lock their course and speed controls
    /// in Track instead.
    /// </remarks>
    void SteerByHeading();
}
