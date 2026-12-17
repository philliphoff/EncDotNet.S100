using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// A line vessels report on when they cross it: a charted radio calling-in
/// point, or one the operator drew.
/// </summary>
/// <remarks>
/// <para>
/// The reporting line of the shore watch design (design note
/// <c>vts-watch-ux.md</c>, P4). A <c>RadioCallingInPoint</c> (S-101 FC
/// 2.0.0/2.1.0, S-127 FC 2.0.0; S-57 <c>RDOCAL</c>) charted as a curve uses
/// its curve. One charted as a point becomes a line through the point, across
/// its <c>orientationValue</c>, half a nautical mile each side by default
/// (<see cref="FromPoint"/>); <see cref="IsFromPoint"/> tells a host to draw
/// it dashed.
/// </para>
/// <para>
/// <see cref="Directions"/> are the charted <c>orientationValue</c>s: the
/// directions of traffic the calling-in point's arrow shows (S-52 symbol
/// <c>RDOCAL02</c>, drawn rotated to each). With an <see cref="TrafficFlow"/>
/// of inbound, outbound or one-way, a crossing reports only when it goes the
/// way of one of them; with two-way, no flow or no direction, every crossing
/// reports.
/// </para>
/// <para>
/// The line is immutable: an edit (dragged ends, a new rule or overdue time)
/// makes a new line with the same <see cref="Id"/>, through the
/// <see cref="ReportingLine(ReportingLine)"/> copy constructor and the
/// <see langword="init"/> properties.
/// </para>
/// </remarks>
public sealed class ReportingLine
{
    /// <summary>How far a line made from a point reaches each side of it by default: half a nautical mile.</summary>
    public static readonly Length DefaultHalfLength = Length.FromNauticalMiles(0.5);

    /// <summary>How long a report may wait before it is overdue by default: five minutes.</summary>
    public static readonly TimeSpan DefaultOverdueAfter = TimeSpan.FromMinutes(5);

    private readonly IReadOnlyList<GeoPosition> _positions = [];
    private readonly IReadOnlyList<Angle> _directions = [];
    private readonly IReadOnlyList<string> _channels = [];
    private readonly ReportingRule _rule = ReportingRule.All;
    private readonly TimeSpan _overdueAfter = DefaultOverdueAfter;
    private BoundingBox? _bounds;

    /// <summary>A line along a curve, such as a calling-in point charted as a curve or a line the operator drew.</summary>
    /// <param name="id">The line's id, unique within its watch area.</param>
    /// <param name="name">The name the operator sees, such as the calling-in point's name.</param>
    /// <param name="positions">The line's vertices; at least two.</param>
    /// <exception cref="ArgumentException"><paramref name="id"/> is empty, or <paramref name="positions"/> has fewer than two vertices.</exception>
    public ReportingLine(string id, string name, IReadOnlyList<GeoPosition> positions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(name);
        Id = id;
        Name = name;
        Positions = positions;
    }

    /// <summary>A copy of a line, to change with the <see langword="init"/> properties.</summary>
    /// <param name="other">The line to copy.</param>
    public ReportingLine(ReportingLine other)
    {
        ArgumentNullException.ThrowIfNull(other);
        Id = other.Id;
        Name = other.Name;
        _positions = other._positions;
        _bounds = other._bounds;
        IsFromPoint = other.IsFromPoint;
        _directions = other._directions;
        TrafficFlow = other.TrafficFlow;
        _rule = other._rule;
        _overdueAfter = other._overdueAfter;
        _channels = other._channels;
        CallSign = other.CallSign;
        Source = other.Source;
    }

