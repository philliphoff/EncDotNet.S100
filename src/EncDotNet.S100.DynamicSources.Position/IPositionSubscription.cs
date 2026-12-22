namespace EncDotNet.S100.DynamicSources.Position;

/// <summary>
/// A long-lived subscription to an <see cref="IPositionSource"/>.
/// Disposing tears down the upstream stream or OS location session.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="IPositionSource.Subscribe"/> returns the subscription idle: it opens no
/// connection or OS location session and raises no event until <see cref="Start"/> is
/// called. Attach the event handlers first, then call <see cref="Start"/>, so no fix is
/// raised before a handler is there to receive it.
/// </para>
/// <para>
/// Events may be raised on any thread; consumers that update UI state must marshal themselves.
/// Drivers may reconnect transparently across the lifetime of a single subscription.
/// </para>
/// </remarks>
public interface IPositionSubscription : IAsyncDisposable
{
    /// <summary>Current connection and fix acquisition state.</summary>
    PositionConnectionStatus ConnectionStatus { get; }

    /// <summary>Raised after <see cref="ConnectionStatus"/> changes.</summary>
    event EventHandler? ConnectionStatusChanged;

    /// <summary>Raised whenever a valid position fix is received.</summary>
    event EventHandler<PositionFix>? FixReceived;

    /// <summary>
    /// Raised when a standalone heading / rate-of-turn reading arrives independently
    /// of a position fix (for example from an NMEA <c>HDT</c>/<c>ROT</c> sensor or compass add-in).
    /// </summary>
    event EventHandler<HeadingReading>? HeadingReceived;

    /// <summary>
    /// Opens the upstream stream or OS location session and begins raising events. Attach
    /// the event handlers before calling it: fixes that arrive while no handler is attached
    /// are dropped. Calls after the first have no effect.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The subscription has been disposed.</exception>
    void Start();
}
