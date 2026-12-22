namespace EncDotNet.S100.Tracking;

/// <summary>
/// Encounter geometry classified according to the International Regulations
/// for Preventing Collisions at Sea (COLREGs Part B, Rules 13–15), from the
/// perspective of the reference vessel.
/// </summary>
public enum ColregsEncounterKind
{
    /// <summary>No close-quarters encounter geometry (diverging, stationary, or outside horizon).</summary>
    None = 0,

    /// <summary>Reciprocal or nearly reciprocal courses ahead of both vessels (COLREGs Rule 14).</summary>
    HeadOn = 1,

    /// <summary>
    /// Crossing encounter with the other vessel on the reference vessel's
    /// starboard side; the reference vessel is give-way (COLREGs Rule 15).
    /// </summary>
    CrossingGiveWay = 2,

    /// <summary>
    /// Crossing encounter with the other vessel on the reference vessel's port
    /// side; the reference vessel is stand-on (COLREGs Rule 15).
    /// </summary>
    CrossingStandOn = 3,

    /// <summary>
    /// Reference vessel is approaching the target from more than 22.5° abaft
    /// the target's beam (COLREGs Rule 13).
    /// </summary>
    Overtaking = 4,

    /// <summary>
    /// Target is approaching the reference vessel from more than 22.5° abaft
    /// the reference vessel's beam (COLREGs Rule 13).
    /// </summary>
    BeingOvertaken = 5,
}
