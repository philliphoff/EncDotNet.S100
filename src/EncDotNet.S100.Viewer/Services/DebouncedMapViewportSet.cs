namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// Central trailing-edge debouncing proxy over an <see cref="IMapViewportSet"/>.
/// Forwards the first non-empty viewport set immediately so startup is not
/// delayed, then coalesces subsequent pan/zoom bursts across all maps through
/// a single <see cref="TimeProvider.CreateTimer"/>-backed
/// <see cref="ViewportDebouncer{T}"/>.
/// </summary>
internal sealed class DebouncedMapViewportSet : ISettledMapViewportSet, IDisposable
{
    /// <summary>Default settle quiet window shared across debounced multi-map viewport consumers.</summary>
    public static readonly TimeSpan DefaultDelay = DebouncedMapViewportNotifier.DefaultDelay;

    private readonly IMapViewportSet _inner;
    private readonly ViewportDebouncer<IReadOnlyList<MapViewViewport>> _debouncer;
    private readonly bool _emitInitialImmediately;
    private int _hasSeenViewport;
    private bool _disposed;

    /// <summary>Creates a debouncing proxy over <paramref name="inner"/>.</summary>
    /// <param name="inner">The live multi-map viewport set to observe.</param>
    /// <param name="time">Clock used to schedule the settle timer.</param>
    /// <param name="delay">
    /// Quiet window before raising <see cref="ViewportsChanged"/>; defaults to
    /// <see cref="DefaultDelay"/>.
    /// </param>
    /// <param name="emitInitialImmediately">
    /// When <see langword="true"/> and <paramref name="inner"/> has no initial
    /// viewports at construction time, the first non-empty viewport snapshot is
    /// forwarded immediately without waiting for <paramref name="delay"/>.
    /// </param>
    public DebouncedMapViewportSet(
        IMapViewportSet inner,
        TimeProvider time,
        TimeSpan? delay = null,
        bool emitInitialImmediately = true)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(time);

        _inner = inner;
        _emitInitialImmediately = emitInitialImmediately;
        _hasSeenViewport = inner.Current.Count > 0 ? 1 : 0;
        _debouncer = new ViewportDebouncer<IReadOnlyList<MapViewViewport>>(
            delay ?? DefaultDelay,
            time,
            OnSettled);
        _inner.ViewportsChanged += OnInnerViewportsChanged;
    }

    /// <inheritdoc />
    public IReadOnlyList<MapViewViewport> Current => _inner.Current;

    /// <inheritdoc />
    public bool HasPending => _debouncer.IsPending;

    /// <inheritdoc />
    public event EventHandler<IReadOnlyList<MapViewViewport>>? ViewportsChanged;

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _inner.ViewportsChanged -= OnInnerViewportsChanged;
        _debouncer.Dispose();
    }

    private void OnInnerViewportsChanged(object? sender, IReadOnlyList<MapViewViewport> viewports)
    {
        if (_disposed)
            return;

        if (_emitInitialImmediately && viewports.Count > 0 && Interlocked.Exchange(ref _hasSeenViewport, 1) == 0)
        {
            _debouncer.EmitImmediately(viewports);
            return;
        }

        _debouncer.Submit(viewports);
    }

    private void OnSettled(IReadOnlyList<MapViewViewport> viewports)
    {
        if (_disposed)
            return;

        ViewportsChanged?.Invoke(this, viewports);
    }
}
