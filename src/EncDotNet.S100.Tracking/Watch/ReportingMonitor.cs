using System.Globalization;
using EncDotNet.S100.DataModel;

namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// Follows vessels through a watch: finds the reporting lines they cross and
/// the watch areas they enter and leave, keeps the report items the operator
/// answers, and records it all in a <see cref="TrafficLog"/>.
/// </summary>
/// <remarks>
/// <para>
/// The reporting monitor of the shore watch design (design note
/// <c>vts-watch-ux.md</c>, P4). A host feeds it each vessel's positions with
/// <see cref="Observe"/>, calls <see cref="Update"/> on a clock so due items
/// become overdue, and passes on the operator's answers with
/// <see cref="Answer"/>.
/// </para>
/// <para>
/// A crossing is found from two consecutive positions of a vessel, with
/// <see cref="ReportingLine.Cross"/>. It makes a <see cref="ReportItem"/>
/// when its direction reports and the line's <see cref="ReportingLine.Rule"/>
/// covers the vessel, unless the vessel already has an open item for that
/// line. Every crossing is logged, whether or not it makes an item.
/// </para>
/// <para>
/// A vessel's first position, a position more than <see cref="MaximumGap"/>
/// after the one before, and the first position after <see cref="Areas"/>
/// changes find no crossing and log no entry or exit: they only set where the
/// vessel is. Positions older than the vessel's last are ignored.
/// </para>
/// <para>
/// The monitor is safe to use from several threads. Its events are raised on
/// the calling thread, outside its lock.
/// </para>
/// </remarks>
public sealed class ReportingMonitor
{
    /// <summary>The longest step between two positions that still counts as a track by default: ten minutes.</summary>
    public static readonly TimeSpan DefaultMaximumGap = TimeSpan.FromMinutes(10);

    private readonly Lock _gate = new();
    private readonly Dictionary<TargetId, VesselState> _vessels = [];
    private readonly List<ReportItem> _items = [];
    private WatchAreaSet _areas;
    private TimeSpan _maximumGap = DefaultMaximumGap;
    private long _nextItem;

    /// <summary>A monitor.</summary>
    /// <param name="areas">The watch areas, with their reporting lines; <see langword="null"/> for none.</param>
    /// <param name="log">The log to record in; <see langword="null"/> for a new one.</param>
    public ReportingMonitor(WatchAreaSet? areas = null, TrafficLog? log = null)
    {
        _areas = areas ?? WatchAreaSet.Empty;
        Log = log ?? new TrafficLog();
    }

    /// <summary>Raised after items are added, change state or are removed.</summary>
    public event EventHandler<ReportItemsChangedEventArgs>? ItemsChanged;

