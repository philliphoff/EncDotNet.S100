namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// A vessel as a shore watch sees it: its kinematics for encounter analysis,
/// plus what the watch rules need to know about it.
/// </summary>
public sealed record WatchVessel
{
    /// <summary>The vessel's id, position and motion.</summary>
    public required EncounterParticipant Participant { get; init; }

    /// <summary>
    /// Whether the vessel is stationary: it reports At anchor or Moored, or
    /// it is barely moving (see <see cref="TrackedTargetSnapshot.IsStationary"/>).
    /// Stationary vessels take part in close approaches only when
    /// <see cref="AreaEncounterOptions.IncludeStationary"/> is set.
    /// </summary>
    public bool IsStationary { get; init; }

    /// <summary>
    /// The AIS ship and cargo type code, 0–99 (ITU-R M.1371-5 Table 53), or
    /// <see langword="null"/> when not known. Used for quiet pairs (see
    /// <see cref="AreaEncounterOptions.ServiceShipTypes"/>).
    /// </summary>
    public int? ShipType { get; init; }

    /// <summary>The vessel's id.</summary>
    public TargetId Id => Participant.Id;
}
