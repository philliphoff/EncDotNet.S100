using EncDotNet.S100.Addins.Protocol.Position.V1;

namespace EncDotNet.S100.Addins.Sdk.Position;

/// <summary>
/// One subscription from the host: its options, its request, and where the
/// provider reports fixes. Every member can be used from any thread.
/// </summary>
/// <typeparam name="TOptions">The add-in's options type.</typeparam>
public interface IPositionSession<out TOptions>
    where TOptions : class
{
    /// <summary>The options the host sent, bound and validated.</summary>
    TOptions Options { get; }

    /// <summary>The host's current request. It changes when the host sends <c>UpdateRequest</c>.</summary>
    PositionRequest Request { get; }

    /// <summary>The subscribe command as the host sent it, for a field the SDK doesn't give yet.</summary>
    PositionSubscribeCommand Raw { get; }

    /// <summary>Waits until the host changes its request, and returns the new one.</summary>
    /// <remarks>
    /// It waits for a request other than the one the provider last read, from
    /// <see cref="Request"/> or an earlier wait, so a change that comes while
    /// the provider isn't waiting is returned at once rather than missed.
    /// Several changes in a row return the latest.
    /// </remarks>
    /// <param name="cancellationToken">Stops waiting.</param>
    /// <returns>The new request.</returns>
    Task<PositionRequest> WaitForRequestChangeAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Reports a fix. When the queue is full, it blocks until there's room; in
    /// asynchronous code, use <see cref="ReportFixAsync"/>.
    /// </summary>
    /// <param name="fix">The fix.</param>
    /// <exception cref="ArgumentOutOfRangeException">A value in the fix is out of range.</exception>
    void ReportFix(PositionFix fix);

    /// <summary>Reports a fix, waiting for room when the queue is full.</summary>
    /// <param name="fix">The fix.</param>
    /// <param name="cancellationToken">Stops waiting.</param>
    /// <returns>A task that completes when the fix is queued.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A value in the fix is out of range.</exception>
    ValueTask ReportFixAsync(PositionFix fix, CancellationToken cancellationToken = default);

    /// <summary>Reports a heading from a sensor apart from the position receiver.</summary>
    /// <param name="heading">The heading.</param>
    /// <exception cref="ArgumentOutOfRangeException">A value in the reading is out of range.</exception>
    void ReportHeading(HeadingReading heading);

    /// <summary>Reports a heading, waiting for room when the queue is full.</summary>
    /// <param name="heading">The heading.</param>
    /// <param name="cancellationToken">Stops waiting.</param>
    /// <returns>A task that completes when the reading is queued.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A value in the reading is out of range.</exception>
    ValueTask ReportHeadingAsync(HeadingReading heading, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets the provider's status. It goes to the host with the next fix, or
    /// alone when there's none. Until a provider sets one, the SDK sends
    /// <see cref="PositionProviderState.Streaming"/> with the first fix.
    /// </summary>
    /// <param name="state">What the provider is doing.</param>
    /// <param name="message">A sentence for the user; <c>null</c> for none.</param>
    void SetStatus(PositionProviderState state, string? message = null);
}
