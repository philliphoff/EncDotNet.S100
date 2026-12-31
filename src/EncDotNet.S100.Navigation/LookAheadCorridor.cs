using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Navigation;

/// <summary>The vessel a look-ahead is for: where it is, how it moves and how deep it sits.</summary>
/// <param name="Position">The vessel's reference point, in WGS-84.</param>
/// <param name="Heading">The true heading.</param>
/// <param name="Draft">The deepest draught.</param>
public sealed record LookAheadVessel(GeoPosition Position, Angle Heading, Depth Draft)
{
    /// <summary>
    /// The true course over the ground, or <c>null</c> to follow
    /// <see cref="Heading"/>. It's used only when the vessel is moving
    /// (<see cref="LookAheadOptions.MinimumSpeed"/>), since a stationary
    /// receiver's course is noise.
    /// </summary>
    public Angle? CourseOverGround { get; init; }

    /// <summary>The speed over the ground, or <c>null</c> when it isn't known.</summary>
    public Speed? SpeedOverGround { get; init; }

    /// <summary>The rate of turn in degrees a minute, positive to starboard.</summary>
    public double TurnRateDegreesPerMinute { get; init; }

    /// <summary>The distance from <see cref="Position"/> forward to the bow.</summary>
    public Length BowOffset { get; init; }

    /// <summary>The vessel's beam.</summary>
    public Length Beam { get; init; }

    /// <summary>
    /// The squat at the present speed, as a fixed allowance: used when
    /// there's no <see cref="SquatEstimate"/> or no
    /// <see cref="SpeedOverGround"/>.
    /// </summary>
    public Depth Squat { get; init; }

    /// <summary>
    /// An optional speed-based squat estimate, or <c>null</c> (the default)
    /// to use <see cref="Squat"/>. With one, the squat is estimated from
    /// <see cref="SpeedOverGround"/> (an approximation of the speed through
    /// the water).
    /// </summary>
    public SquatEstimate? SquatEstimate { get; init; }

    /// <summary>The squat the look-ahead uses: estimated from the speed over the ground when it can be, otherwise <see cref="Squat"/>.</summary>
    public AppliedSquat AppliedSquat => AppliedSquat.Resolve(Squat, SquatEstimate, SpeedOverGround);

    /// <summary>The required under-keel clearance; <c>null</c> is 0 m, as in the passage check.</summary>
    public Depth? RequiredUkc { get; init; }
}

/// <summary>
/// The water the vessel is about to pass over: a band ahead of the bow that
/// follows the present course, or the present turn, and widens with distance.
/// </summary>
/// <remarks>
/// The path is straight, or a circular arc from the speed over the ground and
/// rate of turn, up to half a circle. Positions are worked out on a plane at
/// the bow, which is accurate to well under a metre over the few kilometres a
/// sonar can see.
/// </remarks>
public sealed class LookAheadCorridor
{
    // A path turning less than this over its whole length is drawn straight.
    private const double StraightTurnRadians = 0.5 * Math.PI / 180.0;

    private readonly double _sin;
    private readonly double _cos;
    private readonly double _metresNorth;
    private readonly double _metresEast;
    private readonly double _radius;
    private readonly double _turnSign;
    private readonly double _halfWidth;
    private readonly double _spread;

    private LookAheadCorridor(GeoPosition origin, double directionDegrees, double length, double signedRadius, double halfWidth, double spread)
    {
        Origin = origin;
        Direction = Angle.FromDegrees(directionDegrees).Normalized();
        Length = Length.FromMetres(length);
        var radians = directionDegrees * Math.PI / 180.0;
        _sin = Math.Sin(radians);
        _cos = Math.Cos(radians);
        (_metresNorth, _metresEast) = Wgs84Geodesy.MetresPerDegree(origin.Latitude);
        _radius = Math.Abs(signedRadius);
        _turnSign = signedRadius < 0 ? -1 : 1;
        _halfWidth = halfWidth;
        _spread = spread;
        Outline = BuildOutline();
    }

    /// <summary>The bow, where the corridor starts.</summary>
    public GeoPosition Origin { get; }

    /// <summary>The true direction of travel at the bow.</summary>
    public Angle Direction { get; }

    /// <summary>The distance along the path from the bow to the corridor's end.</summary>
    public Length Length { get; }

    /// <summary>The radius of the turn, or <c>null</c> when the path is straight.</summary>
    public Length? TurnRadius => double.IsInfinity(_radius) ? null : Length.FromMetres(_radius);

    /// <summary>The corridor's closed outline in WGS-84, for drawing.</summary>
    public IReadOnlyList<GeoPosition> Outline { get; }

    /// <summary>Works out the corridor for a vessel's present motion.</summary>
    /// <param name="vessel">The vessel.</param>
    /// <param name="options">The time, distances and widths to look ahead.</param>
    /// <returns>The corridor.</returns>
    public static LookAheadCorridor Create(LookAheadVessel vessel, LookAheadOptions options)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate(nameof(options));

        var speed = vessel.SpeedOverGround?.TotalMetresPerSecond ?? 0;
        var moving = speed >= options.MinimumSpeed.TotalMetresPerSecond;
        var direction = moving && vessel.CourseOverGround is { } course ? course : vessel.Heading;
        var length = Math.Clamp(
            moving ? speed * options.LookAheadTime.TotalSeconds : 0,
            options.MinimumDistance.TotalMetres,
            options.MaximumDistance.TotalMetres);

