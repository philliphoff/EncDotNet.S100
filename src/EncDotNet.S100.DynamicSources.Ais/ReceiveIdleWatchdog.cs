namespace EncDotNet.S100.DynamicSources.Ais;

/// <summary>
/// Notices when a streaming connection has gone quiet: <see cref="Expired"/>
/// completes once no frame has been received, as reported through
/// <see cref="FrameReceived"/>, for the idle timeout. A WebSocket AIS driver
/// awaits it beside its receive so that a stalled or half-open connection
/// goes through the reconnect path rather than waiting forever.
/// </summary>
/// <remarks>
/// <see cref="FrameReceived"/> only records the time, so a busy stream costs
/// one timer per timeout period, not one per frame. The watchdog runs on a
/// <see cref="TimeProvider"/>, so tests drive it with a fake clock.
/// </remarks>
public sealed class ReceiveIdleWatchdog : IDisposable
{
    private readonly TimeSpan _timeout;
    private readonly TimeProvider _timeProvider;
    private readonly object _gate = new();
    private readonly ITimer _timer;
    private long _lastFrame;
    private TaskCompletionSource _expired = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _disposed;

    /// <summary>Creates a watchdog that starts counting at once.</summary>
    /// <param name="timeout">How long the connection may stay quiet; must be positive.</param>
    /// <param name="timeProvider">The clock; <see langword="null"/> for <see cref="TimeProvider.System"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> isn't positive.</exception>
    public ReceiveIdleWatchdog(TimeSpan timeout, TimeProvider? timeProvider = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);
        _timeout = timeout;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _lastFrame = _timeProvider.GetTimestamp();
        _timer = _timeProvider.CreateTimer(_ => OnTimer(), null, timeout, System.Threading.Timeout.InfiniteTimeSpan);
    }

    /// <summary>The idle timeout.</summary>
    public TimeSpan Timeout => _timeout;

    /// <summary>
    /// Completes once the connection has been quiet for <see cref="Timeout"/>.
    /// After <see cref="Restart"/>, this is a new task.
    /// </summary>
    public Task Expired
    {
        get { lock (_gate) return _expired.Task; }
    }

    /// <summary>Records that a frame arrived, which puts off expiry by a full <see cref="Timeout"/>.</summary>
    public void FrameReceived() => Interlocked.Exchange(ref _lastFrame, _timeProvider.GetTimestamp());

    /// <summary>
    /// Starts counting again from now, with a new <see cref="Expired"/> task;
    /// for a quiet period the driver chose to accept.
    /// </summary>
    public void Restart()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            Interlocked.Exchange(ref _lastFrame, _timeProvider.GetTimestamp());
            if (_expired.Task.IsCompleted)
                _expired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _timer.Change(_timeout, System.Threading.Timeout.InfiniteTimeSpan);
        }
    }

    private void OnTimer()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            var quiet = _timeProvider.GetElapsedTime(Interlocked.Read(ref _lastFrame));
            if (quiet >= _timeout)
            {
                _expired.TrySetResult();
                return;
            }

            // A frame came in meanwhile; wait out the rest of the period.
            _timer.Change(_timeout - quiet, System.Threading.Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Stops the timer. <see cref="Expired"/> then never completes.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
        }

        _timer.Dispose();
    }
}
