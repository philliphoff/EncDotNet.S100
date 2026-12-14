namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// The close-approach limits of a watch area: a preset, or custom
/// <see cref="EncounterThresholds"/>.
/// </summary>
/// <remarks>
/// A preset's thresholds are the matching <see cref="EncounterThresholds"/>
/// set, so a host can show the preset by name and still hand
/// <see cref="Thresholds"/> to <see cref="EncounterAnalyzer"/> and
/// <see cref="EncounterAlertTracker"/>.
/// </remarks>
public sealed record WatchLimits
{
    private WatchLimits(WatchLimitsPreset preset, EncounterThresholds thresholds)
    {
        Preset = preset;
        Thresholds = thresholds;
    }

    /// <summary>The Harbour preset: <see cref="EncounterThresholds.Harbour"/>.</summary>
    public static WatchLimits Harbour { get; } = new(WatchLimitsPreset.Harbour, EncounterThresholds.Harbour);

    /// <summary>The Standard preset: <see cref="EncounterThresholds.Default"/>. A new watch area starts here.</summary>
    public static WatchLimits Standard { get; } = new(WatchLimitsPreset.Standard, EncounterThresholds.Default);

    /// <summary>The Coastal preset: <see cref="EncounterThresholds.Coastal"/>.</summary>
    public static WatchLimits Coastal { get; } = new(WatchLimitsPreset.Coastal, EncounterThresholds.Coastal);

    /// <summary>Which preset these are, or <see cref="WatchLimitsPreset.Custom"/>.</summary>
    public WatchLimitsPreset Preset { get; }

    /// <summary>The thresholds to evaluate and alert with.</summary>
    public EncounterThresholds Thresholds { get; }

    /// <summary>The limits of a preset.</summary>
    /// <param name="preset">A preset other than <see cref="WatchLimitsPreset.Custom"/>.</param>
    /// <returns>The preset's limits.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="preset"/> is <see cref="WatchLimitsPreset.Custom"/> or unknown.</exception>
    public static WatchLimits FromPreset(WatchLimitsPreset preset) => preset switch
    {
        WatchLimitsPreset.Harbour => Harbour,
        WatchLimitsPreset.Standard => Standard,
        WatchLimitsPreset.Coastal => Coastal,
        _ => throw new ArgumentOutOfRangeException(nameof(preset), preset, "A custom preset needs thresholds; use Custom."),
    };

    /// <summary>Limits the operator chose.</summary>
    /// <param name="thresholds">The thresholds, such as from <see cref="EncounterThresholds.ForLimits"/>.</param>
    /// <returns>Custom limits.</returns>
    public static WatchLimits Custom(EncounterThresholds thresholds)
    {
        ArgumentNullException.ThrowIfNull(thresholds);
        return new WatchLimits(WatchLimitsPreset.Custom, thresholds);
    }
}
