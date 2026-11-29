namespace EncDotNet.S100.Viewer.Services.PassageCheck;

/// <summary>
/// Follow passage (#904, handoff E3): while it's on, the view time is pinned
/// to the ETA at the profile cursor (or at the minimum UKC when there's no
/// cursor), so the S-104 and S-111 layers show what the ship meets there.
/// </summary>
/// <remarks>
/// <para>
/// Turning it on pins the Timeline. Turning it off leaves the view time
/// where it is. Choosing another time on the Timeline (a scrub, a step, Go
/// live) turns it off, as does turning Check passage off.
/// </para>
/// <para>
/// With the map split, it drives the time of the pane that was active when it
/// was turned on, and the time link moves the others (split map step 3 §2.9).
/// It turns off when that pane closes, or when that pane's time is set by
/// anything else, including a move of another pane while the times are linked.
/// </para>
/// <para>
/// A route without a departure is checked from the view time, so following
/// would move its own departure. Turning Follow passage on therefore sets
/// the route's departure to the one being checked first, as one undoable
/// edit.
/// </para>
/// </remarks>
internal sealed class FollowPassageService
{
    private readonly PassageCheckService _check;
    private readonly MapTimes _times;
    private DateTime? _applied;
    private MapViewId? _map;
    private bool _applying;

    /// <summary>Follows <paramref name="check"/>'s passage with the active map's time.</summary>
    /// <param name="check">Check passage.</param>
    /// <param name="times">Each map's view time; Follow passage sets the time of the map active when it was turned on (split map step 3 §2.9).</param>
    public FollowPassageService(PassageCheckService check, MapTimes times)
    {
        ArgumentNullException.ThrowIfNull(check);
        ArgumentNullException.ThrowIfNull(times);
        _check = check;
        _times = times;
        _check.Changed += (_, _) => OnCheckChanged();
        _times.TimeChanged += (_, map) =>
        {
            if (IsOn && _times.IsSameMap(map, _map) && _times.TimeOf(_map) is { } time)
                OnViewTimeChanged(time);
        };
        _times.ModeChanged += (_, map) =>
        {
            if (IsOn && _times.IsSameMap(map, _map) && _times.ModeOf(_map) == TimeMode.Live)
                SetOn(false);
        };
        _times.Views.ViewRemoved += (_, view) =>
        {
            if (IsOn && _map == view.Id)
                SetOn(false);
        };
    }

    /// <summary>Whether Follow passage is on.</summary>
    public bool IsOn { get; private set; }

    /// <summary>
    /// Whether Follow passage can be turned on: Check passage has a result
    /// with ETAs and some time-aware data is loaded.
    /// </summary>
    public bool CanFollow =>
        _times.Range.IsActive && _check.IsActive && _check.Report is { Clearance.Arrival: not null } && _check.Current is not null;

    /// <summary>The view time Follow passage last set, or <c>null</c>.</summary>
    public DateTime? FollowedTime => IsOn ? _applied : null;

    /// <summary>
    /// The map whose time Follow passage sets: the one active when it was
    /// turned on; <see langword="null"/> while it's off or no map is open.
    /// </summary>
    public MapViewId? FollowedMap => IsOn ? _map : null;

    /// <summary>Raised when <see cref="IsOn"/> or <see cref="CanFollow"/> may have changed.</summary>
    public event EventHandler? Changed;

    /// <summary>Turns Follow passage on or off.</summary>
    /// <param name="on">The new state.</param>
    /// <returns><c>false</c> when it can't be turned on (<see cref="CanFollow"/> is false).</returns>
    public bool SetOn(bool on)
    {
        if (on == IsOn)
            return !on || CanFollow;
        if (on && !CanFollow)
            return false;

        if (on && !_check.HasRouteDeparture && _check.Departure is { } departure)
            _check.SetDeparture(departure);

        IsOn = on;
        _map = on ? _times.ActiveMap : null;
        if (!on)
            _applied = null;
        Changed?.Invoke(this, EventArgs.Empty);
        if (on)
            Apply();
        return true;
    }

    private void OnCheckChanged()
    {
        if (IsOn && !_check.IsActive)
        {
            SetOn(false);
            return;
        }

        if (IsOn)
            Apply();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // Someone else chose a time: the user scrubbed or stepped, or an agent set it.
    private void OnViewTimeChanged(DateTime time)
    {
        if (IsOn && !_applying && _applied is { } applied && time != applied)
            SetOn(false);
    }

    /// <summary>The time the view should follow: the ETA at the cursor, else at the minimum.</summary>
    internal DateTimeOffset? Target()
    {
        if (_check.Current is not { } current)
            return null;
        if (_check.Cursor is { Eta: { } eta })
            return eta;
        return current.Result.Minimum is { HasEta: true } min ? min.Time : null;
    }

    private void Apply()
    {
        if (Target() is not { } target)
            return;
        var utc = target.UtcDateTime;
        if (_applied == utc && _times.TimeOf(_map) == utc)
            return;
        _applied = utc;
        _applying = true;
        try
        {
            _times.SetTime(_map, utc);
        }
        finally
        {
            _applying = false;
        }
    }
}
