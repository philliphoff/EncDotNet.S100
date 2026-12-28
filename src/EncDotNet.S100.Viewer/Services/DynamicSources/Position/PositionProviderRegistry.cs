using EncDotNet.S100.DynamicSources.Position;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Position;

/// <summary>
/// Holds registered own-ship position providers and hot-plugs them into the
/// viewer's single <see cref="AggregatedPositionProvider"/>.
/// </summary>
internal sealed class PositionProviderRegistry
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, PositionProviderEntry> _providers = new(StringComparer.Ordinal);
    private AggregatedPositionProvider? _attached;

    /// <summary>Snapshot of all registered position providers.</summary>
    public IReadOnlyList<PositionProviderEntry> Providers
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

    /// <summary>Registers a provider and attaches it immediately if an aggregator is attached.</summary>
    public void RegisterProvider(PositionProviderEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentException.ThrowIfNullOrWhiteSpace(entry.ProviderId);
        ArgumentNullException.ThrowIfNull(entry.Source);

        AggregatedPositionProvider? attached;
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
                // Already attached or disposed meanwhile.
            }
        }

        Changed?.Invoke();
    }

    /// <summary>Updates a registered provider's priority.</summary>
    public void SetPriority(string providerId, int priority)
    {
        AggregatedPositionProvider? attached;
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
            // Disposed meanwhile.
        }
    }

    /// <summary>Unregisters a provider and detaches it from the aggregator.</summary>
    /// <param name="providerId">The provider identifier.</param>
    /// <param name="forget">Whether its last fix goes with it, instead of staying as the last known position.</param>
    public async ValueTask<bool> UnregisterProviderAsync(string providerId, bool forget)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        AggregatedPositionProvider? attached;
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

    /// <summary>Attaches the viewer's <see cref="AggregatedPositionProvider"/>.</summary>
    public void AttachAggregate(AggregatedPositionProvider? aggregate)
    {
        List<PositionProviderEntry>? toAttach = null;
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
                // Already attached.
            }
        }
    }
}
