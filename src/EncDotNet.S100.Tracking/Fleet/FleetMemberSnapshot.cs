using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Fleet;

/// <summary>
/// Point-in-time evaluation snapshot for a single managed vessel within a fleet.
/// </summary>
public sealed class FleetMemberSnapshot
{
    /// <summary>Static profile of the fleet vessel.</summary>
    public required VesselProfile Profile { get; init; }

    /// <summary>Effective currently bound MMSI, or <see langword="null"/> when unbound.</summary>
    public uint? BoundMmsi { get; init; }

    /// <summary>Current MMSI binding status for this vessel.</summary>
    public required VesselBindingStatus BindingStatus { get; init; }

    /// <summary>Evaluated operational presence of this vessel.</summary>
    public required FleetVesselPresence Presence { get; init; }

    /// <summary>Current tracker snapshot for <see cref="BoundMmsi"/>, when present in the tracker.</summary>
    public TrackedTargetSnapshot? TrackedTarget { get; init; }

    /// <summary>Latest known kinematic state from the tracker or <see cref="IVesselLastKnownStore"/>, when available.</summary>
    public VesselLastKnownState? LastKnown { get; init; }

    /// <summary>UTC timestamp of the vessel's latest known observation, when available.</summary>
    public DateTimeOffset? LastSeenAt { get; init; }

    /// <summary>Elapsed time since <see cref="LastSeenAt"/> at evaluation time, when available.</summary>
    public TimeSpan? SilenceDuration { get; init; }

    /// <summary>Latest AIS static draught reported for <see cref="BoundMmsi"/>, when available.</summary>
    public Depth? ReportedDraught { get; init; }

    /// <summary>
    /// <see langword="true"/> when both <see cref="VesselProfile.Draft"/> and
    /// <see cref="ReportedDraught"/> are available and their absolute difference
    /// meets or exceeds <see cref="FleetMonitor.DraftDiscrepancyTolerance"/>.
    /// </summary>
    public bool HasDraftDiscrepancy { get; init; }

    /// <summary>
    /// Signed difference <c>ReportedDraught - Profile.Draft</c> when both values
    /// are available; otherwise <see langword="null"/>.
    /// </summary>
    public Depth? DraftDiscrepancy { get; init; }

    /// <summary>Most recent MMSI binding change recorded by <see cref="FleetMonitor"/> for this vessel, if any.</summary>
    public VesselBindingChangedEventArgs? LastBindingChange { get; init; }
}