    /// <summary>The watch areas, with their reporting lines. Setting it keeps the items and the log.</summary>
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
                _areas = value;
            }
        }
    }

    /// <summary>The longest step between two positions of a vessel that still finds crossings. Defaults to <see cref="DefaultMaximumGap"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The time isn't positive.</exception>
    public TimeSpan MaximumGap
    {
        get
        {
            lock (_gate)
            {
                return _maximumGap;
            }
        }

        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero);
            lock (_gate)
            {
                _maximumGap = value;
            }
        }
    }

    /// <summary>The traffic log the monitor records in.</summary>
    public TrafficLog Log { get; }

    /// <summary>The report items, open and answered, in the order they were made; a snapshot.</summary>
    public IReadOnlyList<ReportItem> Items
    {
        get
        {
            lock (_gate)
            {
                return _items.ToArray();
            }
        }
    }

    /// <summary>The report item with an id, or <see langword="null"/>.</summary>
    /// <param name="itemId">The item id.</param>
    /// <returns>The item, or <see langword="null"/>.</returns>
    public ReportItem? Find(string itemId)
    {
        ArgumentNullException.ThrowIfNull(itemId);
        lock (_gate)
        {
            var index = IndexOf(itemId);
            return index < 0 ? null : _items[index];
        }
    }

    /// <summary>Takes a vessel's latest position.</summary>
    /// <param name="vessel">The vessel, with the facts its lines' rules ask about.</param>
    /// <param name="position">Its position.</param>
    /// <param name="time">When it was there.</param>
    /// <returns>What the position logged: crossings, entries and exits, in time order; empty when none.</returns>
    public IReadOnlyList<TrafficLogEntry> Observe(ReportingVessel vessel, GeoPosition position, DateTimeOffset time)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        var logged = new List<TrafficLogEntry>();
        var added = new List<ReportItem>();
        lock (_gate)
        {
            var areas = _areas;
            var inside = new Dictionary<string, WatchLocation>(StringComparer.Ordinal);
            foreach (var location in areas.Locate(position))
            {
                inside[location.Area.Id] = location;
            }

            if (!_vessels.TryGetValue(vessel.Id, out var state))
            {
                _vessels[vessel.Id] = new VesselState(position, time, areas, inside);
                return [];
            }

            if (time < state.Time)
            {
                return [];
            }

            if (ReferenceEquals(state.Areas, areas))
            {
                if (time - state.Time <= _maximumGap)
                {
                    Cross(vessel, state, position, time, areas, logged, added);
                }

                EnterAndExit(vessel, state, position, time, inside, logged);
            }

            _vessels[vessel.Id] = new VesselState(position, time, areas, inside);
        }

        foreach (var entry in logged)
        {
            Log.Add(entry);
        }

        if (added.Count > 0)
        {
            ItemsChanged?.Invoke(this, new ReportItemsChangedEventArgs(added, [], []));
        }

        return logged;
    }

    /// <summary>Makes due items whose time is up overdue.</summary>
    /// <param name="now">The time now.</param>
    /// <returns>The items that became overdue, as they now are; empty when none.</returns>
    public IReadOnlyList<ReportItem> Update(DateTimeOffset now)
    {
        var changed = new List<ReportItem>();
        lock (_gate)
        {
            for (var i = 0; i < _items.Count; i++)
            {
                var item = _items[i];
                if (item.State == ReportItemState.Due && now >= item.DueBy)
                {
                    _items[i] = item with { State = ReportItemState.Overdue };
                    changed.Add(_items[i]);
                }
            }
        }

        if (changed.Count > 0)
        {
            ItemsChanged?.Invoke(this, new ReportItemsChangedEventArgs([], changed, []));
        }

        return changed;
    }

    /// <summary>
    /// Records the operator's answer to an item, and logs it. An answered
    /// item can be answered again, to correct it.
    /// </summary>
    /// <param name="itemId">The item id.</param>
    /// <param name="answer">The answer.</param>
    /// <param name="time">When the operator answered.</param>
    /// <returns>The item as it now is, or <see langword="null"/> when the monitor has no item by that id.</returns>
    public ReportItem? Answer(string itemId, ReportAnswer answer, DateTimeOffset time)
    {
        ArgumentNullException.ThrowIfNull(itemId);
        ReportItem answered;
        lock (_gate)
        {
            var index = IndexOf(itemId);
            if (index < 0)
            {
                return null;
            }

            var state = answer == ReportAnswer.Reported ? ReportItemState.Reported : ReportItemState.NotRequired;
            answered = _items[index] with { State = state, AnsweredAt = time };
            _items[index] = answered;
        }

        Log.Add(new TrafficLogEntry
        {
            Time = time,
            Kind = TrafficLogEntryKind.ReportAnswered,
            VesselId = answered.Vessel.Id,
            VesselName = answered.Vessel.Name,
            AreaId = answered.Area.Id,
            AreaName = answered.Area.Name,
            SectorName = answered.Sector?.Name,
            LineId = answered.Line.Id,
            LineName = answered.Line.Name,
            Answer = answer,
            ReportItemId = answered.Id,
        });
        ItemsChanged?.Invoke(this, new ReportItemsChangedEventArgs([], [answered], []));
        return answered;
    }

    /// <summary>Takes answered items off <see cref="Items"/>. The log keeps them.</summary>
    /// <returns>How many items were removed.</returns>
    public int RemoveAnswered()
    {
        List<string> removed = [];
        lock (_gate)
        {
            foreach (var item in _items)
            {
                if (!item.IsOpen)
                {
                    removed.Add(item.Id);
                }
            }

            _items.RemoveAll(item => !item.IsOpen);
        }

        if (removed.Count > 0)
        {
            ItemsChanged?.Invoke(this, new ReportItemsChangedEventArgs([], [], removed));
        }

        return removed.Count;
    }

    /// <summary>
    /// Forgets where a vessel was, such as when it is no longer heard: its
    /// next position finds no crossing. Its items stay.
    /// </summary>
    /// <param name="vesselId">The vessel.</param>
    public void Forget(TargetId vesselId)
    {
        lock (_gate)
        {
            _vessels.Remove(vesselId);
        }
    }

    private void Cross(
        ReportingVessel vessel,
        VesselState state,
        GeoPosition position,
        DateTimeOffset time,
        WatchAreaSet areas,
        List<TrafficLogEntry> logged,
        List<ReportItem> added)
    {
        var crossings = new List<(WatchArea Area, ReportingLine Line, ReportingLineCrossing Crossing)>();
        foreach (var area in areas.Areas)
        {
            foreach (var line in area.ReportingLines)
            {
                if (line.Cross(state.Position, position) is { } crossing)
                {
                    crossings.Add((area, line, crossing));
                }
            }
        }

        crossings.Sort((a, b) => a.Crossing.Fraction.CompareTo(b.Crossing.Fraction));
        foreach (var (area, line, crossing) in crossings)
        {
            var crossedAt = state.Time + (time - state.Time) * crossing.Fraction;
            var sector = area.SectorAt(crossing.Position);
            var required = crossing.Reports && line.Rule.Applies(vessel.Length, vessel.ShipType);
            string? itemId = null;
            if (required)
            {
                var open = _items.Find(i => i.IsOpen && i.Vessel.Id == vessel.Id
                    && string.Equals(i.Area.Id, area.Id, StringComparison.Ordinal)
                    && string.Equals(i.Line.Id, line.Id, StringComparison.Ordinal));
                if (open is null)
                {
                    var item = new ReportItem
                    {
                        Id = "report-" + (++_nextItem).ToString(CultureInfo.InvariantCulture),
                        Vessel = vessel,
                        Area = area,
                        Line = line,
                        Sector = sector,
                        CrossedAt = crossedAt,
                        Position = crossing.Position,
                        Course = crossing.Course,
                        From = crossing.From,
                        State = ReportItemState.Due,
                    };
                    _items.Add(item);
                    added.Add(item);
                    itemId = item.Id;
                }
                else
                {
                    itemId = open.Id;
                }
            }

            logged.Add(new TrafficLogEntry
            {
                Time = crossedAt,
                Kind = TrafficLogEntryKind.LineCrossed,
                VesselId = vessel.Id,
                VesselName = vessel.Name,
                AreaId = area.Id,
                AreaName = area.Name,
                SectorName = sector?.Name,
                LineId = line.Id,
                LineName = line.Name,
                Position = crossing.Position,
                Course = crossing.Course,
                ReportRequired = required,
                ReportItemId = itemId,
            });
        }
    }

    private static void EnterAndExit(
        ReportingVessel vessel,
        VesselState state,
        GeoPosition position,
        DateTimeOffset time,
        Dictionary<string, WatchLocation> inside,
        List<TrafficLogEntry> logged)
    {
        foreach (var (id, was) in state.Inside)
        {
            if (!inside.ContainsKey(id))
            {
                logged.Add(AreaEntry(TrafficLogEntryKind.AreaExited, vessel, was.Area, null, position, time));
            }
        }

        foreach (var (id, now) in inside)
        {
            if (!state.Inside.ContainsKey(id))
            {
                logged.Add(AreaEntry(TrafficLogEntryKind.AreaEntered, vessel, now.Area, now.Sector, position, time));
            }
        }
    }

    private static TrafficLogEntry AreaEntry(
        TrafficLogEntryKind kind,
        ReportingVessel vessel,
        WatchArea area,
        WatchSector? sector,
        GeoPosition position,
        DateTimeOffset time) => new()
        {
            Time = time,
            Kind = kind,
            VesselId = vessel.Id,
            VesselName = vessel.Name,
            AreaId = area.Id,
            AreaName = area.Name,
            SectorName = sector?.Name,
            Position = position,
        };

    private int IndexOf(string itemId) =>
        _items.FindIndex(i => string.Equals(i.Id, itemId, StringComparison.Ordinal));

    private sealed record VesselState(
        GeoPosition Position,
        DateTimeOffset Time,
        WatchAreaSet Areas,
        Dictionary<string, WatchLocation> Inside);
}
