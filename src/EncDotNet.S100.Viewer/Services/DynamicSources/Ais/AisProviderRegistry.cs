using EncDotNet.S100.DynamicSources.Ais;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

/// <summary>
/// The connected AIS inputs' providers, which feed SoundCharts' single
/// aggregated AIS map layer. Adding, removing or ranking one applies to
/// whichever <see cref="AggregatedAisFeatureSource"/> is loaded, without
/// loading it again.
/// </summary>
internal sealed class AisProviderRegistry
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, AisProviderEntry> _providers = new(StringComparer.Ordinal);
    private AggregatedAisFeatureSource? _attached;

    /// <summary>Snapshot of all registered AIS providers.</summary>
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
                // Already attached, or the layer was removed meanwhile (ObjectDisposedException).
            }
        }

        Changed?.Invoke();
    }

    /// <summary>Ranks a provider; does nothing for one that isn't registered.</summary>
    /// <param name="providerId">The provider identifier.</param>
    /// <param name="priority">Its rank; the higher of two is used for a vessel both report.</param>
    public void SetPriority(string providerId, int priority)
    {
        AggregatedAisFeatureSource? attached;
        lock (_gate)
        {
            if (!_providers.TryGetValue(providerId, out var entry) || entry.Priority == priority)
            {
                return;
            }

            _providers[providerId] = entry with { Priority = priority };
            attached = _attached;
        }

        try
        {
            attached?.SetProviderPriority(providerId, priority);
        }
        catch (ObjectDisposedException)
        {
            // The layer was removed meanwhile.
        }
    }

    /// <summary>
    /// Unregisters a provider by id and detaches it from the currently loaded
    /// aggregated AIS source, if any.
    /// </summary>
    /// <param name="providerId">The provider identifier.</param>
    /// <param name="forget">Whether the vessels it reported leave the map at once.</param>
    public async ValueTask<bool> UnregisterProviderAsync(string providerId, bool forget)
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
            await attached.RemoveProviderAsync(providerId, forget).ConfigureAwait(false);
        }

        if (removed)
        {
            Changed?.Invoke();
        }

        return removed;
    }

    /// <summary>Takes every vessel off the loaded map layer; one comes back with its next report.</summary>
    public void ForgetVessels()
    {
        AggregatedAisFeatureSource? attached;
        lock (_gate)
        {
            attached = _attached;
        }

        attached?.ForgetVessels();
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
                // Registered meanwhile, which attached it.
            }

            bool unregistered;
            lock (_gate)
            {
                unregistered = !_providers.ContainsKey(entry.ProviderId);
            }

            if (unregistered)
            {
                _ = aggregate.RemoveProviderAsync(entry.ProviderId, forget: false).AsTask();
            }
        }
    }
}
