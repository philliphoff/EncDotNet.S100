namespace EncDotNet.S100.Tracking.Fleet;

/// <summary>
/// MMSI binding status of a managed fleet vessel.
/// </summary>
public enum VesselBindingStatus
{
    /// <summary>No MMSI is currently bound (for example an IMO-only vessel awaiting an AIS static report).</summary>
    Unbound,

    /// <summary>The vessel is bound to an MMSI (configured statically or auto-bound from an IMO match).</summary>
    Bound,

    /// <summary>
    /// The vessel was previously bound to a different MMSI and was automatically
    /// re-bound after an IMO-matched static report arrived under a new MMSI
    /// (for example following a reflagging).
    /// </summary>
    Rebound,
}
