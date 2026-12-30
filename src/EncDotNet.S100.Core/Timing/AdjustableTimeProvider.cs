namespace EncDotNet.S100.Timing;

/// <summary>
/// A clock that can be moved, paused and run at another speed, for example to
/// replay a recording, run a scenario or test what happens later. Until it is
/// adjusted it tells the same time as the clock it is made over.
/// </summary>
/// <remarks>
/// <para>
/// "Now" can change in two ways. A <b>jump</b> (<see cref="SetNow"/>,
/// <see cref="Reset"/>) changes what the time is, and no time passes: a vessel
/// under way stays where it is. When time <b>passes</b>, by running or by
/// <see cref="Advance"/>, <see cref="GetTimestamp"/> moves with it and timers
/// come due.
/// </para>
/// <para>
/// Timers made by <see cref="CreateTimer"/>, and so <see cref="Task.Delay(TimeSpan, TimeProvider)"/>,
/// count this clock's time: at a <see cref="Rate"/> of 4, a one-minute timer
/// fires after 15 seconds. Two rules keep services that poll working:
/// </para>
/// <list type="bullet">
/// <item>A periodic timer never waits longer than its period in real time, so it
/// keeps firing while the clock is paused or slow. A one-shot timer waits.</item>
/// <item>A periodic timer fires at most once for each <see cref="Advance"/>, however
/// many periods passed, and at most once every <see cref="MinimumTimerInterval"/>.
/// Measure what passed with <see cref="GetTimestamp"/> rather than counting ticks.</item>
/// </list>
/// <para>
/// Every periodic timer also fires once after a jump, so what depends on now is
/// worked out again at once. Timers that fire because of a call run on the
/// caller's thread before it returns.
/// </para>
/// <para>
/// Use it only for what follows the situation shown. Certificate checks,
/// network timeouts and logs need the real clock. All members are thread-safe.
/// </para>
/// </remarks>
public sealed class AdjustableTimeProvider : TimeProvider
{
    /// <summary>The shortest real time between two firings of a periodic timer, however fast the clock runs.</summary>
    public static readonly TimeSpan MinimumTimerInterval = TimeSpan.FromMilliseconds(20);

    private readonly TimeProvider _inner;
    private readonly Lock _gate = new();
    private readonly List<AdjustableTimer> _timers = [];
    private double _rate = 1;
    private bool _isPaused;

    // While the clock keeps real pace, now is the real time plus an offset, so it
    // follows corrections to the computer's clock. Otherwise it's counted from an anchor.
    private TimeSpan _offset;
    private DateTimeOffset _anchorNow;
    private long _anchorElapsed;
    private long _anchorReal;

    /// <summary>Creates a clock that tells the time of <paramref name="inner"/> until it is adjusted.</summary>
    /// <param name="inner">The real clock.</param>
    public AdjustableTimeProvider(TimeProvider inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        _inner = inner;
        _anchorReal = _anchorElapsed = inner.GetTimestamp();
        _anchorNow = inner.GetUtcNow();
    }

    /// <summary>Raised after the clock was adjusted, on the thread that did it. Time passing doesn't raise it.</summary>
    public event EventHandler? Changed;

    /// <summary>The clock this one is made over.</summary>
    internal TimeProvider Inner => _inner;

    /// <summary>How fast the clock runs when it isn't paused: 1 is real pace, 4 is four times as fast.</summary>
    public double Rate
    {
        get { lock (_gate) return _rate; }
    }

    /// <summary>Whether the clock is stopped.</summary>
    public bool IsPaused
    {
        get { lock (_gate) return _isPaused; }
    }

    /// <summary>How far now is ahead of the real time; negative when behind.</summary>
    public TimeSpan Offset
    {
        get { lock (_gate) return KeepsRealPace ? _offset : NowLocked() - _inner.GetUtcNow(); }
    }

    /// <summary>Whether the clock tells the real time: it isn't moved, paused or at another rate.</summary>
    public bool IsRealTime
    {
        get { lock (_gate) return KeepsRealPace && _offset == TimeSpan.Zero; }
    }

