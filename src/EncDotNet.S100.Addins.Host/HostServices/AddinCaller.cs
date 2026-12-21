using Grpc.Core;

namespace EncDotNet.S100.Addins.Host.HostServices;

/// <summary>
/// The add-in calling a host-context service. The host knows it from the
/// socket the call came in on, which belongs to one launch of one add-in.
/// </summary>
/// <param name="AddinId">The add-in's identifier.</param>
/// <param name="GrantedServices">The host services the user granted it: those it declares in <c>addin.json</c>.</param>
public sealed record AddinCaller(string AddinId, IReadOnlyList<string> GrantedServices)
{
    /// <summary>Whether the add-in was granted <paramref name="serviceId"/>.</summary>
    /// <param name="serviceId">The service identifier.</param>
    /// <returns><see langword="true"/> when it was granted.</returns>
    public bool IsGranted(string serviceId) => GrantedServices.Contains(serviceId, StringComparer.Ordinal);
}

/// <summary>Reads the calling add-in in a host-context service.</summary>
public static class AddinCallerExtensions
{
    internal static readonly object UserStateKey = typeof(AddinCaller);

    /// <summary>The add-in making this call.</summary>
    /// <param name="context">The call's context.</param>
    /// <returns>The calling add-in.</returns>
    /// <exception cref="InvalidOperationException">The call didn't come through the host's host-service endpoint.</exception>
    public static AddinCaller GetAddinCaller(this ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.UserState.TryGetValue(UserStateKey, out var value) && value is AddinCaller caller
            ? caller
            : throw new InvalidOperationException("This call didn't come from an add-in through the host's host-service endpoint.");
    }
}
