using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.DynamicSources.Ais;

/// <summary>
/// A long-lived subscription to an <see cref="IAisMessageSource"/>.
/// Disposing tears down the upstream stream.
/// </summary>
/// <remarks>
/// <para>
/// <b>Starting.</b> <see cref="IAisMessageSource.Subscribe"/> returns the
/// subscription idle: it opens no connection and raises no event until
/// <see cref="Start"/> is called. Attach the event handlers first, then call
/// <see cref="Start"/>, so no report is raised before a handler is there to
/// receive it.
/// </para>
/// <para>
/// <b>Threading.</b> Events may be raised on any thread; consumers
/// that update UI state must marshal themselves.
/// </para>
/// <para>
/// <b>Lifetimes.</b> Drivers may transparently reconnect across the
/// lifetime of a single subscription (e.g. aisstream.io WebSocket
/// disconnect → exponential-backoff reconnect → resend subscribe).
/// The <see cref="IAisSubscription"/> instance survives those
/// reconnects.
/// </para>
/// </remarks>
public interface IAisSubscription : IAsyncDisposable
{
    /// <summary>
    /// The active filter — may differ from the
    /// <see cref="AisSubscriptionRequest"/> originally passed to
    /// <see cref="IAisMessageSource.Subscribe"/> if the driver had
    /// to widen it (e.g. service-side spatial quantisation).
    /// </summary>
    AisSubscriptionRequest ActiveRequest { get; }

    /// <summary>
    /// What the connection is doing, so a host can tell a quiet provider from
    /// an unreachable one.
    /// </summary>
    AisConnectionStatus ConnectionStatus { get; }

    /// <summary>Raised after <see cref="ConnectionStatus"/> changes.</summary>
    event EventHandler? ConnectionStatusChanged;

    /// <summary>Raised for every position report matching the active filter.</summary>
    event EventHandler<AisPositionReport>? PositionReportReceived;

    /// <summary>Raised for every static / voyage record matching the active filter.</summary>
    event EventHandler<AisStaticVoyageData>? StaticVoyageDataReceived;

    /// <summary>
    /// Optional disappearance signal. Drivers without an explicit
    /// "vessel left coverage" message (aisstream.io, antennas,
    /// recorded logs) leave this silent and rely on the caller's
    /// aging sweep.
    /// </summary>
    event EventHandler<AisTargetLost>? TargetLost;

    /// <summary>
    /// Opens the upstream stream and begins raising events. Attach the event
    /// handlers before calling it: reports that arrive while no handler is
    /// attached are dropped. Calls after the first have no effect.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The subscription has been disposed.</exception>
    void Start();

    /// <summary>
    /// Replaces <see cref="AisSubscriptionRequest.Areas"/> without tearing the subscription
    /// down. A driver that cannot update in-place returns
    /// <see langword="false"/>; the caller should then dispose this
    /// subscription and open a new one.
    /// </summary>
    /// <param name="areas">The new areas, or <see langword="null"/> for everywhere.</param>
    /// <returns>
    /// <see langword="true"/> when the active filter has been
    /// updated; <see langword="false"/> when the driver does not
    /// support in-place updates.
    /// </returns>
    bool TryUpdateAreas(IReadOnlyList<BoundingBox>? areas);

    /// <summary>
    /// Replaces <see cref="AisSubscriptionRequest.Mmsis"/> without tearing the
    /// subscription down. A driver that cannot update in-place returns
    /// <see langword="false"/>; the caller should then dispose this
    /// subscription and open a new one.
    /// </summary>
    /// <param name="mmsis">
    /// The new MMSI allow-list, or <see langword="null"/> / empty for all vessels.
    /// </param>
    /// <returns>
    /// <see langword="true"/> when the active filter has been updated;
    /// <see langword="false"/> when the driver does not support in-place MMSI
    /// updates.
    /// </returns>
    bool TryUpdateMmsis(IReadOnlyCollection<uint>? mmsis) => false;
}
