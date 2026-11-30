namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// Each map's view time: the time it draws at, whether it follows now, and
/// the window-wide time link (split map step 3 §2.1 and §2.3, D23, #1797).
/// </summary>
/// <remarks>
/// <para>
/// It follows <see cref="MapViews"/>, as <see cref="MapDatasetVisibility"/>
/// does: a map that opens copies the active map's time, mode and live offset
/// in <see cref="MapViews.ViewSeeding"/>, before the loader catches its
/// session up, and so joins the link at a zero offset; a map that closes is
/// dropped; when the split closes the surviving map keeps its own time. Before
/// the first map opens, and after the last one closes, one time stands for
/// "the map".
/// </para>
/// <para>
/// <b>Linked</b> (the default), the maps keep fixed offsets from each other:
/// <see cref="SetTime"/> and <see cref="Step"/> move every map by the same
/// amount, <see cref="GoLive"/> makes every map Live at now plus its offset,
/// and pinning one pins them all. <see cref="SetTimeAlone"/> moves one map
/// alone and so re-captures its offset (Q3). <b>Unlinked</b>, each call moves
/// only its map.
/// </para>
/// <para>
/// A move is applied to every map it touches before any event is raised, and
/// an event a handler causes is raised after the ones already queued, so a
/// handler that sets a time again (Follow passage, say) never sees a
/// half-applied move or re-enters one. Times aren't saved (Q7).
/// </para>
/// <para>
/// Calls that take a <c>map</c> treat <see langword="null"/> as the active map
/// (Q6). Reads of a map that isn't open fall back to the active map; writes
/// to one throw.
/// </para>
/// <para>Use it on the UI thread. Its one-minute Live tick is dispatched there.</para>
/// </remarks>
internal sealed class MapTimes : IDisposable
{
    private readonly MapViews _views;
    private readonly TimelineRange _range;
    private readonly TimeProvider _clock;
    private readonly ITimer _tick;
    private readonly Dictionary<MapViewId, State> _maps = [];
    private readonly Queue<(Kind Kind, MapViewId? Map)> _pending = new();
    private State _detached = new();
    private bool _raising;
    private bool _wasActive;
    private bool _hadViewTime;
    private bool _disposed;

    /// <summary>Starts following <paramref name="views"/> and <paramref name="range"/>.</summary>
    /// <param name="views">The maps in the window.</param>
    /// <param name="range">The loaded range: a first timed dataset, or open-ended predictions, start the view time.</param>
    /// <param name="clock">The app's clock: what now is.</param>
    /// <param name="dispatch">Runs the Live tick on the UI thread.</param>
    public MapTimes(MapViews views, TimelineRange range, TimeProvider clock, Action<Action> dispatch)
    {
        ArgumentNullException.ThrowIfNull(views);
        ArgumentNullException.ThrowIfNull(range);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(dispatch);
        _views = views;
        _range = range;
        _clock = clock;

        foreach (var view in views.All)
            _maps[view.Id] = new State();
        _views.ViewSeeding += OnViewSeeding;
        _views.ViewRemoved += OnViewRemoved;
        _views.ActiveChanged += OnActiveChanged;
        _range.RangeChanged += OnRangeChanged;

        // Now moves by the minute: a Live map follows it (#706, #713).
        _tick = clock.CreateTimer(_ => dispatch(Tick), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));

