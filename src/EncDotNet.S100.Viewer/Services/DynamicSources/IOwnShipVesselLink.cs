namespace EncDotNet.S100.Viewer.Services.DynamicSources;

/// <summary>
/// Own ship's link to an AIS vessel (own-ship UX design P7): start from it,
/// shadow it, or release it. Every place that offers Release (the Own ship
/// panel, Object information, the Vessels panel and the map's context menu)
/// goes through it, so they all do the same thing.
/// </summary>
internal interface IOwnShipVesselLink
{
    /// <summary>The vessel own ship started from or shadows, or <see langword="null"/>.</summary>
    HelmVesselStatus? Status { get; }

    /// <summary>
    /// Raised when <see cref="Status"/> changes: a vessel is taken or
    /// released, a shadowed vessel reports, is lost or is found again. May
    /// be raised on any thread.
    /// </summary>
    event EventHandler? Changed;

    /// <summary>Starts from or shadows <paramref name="mmsi"/>, and turns own ship on.</summary>
    /// <param name="mmsi">The vessel.</param>
    /// <param name="mode">Start from it once, or shadow it.</param>
    /// <returns>Whether the vessel's report was taken at once or own ship waits for one.</returns>
    PirateFollowOutcome Engage(uint mmsi, HelmVesselMode mode);

    /// <summary>
    /// Lets go of the vessel. Own ship stays simulated at its current
    /// position, course and speed, at the size set in Settings › Vessels, and
    /// the vessel shows again. Does nothing when no vessel is linked.
    /// </summary>
    void Release();
}
