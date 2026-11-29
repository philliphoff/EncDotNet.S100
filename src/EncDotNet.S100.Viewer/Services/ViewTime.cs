using System.ComponentModel;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// A view time a consumer reads: what a route's ETAs run from when the route
/// has no departure (handoff decision 2), the time a navigational warning's
/// status is read at (#932), the time a pick reports at. Each map has its own
/// (split map step 3 §2.1); the kinds say whose: <see cref="MapViewTime"/>,
/// <see cref="ActiveViewTime"/> and <see cref="PickedViewTime"/>.
/// </summary>
internal interface IViewTime
{
    /// <summary>The view time, or now while there's none.</summary>
    DateTimeOffset Current { get; }

    /// <summary>The view time, or <see langword="null"/> while there's none (no timed dataset and no open-ended predictions).</summary>
    DateTime? Time { get; }

    /// <summary>Raised when <see cref="Current"/> or <see cref="Time"/> may have moved.</summary>
    event EventHandler? Changed;
}

/// <summary>
/// An <see cref="IViewTime"/> that is always now and has no view time. Used
/// where there is no Timeline, such as in headless hosts.
/// </summary>
internal sealed class ClockViewTime(TimeProvider clock) : IViewTime
{
    /// <inheritdoc />
    public DateTimeOffset Current => clock.GetUtcNow();

    /// <inheritdoc />
    public DateTime? Time => null;

    /// <inheritdoc />
    public event EventHandler? Changed { add { } remove { } }
}

/// <summary>
/// One map's view time from <see cref="MapTimes"/>, as a map it follows sees
/// it. <see cref="Changed"/> is raised when that map's time moves, when the
/// range starts or ends the view time, and when the map it follows changes to
/// one at another time. With no view time, <see cref="Current"/> is now.
/// </summary>
internal abstract class FollowedViewTime : IViewTime, IDisposable
{
    private (DateTime? Time, TimeMode Mode) _last;
    private bool _disposed;

    /// <summary>Starts following <paramref name="times"/>.</summary>
    /// <param name="times">Each map's time.</param>
    /// <param name="clock">What now is while there's no view time.</param>
    protected FollowedViewTime(MapTimes times, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(times);
        ArgumentNullException.ThrowIfNull(clock);
        Times = times;
        Clock = clock;
        Times.TimeChanged += OnTimeChanged;
        Times.ModeChanged += OnModeChanged;
        Times.Range.RangeChanged += OnRangeChanged;
    }

    /// <summary>Each map's time: the Timeline's other panes' cursors and the link read it (D21, D23).</summary>
    public MapTimes Times { get; }

    /// <summary>The app's clock: what now is, and what a Live map follows.</summary>
    public TimeProvider Clock { get; }

    /// <summary>The map read; <see langword="null"/> for the active map.</summary>
    public abstract MapViewId? Map { get; }

    /// <summary>
    /// The map read, with the active map named: <see cref="Map"/>, or the
    /// active map's id; <see langword="null"/> while no map is open.
    /// </summary>
    public MapViewId? ResolvedMap => Map ?? Times.ActiveMap;

    /// <inheritdoc />
    public DateTimeOffset Current => Time is { } t
        ? new DateTimeOffset(t.Kind == DateTimeKind.Local ? t.ToUniversalTime() : DateTime.SpecifyKind(t, DateTimeKind.Utc))
        : Clock.GetUtcNow();

    /// <inheritdoc />
    public DateTime? Time => Times.TimeOf(Map);

    /// <summary>Whether the map read follows now or stays where it was put.</summary>
    public TimeMode Mode => Times.ModeOf(Map);

    /// <summary>How far the map read is from now while Live (D24).</summary>
    public TimeSpan LiveOffset => Times.LiveOffsetOf(Map);

    /// <summary>The loaded range the time is read against.</summary>
    public TimelineRange Range => Times.Range;

    /// <summary>
    /// Pins the map read at <paramref name="time"/>; while linked the other
    /// maps move by the same amount (<see cref="MapTimes.SetTime"/>).
    /// </summary>
    /// <param name="time">The time.</param>
    public void SetTime(DateTime time) => Times.SetTime(Map, time);

    /// <summary>Makes the map read Live; while linked the others too (<see cref="MapTimes.GoLive"/>).</summary>
    public void GoLive() => Times.GoLive(Map);

    /// <inheritdoc />
    public event EventHandler? Changed;

