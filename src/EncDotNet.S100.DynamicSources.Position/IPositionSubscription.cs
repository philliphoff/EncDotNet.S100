namespace EncDotNet.S100.DynamicSources.Position;

/// <summary>
/// A long-lived subscription to an <see cref="IPositionSource"/>.
/// Disposing tears down the upstream stream or OS location session.
/// </summary>
/// <remarks>
/// Events may be raised on any thread; consumers that update UI state must marshal themselves.
/// Drivers may reconnect transparently across the lifetime of a single subscription.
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
}
