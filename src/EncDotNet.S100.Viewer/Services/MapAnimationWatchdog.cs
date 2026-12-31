using Mapsui;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// Finishes a map's animated moves when no frame is drawn to advance them.
/// Mapsui advances an animation as part of drawing, and on macOS Avalonia
/// doesn't draw a window that is fully covered (AvaloniaUI/Avalonia#23168), so
/// without this a zoom or a "go to" started behind another window would stop
/// where it was until the window is seen again.
/// </summary>
/// <remarks>
/// The navigator raises <see cref="Navigator.ViewportChanged"/> when an
/// animation starts and at each step. Each one restarts a timer, so the
/// watchdog leaves an animation alone while frames advance it, and steps it
/// only once they stop. Steps go by elapsed time, so a stalled move still ends
/// when it should, to within <see cref="StallDelay"/>.
/// </remarks>
internal sealed class MapAnimationWatchdog : IDisposable
{
    /// <summary>How long an animation goes without a step before it counts as stalled.</summary>
    public static readonly TimeSpan StallDelay = TimeSpan.FromMilliseconds(250);

    private readonly Navigator _navigator;
    private readonly Action<Action> _dispatch;
    private readonly ITimer _timer;
    private volatile bool _isMoving;
    private volatile bool _disposed;

    /// <summary>Starts watching <paramref name="navigator"/>.</summary>
    /// <param name="navigator">The map's navigator.</param>
    /// <param name="time">
    /// The timer's clock. Mapsui times animations by the system clock, so the
    /// app passes <see cref="TimeProvider.System"/>, not its adjustable clock.
    /// </param>
    /// <param name="dispatch">Runs a step on the UI thread.</param>
    public MapAnimationWatchdog(Navigator navigator, TimeProvider time, Action<Action> dispatch)
    {
        ArgumentNullException.ThrowIfNull(navigator);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(dispatch);

        _navigator = navigator;
        _dispatch = dispatch;
        _timer = time.CreateTimer(
            _ => _dispatch(Step), state: null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _navigator.ViewportChanged += OnViewportChanged;
    }

    /// <summary>
    /// Whether an animated move has started and isn't known to have finished.
    /// Clears up to <see cref="StallDelay"/> after the last step.
    /// </summary>
    public bool IsMoving => _isMoving;

    /// <summary>Stops watching.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _isMoving = false;
        _navigator.ViewportChanged -= OnViewportChanged;
        _timer.Dispose();
    }

    private void OnViewportChanged(object sender, ViewportChangedEventArgs e)
    {
        if (_disposed)
            return;

        // The navigator reports the start of an animation as a change from the
        // current viewport to itself.
        if (e.PreviousViewport == e.Viewport)
            _isMoving = true;
        Arm();
    }

    private void Step()
    {
        if (_disposed)
            return;

        if (_navigator.UpdateAnimations())
            Arm();
        else
            _isMoving = false;
    }

    private void Arm() => _timer.Change(StallDelay, Timeout.InfiniteTimeSpan);
}