    /// <summary>Raised when <see cref="Mode"/> changes, or the map read changes to one in another mode.</summary>
    public event EventHandler? ModeChanged;

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Times.TimeChanged -= OnTimeChanged;
        Times.ModeChanged -= OnModeChanged;
        Times.Range.RangeChanged -= OnRangeChanged;
        OnDisposing();
    }

    /// <summary>Unsubscribes what a kind subscribed to.</summary>
    protected virtual void OnDisposing()
    {
    }

    /// <summary>
    /// The map read changed (the active map, the picked map): raises
    /// <see cref="Changed"/> and <see cref="ModeChanged"/> only when the new
    /// map's time or mode differs from the one last reported.
    /// </summary>
    protected void OnMapSwitched()
    {
        var previous = _last;
        _last = (Time, Mode);
        if (previous.Time != _last.Time)
            Changed?.Invoke(this, EventArgs.Empty);
        if (previous.Mode != _last.Mode)
            ModeChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Records the reading the next switch compares with; kinds call it once constructed.</summary>
    protected void Prime() => _last = (Time, Mode);

    private void OnTimeChanged(object? sender, MapViewId? map)
    {
        if (!Times.IsSameMap(map, Map))
            return;
        _last = (Time, Mode);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnModeChanged(object? sender, MapViewId? map)
    {
        if (!Times.IsSameMap(map, Map))
            return;
        _last = (Time, Mode);
        ModeChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnRangeChanged()
    {
        _last = (Time, Mode);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>One map's view time (split map step 3 §2.1): what that map draws at.</summary>
internal sealed class MapViewTime : FollowedViewTime
{
    private readonly MapViewId _map;

    /// <summary>Follows <paramref name="map"/>'s time.</summary>
    /// <param name="times">Each map's time.</param>
    /// <param name="clock">What now is while there's no view time.</param>
    /// <param name="map">The map.</param>
    public MapViewTime(MapTimes times, TimeProvider clock, MapViewId map)
        : base(times, clock)
    {
        _map = map;
        Prime();
    }

    /// <inheritdoc />
    public override MapViewId? Map => _map;
}

/// <summary>
/// The active map's view time (D6): what the Timeline, the Library, the
/// Legend, DEPTHS and the warnings panel read. With one map it's that map's.
/// </summary>
internal sealed class ActiveViewTime : FollowedViewTime
{
    /// <summary>Follows the active map's time.</summary>
    /// <param name="times">Each map's time.</param>
    /// <param name="clock">What now is while there's no view time.</param>
    public ActiveViewTime(MapTimes times, TimeProvider clock)
        : base(times, clock)
    {
        Times.ActiveMapChanged += OnActiveMapChanged;
        Prime();
    }

    /// <inheritdoc />
    public override MapViewId? Map => null;

    /// <inheritdoc />
    protected override void OnDisposing() => Times.ActiveMapChanged -= OnActiveMapChanged;

    private void OnActiveMapChanged(object? sender, EventArgs e) => OnMapSwitched();
}

/// <summary>
/// The view time of the map the open pick was made in (D11): what Object
/// information's values, charts and cards read. It follows
/// <see cref="PickReportViewModel.PickedMap"/>, and the active map while there's
/// no pick or the pick names no map.
/// </summary>
internal sealed class PickedViewTime : FollowedViewTime
{
    private PickReportViewModel? _pick;

    /// <summary>Follows the active map's time until <see cref="Follow"/> names the pick.</summary>
    /// <param name="times">Each map's time.</param>
    /// <param name="clock">What now is while there's no view time.</param>
    public PickedViewTime(MapTimes times, TimeProvider clock)
        : base(times, clock)
    {
        Times.ActiveMapChanged += OnActiveMapChanged;
        Prime();
    }

    /// <inheritdoc />
    public override MapViewId? Map => _pick?.PickedMap;

    /// <summary>
    /// Follows <paramref name="pick"/>'s picked map. The pick report is built
    /// from cards that read this time, so it's handed over once built.
    /// </summary>
    /// <param name="pick">The pick report.</param>
    public void Follow(PickReportViewModel pick)
    {
        ArgumentNullException.ThrowIfNull(pick);
        if (_pick is not null)
            _pick.PropertyChanged -= OnPickChanged;
        _pick = pick;
        _pick.PropertyChanged += OnPickChanged;
        OnMapSwitched();
    }

    /// <inheritdoc />
    protected override void OnDisposing()
    {
        Times.ActiveMapChanged -= OnActiveMapChanged;
        if (_pick is not null)
            _pick.PropertyChanged -= OnPickChanged;
    }

    // A pick without a map, or in a map that closed, follows the active map;
    // the switch is reported only when the time read differs.
    private void OnActiveMapChanged(object? sender, EventArgs e) => OnMapSwitched();

    private void OnPickChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PickReportViewModel.PickedMap))
            OnMapSwitched();
    }
}
