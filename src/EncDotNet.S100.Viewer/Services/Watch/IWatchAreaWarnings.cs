using EncDotNet.S100.Tracking.Watch;

namespace EncDotNet.S100.Viewer.Services.Watch;

/// <summary>
/// The navigational warnings in force inside a watch area, for Watch › Areas
/// (shore watch design note P2): how many, and a way to list them in the
/// Navigational warnings panel. Watch doesn't list warnings itself.
/// </summary>
internal interface IWatchAreaWarnings
{
    /// <summary>
    /// How many warning parts are in force at the Navigational warnings
    /// panel's time (now or the view time) and lie in or cross <paramref name="area"/>.
    /// </summary>
    /// <param name="area">The watch area.</param>
    /// <returns>The count; text-only parts never count.</returns>
    int CountInForce(WatchArea area);

    /// <summary>Opens the Navigational warnings panel with its area filter set to the area.</summary>
    /// <param name="areaId">The watch area's id.</param>
    void ShowInArea(string areaId);

    /// <summary>Raised when the counts may have changed: warnings, the panel's time, or the areas.</summary>
    event EventHandler? InForceChanged;
}