    /// <inheritdoc />
    public override TimeZoneInfo LocalTimeZone => _inner.LocalTimeZone;

    /// <inheritdoc />
    public override long TimestampFrequency => _inner.TimestampFrequency;

    private bool KeepsRealPace => !_isPaused && _rate == 1;

    /// <summary>Counts the time that passed on this clock. Jumps don't change it, so it never goes back.</summary>
    /// <returns>The timestamp, in <see cref="TimestampFrequency"/> units.</returns>
    public override long GetTimestamp()
    {
        lock (_gate)
            return ElapsedLocked();
    }

    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow()
    {
        lock (_gate)
            return NowLocked();
    }

    /// <summary>Jumps to a time. A paused clock stays paused, and a running one runs on from there.</summary>
    /// <param name="now">The new time.</param>
    public void SetNow(DateTimeOffset now) => Adjust(isJump: true, () =>
    {
        _anchorNow = now;
        _offset = now - _inner.GetUtcNow();
    });

    /// <summary>
    /// Lets <paramref name="duration"/> pass at once, paused or running.
    /// Timers that come due fire before this returns.
    /// </summary>
    /// <param name="duration">How much time passes; not negative. To go back, use <see cref="SetNow"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="duration"/> is negative.</exception>
    public void Advance(TimeSpan duration)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(duration, TimeSpan.Zero);
        Adjust(isJump: false, () =>
        {
            _anchorNow += duration;
            _offset += duration;
            _anchorElapsed += ToTicks(duration);
        });
    }

    /// <summary>Stops the clock. Does nothing if it is stopped.</summary>
    public void Pause() => Adjust(isJump: false, () => SetPaceLocked(_rate, isPaused: true));

    /// <summary>Lets a paused clock run on from where it stopped.</summary>
    public void Resume() => Adjust(isJump: false, () => SetPaceLocked(_rate, isPaused: false));

    /// <summary>Sets how fast the clock runs. A paused clock stays paused.</summary>
    /// <param name="rate">The rate, where 1 is real pace; greater than 0.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="rate"/> isn't a finite number greater than 0.</exception>
    public void SetRate(double rate)
    {
        if (!double.IsFinite(rate) || rate <= 0)
            throw new ArgumentOutOfRangeException(nameof(rate), rate, "The rate must be a finite number greater than 0.");
        Adjust(isJump: false, () => SetPaceLocked(rate, _isPaused));
    }

    /// <summary>Jumps back to the real time, running at real pace.</summary>
    public void Reset() => Adjust(isJump: true, () =>
    {
        _isPaused = false;
        _rate = 1;
        _offset = TimeSpan.Zero;
    });

    /// <inheritdoc />
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ArgumentNullException.ThrowIfNull(callback);
        var timer = new AdjustableTimer(this, callback, state);
        lock (_gate)
            _timers.Add(timer);
        try
        {
            timer.Change(dueTime, period);
        }
        catch
        {
            timer.Dispose();
            throw;
        }

        return timer;
    }

    private void Adjust(bool isJump, Action change)
    {
        AdjustableTimer[] due;
        lock (_gate)
        {
            // Count from here, so what already passed keeps the rate it passed at.
            var (now, elapsed) = (NowLocked(), ElapsedLocked());
            _anchorNow = now;
            _anchorElapsed = elapsed;
            _anchorReal = _inner.GetTimestamp();
            change();
            due = [.. _timers.Where(timer => timer.AdjustedLocked(isJump))];
        }

        foreach (var timer in due)
            timer.Fire();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void SetPaceLocked(double rate, bool isPaused)
    {
        var keptRealPace = KeepsRealPace;
        _rate = rate;
        _isPaused = isPaused;
        if (KeepsRealPace && !keptRealPace)
            _offset = _anchorNow - _inner.GetUtcNow();
    }

    private DateTimeOffset NowLocked() => KeepsRealPace
        ? _inner.GetUtcNow() + _offset
        : _anchorNow + ToTimeSpan(ElapsedLocked() - _anchorElapsed);

    private long ElapsedLocked()
    {
        if (_isPaused)
            return _anchorElapsed;
        var real = _inner.GetTimestamp() - _anchorReal;
        return _anchorElapsed + (_rate == 1 ? real : (long)(real * _rate));
    }

    private long ToTicks(TimeSpan duration) =>
        (long)Math.Ceiling(duration.Ticks * ((double)TimestampFrequency / TimeSpan.TicksPerSecond));

    private TimeSpan ToTimeSpan(long ticks) =>
        new((long)(ticks * ((double)TimeSpan.TicksPerSecond / TimestampFrequency)));

    private sealed class AdjustableTimer(AdjustableTimeProvider owner, TimerCallback callback, object? state) : ITimer
    {
        private ITimer? _wake;
        private long? _due;
        private long _realDue;
        private long _period;
        private bool _isDisposed;

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(dueTime, Timeout.InfiniteTimeSpan);
            ArgumentOutOfRangeException.ThrowIfLessThan(period, Timeout.InfiniteTimeSpan);
            lock (owner._gate)
            {
                if (_isDisposed)
                    return false;
                _period = period > TimeSpan.Zero ? owner.ToTicks(period) : 0;
                if (dueTime < TimeSpan.Zero)
                {
                    _due = null;
                }
                else
                {
                    _due = owner.ElapsedLocked() + owner.ToTicks(dueTime);
                    _realDue = owner._inner.GetTimestamp() + owner.ToTicks(dueTime);
                }

                ScheduleLocked(TimeSpan.Zero);
                return true;
            }
        }

        public void Fire() => callback(state);

        /// <summary>Reschedules after an adjustment, and says whether the timer fires because of it.</summary>
        public bool AdjustedLocked(bool isJump)
        {
            if (_due is null)
                return false;
            var fires = (isJump && _period > 0) || _due <= owner.ElapsedLocked();
            if (fires)
                NextLocked();
            ScheduleLocked(fires ? MinimumTimerInterval : TimeSpan.Zero);
            return fires;
        }

        public void Dispose()
        {
            ITimer? wake;
            lock (owner._gate)
            {
                _isDisposed = true;
                _due = null;
                owner._timers.Remove(this);
                wake = _wake;
            }

            wake?.Dispose();
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }

        private void OnWake()
        {
            lock (owner._gate)
            {
                if (_due is not { } due)
                    return;
                var isDue = due <= owner.ElapsedLocked()
                    || (_period > 0 && _realDue <= owner._inner.GetTimestamp());
                if (isDue)
                    NextLocked();
                ScheduleLocked(isDue ? MinimumTimerInterval : TimeSpan.Zero);
                if (!isDue)
                    return;
            }

            Fire();
        }

        private void NextLocked()
        {
            if (_period == 0)
            {
                _due = null;
                return;
            }

            // Keep the beat, and skip the periods that were missed.
            var elapsed = owner.ElapsedLocked();
            if (_due is { } due && due <= elapsed)
                _due = due + ((((elapsed - due) / _period) + 1) * _period);
            _realDue = owner._inner.GetTimestamp() + _period;
        }

        private void ScheduleLocked(TimeSpan atLeast)
        {
            // Made before it is set: some clocks call back while setting it.
            _wake ??= owner._inner.CreateTimer(
                static s => ((AdjustableTimer)s!).OnWake(), this, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            if (_due is not { } due)
            {
                _wake.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                return;
            }

            var remaining = Math.Max(0, due - owner.ElapsedLocked());
            double wait = remaining == 0 ? 0
                : owner._isPaused ? double.PositiveInfinity
                : remaining / owner._rate;
            if (_period > 0)
                wait = Math.Min(wait, Math.Max(0, _realDue - owner._inner.GetTimestamp()));

            // Whole milliseconds, rounded up: the system's timers drop the rest and would wake early.
            var milliseconds = Math.Ceiling(wait * 1000 / owner.TimestampFrequency);
            var delay = double.IsPositiveInfinity(milliseconds)
                ? Timeout.InfiniteTimeSpan
                : TimeSpan.FromMilliseconds(Math.Clamp(milliseconds, atLeast.TotalMilliseconds, int.MaxValue));
            _wake.Change(delay, Timeout.InfiniteTimeSpan);
        }
    }
}
