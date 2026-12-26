namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// The kind of charted or regulatory zone represented by a <see cref="ComplianceZone"/>.
/// </summary>
public enum ComplianceZoneKind
{
    /// <summary>A traffic separation scheme lane part (<c>TrafficSeparationSchemeLanePart</c>).</summary>
    TssLane,

    /// <summary>A traffic separation zone surface (<c>SeparationZoneOrLine</c> surface or legacy <c>TrafficSeparationZone</c>).</summary>
    SeparationZone,

    /// <summary>A traffic separation scheme crossing (<c>TrafficSeparationSchemeCrossing</c>).</summary>
    TssCrossing,

    /// <summary>A traffic separation scheme roundabout (<c>TrafficSeparationSchemeRoundabout</c>).</summary>
    TssRoundabout,

    /// <summary>A precautionary area (<c>PrecautionaryArea</c>).</summary>
    PrecautionaryArea,

    /// <summary>An inshore traffic zone (<c>InshoreTrafficZone</c>).</summary>
    InshoreTrafficZone,

    /// <summary>A regulated or restricted area (restricted, military practice, offshore production, submarine transit, anchorage, mooring, fairway, dredged, or marine farm area).</summary>
    RestrictedArea,

    /// <summary>An area whose primary compliance constraint is a charted vessel speed limit.</summary>
    SpeedZone,

    /// <summary>A marine protected area (S-122 <c>MarineProtectedArea</c>).</summary>
    MarineProtectedArea,

    /// <summary>An active navigational warning surface (S-124 <c>NavwarnPart</c> or <c>NavwarnAreaAffected</c>).</summary>
    NavigationalWarning,
}