    /// <summary>
    /// A line through a point, across a direction of traffic: the reporting
    /// line of a calling-in point charted as a point (design note Q4).
    /// </summary>
    /// <remarks>
    /// The line runs from <paramref name="halfLength"/> to the left of
    /// <paramref name="orientation"/> to as far to its right, along geodesics,
    /// so a vessel going the way of <paramref name="orientation"/> crosses it
    /// from right to left. <see cref="Directions"/> is set to
    /// <paramref name="orientation"/> when given. Without one, the line runs
    /// east–west.
    /// </remarks>
    /// <param name="id">The line's id, unique within its watch area.</param>
    /// <param name="name">The name the operator sees.</param>
    /// <param name="point">The calling-in point.</param>
    /// <param name="orientation">The direction of traffic, from true north (<c>orientationValue</c>), or <see langword="null"/> when not charted.</param>
    /// <param name="halfLength">How far the line reaches each side of the point; <see langword="null"/> for <see cref="DefaultHalfLength"/>.</param>
    /// <returns>The line, with <see cref="IsFromPoint"/> set.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="halfLength"/> isn't positive.</exception>
    public static ReportingLine FromPoint(string id, string name, GeoPosition point, Angle? orientation, Length? halfLength = null)
    {
        var half = halfLength ?? DefaultHalfLength;
        if (!(half.TotalMetres > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(halfLength), "The half length must be positive.");
        }

        var across = orientation?.Normalized().TotalDegrees ?? 0;
        var start = Wgs84Geodesy.GeodesicDestination(point, across - 90, half.TotalMetres);
        var end = Wgs84Geodesy.GeodesicDestination(point, across + 90, half.TotalMetres);
        return new ReportingLine(id, name, [start, end])
        {
            IsFromPoint = true,
            Directions = orientation is { } o ? [o] : [],
        };
    }

    /// <summary>The line's id, unique within its watch area.</summary>
    public string Id { get; }

    /// <summary>The name the operator sees.</summary>
    public string Name { get; init; }

