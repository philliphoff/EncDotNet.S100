using EncDotNet.S100.DynamicSources.Ais;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

/// <summary>
/// Registry of additional AIS providers (such as out-of-proc gRPC add-ins or
/// user-configured remote feeds) that feed SoundCharts' single aggregated AIS
/// map layer. Providers registered or removed at runtime are hot-wired into
/// whichever <see cref="AggregatedAisFeatureSource"/> is currently loaded.
/// </summary>
internal sealed class AisProviderRegistry
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, AisProviderEntry> _providers = new(StringComparer.Ordinal);
    private AggregatedAisFeatureSource? _attached;

    /// <summary>Snapshot of all registered external AIS providers.</summary>
    public IReadOnlyList<AisProviderEntry> Providers
    {
        get
        {
            lock (_gate)
            {
                return [.. _providers.Values];
            }
        }
    }

    /// <summary>Raised whenever a provider is registered or unregistered.</summary>
    public event Action? Changed;

    /// <summary>
    /// Registers an AIS provider. If the aggregated AIS map layer is currently
    /// loaded, the provider is attached to it immediately.
    /// </summary>
    /// <param name="entry">The provider entry to register.</param>
    public void RegisterProvider(AisProviderEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentException.ThrowIfNullOrWhiteSpace(entry.ProviderId);
        ArgumentNullException.ThrowIfNull(entry.MessageSource);

        AggregatedAisFeatureSource? attached;
        lock (_gate)
        {
            _providers[entry.ProviderId] = entry;
            attached = _attached;
        }

        if (attached is not null)
        {
            try
            {
                attached.AddProvider(entry);
            }
            catch (InvalidOperationException)
            {
                // Already attached when the source was constructed.
            }
        }

        Changed?.Invoke();
    }

    /// <summary>
    /// Unregisters a provider by id and detaches it from the currently loaded
    /// aggregated AIS source, if any.
    /// </summary>
    /// <param name="providerId">The provider identifier.</param>
    public async ValueTask<bool> UnregisterProviderAsync(string providerId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        AggregatedAisFeatureSource? attached;
        bool removed;
        lock (_gate)
        {
            removed = _providers.Remove(providerId);
            attached = _attached;
        }

        if (attached is not null)
        {
            await attached.RemoveProviderAsync(providerId).ConfigureAwait(false);
        }

        if (removed)
        {
            Changed?.Invoke();
        }

        return removed;
    }

    /// <summary>
    /// Attaches the live <see cref="AggregatedAisFeatureSource"/> (or
    /// <see langword="null"/> on unload) so runtime provider registrations hot-plug
    /// directly into the single AIS layer.
    /// </summary>
    public void AttachAggregate(AggregatedAisFeatureSource? aggregate)
    {
        List<AisProviderEntry>? toAttach = null;
        lock (_gate)
        {
            _attached = aggregate;
            if (aggregate is not null && _providers.Count > 0)
            {
                toAttach = [.. _providers.Values];
            }
        }

        if (aggregate is null || toAttach is null)
        {
            return;
        }

        foreach (var entry in toAttach)
        {
            try
            {
                aggregate.AddProvider(entry);
            }
            catch (InvalidOperationException)
            {
                // Already present from initial construction.
            }
        }
    }
}
