using EncDotNet.S100.Addins.Protocol.Alerts.V1;

namespace EncDotNet.S100.Addins.Sdk.Alerts;

/// <summary>
/// One subscription from the host: its options, and where the provider raises
/// and clears alerts. Every member can be used from any thread.
/// </summary>
/// <typeparam name="TOptions">The add-in's options type.</typeparam>
public interface IAlertSession<out TOptions>
    where TOptions : class
{
    /// <summary>The options the host sent, bound and validated.</summary>
    TOptions Options { get; }

    /// <summary>The subscribe command as the host sent it, for a field the SDK doesn't give yet.</summary>
    AlertsSubscribeCommand Raw { get; }

    /// <summary>The ids of the alerts raised and not cleared.</summary>
    IReadOnlyCollection<string> Raised { get; }

    /// <summary>
    /// Raises an alert, or updates the one with its id. Raising an alert
    /// that's the same as the one already raised, apart from its time, sends
    /// nothing, so a provider can raise the same alert on every check.
    /// </summary>
    /// <param name="alert">The alert.</param>
    /// <exception cref="ArgumentException">A field is missing, too long or out of range.</exception>
    /// <remarks>An alert whose severity goes up needs acknowledging again.</remarks>
    void Raise(Alert alert);

    /// <summary>Clears an alert: the condition has gone. Does nothing for an id that isn't raised.</summary>
    /// <param name="alertId">The alert's id.</param>
    void Clear(string alertId);

    /// <summary>Clears every alert raised.</summary>
    void ClearAll();

    /// <summary>Whether the user has acknowledged a raised alert at its present severity.</summary>
    /// <param name="alertId">The alert's id.</param>
    /// <returns>Whether it's acknowledged; <see langword="false"/> for an id that isn't raised.</returns>
    bool IsAcknowledged(string alertId);

    /// <summary>
    /// Sets the provider's status. The SDK sends
    /// <see cref="AlertsProviderState.Watching"/> as soon as the host
    /// subscribes, unless the provider sets one first. When it can't watch,
    /// set <see cref="AlertsProviderState.Error"/> and keep trying: there's no
    /// need to end the subscription.
    /// </summary>
    /// <param name="state">What the provider is doing.</param>
    /// <param name="message">A sentence for the user; <see langword="null"/> for none.</param>
    void SetStatus(AlertsProviderState state, string? message = null);
}
