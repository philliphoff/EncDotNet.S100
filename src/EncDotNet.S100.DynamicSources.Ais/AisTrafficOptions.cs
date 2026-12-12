using EncDotNet.S100.Tracking;

namespace EncDotNet.S100.DynamicSources.Ais;

/// <summary>
/// What an <see cref="AggregatedAisFeatureSource"/> alerts on and draws ahead
/// of and behind each target. Set
/// <see cref="AggregatedAisFeatureSource.TrafficOptions"/> to change them while it runs.
/// </summary>
public sealed record AisTrafficOptions
{
    /// <summary>The defaults: 0.5 NM within 15 minutes, 6 minute course vectors.</summary>
    public static AisTrafficOptions Default { get; } = new();

    /// <summary>The limits of a close approach and how far ahead approaches are predicted.</summary>
    public EncounterThresholds Thresholds { get; init; } = EncounterThresholds.Default;

    /// <summary>
    /// Whether close approaches raise alerts. When off, targets still carry
    /// their predicted closest approach, but none is marked dangerous.
    /// </summary>
    public bool AlertsEnabled { get; init; } = true;

    /// <summary>Whether targets at anchor, moored or stopped raise alerts. Off by default.</summary>
    public bool IncludeStationaryTargets { get; init; }

    /// <summary>How far ahead each target's predicted path reaches; <see cref="TimeSpan.Zero"/> for none.</summary>
    public TimeSpan PredictionHorizon { get; init; } = AggregatedAisFeatureSource.DefaultPredictionHorizon;

    /// <summary>
    /// How much of each target's past track is published, up to
    /// <see cref="TargetTrackerOptions.HistoryRetention"/>;
    /// <see langword="null"/> for all of it and <see cref="TimeSpan.Zero"/> for none.
    /// </summary>
    public TimeSpan? PastTrackLength { get; init; }
}
