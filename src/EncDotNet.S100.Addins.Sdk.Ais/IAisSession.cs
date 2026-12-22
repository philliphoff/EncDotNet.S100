using EncDotNet.S100.Addins.Protocol.Ais.V1;

namespace EncDotNet.S100.Addins.Sdk.Ais;

/// <summary>
/// One subscription from the host: its options, its filter, and where the
/// provider reports targets. Every member can be used from any thread.
/// </summary>
/// <typeparam name="TOptions">The add-in's options type.</typeparam>
public interface IAisSession<out TOptions>
    where TOptions : class
{
    /// <summary>The options the host sent, bound and validated.</summary>
    TOptions Options { get; }

    /// <summary>What the host asked for, apart from the filter.</summary>
    AisSubscription Subscription { get; }

    /// <summary>The host's current filter. It changes when the host sends a new area or new MMSIs.</summary>
    AisFilter Filter { get; }

    /// <summary>
    /// The subscribe command as the host sent it, for a field the SDK doesn't
    /// give yet.
    /// </summary>
    AisSubscribeCommand Raw { get; }

    /// <summary>
    /// Waits until the host changes the filter, and returns the new one. Use it
    /// when the provider's source takes a query area, to ask again.
    /// </summary>
    /// <remarks>
    /// It waits for a filter other than the one the provider last read, from
    /// <see cref="Filter"/> or an earlier wait, so a change that comes while the
    /// provider isn't waiting is returned at once rather than missed. Several
    /// changes in a row return the latest.
    /// </remarks>
    /// <param name="cancellationToken">Stops waiting.</param>
    /// <returns>The new filter.</returns>
    Task<AisFilter> WaitForFilterChangeAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Reports a target. A report the filter or the subscription doesn't want
    /// is dropped. When the queue is full, it blocks until there's room; in
    /// asynchronous code, use <see cref="ReportAsync"/>.
    /// </summary>
    /// <param name="report">The report.</param>
    /// <exception cref="ArgumentOutOfRangeException">A value in the report is out of range.</exception>
    void Report(AisReport report);

    /// <summary>
    /// Reports a target, waiting for room when the queue is full. A report the
    /// filter or the subscription doesn't want is dropped.
    /// </summary>
    /// <param name="report">The report.</param>
    /// <param name="cancellationToken">Stops waiting.</param>
    /// <returns>A task that completes when the report is queued or dropped.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A value in the report is out of range.</exception>
    ValueTask ReportAsync(AisReport report, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets the provider's status. It goes to the host with the next reports,
    /// or alone when there are none. Until a provider sets one, the SDK sends
    /// <see cref="AisProviderState.Streaming"/> with the first reports.
    /// </summary>
    /// <param name="state">What the provider is doing.</param>
    /// <param name="message">A sentence for the user; <c>null</c> for none.</param>
    void SetStatus(AisProviderState state, string? message = null);
}
