namespace EncDotNet.S100.DynamicSources.Ais;

/// <summary>
/// The names of the <see cref="DynamicFeature.Attributes"/> an
/// <see cref="AggregatedAisFeatureSource"/> gives each target. An attribute
/// that isn't known is absent.
/// </summary>
public static class AisTargetAttributes
{
    /// <summary>The MMSI, a <see cref="uint"/>.</summary>
    public const string Mmsi = "mmsi";

    /// <summary>The raw ship type code (ITU-R M.1371-5 Table 53), an <see cref="int"/>; see <see cref="AisShipTypeFacts"/>.</summary>
    public const string ShipType = "shipType";

    /// <summary>The <see cref="AisShipTypeClass"/> of <see cref="ShipType"/>.</summary>
    public const string ShipTypeClass = "shipTypeClass";

    /// <summary>The maximum present static draught in metres, a <see cref="double"/>.</summary>
    public const string DraughtMetres = "draughtMetres";

    /// <summary>The last reported <see cref="AisNavigationStatus"/>.</summary>
    public const string NavigationStatus = "navigationStatus";

    /// <summary>The <see cref="Tracking.TargetLifecycleState"/>.</summary>
    public const string LifecycleState = "lifecycleState";

    /// <summary>
    /// Whether the features are for a time well after now, so the position is
    /// a prediction however fresh the last report is, a <see cref="bool"/>.
    /// It's <see langword="false"/> on a live map, whose positions are only
    /// carried forward from the last report to now.
    /// </summary>
    public const string IsPrediction = "isPrediction";

    /// <summary>Whether the target is at anchor, moored or stopped, a <see cref="bool"/>.</summary>
    public const string IsStationary = "isStationary";

    /// <summary>Whether this is the host's own transponder (<c>!AIVDO</c>), a <see cref="bool"/>.</summary>
    public const string IsOwnVessel = "isOwnVessel";

    /// <summary>The providers that report the target, a list of <see cref="AisTargetSourceReport"/>, the used one first.</summary>
    public const string SourceReports = "sourceReports";

    /// <summary>
    /// Whether the target has a confirmed close-approach alert, a
    /// <see cref="bool"/>. It follows <see cref="Tracking.EncounterAlertTracker"/>,
    /// so it doesn't flicker as reports jitter across a limit.
    /// </summary>
    public const string IsDangerous = "isDangerous";

    /// <summary>The predicted closest approach in metres, a <see cref="double"/>.</summary>
    public const string CpaMetres = "cpaMetres";

    /// <summary>The time to the closest approach in seconds, a <see cref="double"/>.</summary>
    public const string TcpaSeconds = "tcpaSeconds";

    /// <summary>Whether the range is closing, a <see cref="bool"/>.</summary>
    public const string IsApproaching = "isApproaching";

    /// <summary>The range from own ship in metres, a <see cref="double"/>.</summary>
    public const string RangeMetres = "rangeMetres";

    /// <summary>The true bearing from own ship in degrees, a <see cref="double"/>.</summary>
    public const string BearingDegrees = "bearingDegrees";

    /// <summary>The bearing clockwise from own ship's bow in degrees, a <see cref="double"/>.</summary>
    public const string RelativeBearingDegrees = "relativeBearingDegrees";

    /// <summary>The geometry of the encounter, a <see cref="Tracking.ColregsEncounterKind"/>.</summary>
    public const string EncounterKind = "colregsKind";

    /// <summary>The bow crossing range in metres, negative astern, a <see cref="double"/>.</summary>
    public const string BowCrossingMetres = "bcrMetres";

    /// <summary>The time to the bow crossing in seconds, a <see cref="double"/>.</summary>
    public const string BowCrossingSeconds = "tbcrSeconds";

    /// <summary>Own ship's predicted position at the closest approach, on alerting targets.</summary>
    public const string CpaReferencePosition = "cpaReferencePosition";

    /// <summary>The target's predicted position at the closest approach, on alerting targets.</summary>
    public const string CpaTargetPosition = "cpaTargetPosition";

    /// <summary>The past track, a list of position lists split at reporting gaps.</summary>
    public const string TrackSegments = "trackSegments";

    /// <summary>The predicted path, a list of positions.</summary>
    public const string PredictedPath = "predictedPath";
}

/// <summary>One provider's reports of a target.</summary>
public sealed record AisTargetSourceReport
{
    /// <summary>The provider, an <see cref="AisProviderEntry.ProviderId"/>.</summary>
    public required string ProviderId { get; init; }

    /// <summary>When the provider's last position report of the target arrived here.</summary>
    public required DateTimeOffset LastReceivedAt { get; init; }

    /// <summary>Whether the target's current position came from this provider.</summary>
    public required bool IsUsed { get; init; }
}
