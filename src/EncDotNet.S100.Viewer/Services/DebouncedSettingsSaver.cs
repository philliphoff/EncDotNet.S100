namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// Coalesces frequent settings writes (PR-M3): each <see cref="RequestSave"/>
/// call (re)starts a <see cref="DelayMilliseconds"/> timer; on fire the
/// supplied save action runs exactly once on the UI thread (via the
/// optional dispatch callback) or synchronously on the timer thread.
/// <see cref="Flush"/> cancels any pending timer and writes immediately —
/// MainWindow calls it during shutdown so the last splitter drag is
/// always captured.
/// </summary>
/// <remarks>
/// Saves never overlap, and <see cref="Flush"/> and <see cref="Dispose"/>
/// wait for one that is running on another thread, so the file is closed when
/// they return. They don't wait for a save that was dispatched but hasn't
/// started: they are called on the UI thread, which has to run it. The save
/// action must not block on a thread that may be in either method.
/// </remarks>
internal sealed class DebouncedSettingsSaver : IDisposable
{
    public const int DefaultDelayMilliseconds = 500;

    private readonly Action _save;
    private readonly Action<Action>? _dispatch;
    // Held while a save runs. Taken before _gate, never while holding it.
    private readonly Lock _saveLock = new();
    // Guards the fields below; never held while a save runs.
    private readonly Lock _gate = new();
    private readonly Timer _timer;
    private bool _isPending;
    private bool _disposed;

    /// <summary>Debounce window in milliseconds.</summary>
    public int DelayMilliseconds { get; }

    /// <summary>Creates a new saver.</summary>
    /// <param name="save">Action that writes settings to disk.</param>
    /// <param name="delayMilliseconds">Debounce window; defaults to 500 ms.</param>
    /// <param name="dispatch">
    /// Optional dispatcher (typically <c>Dispatcher.UIThread.Post</c>) that marshals
    /// the save call onto the UI thread. When <c>null</c>, the save runs on the
    /// timer thread — fine for tests, but real code should pass the UI dispatcher
    /// so settings stay consistent with view-model reads.
    /// </param>
    public DebouncedSettingsSaver(Action save, Action<Action>? dispatch, int delayMilliseconds = DefaultDelayMilliseconds)
    {
        ArgumentNullException.ThrowIfNull(save);
        if (delayMilliseconds < 0) throw new ArgumentOutOfRangeException(nameof(delayMilliseconds));
        _save = save;
        _dispatch = dispatch;
        DelayMilliseconds = delayMilliseconds;
        _timer = new Timer(OnTimerFired, state: null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>
    /// Schedules a debounced save. If a save is already pending, the
    /// timer is restarted so multiple rapid calls coalesce into one write.
    /// </summary>
    public void RequestSave()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _isPending = true;
            _timer.Change(DelayMilliseconds, Timeout.Infinite);
        }
    }

    /// <summary>
    /// Cancels any pending timer and writes immediately if a save was queued,
    /// after waiting for a save already running on another thread.
    /// Called on shutdown so the final splitter drag isn't lost.
    /// </summary>
    /// <remarks>
    /// Called from the save action itself, it does nothing: a save requested
    /// by the action stays scheduled.
    /// </remarks>
    public void Flush()
    {
        if (_saveLock.IsHeldByCurrentThread) return;
        lock (_gate)
        {
            if (!_disposed)
                _timer.Change(Timeout.Infinite, Timeout.Infinite);
        }

        RunSave();

        // With a dispatcher the call above doesn't wait for a save that is
        // already running, so do that here.
        lock (_saveLock)
        {
        }
    }

    private void OnTimerFired(object? state) => RunSave();

    private void RunSave()
    {
        try
        {
            if (_dispatch is { } d)
            {
                lock (_gate)
                {
                    if (!_isPending) return;
                }

                d(SavePending);
            }
            else
                SavePending();
        }
        catch
        {
            // Best-effort: settings save failures must not crash the
            // viewer. The next RequestSave (or Flush) will try again.
        }
    }

    /// <summary>
    /// Runs the save if one is still pending. The request is taken only once
    /// the save lock is held: taken earlier, <see cref="Flush"/> could find
    /// nothing pending and nothing running just before the save starts.
    /// </summary>
    private void SavePending()
    {
        if (_saveLock.IsHeldByCurrentThread) return;
        lock (_saveLock)
        {
            // Again only when the save action requested another save and then
            // disposed the saver: no timer is left to run that one.
            do
            {
                lock (_gate)
                {
                    if (!_isPending) return;
                    _isPending = false;
                }

                _save();
            }
            while (IsDisposed());
        }
    }

    private bool IsDisposed()
    {
        lock (_gate)
            return _disposed;
    }

    /// <summary>
    /// Releases the timer and flushes any pending save, waiting as
    /// <see cref="Flush"/> does. Safe to call multiple times.
    /// </summary>
    public void Dispose()
    {
        // Disposed first, so no request can start another save after the flush.
        lock (_gate)
        {
            if (!_disposed)
            {
                _disposed = true;
                _timer.Dispose();
            }
        }

        Flush();
    }
}
