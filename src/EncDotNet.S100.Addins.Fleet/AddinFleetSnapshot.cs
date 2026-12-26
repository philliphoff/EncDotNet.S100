using System.Collections.ObjectModel;
using EncDotNet.S100.Tracking.Fleet;

namespace EncDotNet.S100.Addins.Fleet;

/// <summary>
/// Immutable point-in-time snapshot of the fleets, voyage assignments, and
/// sync status held by an <see cref="AddinFleetFeed"/>.
/// </summary>
public sealed class AddinFleetSnapshot
{
    /// <summary>An empty snapshot for a stopped feed.</summary>
    public static AddinFleetSnapshot Empty { get; } = new(
        ReadOnlyCollection<FleetDefinition>.Empty,
        ReadOnlyCollection<AddinFleetVoyage>.Empty,
        AddinFleetFeedState.Stopped,
        statusMessage: null,
        lastSyncedAt: null);

    /// <summary>Creates an immutable fleet snapshot.</summary>
    /// <param name="fleets">Externally managed fleet definitions.</param>
    /// <param name="voyages">Active voyage assignments.</param>
    /// <param name="state">Feed state at the time of the snapshot.</param>
    /// <param name="statusMessage">Optional status or error text.</param>
    /// <param name="lastSyncedAt">When the provider last completed a sync, if known.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="fleets"/> or <paramref name="voyages"/> is <see langword="null"/>.</exception>
    public AddinFleetSnapshot(
        IReadOnlyList<FleetDefinition> fleets,
        IReadOnlyList<AddinFleetVoyage> voyages,
        AddinFleetFeedState state,
        string? statusMessage,
        DateTimeOffset? lastSyncedAt)
    {
        ArgumentNullException.ThrowIfNull(fleets);
        ArgumentNullException.ThrowIfNull(voyages);
        Fleets = fleets.Count == 0 ? ReadOnlyCollection<FleetDefinition>.Empty : Array.AsReadOnly([.. fleets]);
        Voyages = voyages.Count == 0 ? ReadOnlyCollection<AddinFleetVoyage>.Empty : Array.AsReadOnly([.. voyages]);
        State = state;
        StatusMessage = statusMessage;
        LastSyncedAt = lastSyncedAt;
    }

    /// <summary>Externally managed fleet definitions, in arrival order.</summary>
    public IReadOnlyList<FleetDefinition> Fleets { get; }

    /// <summary>Active voyage route assignments, in arrival order.</summary>
    public IReadOnlyList<AddinFleetVoyage> Voyages { get; }

    /// <summary>Feed state when this snapshot was produced.</summary>
    public AddinFleetFeedState State { get; }

    /// <summary>Optional status or error message reported by the provider or transport.</summary>
    public string? StatusMessage { get; }

    /// <summary>When the provider last completed a sync, or <see langword="null"/> if not yet synced.</summary>
    public DateTimeOffset? LastSyncedAt { get; }
}