    /// <summary>The line's vertices, at least two. Setting them (dragged ends) keeps <see cref="IsFromPoint"/>.</summary>
    /// <exception cref="ArgumentException">Fewer than two vertices.</exception>
    public IReadOnlyList<GeoPosition> Positions
    {
        get => _positions;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            if (value.Count < 2)
            {
                throw new ArgumentException("A reporting line needs at least two vertices.", nameof(value));
            }

            _positions = value.ToArray();
            _bounds = null;
        }
    }

    /// <summary>The box round the line.</summary>
    public BoundingBox Bounds => _bounds ??= GeoGeometry.Bounds(_positions);

    /// <summary>
    /// Where a host puts the line's symbol: half way along it. For a line made
    /// from a point, the calling-in point, until its ends are dragged.
    /// </summary>
    public GeoPosition Midpoint
    {
        get
        {
            var total = 0.0;
            for (var i = 1; i < _positions.Count; i++)
            {
                total += Wgs84Geodesy.GeodesicDistanceMetres(_positions[i - 1], _positions[i]);
            }

            var left = total / 2;
            for (var i = 1; i < _positions.Count; i++)
            {
                var (a, b) = (_positions[i - 1], _positions[i]);
                var length = Wgs84Geodesy.GeodesicDistanceMetres(a, b);
                if (length > 0 && left <= length)
                {
                    return Along(a, b, left / length);
                }

                left -= length;
            }

            return _positions[0];
        }
    }

    /// <summary>
    /// Whether the line was made from a point (<see cref="FromPoint"/>)
    /// rather than charted or drawn as a line: a host draws it dashed
    /// (design note Q4).
    /// </summary>
    public bool IsFromPoint { get; init; }

    /// <summary>
    /// The directions of traffic, from true north: the charted
    /// <c>orientationValue</c>s (at most two in S-127 FC 2.0.0); empty when
    /// not charted.
    /// </summary>
    public IReadOnlyList<Angle> Directions
    {
        get => _directions;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _directions = value.ToArray();
        }
    }

    /// <summary>
    /// The charted <c>trafficFlow</c> (S-101 FC 2.0.0/2.1.0, S-127 FC 2.0.0),
    /// or <see langword="null"/> when not charted.
    /// </summary>
    public TrafficFlow? TrafficFlow { get; init; }

    /// <summary>
    /// Whether only crossings the way of <see cref="Directions"/> report: an
    /// inbound, outbound or one-way <see cref="TrafficFlow"/> with at least
    /// one direction.
    /// </summary>
    public bool IsDirectional =>
        _directions.Count > 0 && TrafficFlow is Watch.TrafficFlow.Inbound or Watch.TrafficFlow.Outbound or Watch.TrafficFlow.OneWay;

    /// <summary>Which vessels must report. Defaults to <see cref="ReportingRule.All"/>.</summary>
    public ReportingRule Rule
    {
        get => _rule;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _rule = value;
        }
    }

    /// <summary>How long a report may wait before it is overdue. Defaults to <see cref="DefaultOverdueAfter"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The time is negative.</exception>
    public TimeSpan OverdueAfter
    {
        get => _overdueAfter;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, TimeSpan.Zero);
            _overdueAfter = value;
        }
    }

    /// <summary>The VHF channels to expect the report on: <c>communicationChannel</c>, as charted.</summary>
    public IReadOnlyList<string> CommunicationChannels
    {
        get => _channels;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _channels = value.ToArray();
        }
    }

    /// <summary>The call sign vessels call: S-127 <c>callSign</c>; <see langword="null"/> when not charted.</summary>
    public string? CallSign { get; init; }

    /// <summary>The chart feature the line was made from, or <see langword="null"/> for a drawn line.</summary>
    public WatchFeatureLink? Source { get; init; }

    /// <summary>
    /// Where a step of a vessel's track first crosses the line, and whether
    /// that crossing reports.
    /// </summary>
    /// <param name="from">The vessel's previous position.</param>
    /// <param name="to">Its latest position.</param>
    /// <returns>The first crossing along the step, or <see langword="null"/> when the step doesn't cross the line.</returns>
    public ReportingLineCrossing? Cross(GeoPosition from, GeoPosition to)
    {
        SegmentCrossing? first = null;
        var firstSegment = -1;
        for (var i = 1; i < _positions.Count; i++)
        {
            if (GeoGeometry.Crossing(from, to, _positions[i - 1], _positions[i]) is { } crossing
                && (first is null || crossing.Fraction < first.Value.Fraction))
            {
                first = crossing;
                firstSegment = i - 1;
            }
        }

        if (first is not { } found)
        {
            return null;
        }

        var a = _positions[firstSegment];
        var b = _positions[firstSegment + 1];
        var position = Along(a, b, found.LineFraction);
        var course = Angle.FromDegrees(Wgs84Geodesy.RhumbBearingDegrees(from, to));
        return new ReportingLineCrossing(found.Fraction, position, found.From, course, Reports(a, b, found.From));
    }

    /// <inheritdoc/>
    public override string ToString() => $"{Name} ({Id})";

    // Whether a crossing of segment a–b, from side `from`, goes the way of one
    // of the directions: the direction points into the side the vessel ends on.
    // Sides are taken in the same longitude/latitude plane GeoGeometry.Crossing
    // uses, the direction's east component scaled by 1/cos(latitude).
    private bool Reports(GeoPosition a, GeoPosition b, LineSide from)
    {
        if (!IsDirectional)
        {
            return true;
        }

        var sx = Wrap(b.Longitude - a.Longitude);
        var sy = b.Latitude - a.Latitude;
        var cosLatitude = Math.Max(Math.Cos((a.Latitude + b.Latitude) / 2 * Math.PI / 180), 1e-9);
        foreach (var direction in _directions)
        {
            var ox = Math.Sin(direction.TotalRadians) / cosLatitude;
            var oy = Math.Cos(direction.TotalRadians);
            var cross = sx * oy - sy * ox;
            if (cross == 0)
            {
                continue;
            }

            var pointsInto = cross > 0 ? LineSide.Left : LineSide.Right;
            if (pointsInto != from)
            {
                return true;
            }
        }

        return false;
    }

    // On the straight segment as GeoGeometry.Crossing sees it.
    private static GeoPosition Along(GeoPosition a, GeoPosition b, double fraction) => Normalize(new GeoPosition(
        a.Latitude + (b.Latitude - a.Latitude) * fraction,
        a.Longitude + Wrap(b.Longitude - a.Longitude) * fraction));

    private static double Wrap(double degrees) =>
        degrees > 180 ? degrees - 360 : degrees < -180 ? degrees + 360 : degrees;

    private static GeoPosition Normalize(GeoPosition p) =>
        p.Longitude is > 180 or < -180 ? new GeoPosition(p.Latitude, Wrap(p.Longitude)) : p;
}

/// <summary>Where a step of a vessel's track crosses a <see cref="ReportingLine"/>, from <see cref="ReportingLine.Cross"/>.</summary>
/// <param name="Fraction">How far along the step the crossing is, from 0 at its start to 1 at its end.</param>
/// <param name="Position">Where on the line the crossing is.</param>
/// <param name="From">The side of the line the vessel came from, looking along the line from its first vertex to its last.</param>
/// <param name="Course">The vessel's course over the step, from true north (rhumb line).</param>
/// <param name="Reports">
/// Whether the crossing goes a way that reports: always, unless the line
/// <see cref="ReportingLine.IsDirectional"/> and the vessel goes against
/// every one of its <see cref="ReportingLine.Directions"/>.
/// </param>
public readonly record struct ReportingLineCrossing(double Fraction, GeoPosition Position, LineSide From, Angle Course, bool Reports);
