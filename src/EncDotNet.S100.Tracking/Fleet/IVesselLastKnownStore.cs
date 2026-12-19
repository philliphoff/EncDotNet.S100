namespace EncDotNet.S100.Tracking.Fleet;

/// <summary>
/// Persistence abstraction for storing and retrieving the last-known kinematic
/// state of managed fleet vessels across tracker resets or application restarts.
/// </summary>
public interface IVesselLastKnownStore
{
    /// <summary>Attempts to retrieve the last-known state for <paramref name="key"/>.</summary>
    /// <param name="key">The durable vessel key.</param>
    /// <param name="state">The stored state when found; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when a stored state exists for <paramref name="key"/>.</returns>
    bool TryGet(VesselKey key, out VesselLastKnownState? state);

    /// <summary>Stores or replaces the last-known state for <see cref="VesselLastKnownState.Key"/>.</summary>
    /// <param name="state">The last-known vessel state to store.</param>
    void Set(VesselLastKnownState state);

    /// <summary>Removes the stored last-known state for <paramref name="key"/>.</summary>
    /// <param name="key">The durable vessel key to remove.</param>
    /// <returns><see langword="true"/> when an entry was present and removed.</returns>
    bool Remove(VesselKey key);

    /// <summary>Returns a snapshot of all stored last-known vessel states.</summary>
    /// <returns>All stored last-known states.</returns>
    IReadOnlyList<VesselLastKnownState> GetAll();
}