        // A range that already has a view time starts it now.
        OnRangeChanged();
    }

    /// <summary>The loaded range the times are read against.</summary>
    public TimelineRange Range => _range;

    /// <summary>The maps whose times this keeps.</summary>
    public MapViews Views => _views;

    /// <summary>The active map's id, or <see langword="null"/> when no map is open.</summary>
    public MapViewId? ActiveMap => _views.ActiveId;

    /// <summary>Whether the maps' times are linked (D23). Times start linked.</summary>
    public bool IsLinked { get; private set; } = true;

    /// <summary>Raised with the map whose time moved, or <see langword="null"/> while no map is open.</summary>
    public event EventHandler<MapViewId?>? TimeChanged;

    /// <summary>Raised with the map whose <see cref="ModeOf"/> changed, or <see langword="null"/> while no map is open.</summary>
    public event EventHandler<MapViewId?>? ModeChanged;

    /// <summary>Raised when <see cref="IsLinked"/> changes.</summary>
    public event EventHandler? LinkChanged;

    /// <summary>Raised after the active map changes, once its time can be read.</summary>
    public event EventHandler? ActiveMapChanged;

    /// <summary>
    /// The time <paramref name="map"/> draws at, or <see langword="null"/>
    /// while there's no view time (no timed dataset and no open-ended
    /// predictions).
    /// </summary>
    /// <param name="map">The map; <see langword="null"/> for the active map.</param>
    /// <returns>The time.</returns>
    public DateTime? TimeOf(MapViewId? map) => _range.HasViewTime ? Resolve(map).Current : null;

    /// <summary>
    /// The time <paramref name="map"/> draws at as an instant: its
    /// <see cref="TimeOf"/>, or now while there's no view time (as
    /// <see cref="IViewTime.Current"/> reads it).
    /// </summary>
    /// <param name="map">The map; <see langword="null"/> for the active map.</param>
    /// <returns>The instant.</returns>
    public DateTimeOffset CurrentOf(MapViewId? map) => TimeOf(map) is { } t
        ? new DateTimeOffset(t.Kind == DateTimeKind.Local ? t.ToUniversalTime() : DateTime.SpecifyKind(t, DateTimeKind.Utc))
        : _clock.GetUtcNow();

    /// <summary>Whether <paramref name="map"/> follows now or stays where it was put.</summary>
    /// <param name="map">The map; <see langword="null"/> for the active map.</param>
    /// <returns>The mode.</returns>
    public TimeMode ModeOf(MapViewId? map) => Resolve(map).Mode;

    /// <summary>
    /// How far a Live <paramref name="map"/> is from now ("Live +6 h", D24);
    /// zero while it's pinned.
    /// </summary>
    /// <param name="map">The map; <see langword="null"/> for the active map.</param>
    /// <returns>The offset.</returns>
    public TimeSpan LiveOffsetOf(MapViewId? map) => Resolve(map).LiveOffset;

    /// <summary>
    /// <paramref name="map"/>'s offset from the active map: what the link
    /// keeps while <see cref="IsLinked"/>.
    /// </summary>
    /// <param name="map">The map.</param>
    /// <returns>The offset; zero for the active map.</returns>
    public TimeSpan OffsetOf(MapViewId map) => Resolve(map).Current - Resolve(null).Current;

    /// <summary>
    /// Whether <paramref name="changed"/>, as an event names it, is the map a
    /// reader of <paramref name="reader"/> reads (one map's time can stand for
    /// another's that isn't open).
    /// </summary>
    /// <param name="changed">The map an event named.</param>
    /// <param name="reader">The map read; <see langword="null"/> for the active map.</param>
    /// <returns><see langword="true"/> when both resolve to the same map.</returns>
    public bool IsSameMap(MapViewId? changed, MapViewId? reader) =>
        ReferenceEquals(Resolve(changed), Resolve(reader));

    /// <summary>
    /// Pins <paramref name="map"/> at <paramref name="time"/>: a scrub, a step,
    /// a jump to data. While linked every map moves by the same amount and is
    /// pinned (O4). The time isn't clamped to the loaded range.
    /// </summary>
    /// <param name="map">The map; <see langword="null"/> for the active map.</param>
    /// <param name="time">The time.</param>
    public void SetTime(MapViewId? map, DateTime time)
    {
        var target = ResolveForWrite(map);
        if (!IsLinked)
        {
            Pin(target, time);
        }
        else
        {
            var delta = time - target.Current;
            foreach (var state in LinkedStates())
                Pin(state, ReferenceEquals(state, target) ? time : state.Current + delta);
        }
        Raise();
    }

    /// <summary>
    /// Moves <paramref name="map"/> by <paramref name="delta"/>, as
    /// <see cref="SetTime"/> does. A Sample or Data step passes the delta to
    /// the stepped map's next sample, so that map snaps and, while linked,
    /// the others move by the same delta (Q2).
    /// </summary>
    /// <param name="map">The map; <see langword="null"/> for the active map.</param>
    /// <param name="delta">How far.</param>
    public void Step(MapViewId? map, TimeSpan delta) =>
        SetTime(map, ResolveForWrite(map).Current + delta);

    /// <summary>
    /// Pins <paramref name="map"/> alone at <paramref name="time"/>, linked or
    /// not: the time chip's jumps and an Alt-drag of its cursor (Q3). While
    /// linked this re-captures its offset, and the other maps, which share
    /// its mode, are pinned where they are.
    /// </summary>
    /// <param name="map">The map; <see langword="null"/> for the active map.</param>
    /// <param name="time">The time.</param>
    public void SetTimeAlone(MapViewId? map, DateTime time)
    {
        var target = ResolveForWrite(map);
        if (IsLinked)
        {
            foreach (var state in LinkedStates())
                Pin(state, state.Current);
        }
        Pin(target, time);
        Raise();
    }

    /// <summary>
    /// Makes <paramref name="map"/> Live at now. While linked every map goes
    /// Live, each at now plus its offset from <paramref name="map"/> (D24).
    /// </summary>
    /// <param name="map">The map; <see langword="null"/> for the active map.</param>
    public void GoLive(MapViewId? map)
    {
        var target = ResolveForWrite(map);
        var now = Now;
        if (!IsLinked)
        {
            Live(target, TimeSpan.Zero, now);
        }
        else
        {
            var reference = target.Current;
            foreach (var state in LinkedStates())
                Live(state, ReferenceEquals(state, target) ? TimeSpan.Zero : state.Current - reference, now);
        }
        Raise();
    }

    /// <summary>
    /// Links or unlinks the maps' times. Linking captures every map's offset
    /// from the active map, and the maps take the active map's mode; a map
    /// that goes Live keeps its time as its offset from now. Unlinking keeps
    /// every map where it is.
    /// </summary>
    /// <param name="linked">Link or unlink.</param>
    public void SetLinked(bool linked)
    {
        if (IsLinked == linked)
            return;
        IsLinked = linked;
        if (linked)
        {
            var active = Resolve(null);
            var now = Now;
            foreach (var state in LinkedStates())
            {
                if (active.Mode == TimeMode.Pinned)
                    Pin(state, state.Current);
                else if (state.Mode == TimeMode.Pinned)
                    Live(state, active.LiveOffset + (state.Current - active.Current), now);
            }
        }
        _pending.Enqueue((Kind.Link, null));
        Raise();
    }

    /// <summary>
    /// Puts each map in <paramref name="offsets"/> at the active map's time
    /// plus its offset, in the active map's mode: pinned there, or Live at
    /// that offset from now (MCP <c>set_time_link</c>, split map step 3 §2.10).
    /// The active map doesn't move; while linked the link keeps the offsets
    /// from then on.
    /// </summary>
    /// <param name="offsets">Each map's offset from the active map.</param>
    /// <exception cref="ArgumentException">A map isn't open, or the active map is given a non-zero offset.</exception>
    public void SetOffsets(IReadOnlyDictionary<MapViewId, TimeSpan> offsets)
    {
        ArgumentNullException.ThrowIfNull(offsets);
        var active = Resolve(null);
        var targets = new List<(State State, TimeSpan Offset)>(offsets.Count);
        foreach (var (map, offset) in offsets)
        {
            var state = ResolveForWrite(map);
            if (ReferenceEquals(state, active))
            {
                if (offset != TimeSpan.Zero)
                    throw new ArgumentException($"Map '{map}' is the active map; its offset is zero.", nameof(offsets));
                continue;
            }
            targets.Add((state, offset));
        }

        var now = Now;
        foreach (var (state, offset) in targets)
        {
            if (active.Mode == TimeMode.Live)
                Live(state, active.LiveOffset + offset, now);
            else
                Pin(state, active.Current + offset);
        }
        Raise();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _tick.Dispose();
        _views.ViewSeeding -= OnViewSeeding;
        _views.ViewRemoved -= OnViewRemoved;
        _views.ActiveChanged -= OnActiveChanged;
        _range.RangeChanged -= OnRangeChanged;
    }

    private DateTime Now => _clock.GetUtcNow().UtcDateTime;

    private IEnumerable<State> LinkedStates() => _maps.Count == 0 ? [_detached] : _maps.Values;

    private State Resolve(MapViewId? map)
    {
        if (map is { } id && _maps.TryGetValue(id, out var state))
            return state;
        if (_views.ActiveId is { } active && _maps.TryGetValue(active, out var activeState))
            return activeState;
        return _maps.Count == 0 ? _detached : _maps.Values.First();
    }

    private State ResolveForWrite(MapViewId? map)
    {
        if (map is { } id && !_maps.ContainsKey(id) && _maps.Count > 0)
            throw new ArgumentException($"No map '{id}' is open.", nameof(map));
        return Resolve(map);
    }

    private MapViewId? KeyOf(State state)
    {
        foreach (var (id, candidate) in _maps)
        {
            if (ReferenceEquals(candidate, state))
                return id;
        }
        return null;
    }

    private void Pin(State state, DateTime time)
    {
        SetMode(state, TimeMode.Pinned);
        state.LiveOffset = TimeSpan.Zero;
        SetCurrent(state, time);
    }

    private void Live(State state, TimeSpan offset, DateTime now)
    {
        SetMode(state, TimeMode.Live);
        state.LiveOffset = offset;
        SetCurrent(state, now + offset);
    }

    private void SetMode(State state, TimeMode mode)
    {
        if (state.Mode == mode)
            return;
        state.Mode = mode;
        _pending.Enqueue((Kind.Mode, KeyOf(state)));
    }

    private void SetCurrent(State state, DateTime time, bool force = false)
    {
        if (state.Current == time && !force)
            return;
        state.Current = time;
        _pending.Enqueue((Kind.Time, KeyOf(state)));
    }

    private void Raise()
    {
        // A handler that moves a time again queues its events behind these
        // instead of raising them inside this loop (no re-entry).
        if (_raising)
            return;
        _raising = true;
        try
        {
            while (_pending.TryDequeue(out var change))
            {
                switch (change.Kind)
                {
                    case Kind.Time:
                        TimeChanged?.Invoke(this, change.Map);
                        break;
                    case Kind.Mode:
                        ModeChanged?.Invoke(this, change.Map);
                        break;
                    case Kind.Link:
                        LinkChanged?.Invoke(this, EventArgs.Empty);
                        break;
                    case Kind.Active:
                        ActiveMapChanged?.Invoke(this, EventArgs.Empty);
                        break;
                }
            }
        }
        finally
        {
            _raising = false;
        }
    }

    private void Tick()
    {
        if (_disposed)
            return;
        var now = Now;
        foreach (var state in LinkedStates().ToArray())
        {
            if (state.Mode == TimeMode.Live)
                SetCurrent(state, now + state.LiveOffset);
        }
        Raise();
    }

    private void OnRangeChanged()
    {
        var isActive = _range.IsActive;
        var hasViewTime = _range.HasViewTime;
        var becameActive = isActive && !_wasActive;
        var startedOpenEnded = hasViewTime && !_hadViewTime && !isActive;
        _wasActive = isActive;
        _hadViewTime = hasViewTime;
        if (!becameActive && !startedOpenEnded)
            return;

        // The view time starts: a pinned map at the first sample (the
        // session's clock starts there), a Live map at now, each keeping its
        // offset from the active map. Open-ended predictions alone start
        // every map Live (D14). Loading or replacing a dataset while the
        // range is active changes neither the times nor the modes (#713).
        var now = Now;
        var reference = Resolve(null).Current;
        var start = _range.MinTime ?? now;
        foreach (var state in LinkedStates())
        {
            var offset = state.Current - reference;
            if (startedOpenEnded && state.Mode == TimeMode.Pinned)
            {
                SetMode(state, TimeMode.Live);
                state.LiveOffset = offset;
            }
            // Every map is told, even one whose time didn't move: the
            // sessions' clocks only start now.
            SetCurrent(state, state.Mode == TimeMode.Live ? now + state.LiveOffset : start + offset, force: true);
        }
        Raise();
    }

    private void OnViewSeeding(object? sender, IMapViewCapabilities view)
    {
        var source = _views.Active is { } active && active.Id != view.Id && _maps.TryGetValue(active.Id, out var activeState)
            ? activeState
            : _maps.Count == 0 ? _detached : _maps.Values.First();
        _maps[view.Id] = source.Copy();
    }

    private void OnViewRemoved(object? sender, IMapViewCapabilities view)
    {
        if (!_maps.Remove(view.Id, out var removed))
            return;
        // The last map closed: its time stands for "the map" until one opens.
        if (_maps.Count == 0)
            _detached = removed;
    }

    private void OnActiveChanged(object? sender, EventArgs e)
    {
        _pending.Enqueue((Kind.Active, null));
        Raise();
    }

    private enum Kind
    {
        Time,
        Mode,
        Link,
        Active,
    }

    private sealed class State
    {
        public DateTime Current { get; set; }

        public TimeMode Mode { get; set; } = TimeMode.Pinned;

        public TimeSpan LiveOffset { get; set; }

        public State Copy() => new() { Current = Current, Mode = Mode, LiveOffset = LiveOffset };
    }
}

/// <summary>Whether a map's view time follows now or stays where it was put (#713).</summary>
internal enum TimeMode
{
    /// <summary>The view time was chosen (scrub, step, jump) and stays there.</summary>
    Pinned,

    /// <summary>The view time is now and moves on with the clock.</summary>
    Live,
}
