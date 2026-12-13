namespace EncDotNet.S100.Viewer.Services.DynamicSources;

/// <summary>
/// The AIS vessel own ship started from or shadows, as the Own ship panel,
/// its status cell, the Vessels panel and the context menu show it
/// (own-ship UX design P7).
/// </summary>
/// <param name="Mmsi">The vessel's MMSI.</param>
/// <param name="Name">The vessel's name from its static report, or <see langword="null"/> while it isn't known.</param>
/// <param name="Mode">Whether own ship started from the vessel or shadows it.</param>
/// <param name="LastReportUtc">
/// When own ship last took a report from the vessel, on the viewer's clock
/// (not the report's own time stamp, which a replay sets in the past), or
/// <see langword="null"/> while it waits for the vessel's first report.
/// </param>
/// <param name="LostFor">
/// While shadowing, how long the vessel has been silent once it counts as
/// lost (see <see cref="PirateModeController.LostAfter"/>); otherwise
/// <see langword="null"/>. Own ship dead-reckons while the vessel is lost.
/// </param>
internal sealed record HelmVesselStatus(
    uint Mmsi,
    string? Name,
    HelmVesselMode Mode,
    DateTimeOffset? LastReportUtc,
    TimeSpan? LostFor)
{
    /// <summary>Whether own ship waits for the vessel's first report.</summary>
    public bool IsWaiting => LastReportUtc is null;

    /// <summary>Whether the shadowed vessel has stopped reporting.</summary>
    public bool IsLost => LostFor is not null;

    /// <summary>Whether own ship shadows the vessel.</summary>
    public bool IsShadowing => Mode == HelmVesselMode.Shadow;
}
