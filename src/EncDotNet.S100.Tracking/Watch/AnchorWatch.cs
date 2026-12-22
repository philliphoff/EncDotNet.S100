using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// Follows the vessels at anchor in the watch areas: where each anchored,
/// whether it drags, and whether it lies outside every anchorage or in a fairway.
/// </summary>
/// <remarks>
/// <para>
/// The anchor watch of the shore watch design (design note
/// <c>vts-watch-ux.md</c>, P5). A host calls <see cref="Update"/> on a clock
/// with the last report of every vessel it hears.
/// </para>
/// <para>
/// A vessel is anchored while it reports At anchor, or once it has stayed
/// under <see cref="AnchorWatchOptions.SlowSpeed"/> for
/// <see cref="AnchorWatchOptions.SlowFor"/> away from a berth, until it moves
/// off. One that reports Moored or Aground never is. One that reports At
/// anchor at <see cref="AnchorWatchOptions.UnderWaySpeed"/> or more is under way.
/// </para>
/// <para>
/// <b>Dragging.</b> The vessel's reports have been outside its swing circle
/// for <see cref="AnchorWatchOptions.DragFor"/>. Time passing between reports
/// doesn't count, so one wrong position doesn't make a vessel drag, and one
/// that reports every 3 minutes is found at its second report outside.
/// </para>
/// <para>
/// Every vessel is followed, whether or not it's in a watch area, so an area
/// drawn later lists those already anchored in it. The watch is safe to use
/// from several threads.
/// </para>
/// </remarks>
public sealed class AnchorWatch
{
    private readonly Lock _gate = new();
    private readonly Dictionary<TargetId, State> _vessels = [];
    private readonly AnchorWatchOptions _options;
    private WatchAreaSet _areas;
    private AnchorGrounds _grounds = AnchorGrounds.Empty;
    private HashSet<string>? _areasWithAnchorage;

    /// <summary>An anchor watch.</summary>
    /// <param name="areas">The watch areas.</param>
    /// <param name="options">When a vessel is anchored or dragging; <see langword="null"/> for the defaults.</param>
    public AnchorWatch(WatchAreaSet areas, AnchorWatchOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(areas);
        _areas = areas;
        _options = options ?? AnchorWatchOptions.Default;
    }

    /// <summary>The watch areas. Setting them keeps the anchor positions.</summary>
    public WatchAreaSet Areas
    {
        get
        {
            lock (_gate)
            {
                return _areas;
            }
        }

        set
        {
            ArgumentNullException.ThrowIfNull(value);
            lock (_gate)
            {
                if (!ReferenceEquals(_areas, value))
                {
                    _areas = value;
                    _areasWithAnchorage = null;
                }
            }
        }
    }

    /// <summary>The charted areas to check against. Defaults to <see cref="AnchorGrounds.Empty"/>.</summary>
    public AnchorGrounds Grounds
    {
        get
        {
            lock (_gate)
            {
                return _grounds;
            }
        }

        set
        {
            ArgumentNullException.ThrowIfNull(value);
            lock (_gate)
            {
                if (!ReferenceEquals(_grounds, value))
                {
                    _grounds = value;
                    _areasWithAnchorage = null;
                }
            }
        }
    }

    /// <summary>Takes the vessels' last reports and finds those at anchor in the watch areas.</summary>
    /// <param name="now">The time now.</param>
    /// <param name="vessels">
    /// Every vessel heard, with its last report. One already taken may be
    /// given again. A vessel left out isn't in the result, but keeps its anchor
    /// position for <see cref="AnchorWatchOptions.RememberFor"/>.
    /// </param>
    /// <returns>The vessels at anchor, in the order given.</returns>
    public IReadOnlyList<AnchoredVessel> Update(DateTimeOffset now, IReadOnlyList<AnchorWatchVessel> vessels)
    {
        ArgumentNullException.ThrowIfNull(vessels);
        var anchored = new List<AnchoredVessel>();
        lock (_gate)
        {
            foreach (var vessel in vessels)
            {
                if (!_vessels.TryGetValue(vessel.Vessel.Id, out var state))
                {
                    _vessels[vessel.Vessel.Id] = state = new State();
                }

                state.HeardAt = now;
                Take(state, vessel);
                if (ToAnchored(state) is { } found)
                {
                    anchored.Add(found);
                }
            }

            foreach (var (id, state) in _vessels)
            {
                if (now - state.HeardAt > _options.RememberFor)
                {
                    _vessels.Remove(id);
                }
            }
        }

        return anchored;
    }

