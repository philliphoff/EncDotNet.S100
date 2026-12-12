using System.Text.Json.Serialization;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;

namespace EncDotNet.S100.Viewer;

/// <summary>Which close approach limits apply. Never switched automatically.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CloseApproachPreset>))]
internal enum CloseApproachPreset
{
    /// <summary>0.5 NM within 15 minutes.</summary>
    Standard,

    /// <summary>0.2 NM within 6 minutes.</summary>
    Harbour,

    /// <summary>1 NM within 20 minutes.</summary>
    Coastal,

    /// <summary><see cref="VesselTrafficSettings.CustomDistanceNauticalMiles"/> within <see cref="VesselTrafficSettings.CustomTimeMinutes"/>.</summary>
    Custom,
}

/// <summary>Which vessels draw their past track.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PastTrackVessels>))]
internal enum PastTrackVessels
{
    /// <summary>The selected vessel and those with a close approach alert.</summary>
    SelectedAndCloseApproaches,

    /// <summary>No vessel.</summary>
    None,

    /// <summary>Every vessel.</summary>
    All,
}

/// <summary>
/// How vessels are drawn and which close approaches alert (design note
/// <c>docs/design/ais-traffic-ux.md</c>). Persisted under
/// <see cref="ViewerSettings.VesselTraffic"/>; read and change it through
/// <see cref="Services.DynamicSources.Ais.VesselTrafficState"/>, with a <c>with</c> copy.
/// </summary>
/// <remarks>The properties have setters, not <c>init</c>: source-generated JSON would otherwise drop their defaults.</remarks>
internal sealed record VesselTrafficSettings
{
    /// <summary>The smallest custom distance, in nautical miles.</summary>
    public const double MinDistanceNauticalMiles = 0.05;

    /// <summary>The largest custom distance, in nautical miles.</summary>
    public const double MaxDistanceNauticalMiles = 10;

    /// <summary>The shortest custom time, in minutes.</summary>
    public const double MinTimeMinutes = 1;

    /// <summary>The longest custom time, in minutes.</summary>
    public const double MaxTimeMinutes = 60;

    /// <summary>Whether close approaches alert.</summary>
    public bool AlertsEnabled { get; set; } = true;

    /// <summary>The limits in use.</summary>
    public CloseApproachPreset Preset { get; set; } = CloseApproachPreset.Standard;

    /// <summary>The distance of <see cref="CloseApproachPreset.Custom"/>, kept while another preset is in use.</summary>
    public double CustomDistanceNauticalMiles { get; set; } = 0.5;

    /// <summary>The time of <see cref="CloseApproachPreset.Custom"/>, kept while another preset is in use.</summary>
    public double CustomTimeMinutes { get; set; } = 15;

    /// <summary>Whether a vessel crossing ahead within the distance also alerts.</summary>
    public bool IncludeCrossingAhead { get; set; } = true;

    /// <summary>Whether vessels at anchor, moored or stopped alert.</summary>
    public bool IncludeStationary { get; set; }

    /// <summary>The length of course vectors in minutes, own ship's too: 0 (off), 6, 12 or 30.</summary>
    public int CourseVectorMinutes { get; set; } = 6;

    /// <summary>Which vessels draw their past track.</summary>
    public PastTrackVessels PastTracks { get; set; } = PastTrackVessels.SelectedAndCloseApproaches;

    /// <summary>The length of past tracks in minutes: 6, 12 or 30.</summary>
    public int PastTrackMinutes { get; set; } = 12;

    /// <summary>The limits in use, with the distance and time they clear beyond.</summary>
    public EncounterThresholds ToThresholds()
    {
        var (distance, minutes) = Limits(Preset);
        return EncounterThresholds.ForLimits(
            Length.FromNauticalMiles(distance),
            TimeSpan.FromMinutes(minutes),
            IncludeCrossingAhead);
    }

    /// <summary>The distance in nautical miles and time in minutes of a preset.</summary>
    /// <param name="preset">The preset.</param>
    public (double DistanceNauticalMiles, double TimeMinutes) Limits(CloseApproachPreset preset) => preset switch
    {
        CloseApproachPreset.Harbour => Of(EncounterThresholds.Harbour),
        CloseApproachPreset.Coastal => Of(EncounterThresholds.Coastal),
        CloseApproachPreset.Custom => (
            ClampOr(CustomDistanceNauticalMiles, MinDistanceNauticalMiles, MaxDistanceNauticalMiles, 0.5),
            ClampOr(CustomTimeMinutes, MinTimeMinutes, MaxTimeMinutes, 15)),
        _ => Of(EncounterThresholds.Default),
    };

    /// <summary>The options of the AIS layer these settings ask for.</summary>
    public AisTrafficOptions ToTrafficOptions() => new()
    {
        Thresholds = ToThresholds(),
        AlertsEnabled = AlertsEnabled,
        IncludeStationaryTargets = IncludeStationary,
        PredictionHorizon = TimeSpan.FromMinutes(Math.Clamp(CourseVectorMinutes, 0, 30)),
        PastTrackLength = PastTracks == PastTrackVessels.None
            ? TimeSpan.Zero
            : TimeSpan.FromMinutes(Math.Clamp(PastTrackMinutes, 0, 30)),
    };

    private static (double DistanceNauticalMiles, double TimeMinutes) Of(EncounterThresholds thresholds) =>
        (thresholds.MaxCpa.TotalNauticalMiles, thresholds.MaxTcpa.TotalMinutes);

    // A hand-edited settings file can hold anything.
    private static double ClampOr(double value, double min, double max, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
}