        var radius = double.PositiveInfinity;
        var turn = vessel.TurnRateDegreesPerMinute * Math.PI / 180.0 / 60.0;
        if (moving && turn != 0 && double.IsFinite(turn) && Math.Abs(turn) * length / speed >= StraightTurnRadians)
        {
            radius = speed / turn;

            // Beyond half a circle the path comes back on itself.
            length = Math.Min(length, Math.PI * Math.Abs(radius));
        }

        var bow = vessel.BowOffset.TotalMetres == 0
            ? vessel.Position
            : Wgs84Geodesy.GeodesicDestination(vessel.Position, vessel.Heading.TotalDegrees, vessel.BowOffset.TotalMetres);
        return new LookAheadCorridor(
            bow,
            direction.TotalDegrees,
            length,
            radius,
            (vessel.Beam.TotalMetres / 2) + options.LateralMargin.TotalMetres,
            Math.Tan(options.SpreadAngle.TotalRadians));
    }

    /// <summary>The distance from the path to the corridor's edge, at a distance along the path.</summary>
    /// <param name="along">The distance along the path from the bow.</param>
    /// <returns>Half the corridor's width there.</returns>
    public Length HalfWidthAt(Length along) => Length.FromMetres(HalfWidth(along.TotalMetres));

    /// <summary>Finds where a position lies in the corridor.</summary>
    /// <param name="position">The position, in WGS-84.</param>
    /// <param name="along">The distance along the path from the bow.</param>
    /// <param name="across">The distance from the path, positive to starboard.</param>
    /// <returns><c>true</c> when the position is inside the corridor.</returns>
    public bool TryLocate(GeoPosition position, out Length along, out Length across)
    {
        var (s, offset, inside) = Project(position);
        along = Length.FromMetres(s);
        across = Length.FromMetres(offset);
        return inside;
    }

    /// <summary>The corridor's area in square metres.</summary>
    internal double AreaSquareMeters => Length.TotalMetres * (HalfWidth(0) + HalfWidth(Length.TotalMetres));

    /// <summary>The WGS-84 position at a distance along and across the corridor in metres.</summary>
    internal GeoPosition PositionAt(double along, double across) => At(along, across);

    /// <summary>
    /// Projects a WGS-84 position into corridor-local along/across metres,
    /// testing containment with an optional boundary tolerance.
    /// </summary>
    internal (double Along, double Across, bool Inside) Project(GeoPosition position, double toleranceMeters = 0)
    {
        var north = (position.Latitude - Origin.Latitude) * _metresNorth;
        var east = Math.IEEERemainder(position.Longitude - Origin.Longitude, 360.0) * _metresEast;
        var forward = (north * _cos) + (east * _sin);
        var starboard = (east * _cos) - (north * _sin);

        double s, offset;
        if (double.IsInfinity(_radius))
        {
            s = forward;
            offset = starboard;
        }
        else
        {
            // Mirrored for a turn to port, so the centre is always to starboard.
            var inward = _radius - (starboard * _turnSign);
            var angle = Math.Atan2(forward, inward);
            if (angle < 0)
            {
                if (toleranceMeters > 0 && -angle * _radius <= toleranceMeters)
                {
                    angle = 0;
                }
                else
                {
                    angle += 2 * Math.PI;
                }
            }

            s = angle * _radius;
            offset = (_radius - Math.Sqrt((forward * forward) + (inward * inward))) * _turnSign;
        }

        var inside = s >= -toleranceMeters
            && s <= Length.TotalMetres + toleranceMeters
            && Math.Abs(offset) <= HalfWidth(Math.Clamp(s, 0, Length.TotalMetres)) + toleranceMeters;
        return (s, offset, inside);
    }

    /// <summary>The corridor's extent as metres north and east of the bow.</summary>
    internal (double South, double West, double North, double East) LocalExtent()
    {
        double south = 0, west = 0, north = 0, east = 0;
        foreach (var p in Outline)
        {
            var n = (p.Latitude - Origin.Latitude) * _metresNorth;
            var e = Math.IEEERemainder(p.Longitude - Origin.Longitude, 360.0) * _metresEast;
            south = Math.Min(south, n);
            north = Math.Max(north, n);
            west = Math.Min(west, e);
            east = Math.Max(east, e);
        }

        return (south, west, north, east);
    }

    private double HalfWidth(double along) => _halfWidth + (Math.Max(0, along) * _spread);

    private GeoPosition[] BuildOutline()
    {
        var length = Length.TotalMetres;

        // About 3 degrees of turn a step keeps an arc's outline smooth.
        var steps = double.IsInfinity(_radius) ? 1 : Math.Max(2, (int)Math.Ceiling(length / _radius / 0.05));
        var outline = new GeoPosition[(2 * (steps + 1)) + 1];
        for (var i = 0; i <= steps; i++)
        {
            var along = length * i / steps;
            var half = HalfWidth(along);
            outline[i] = At(along, half);
            outline[^(i + 2)] = At(along, -half);
        }

        outline[^1] = outline[0];
        return outline;
    }

    private GeoPosition At(double along, double across)
    {
        double forward = along, starboard = across;
        if (!double.IsInfinity(_radius))
        {
            // The inner edge stops at the centre of the turn.
            var r = Math.Max(0, _radius - (across * _turnSign));
            var angle = along / _radius;
            forward = r * Math.Sin(angle);
            starboard = (_radius - (r * Math.Cos(angle))) * _turnSign;
        }

        var north = (forward * _cos) - (starboard * _sin);
        var east = (forward * _sin) + (starboard * _cos);
        var longitude = Origin.Longitude + (east / _metresEast);
        return new GeoPosition(
            Origin.Latitude + (north / _metresNorth),
            longitude > 180 ? longitude - 360 : longitude < -180 ? longitude + 360 : longitude);
    }
}