    /// <summary>
    /// Sets the radius of an anchored vessel's swing circle, until it weighs
    /// anchor. A vessel the new circle takes in stops dragging at once.
    /// </summary>
    /// <param name="vesselId">The vessel.</param>
    /// <param name="radius">The radius, or <see langword="null"/> for its length plus <see cref="AnchorWatchOptions.ScopeAllowance"/> again.</param>
    /// <returns>Whether the vessel is anchored, so the radius was set.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The radius isn't positive.</exception>
    public bool SetSwingRadius(TargetId vesselId, Length? radius)
    {
        if (radius is { } value)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value.TotalMetres, nameof(radius));
        }

        return Change(vesselId, anchor => anchor.Radius = radius);
    }

    /// <summary>
    /// Moves an anchored vessel's anchor position to where it last reported,
    /// such as once it holds again after dragging. It stops dragging at once.
    /// </summary>
    /// <param name="vesselId">The vessel.</param>
    /// <returns>Whether the vessel is anchored, so the position was moved.</returns>
    public bool MoveAnchorToVessel(TargetId vesselId)
    {
        lock (_gate)
        {
            return _vessels.TryGetValue(vesselId, out var state)
                && state.Report is { } report
                && Change(vesselId, anchor => anchor.Position = report.Position);
        }
    }

    /// <summary>Forgets every vessel, such as when the source of the reports is replaced.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _vessels.Clear();
        }
    }

    private bool Change(TargetId vesselId, Action<Anchor> change)
    {
        lock (_gate)
        {
            if (!_vessels.TryGetValue(vesselId, out var state) || state is not { Anchor: { } anchor, Report: { } report })
            {
                return false;
            }

            change(anchor);
            if (Distance(anchor, report).TotalMetres <= Radius(anchor, report).TotalMetres)
            {
                (anchor.OutsideSince, anchor.InsideSince, anchor.IsDragging) = (null, null, false);
            }
            else
            {
                anchor.OutsideSince ??= report.ReportedAt;
            }

            return true;
        }
    }

    private void Take(State state, AnchorWatchVessel report)
    {
        var last = state.Report;
        if (last is not null && report.ReportedAt <= last.ReportedAt)
        {
            // Its name and length can come after its position.
            if (report.ReportedAt == last.ReportedAt)
            {
                state.Report = report;
            }

            return;
        }

        state.Report = report;
        if (last is not null && report.ReportedAt - last.ReportedAt > _options.MaximumGap)
        {
            state.FasterSince = null;
            if (state.Anchor is null)
            {
                state.Slow = null;
            }
            else if (!state.Anchor.IsDragging)
            {
                state.Anchor.OutsideSince = null;
            }
        }

        if (report.ReportsFast)
        {
            (state.Anchor, state.Slow, state.FasterSince) = (null, null, null);
            return;
        }

        TakeSpeed(state, report);
        var isUnderWay = report.SpeedOverGround is { } speed && speed >= _options.UnderWaySpeed;
        var reportsAtAnchor = report.ReportsAtAnchor && !isUnderWay;
        if (state.Anchor is null)
        {
            if (reportsAtAnchor)
            {
                state.Anchor = new Anchor(report.Position, report.ReportedAt);
            }
            else if (state.Slow is { } slow && report.ReportedAt - slow.Since >= _options.SlowFor)
            {
                state.Anchor = new Anchor(slow.Position, slow.Since);
            }
        }
        else if (!reportsAtAnchor && state.Slow is null)
        {
            state.Anchor = null;
        }

        if (state.Anchor is { } anchor)
        {
            TakeDrag(anchor, report);
        }
    }

    // While anchored, a short burst of speed, as when a vessel swings, doesn't end the slow time.
    private void TakeSpeed(State state, AnchorWatchVessel report)
    {
        if (report.SpeedOverGround is not { } speed)
        {
            return;
        }

        if (speed < _options.SlowSpeed)
        {
            state.Slow ??= (report.Position, report.ReportedAt);
            state.FasterSince = null;
            return;
        }

        state.FasterSince ??= report.ReportedAt;
        if (state.Anchor is null || report.ReportedAt - state.FasterSince >= _options.FasterFor)
        {
            state.Slow = null;
        }
    }

    private void TakeDrag(Anchor anchor, AnchorWatchVessel report)
    {
        if (Distance(anchor, report) > Radius(anchor, report))
        {
            anchor.InsideSince = null;
            anchor.OutsideSince ??= report.ReportedAt;
            anchor.IsDragging |= report.ReportedAt - anchor.OutsideSince >= _options.DragFor;
            return;
        }

        anchor.InsideSince ??= report.ReportedAt;
        if (!anchor.IsDragging || report.ReportedAt - anchor.InsideSince >= _options.DragFor)
        {
            (anchor.OutsideSince, anchor.IsDragging) = (null, false);
        }
    }

    private AnchoredVessel? ToAnchored(State state)
    {
        if (state is not { Anchor: { } anchor, Report: { } report } || _areas.Areas.Count == 0)
        {
            return null;
        }

        var at = anchor.IsDragging ? report.Position : anchor.Position;
        var locations = _areas.Locate(at);
        if (locations.Count == 0 && anchor.IsDragging)
        {
            locations = _areas.Locate(anchor.Position);
        }

        if (locations.Count == 0)
        {
            return null;
        }

        if (anchor.Place is not { } place || place.At != at || !ReferenceEquals(place.Grounds, _grounds))
        {
            // Charts put anchorages inside harbour fairways; anchoring there is allowed.
            var anchorage = _grounds.AnchorageAt(at);
            anchor.Place = place = new Place(
                at, _grounds, anchorage, anchorage is null ? _grounds.FairwayAt(at) : null, _grounds.IsAtBerth(anchor.Position, _options.BerthMargin));
        }

        // A vessel that stops at a berth without reporting Moored is alongside.
        if (place.IsAtBerth && !report.ReportsAtAnchor)
        {
            return null;
        }

        _areasWithAnchorage ??= [.. _areas.Areas.Where(_grounds.HasAnchorageIn).Select(a => a.Id)];
        return new AnchoredVessel
        {
            Report = report,
            Locations = locations,
            AnchorPosition = anchor.Position,
            AnchoredAt = anchor.Since,
            SwingRadius = Radius(anchor, report),
            IsSwingRadiusSet = anchor.Radius is not null,
            DistanceFromAnchor = Distance(anchor, report),
            DraggingSince = anchor.IsDragging ? anchor.OutsideSince : null,
            Anchorage = place.Anchorage,
            IsOutsideAnchorage = place.Anchorage is null && locations.Any(l => _areasWithAnchorage.Contains(l.Area.Id)),
            Fairway = place.Fairway,
        };
    }

    private Length Radius(Anchor anchor, AnchorWatchVessel report) => anchor.Radius
        ?? Length.FromMetres((report.Vessel.Length?.TotalMetres ?? 0) + _options.ScopeAllowance.TotalMetres);

    private static Length Distance(Anchor anchor, AnchorWatchVessel report) =>
        Length.FromMetres(Wgs84Geodesy.GeodesicDistanceMetres(anchor.Position, report.Position));

    private sealed record Place(GeoPosition At, AnchorGrounds Grounds, AnchorGround? Anchorage, AnchorGround? Fairway, bool IsAtBerth);

    private sealed class Anchor(GeoPosition position, DateTimeOffset since)
    {
        public GeoPosition Position { get; set; } = position;

        public DateTimeOffset Since { get; } = since;

        public Length? Radius { get; set; }

        public DateTimeOffset? OutsideSince { get; set; }

        public DateTimeOffset? InsideSince { get; set; }

        public bool IsDragging { get; set; }

        public Place? Place { get; set; }
    }

    private sealed class State
    {
        public DateTimeOffset HeardAt { get; set; }

        public AnchorWatchVessel? Report { get; set; }

        public Anchor? Anchor { get; set; }

        public (GeoPosition Position, DateTimeOffset Since)? Slow { get; set; }

        public DateTimeOffset? FasterSince { get; set; }
    }
}
