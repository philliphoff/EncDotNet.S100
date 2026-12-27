using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

/// <summary>
/// Steerable <see cref="IOwnShipPositionProvider"/> that dead-reckons a
/// single vessel and exposes a writable <see cref="IOwnShipHelm"/> so
/// the map gestures, the helm panel, the MCP <c>set_own_ship</c> tool,
/// and the pirate-mode controller can drive it. This is the default
/// own-ship driver.
/// </summary>
/// <remarks>
/// <para>
/// With no helm input the provider integrates the seed course and speed
/// along a great-circle solution and publishes one fix per tick. Helm
/// commands mutate the live kinematic state under a lock and re-base the
/// dead-reckoning clock so the next tick advances from the moment of the
/// correction — this <em>timestamp-baselined</em> advance prevents the
/// over-advance / jitter that a fixed-cadence tick would produce
/// immediately after an out-of-band correction (an MCP call, a helm
/// nudge, or an AIS fix in pirate mode).
/// </para>
/// <para>
/// The helm holds <em>ordered</em> values (own-ship UX design P5, P5a): an
/// ordered course, an engine order with a trim, and a turn rate. The ship
/// answers: its speed ramps toward the ordered speed at
/// <see cref="AccelerationMs2"/>, and its course turns toward the ordered
/// course the shorter way round at the turn rate, so a fix read mid-turn
/// shows the actual course and speed while <see cref="OrderedCourseDeg"/>
/// and <see cref="OrderedSpeedMs"/> keep what was ordered.
/// <see cref="Hold"/> is the <see cref="EngineOrder.Stop"/> order and
/// remembers the order left for <see cref="Resume"/>; <see cref="IsHeld"/>
/// says so explicitly.
/// </para>
/// <para>
/// <see cref="FollowTrack"/> steers by Track (own-ship UX design P6): each
/// step orders the leg's course, aiming <see cref="TrackLookaheadSeconds"/>
/// ahead along it to close the cross-track error, and the leg's speed; the
/// vessel moves on to the next leg at the wheel-over point and orders STOP in
/// time to stop at the last waypoint. Any other course or speed order hands
/// back to Heading first.
/// </para>
/// <para>
/// The timer path measures real elapsed wall-clock time via the
/// injected <see cref="TimeProvider"/>; the <see cref="Tick(TimeSpan)"/>
/// seam advances by an explicit interval for deterministic tests.
/// </para>
/// </remarks>
internal sealed class SteerableOwnShipPositionProvider
    : IOwnShipPositionProvider, IOwnShipHelm, IOwnShipHelmState, IDisposable
{
    /// <summary>WGS-84 mean Earth radius in metres.</summary>
    private const double EarthRadiusMetres = 6_371_008.8;

    /// <summary>The turn rate a new vessel turns at, in degrees per second.</summary>
    public const double DefaultTurnRateDegPerSec = 3.0;

    /// <summary>The slowest turn rate the helm accepts, in degrees per second.</summary>
    public const double MinTurnRateDegPerSec = 0.1;

    /// <summary>The fastest turn rate the helm accepts, in degrees per second.</summary>
    public const double MaxTurnRateDegPerSec = 30.0;

    /// <summary>
    /// How fast the actual speed ramps toward the ordered speed, in metres
    /// per second squared: about 40 s from stopped to 12 kn.
    /// </summary>
    public const double AccelerationMs2 = 0.15;

    /// <summary>
    /// In Track, how far ahead along the leg the vessel aims, in seconds at
    /// its speed: the larger, the gentler it closes the cross-track error.
    /// </summary>
    public const double TrackLookaheadSeconds = 60.0;

    /// <summary>In Track, the shortest distance ahead along the leg the vessel aims, in metres.</summary>
    public const double MinTrackLookaheadMetres = 200.0;

    /// <summary>In Track, the widest angle at which the vessel closes a leg, in degrees.</summary>
    public const double MaxTrackInterceptDeg = 60.0;

    /// <summary>In Track, how close to a waypoint counts as reaching it, in metres.</summary>
    public const double WaypointReachedMetres = 10.0;

    private readonly object _gate = new();
    private readonly TimeProvider _time;
    private readonly ITimer? _timer;
    private readonly TimeSpan _cadence;

    private double _lat;
    private double _lon;
    private double _courseDeg;
    private double _orderedCourseDeg;
    private double _speedMs;
    private double _turnRateDegPerSec = DefaultTurnRateDegPerSec;
    private double? _headingDeg;
    private EngineOrderSpeeds _speeds = EngineOrderSpeeds.Default;
    private EngineOrder _order;
    private double _trimKn;
    private EngineOrder _resumeOrder = EngineOrder.DeadSlow;
    private double _resumeTrimKn;
    private OwnShipTrack? _track;
    private int _legIndex;
    private double _trackFallbackKnots;
    private OwnShipTrackStatus? _trackStatus;
    private OwnShipPosition _current;
    private long _lastAdvance;
    private int _disposed;

    /// <summary>
    /// Creates a steerable provider with the supplied initial fix and an
    /// internal timer ticking at <paramref name="cadence"/>.
    /// </summary>
    /// <param name="start">
    /// Initial fix. A <see langword="null"/> course or speed is treated
    /// as zero (a stationary vessel pointing north) — unlike the
    /// synthetic driver, the steerable driver does not require motion at
    /// construction because the helm can supply it later.
    /// </param>
    /// <param name="cadence">
    /// Time between simulated fixes. Defaults to 1 second.
    /// </param>
    /// <param name="time">The clock the vessel dead-reckons by.</param>
    public SteerableOwnShipPositionProvider(
        OwnShipPosition start,
        TimeProvider time,
        TimeSpan? cadence = null)
        : this(start, cadence, time, startTimer: true) { }

    private SteerableOwnShipPositionProvider(
        OwnShipPosition start,
        TimeSpan? cadence,
        TimeProvider? time,
        bool startTimer)
    {
        _time = time ?? TimeProvider.System;
        _lat = start.Latitude;
        _lon = start.Longitude;
        _courseDeg = Normalize360(start.CourseOverGround?.TotalDegrees ?? 0.0);
        _orderedCourseDeg = _courseDeg;
        _speedMs = Math.Max(0.0, start.SpeedOverGround?.TotalMetresPerSecond ?? 0.0);
        _headingDeg = start.Heading is { } h ? Normalize360(h.TotalDegrees) : null;
        OrderSpeedLocked(_speedMs);
        _current = Snapshot(start.Timestamp);
        _lastAdvance = _time.GetTimestamp();
        _cadence = cadence ?? TimeSpan.FromSeconds(1);

        if (startTimer)
        {
            _timer = _time.CreateTimer(_ => OnTimer(), state: null, _cadence, _cadence);
        }
    }

    /// <summary>
    /// Factory that creates a timer-less provider for tests — the
    /// simulation is advanced explicitly via <see cref="Tick(TimeSpan)"/>.
    /// </summary>
    public static SteerableOwnShipPositionProvider CreateManual(
        OwnShipPosition start,
        TimeProvider? time = null)
        => new(start, cadence: null, time, startTimer: false);

    /// <inheritdoc />
    public OwnShipPosition? Current
    {
        get { lock (_gate) return _current; }
    }

    /// <inheritdoc />
    public event EventHandler<OwnShipPosition>? Updated;

    // ---- IOwnShipHelmState -------------------------------------------

    /// <inheritdoc />
    public bool IsHeld
    {
        get { lock (_gate) return _order == EngineOrder.Stop; }
    }

    /// <inheritdoc />
    public double OrderedCourseDeg
    {
        get { lock (_gate) return _orderedCourseDeg; }
    }

    /// <inheritdoc />
    public double OrderedSpeedMs
    {
        get { lock (_gate) return OrderedSpeedLocked(); }
    }

    /// <inheritdoc />
    public double ResumeSpeedMs
    {
        get { lock (_gate) return _speeds.MetresPerSecond(_resumeOrder, _resumeTrimKn); }
    }

    /// <inheritdoc />
    public EngineOrder EngineOrder
    {
        get { lock (_gate) return _order; }
    }

    /// <inheritdoc />
    public double TrimKnots
    {
        get { lock (_gate) return _trimKn; }
    }

    /// <inheritdoc />
    public EngineOrder ResumeEngineOrder
    {
        get { lock (_gate) return _resumeOrder; }
    }

    /// <inheritdoc />
    public EngineOrderSpeeds EngineOrderSpeeds
    {
        get { lock (_gate) return _speeds; }
    }

    /// <inheritdoc />
    public double RateOfTurnDegPerMin
    {
        get
        {
            lock (_gate)
            {
                var turn = SignedDifference(_courseDeg, _orderedCourseDeg);
                return turn == 0.0 ? 0.0 : Math.CopySign(_turnRateDegPerSec * 60.0, turn);
            }
        }
    }

    /// <inheritdoc />
    public double TurnRateDegPerSec
    {
        get { lock (_gate) return _turnRateDegPerSec; }
    }

    /// <inheritdoc />
    public OwnShipSteerBy SteerBy
    {
        get { lock (_gate) return _track is null ? OwnShipSteerBy.Heading : OwnShipSteerBy.Track; }
    }

    /// <inheritdoc />
    public OwnShipTrackStatus? Track
    {
        get { lock (_gate) return _trackStatus; }
    }

    /// <summary>
    /// What the helm needs to come back after a restart (own-ship UX
    /// design P2): position, ordered course, the speed to resume, the
    /// turn rate and the route followed by Track.
    /// </summary>
    /// <returns>The current helm state.</returns>
    public OwnShipHelmSnapshot Capture()
    {
        lock (_gate)
        {
            var held = _order == EngineOrder.Stop;
            var order = held ? _resumeOrder : _order;
            var trim = held ? _resumeTrimKn : _trimKn;
            return new OwnShipHelmSnapshot(
                _lat,
                _lon,
                _orderedCourseDeg,
                _speeds.MetresPerSecond(order, trim),
                _turnRateDegPerSec,
                order,
                trim,
                _track?.RouteId);
        }
    }

    /// <summary>
    /// Puts the vessel back where <paramref name="snapshot"/> left it,
    /// held, pointing on its ordered course, with the snapshot's speed
    /// remembered for <see cref="Resume"/> (own-ship UX design Q2).
    /// Publishes a fresh fix.
    /// </summary>
    /// <param name="snapshot">The state saved by <see cref="Capture"/>.</param>
    public void RestoreHeld(OwnShipHelmSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        MutateAndPublish(() =>
        {
            HeadingLocked();
            _lat = snapshot.Latitude;
            _lon = snapshot.Longitude;
            _courseDeg = _orderedCourseDeg = Normalize360(snapshot.CourseDeg);
            _headingDeg = null;
            _turnRateDegPerSec = ClampTurnRate(snapshot.TurnRateDegPerSec);
            if (snapshot.ResumeOrder is { } order && order != EngineOrder.Stop)
            {
                _order = order;
                _trimKn = snapshot.ResumeTrimKnots;
            }
            else
            {
                OrderSpeedLocked(Math.Max(0.0, snapshot.SpeedMs));
            }
            HoldLocked();
            _speedMs = 0.0;
        });
    }

    /// <summary>
    /// Advances the simulation by <paramref name="elapsed"/> of
    /// simulated time and publishes the new fix. Used by tests; the
    /// timestamp advances by the supplied interval from the current
    /// fix's timestamp.
    /// </summary>
    public void Tick(TimeSpan elapsed)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        if (elapsed <= TimeSpan.Zero) return;

        OwnShipPosition next;
        lock (_gate)
        {
            var timestamp = _current.Timestamp + elapsed;
            next = AdvanceLocked(elapsed, timestamp);
        }
        Updated?.Invoke(this, next);
    }

    private void OnTimer()
    {
        if (Volatile.Read(ref _disposed) != 0) return;

        OwnShipPosition next;
        lock (_gate)
        {
            // What passed, not how far now moved: setting the clock doesn't move the vessel.
            var timestamp = _time.GetTimestamp();
            var elapsed = _time.GetElapsedTime(_lastAdvance, timestamp);
            if (elapsed <= TimeSpan.Zero)
                return;
            _lastAdvance = timestamp;

            // A fast clock lets several fixes' worth pass at once; step through them to keep the turns.
            var now = _time.GetUtcNow();
            for (; elapsed > _cadence; elapsed -= _cadence)
                AdvanceLocked(_cadence, now - elapsed + _cadence);
            next = AdvanceLocked(elapsed, now);
        }
        Updated?.Invoke(this, next);
    }

    /// <summary>
    /// Integrates one step under the lock: ramps the actual speed toward the
    /// ordered speed, turns the actual course toward the ordered course at the
    /// turn rate, advances the position along the resulting course at the
    /// mean speed of the step, and updates the cached fix and returns the new
    /// fix; the caller raises <see cref="Updated"/> outside the lock.
    /// </summary>
    private OwnShipPosition AdvanceLocked(TimeSpan elapsed, DateTimeOffset timestamp)
    {
        var seconds = elapsed.TotalSeconds;
        SteerTrackLocked();

        var turn = SignedDifference(_courseDeg, _orderedCourseDeg);
        if (turn != 0.0)
        {
            var step = _turnRateDegPerSec * seconds;
            _courseDeg = Math.Abs(turn) <= step
                ? _orderedCourseDeg
                : Normalize360(_courseDeg + Math.CopySign(step, turn));
        }

        var startSpeed = _speedMs;
        var ordered = OrderedSpeedLocked();
        var change = ordered - _speedMs;
        if (change != 0.0)
        {
            var step = AccelerationMs2 * seconds;
            _speedMs = Math.Abs(change) <= step ? ordered : _speedMs + Math.CopySign(step, change);
        }

        var distanceMetres = (startSpeed + _speedMs) / 2.0 * seconds;
        if (distanceMetres > 0.0)
        {
            (_lat, _lon) = GeodeticDestination(_lat, _lon, _courseDeg, distanceMetres);
        }

        UpdateTrackStatusLocked();
        _current = Snapshot(timestamp);
        return _current;
    }

    private OwnShipPosition Snapshot(DateTimeOffset timestamp)
        => new(
            Latitude: _lat,
            Longitude: _lon,
            CourseOverGround: Angle.FromDegrees(_courseDeg),
            SpeedOverGround: Speed.FromMetresPerSecond(_speedMs),
            Timestamp: timestamp,
            Heading: _headingDeg is { } h ? Angle.FromDegrees(h) : null);

    // ---- IOwnShipHelm -------------------------------------------------

    /// <inheritdoc />
    public void SetState(
        double latitude,
        double longitude,
        double? courseOverGroundDeg = null,
        double? speedOverGroundMs = null,
        double? headingDeg = null)
        => MutateAndPublish(() =>
        {
            if (courseOverGroundDeg is not null || speedOverGroundMs is not null)
                HeadingLocked();
            _lat = latitude;
            _lon = longitude;
            if (_track is { } track)
                _legIndex = track.Nearest(new GeoPosition(_lat, _lon)).LegIndex;
            if (courseOverGroundDeg is { } cog) _courseDeg = _orderedCourseDeg = Normalize360(cog);
            if (speedOverGroundMs is { } sog)
            {
                OrderSpeedLocked(sog);
                _speedMs = OrderedSpeedLocked();
            }
            _headingDeg = headingDeg is { } h ? Normalize360(h) : null;
        });

    /// <inheritdoc />
    public void SetCourse(double courseDeg)
        => MutateAndPublish(() =>
        {
            HeadingLocked();
            _orderedCourseDeg = Normalize360(courseDeg);
        });

    /// <inheritdoc />
    public void NudgeCourse(double deltaDeg)
        => MutateAndPublish(() =>
        {
            HeadingLocked();
            _orderedCourseDeg = Normalize360(_orderedCourseDeg + deltaDeg);
        });

    /// <inheritdoc />
    public void SetSpeed(double speedMs)
        => MutateAndPublish(() =>
        {
            HeadingLocked();
            OrderSpeedLocked(speedMs);
        });

    /// <inheritdoc />
    public void NudgeSpeed(double deltaMs)
        => MutateAndPublish(() =>
        {
            HeadingLocked();
            OrderSpeedLocked(OrderedSpeedLocked() + deltaMs);
        });

    /// <inheritdoc />
    public void SetEngineOrder(EngineOrder order)
        => MutateAndPublish(() =>
        {
            HeadingLocked();
            EngineOrderLocked(order);
        });

    /// <inheritdoc />
    public void StepEngineOrder(int detents)
        => MutateAndPublish(() =>
        {
            HeadingLocked();
            EngineOrderLocked(
                (EngineOrder)Math.Clamp((int)_order + detents, (int)EngineOrder.Stop, (int)EngineOrder.Full));
        });

    /// <inheritdoc />
    public void TrimSpeed(double deltaKnots)
        => MutateAndPublish(() =>
        {
            if (!double.IsFinite(deltaKnots) || deltaKnots == 0.0)
                return;
            HeadingLocked();
            if (_order == EngineOrder.Stop)
            {
                OrderKnotsLocked(deltaKnots);
                return;
            }
            var trim = Math.Round(_trimKn + deltaKnots, 2);
            if (_speeds.KnotsFor(_order) + trim <= 0.0)
                HoldLocked();
            else
                _trimKn = trim;
        });

    /// <inheritdoc />
    public void SetEngineOrderSpeeds(EngineOrderSpeeds speeds)
    {
        ArgumentNullException.ThrowIfNull(speeds);
        MutateAndPublish(() => _speeds = speeds);
    }

    /// <inheritdoc />
    public void SetTurnRate(double degreesPerSecond)
        => MutateAndPublish(() => _turnRateDegPerSec = ClampTurnRate(degreesPerSecond));

    /// <inheritdoc />
    public void SteerToward(double latitude, double longitude)
        => MutateAndPublish(() =>
        {
            HeadingLocked();
            _orderedCourseDeg = InitialBearing(_lat, _lon, latitude, longitude);
        });

    /// <inheritdoc />
    public void Hold()
        => MutateAndPublish(() =>
        {
            HeadingLocked();
            HoldLocked();
        });

    /// <inheritdoc />
    public void Resume()
        => MutateAndPublish(() =>
        {
            if (_track is { } track && _order == EngineOrder.Stop)
            {
                // Held in Track (a restored Track, #2032): set off along it
                // from the nearest point ahead at the leg's speed.
                _legIndex = track.Nearest(new GeoPosition(_lat, _lon)).LegIndex;
                ResumeLocked();
                SteerTrackLocked();
                return;
            }
            HeadingLocked();
            ResumeLocked();
        });

    /// <summary>Ends a hold, returning to the order and trim it remembered. A no-op when not held.</summary>
    private void ResumeLocked()
    {
        if (_order != EngineOrder.Stop) return;
        _order = _resumeOrder == EngineOrder.Stop ? EngineOrder.DeadSlow : _resumeOrder;
        _trimKn = _resumeOrder == EngineOrder.Stop ? 0.0 : _resumeTrimKn;
    }

    /// <inheritdoc />
    public void FollowTrack(OwnShipTrack track, OwnShipTrackJoin join)
    {
        ArgumentNullException.ThrowIfNull(track);
        MutateAndPublish(() =>
        {
            StartTrackLocked(track);
            ResumeLocked();
            if (join == OwnShipTrackJoin.FirstWaypoint)
            {
                var first = track.Legs[0];
                _lat = first.Start.Latitude;
                _lon = first.Start.Longitude;
                _courseDeg = _orderedCourseDeg = Normalize360(first.InitialCourseDeg);
                _headingDeg = null;
                _legIndex = 0;
            }
            else
            {
                _legIndex = track.Nearest(new GeoPosition(_lat, _lon)).LegIndex;
            }
            SteerTrackLocked();
        });
    }

    /// <inheritdoc />
    public void FollowTrackHeld(OwnShipTrack track)
    {
        ArgumentNullException.ThrowIfNull(track);
        MutateAndPublish(() =>
        {
            StartTrackLocked(track);
            _legIndex = track.Nearest(new GeoPosition(_lat, _lon)).LegIndex;
            SteerTrackLocked();
        });
    }

    /// <summary>
    /// Starts steering by <paramref name="track"/>, remembering the speed for
    /// a leg without a passage speed: the speed ordered now, or the speed
    /// Resume would give when held.
    /// </summary>
    private void StartTrackLocked(OwnShipTrack track)
    {
        var fallback = _order == EngineOrder.Stop
            ? _speeds.MetresPerSecond(_resumeOrder, _resumeTrimKn)
            : OrderedSpeedLocked();
        _trackFallbackKnots = fallback > 0.0
            ? Speed.FromMetresPerSecond(fallback).TotalKnots
            : _speeds.KnotsFor(EngineOrder.DeadSlow);
        _track = track;
    }

    /// <inheritdoc />
    public void UpdateTrack(OwnShipTrack track)
    {
        ArgumentNullException.ThrowIfNull(track);
        MutateAndPublish(() =>
        {
            if (_track is null)
                return;
            _track = track;
            _legIndex = track.Nearest(new GeoPosition(_lat, _lon)).LegIndex;
            SteerTrackLocked();
        });
    }

    /// <inheritdoc />
    public void SteerByHeading() => MutateAndPublish(HeadingLocked);

    /// <summary>
    /// Leaves Track, if in it, taking control at the current heading; the
    /// engine order and trim keep the leg's speed (decision Q8).
    /// </summary>
    private void HeadingLocked()
    {
        if (_track is null)
            return;
        _track = null;
        _trackStatus = null;
        _orderedCourseDeg = _courseDeg;
    }

    /// <summary>
    /// In Track, orders the course and speed of the leg: moves on to the next
    /// leg at the wheel-over point, where a turn at the turn rate meets it,
    /// aims ahead along the leg to close the cross-track error, and at the
    /// last waypoint orders STOP so the vessel stops there and steers by
    /// Heading again.
    /// </summary>
    private void SteerTrackLocked()
    {
        if (_track is not { } track)
            return;
        var position = new GeoPosition(_lat, _lon);
        var fix = track.Locate(_legIndex, position);
        while (_legIndex + 1 < track.Legs.Count
            && (fix.IsPastEnd || fix.DistanceToEndMetres <= WheelOverMetres(track, _legIndex)))
        {
            _legIndex++;
            fix = track.Locate(_legIndex, position);
        }

        if (_legIndex == track.Legs.Count - 1
            && (fix.IsPastEnd || fix.DistanceToEndMetres <= StoppingMetres()))
        {
            HeadingLocked();
            HoldLocked();
            return;
        }

        // Held in Track (restored on launch, #2032): keep the course and the
        // hold until Resume.
        if (_order == EngineOrder.Stop)
            return;

        var lookahead = Math.Max(MinTrackLookaheadMetres, _speedMs * TrackLookaheadSeconds);
        var intercept = Math.Clamp(
            Math.Atan2(fix.CrossTrackMetres, lookahead) * 180.0 / Math.PI,
            -MaxTrackInterceptDeg,
            MaxTrackInterceptDeg);
        _orderedCourseDeg = Normalize360(fix.LegCourseDeg - intercept);
        OrderKnotsLocked(track.Legs[_legIndex].SpeedKnots ?? _trackFallbackKnots);
    }

    /// <summary>
    /// How far before a waypoint the vessel starts turning onto the next leg:
    /// the distance at which a turn at the turn rate and the speed now meets
    /// it, <c>r · tan(Δ / 2)</c>.
    /// </summary>
    private double WheelOverMetres(OwnShipTrack track, int legIndex)
    {
        var turn = Math.Abs(SignedDifference(
            track.Legs[legIndex].FinalCourseDeg, track.Legs[legIndex + 1].InitialCourseDeg));
        var radius = _speedMs / (_turnRateDegPerSec * Math.PI / 180.0);
        return Math.Max(WaypointReachedMetres, radius * Math.Tan(Math.Min(turn, 170.0) * Math.PI / 360.0));
    }

    /// <summary>How far the vessel runs while slowing from its speed now to a stop, plus a margin.</summary>
    private double StoppingMetres() =>
        (_speedMs * _speedMs / (2.0 * AccelerationMs2)) + WaypointReachedMetres;

    private void UpdateTrackStatusLocked()
    {
        if (_track is not { } track)
        {
            _trackStatus = null;
            return;
        }
        var fix = track.Locate(_legIndex, new GeoPosition(_lat, _lon));
        _trackStatus = new OwnShipTrackStatus(
            track.RouteId,
            track.RouteName,
            _legIndex,
            track.WaypointLabels[_legIndex + 1],
            fix.CrossTrackMetres,
            track.Legs[_legIndex].LimitMetres(fix.CrossTrackMetres),
            fix.DistanceToEndMetres,
            _speedMs > 0.05 ? TimeSpan.FromSeconds(fix.DistanceToEndMetres / _speedMs) : null);
    }

    private double OrderedSpeedLocked() => _speeds.MetresPerSecond(_order, _trimKn);

    /// <summary>Puts the telegraph to STOP, remembering the order left. A no-op when held.</summary>
    private void HoldLocked()
    {
        if (_order == EngineOrder.Stop) return;
        _resumeOrder = _order;
        _resumeTrimKn = _trimKn;
        _order = EngineOrder.Stop;
        _trimKn = 0.0;
    }

    private void EngineOrderLocked(EngineOrder order)
    {
        if (order == EngineOrder.Stop)
        {
            HoldLocked();
            return;
        }
        _order = order;
        _trimKn = 0.0;
    }

    /// <summary>
    /// Orders a speed (clamped to be non-negative) as the nearest engine
    /// order and a trim. Zero is STOP, which holds.
    /// </summary>
    private void OrderSpeedLocked(double speedMs)
        => OrderKnotsLocked(Speed.FromMetresPerSecond(Math.Max(0.0, speedMs)).TotalKnots);

    private void OrderKnotsLocked(double knots)
    {
        var (order, trim) = _speeds.Nearest(knots);
        if (order == EngineOrder.Stop)
        {
            HoldLocked();
            return;
        }
        _order = order;
        _trimKn = trim;
    }

    private static double ClampTurnRate(double degreesPerSecond)
        => double.IsFinite(degreesPerSecond) && degreesPerSecond != 0.0
            ? Math.Clamp(Math.Abs(degreesPerSecond), MinTurnRateDegPerSec, MaxTurnRateDegPerSec)
            : DefaultTurnRateDegPerSec;

    /// <summary>
    /// Applies <paramref name="mutate"/> under the lock, re-bases the
    /// dead-reckoning clock to "now" so the following tick measures
    /// elapsed time from this correction, and publishes a fresh fix
    /// stamped now. Raises <see cref="Updated"/> outside the lock.
    /// </summary>
    private void MutateAndPublish(Action mutate)
    {
        if (Volatile.Read(ref _disposed) != 0) return;

        OwnShipPosition next;
        lock (_gate)
        {
            mutate();
            UpdateTrackStatusLocked();
            var now = _time.GetUtcNow();
            _lastAdvance = _time.GetTimestamp();
            _current = Snapshot(now);
            next = _current;
        }
        Updated?.Invoke(this, next);
    }

    // ---- Geodesy ------------------------------------------------------

    /// <summary>
    /// Great-circle destination given a start point (degrees), bearing
    /// (degrees true), and distance (metres).
    /// </summary>
    internal static GeoPosition GeodeticDestination(
        double latDeg, double lonDeg, double bearingDeg, double distanceMetres)
    {
        var δ = distanceMetres / EarthRadiusMetres;
        var θ = bearingDeg * Math.PI / 180.0;
        var φ1 = latDeg * Math.PI / 180.0;
        var λ1 = lonDeg * Math.PI / 180.0;

        var sinφ1 = Math.Sin(φ1);
        var cosφ1 = Math.Cos(φ1);
        var sinδ = Math.Sin(δ);
        var cosδ = Math.Cos(δ);

        var sinφ2 = sinφ1 * cosδ + cosφ1 * sinδ * Math.Cos(θ);
        var φ2 = Math.Asin(sinφ2);
        var y = Math.Sin(θ) * sinδ * cosφ1;
        var x = cosδ - sinφ1 * sinφ2;
        var λ2 = λ1 + Math.Atan2(y, x);

        var latOut = φ2 * 180.0 / Math.PI;
        var lonOut = ((λ2 * 180.0 / Math.PI) + 540.0) % 360.0 - 180.0;
        return new GeoPosition(latOut, lonOut);
    }

    /// <summary>
    /// Initial great-circle bearing (degrees true, in [0, 360)) from one
    /// point to another, both in decimal degrees.
    /// </summary>
    internal static double InitialBearing(
        double lat1Deg, double lon1Deg, double lat2Deg, double lon2Deg)
    {
        var φ1 = lat1Deg * Math.PI / 180.0;
        var φ2 = lat2Deg * Math.PI / 180.0;
        var Δλ = (lon2Deg - lon1Deg) * Math.PI / 180.0;

        var y = Math.Sin(Δλ) * Math.Cos(φ2);
        var x = Math.Cos(φ1) * Math.Sin(φ2) - Math.Sin(φ1) * Math.Cos(φ2) * Math.Cos(Δλ);
        var θ = Math.Atan2(y, x);
        return Normalize360(θ * 180.0 / Math.PI);
    }

    /// <summary>
    /// The turn from <paramref name="fromDeg"/> to <paramref name="toDeg"/>
    /// the shorter way round, in degrees in (-180, 180]; positive is to
    /// starboard.
    /// </summary>
    internal static double SignedDifference(double fromDeg, double toDeg)
    {
        var d = Normalize360(toDeg - fromDeg);
        return d > 180.0 ? d - 360.0 : d;
    }

    /// <summary>Normalises an angle in degrees to [0, 360).</summary>
    internal static double Normalize360(double degrees)
    {
        var r = degrees % 360.0;
        return r < 0.0 ? r + 360.0 : r;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _timer?.Dispose();
    }
}
