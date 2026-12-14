namespace EncDotNet.S100.Tracking.Watch;

/// <summary>Why a close approach between two vessels does not alert.</summary>
public enum AreaEncounterQuiet
{
    /// <summary>Not quiet: the pair alerts by the area's limits.</summary>
    None = 0,

    /// <summary>
    /// One of the two is a service craft (towing, pilot, tug or port tender)
    /// and the other is not; see <see cref="AreaEncounterOptions.QuietServicePairs"/>.
    /// </summary>
    ServiceCraft = 1,

    /// <summary>The operator ignored the pair; see <see cref="AreaEncounterMonitor.IgnorePair"/>.</summary>
    Ignored = 2,
}
