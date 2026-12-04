namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// Central trailing-edge debouncing proxy over an <see cref="IMapViewportNotifier"/>.
/// Forwards the first non-null viewport immediately so startup is not delayed,
/// then coalesces subsequent pan/zoom bursts through a single
/// <see cref="TimeProvider.CreateTimer"/>-backed <see cref="ViewportDebouncer{T}"/>.
/// </summary>
internal sealed class DebouncedMapViewportNotifier : ISettledMapViewportNotifier, IDisposable
{
    /// <summary>Default settle quiet window shared across debounced viewport consumers.</summary>
    public static readonly TimeSpan DefaultDelay = TimeSpan.FromMilliseconds(200);

    private readonly IMapViewportNotifier _inner;
    private readonly ViewportDebouncer<MapViewportSnapshot> _debouncer;
    private readonly bool _emitInitialImmediately;
    private int _hasSeenViewport;
    private bool _disposed;

    /// <summary>Creates a debouncing proxy over <paramref name="inner"/>.</summary>
    /// <param name="inner">The live viewport notifier to observe.</param>
    /// <param name="time">Clock used to schedule the settle timer.</param>
    /// <param name="delay">
    /// Quiet window before raising <see cref="ViewportChanged"/>; defaults to
    /// <see cref="DefaultDelay"/>.
    /// </param>
    /// <param name="emitInitialImmediately">
    /// When <see langword="true"/> and <paramref name="inner"/> has no initial
    /// <see cref="IMapViewportNotifier.Current"/> snapshot at construction time,
    /// the first snapshot is forwarded immediately without waiting for
    /// <paramref name="delay"/>.
    /// </param>
    public DebouncedMapViewportNotifier(
        IMapViewportNotifier inner,
        TimeProvider time,
        TimeSpan? delay = null,
        bool emitInitialImmediately = true)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(time);

        _inner = inner;
        _emitInitialImmediately = emitInitialImmediately;
        _hasSeenViewport = inner.Current is not null ? 1 : 0;
        _debouncer = new ViewportDebouncer<MapViewportSnapshot>(
            delay ?? DefaultDelay,
            time,
            OnSettled);
        _inner.ViewportChanged += OnInnerViewportChanged;
    }

    /// <inheritdoc />
    public MapViewportSnapshot? Current => _inner.Current;

    /// <inheritdoc />
    public bool HasPending => _debouncer.IsPending;

    /// <inheritdoc />
    public event EventHandler<MapViewportSnapshot>? ViewportChanged;

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _inner.ViewportChanged -= OnInnerViewportChanged;
        _debouncer.Dispose();
    }

    private void OnInnerViewportChanged(object? sender, MapViewportSnapshot snapshot)
    {
        if (_disposed)
            return;

        if (_emitInitialImmediately && Interlocked.Exchange(ref _hasSeenViewport, 1) == 0)
        {
            _debouncer.EmitImmediately(snapshot);
            return;
        }

        _debouncer.Submit(snapshot);
    }

    private void OnSettled(MapViewportSnapshot snapshot)
    {
        if (_disposed)
            return;

        ViewportChanged?.Invoke(this, snapshot);
    }
}
