using EncDotNet.S100.Addins.Protocol.Sonar.V1;

namespace EncDotNet.S100.Addins.Sdk.Sonar;

/// <summary>
/// One subscription from the host: its options, and where the provider
/// reports pings. Every member can be used from any thread.
/// </summary>
/// <typeparam name="TOptions">The add-in's options type.</typeparam>
public interface ISonarSession<out TOptions>
    where TOptions : class
{
    /// <summary>The options the host sent, bound and validated.</summary>
    TOptions Options { get; }

    /// <summary>The request as the host sent it, for a field the SDK doesn't give yet.</summary>
    SonarSubscribeRequest Raw { get; }

    /// <summary>
    /// Reports a ping. When the queue is full, it blocks until there's room; in
    /// asynchronous code, use <see cref="ReportPingAsync"/>.
    /// </summary>
    /// <param name="ping">The ping.</param>
    /// <exception cref="ArgumentException">A value in the ping is out of range.</exception>
    void ReportPing(SonarPing ping);

    /// <summary>Reports a ping, waiting for room when the queue is full.</summary>
    /// <param name="ping">The ping.</param>
    /// <param name="cancellationToken">Stops waiting.</param>
    /// <returns>A task that completes when the ping is queued.</returns>
    /// <exception cref="ArgumentException">A value in the ping is out of range.</exception>
    ValueTask ReportPingAsync(SonarPing ping, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets the provider's status. The SDK sends
    /// <see cref="SonarProviderState.Connecting"/> as soon as the host
    /// subscribes, and <see cref="SonarProviderState.Streaming"/> with the
    /// first ping unless the provider has set a status. A sonar that's
    /// connected but not pinging should set <see cref="SonarProviderState.Streaming"/>
    /// itself. When the sonar is lost, set <see cref="SonarProviderState.Error"/>
    /// and keep trying: there's no need to end the subscription.
    /// </summary>
    /// <param name="state">What the provider is doing.</param>
    /// <param name="message">A sentence for the user; <c>null</c> for none.</param>
    void SetStatus(SonarProviderState state, string? message = null);
}
