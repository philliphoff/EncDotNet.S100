namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// Zero-per-tick-allocation trailing-edge debouncer backed by
/// <see cref="TimeProvider.CreateTimer"/>. Coalesces rapid bursts of values
/// (such as 60–120 Hz pan/zoom viewport updates) into a single callback once
/// input has been quiet for the configured delay.
/// </summary>
/// <typeparam name="T">The payload carried to the settled callback.</typeparam>
internal sealed class ViewportDebouncer<T> : IDisposable
{
    private readonly TimeSpan _delay;
    private readonly Action<T> _onSettled;
    private readonly ITimer? _timer;
    private readonly Lock _lock = new();
    private T? _pendingValue;
    private bool _hasPending;
    private bool _isDelivering;
    private bool _disposed;

    /// <summary>
    /// Whether a submitted value is waiting for the settle window or currently
    /// being delivered to the settled callback.
    /// </summary>
    public bool IsPending
    {
        get
        {
            lock (_lock)
                return !_disposed && (_hasPending || _isDelivering);
        }
    }

    /// <summary>Creates a trailing-edge debouncer.</summary>
    /// <param name="delay">
    /// Quiet window required before <paramref name="onSettled"/> runs.
    /// Values ≤ <see cref="TimeSpan.Zero"/> pass through synchronously with no timer.
    /// </param>
    /// <param name="time">Clock used to schedule the settle timer.</param>
    /// <param name="onSettled">Callback invoked with the latest value once quiet.</param>
    public ViewportDebouncer(TimeSpan delay, TimeProvider time, Action<T> onSettled)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(onSettled);

        _delay = delay;
        _onSettled = onSettled;
        if (delay > TimeSpan.Zero)
        {
            _timer = time.CreateTimer(OnTimer, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Records <paramref name="value"/> and resets the trailing-edge settle timer.</summary>
    public void Submit(T value)
    {
        if (_timer is null)
        {
            lock (_lock)
            {
                if (_disposed)
                    return;
            }

            _onSettled(value);
            return;
        }

        lock (_lock)
        {
            if (_disposed)
                return;
            _pendingValue = value;
            _hasPending = true;
            _timer.Change(_delay, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>
    /// Cancels any pending timer and delivers <paramref name="value"/> synchronously.
    /// Used when an initial viewport first becomes available so startup consumers do
    /// not wait a full settle window.
    /// </summary>
    public void EmitImmediately(T value)
    {
        lock (_lock)
        {
            if (_disposed)
                return;
            _hasPending = false;
            _pendingValue = default;
            _timer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        _onSettled(value);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
                return;
            _disposed = true;
            _hasPending = false;
            _pendingValue = default;
        }

        _timer?.Dispose();
    }

    private void OnTimer(object? state)
    {
        T value;
        lock (_lock)
        {
            if (_disposed || !_hasPending)
                return;
            value = _pendingValue!;
            _hasPending = false;
            _pendingValue = default;
            _isDelivering = true;
        }

        try
        {
            _onSettled(value);
        }
        finally
        {
            lock (_lock)
                _isDelivering = false;
        }
    }
}
