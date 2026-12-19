using System.Collections.ObjectModel;

namespace EncDotNet.S100.Tracking.Fleet;

/// <summary>
/// Thread-safe in-memory implementation of <see cref="IVesselLastKnownStore"/>.
/// </summary>
public sealed class InMemoryVesselLastKnownStore : IVesselLastKnownStore
{
    private readonly Lock _lock = new();
    private readonly Dictionary<VesselKey, VesselLastKnownState> _states = [];

    /// <summary>Number of vessels currently stored.</summary>
    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _states.Count;
            }
        }
    }

    /// <inheritdoc />
    public bool TryGet(VesselKey key, out VesselLastKnownState? state)
    {
        lock (_lock)
        {
            return _states.TryGetValue(key, out state);
        }
    }

    /// <inheritdoc />
    public void Set(VesselLastKnownState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        lock (_lock)
        {
            _states[state.Key] = state;
        }
    }

    /// <inheritdoc />
    public bool Remove(VesselKey key)
    {
        lock (_lock)
        {
            return _states.Remove(key);
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<VesselLastKnownState> GetAll()
    {
        lock (_lock)
        {
            if (_states.Count == 0)
            {
                return ReadOnlyCollection<VesselLastKnownState>.Empty;
            }

            var copy = new VesselLastKnownState[_states.Count];
            var i = 0;
            foreach (var state in _states.Values)
            {
                copy[i++] = state;
            }

            return Array.AsReadOnly(copy);
        }
    }

    /// <summary>Removes all stored vessel states.</summary>
    public void Clear()
    {
        lock (_lock)
        {
            _states.Clear();
        }
    }
}
