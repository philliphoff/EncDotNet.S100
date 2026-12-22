namespace EncDotNet.S100.Tracking.Fleet;

/// <summary>
/// Event data raised by <see cref="FleetMonitor.VesselBindingChanged"/> when a
/// managed fleet vessel is bound to an MMSI or re-bound to a new MMSI after an
/// IMO match.
/// </summary>
public sealed class VesselBindingChangedEventArgs : EventArgs
{
    /// <summary>Creates a vessel binding change event payload.</summary>
    /// <param name="vesselKey">Durable key of the managed vessel whose binding changed.</param>
    /// <param name="previousMmsi">The previously bound MMSI, or <see langword="null"/> if previously unbound.</param>
    /// <param name="newMmsi">The newly bound MMSI.</param>
    /// <param name="occurredAt">UTC timestamp of the static report that triggered the change.</param>
    /// <param name="isReflag">
    /// <see langword="true"/> when an already-bound vessel transitioned to a different MMSI
    /// (typically indicating reflagging); <see langword="false"/> for an initial auto-bind.
    /// </param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="vesselKey"/> is empty.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="newMmsi"/> is zero or <paramref name="previousMmsi"/> is zero.
    /// </exception>
    public VesselBindingChangedEventArgs(
        VesselKey vesselKey,
        uint? previousMmsi,
        uint newMmsi,
        DateTimeOffset occurredAt,
        bool isReflag)
    {
        if (string.IsNullOrEmpty(vesselKey.Value))
        {
            throw new ArgumentException("Vessel key must not be empty.", nameof(vesselKey));
        }

        if (previousMmsi == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(previousMmsi), previousMmsi, "MMSI must be greater than zero.");
        }

        if (newMmsi == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(newMmsi), newMmsi, "MMSI must be greater than zero.");
        }

        VesselKey = vesselKey;
        PreviousMmsi = previousMmsi;
        NewMmsi = newMmsi;
        OccurredAt = occurredAt;
        IsReflag = isReflag;
    }

    /// <summary>Durable key of the managed vessel whose binding changed.</summary>
    public VesselKey VesselKey { get; }

    /// <summary>Previously bound MMSI, or <see langword="null"/> when the vessel was unbound.</summary>
    public uint? PreviousMmsi { get; }

    /// <summary>Newly bound MMSI.</summary>
    public uint NewMmsi { get; }

    /// <summary>UTC timestamp of the static report that triggered the binding change.</summary>
    public DateTimeOffset OccurredAt { get; }

    /// <summary>Whether the binding replaced a different previously bound MMSI (reflagging).</summary>
    public bool IsReflag { get; }
}
