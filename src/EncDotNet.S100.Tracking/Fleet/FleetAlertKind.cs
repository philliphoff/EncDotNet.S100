namespace EncDotNet.S100.Tracking.Fleet;

/// <summary>
/// Classification of a proactive fleet or voyage alert raised by
/// <see cref="FleetAlertMonitor"/>.
/// </summary>
public enum FleetAlertKind
{
    /// <summary>
    /// High-signal default: a vessel has diverted from its assigned voyage
    /// (<see cref="Voyage.VoyageStatus.Diverted"/>).
    /// </summary>
    VoyageDiverted,

    /// <summary>
    /// High-signal default: a vessel is outside its active cross-track or
    /// course corridor on an assigned voyage (<see cref="Voyage.VoyageStatus.OffTrack"/>).
    /// </summary>
    VoyageOffTrack,

    /// <summary>
    /// High-signal default: signal has been lost for a vessel on an active
    /// assigned voyage (<see cref="Voyage.VoyageStatus.SignalLost"/>).
    /// </summary>
    VoyageSignalLost,

    /// <summary>
    /// High-signal default: one or more new passage risk findings appeared
    /// ahead of a vessel on its assigned voyage.
    /// </summary>
    VoyageRiskAdded,

    /// <summary>
    /// High-signal default: one or more existing passage risk findings
    /// worsened ahead of a vessel on its assigned voyage.
    /// </summary>
    VoyageRiskWorsened,

    /// <summary>
    /// High-signal default: an IMO-matched managed vessel was rebound from one
    /// MMSI to a different MMSI (indicating reflagging or transponder change).
    /// </summary>
    MmsiRebound,

    /// <summary>
    /// Opt-in signal: a vessel's estimated arrival has slipped behind its
    /// planned schedule beyond the voyage schedule-slip threshold.
    /// </summary>
    VoyageDelayed,

    /// <summary>
    /// Opt-in signal: a vessel's AIS-reported static draught differs from its
    /// configured profile draft by at least <see cref="FleetMonitor.DraftDiscrepancyTolerance"/>.
    /// </summary>
    DraftDiscrepancy,

    /// <summary>
    /// Opt-in signal: a previously active fleet vessel transitioned from
    /// <see cref="FleetVesselPresence.Live"/> or <see cref="FleetVesselPresence.Stale"/>
    /// to <see cref="FleetVesselPresence.Silent"/>.
    /// </summary>
    VesselSilent,

    /// <summary>
    /// Opt-in signal: a vessel arrived at the destination of its assigned
    /// voyage (<see cref="Voyage.VoyageStatus.Arrived"/>).
    /// </summary>
    VoyageArrived,

    /// <summary>
    /// High-signal default: a vessel's live under-hull or look-ahead
    /// under-keel clearance (UKC) is below its required margin.
    /// </summary>
    UkcBreach,

    /// <summary>
    /// High-signal default: charted land, drying area, shoaler depth area, or
    /// isolated danger lies ahead in the vessel's projected corridor.
    /// </summary>
    GroundingAhead,
}
