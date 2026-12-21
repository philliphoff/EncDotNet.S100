namespace EncDotNet.S100.Addins.Host.HostServices;

/// <summary>
/// The host-context services a host serves to its local add-ins. Give it to
/// <see cref="OutOfProcAddinOptions.HostServices"/>; an add-in that declares
/// a host service then gets a second socket on which the host serves them.
/// </summary>
public sealed class AddinHostServiceCatalog
{
    /// <summary>Creates the catalogue.</summary>
    /// <param name="hostName">The host's name that <c>HostInfo.GetServices</c> reports, such as <c>SoundCharts</c>.</param>
    /// <param name="services">The services the host serves; none for a host that has none, so that add-ins see theirs as not in this host.</param>
    /// <exception cref="ArgumentException">Two services have the same identifier or gRPC service.</exception>
    public AddinHostServiceCatalog(string hostName, IEnumerable<AddinHostServiceDefinition> services)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hostName);
        ArgumentNullException.ThrowIfNull(services);
        HostName = hostName;
        Services = [.. services];
        if (Services.Select(s => s.Id).Distinct(StringComparer.Ordinal).Count() != Services.Count
            || Services.Select(s => s.GrpcServiceName).Distinct(StringComparer.Ordinal).Count() != Services.Count)
        {
            throw new ArgumentException("Each host service can be served once.", nameof(services));
        }
    }

    /// <summary>The host's name that <c>HostInfo.GetServices</c> reports.</summary>
    public string HostName { get; }

    /// <summary>The services the host serves.</summary>
    public IReadOnlyList<AddinHostServiceDefinition> Services { get; }

    /// <summary>The service with identifier <paramref name="id"/>, or <see langword="null"/> when the host doesn't serve it.</summary>
    /// <param name="id">The service identifier.</param>
    /// <returns>The service, or <see langword="null"/>.</returns>
    public AddinHostServiceDefinition? Find(string id) =>
        Services.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.Ordinal));
}
