namespace EncDotNet.S100.Viewer.Services.DynamicSources;

/// <summary>
/// Read-only view of own ship's link to an AIS vessel (start from or
/// shadow, own-ship UX design P7) for UI consumers that need to reflect it
/// without taking a dependency on the concrete
/// <see cref="PirateModeController"/>. The Vessels panel binds to it to
/// label the own-ship row and gate its start-from, shadow and release
/// commands.
/// </summary>
internal interface IHelmStatusProvider
{
    /// <summary>
    /// <see langword="true"/> while a vessel is linked, regardless of
    /// whether a report has been taken yet.
    /// </summary>
    bool IsActive { get; }

    /// <summary>MMSI of the linked vessel, or <see langword="null"/>
    /// when inactive.</summary>
    uint? FollowedMmsi { get; }

    /// <summary>
    /// The report time of the last AIS report own ship took, or
    /// <see langword="null"/> when none has been taken since the link began.
    /// Distinguishes "linked" (a report has landed) from "armed, waiting"
    /// (still at the previous own-ship fix).
    /// </summary>
    DateTimeOffset? LastFixUtc { get; }

    /// <summary>The linked vessel, its mode and whether it is lost, or <see langword="null"/>.</summary>
    HelmVesselStatus? Status { get; }
}
