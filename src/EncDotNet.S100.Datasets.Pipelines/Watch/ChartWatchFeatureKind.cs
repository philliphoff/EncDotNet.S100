namespace EncDotNet.S100.Datasets.Pipelines.Watch;

/// <summary>What a charted feature is to a shore watch.</summary>
public enum ChartWatchFeatureKind
{
    /// <summary>
    /// A vessel traffic service area: S-101 <c>VesselTrafficServiceArea</c>
    /// (FC 2.0.0/2.1.0, surface) or S-127 <c>VesselTrafficServiceArea</c>
    /// (FC 2.0.0, surface; role <c>consistsOf</c> its calling-in points).
    /// A watch area can be made from it.
    /// </summary>
    VesselTrafficServiceArea,

    /// <summary>
    /// A ship reporting service area: S-127 <c>ShipReportingService</c> (FC
    /// 2.0.0, surface, a <c>ReportableServiceArea</c>; role
    /// <c>consistsOf</c>). A watch area can be made from it.
    /// </summary>
    ShipReportingService,

    /// <summary>
    /// A reporting point: S-101 <c>RadioCallingInPoint</c> (FC 2.0.0/2.1.0)
    /// or S-127 <c>RadioCallingInPoint</c> (FC 2.0.0), a point or a curve;
    /// S-57 <c>RDOCAL</c> through the S-101 translation.
    /// </summary>
    RadioCallingInPoint,

    /// <summary>
    /// An anchorage: S-101 <c>AnchorageArea</c> (FC 2.0.0/2.1.0, point or
    /// surface); S-57 <c>ACHARE</c> through the translation. S-127 has none.
    /// A watch area can be made from a surface one.
    /// </summary>
    AnchorageArea,

    /// <summary>A fairway: S-101 <c>Fairway</c> (FC 2.0.0/2.1.0, surface); S-57 <c>FAIRWY</c>.</summary>
    Fairway,

    /// <summary>
    /// A part of a traffic separation scheme: S-101
    /// <c>TrafficSeparationSchemeLanePart</c>, <c>SeparationZoneOrLine</c>
    /// (surface), <c>TrafficSeparationSchemeCrossing</c> and
    /// <c>TrafficSeparationSchemeRoundabout</c> (FC 2.0.0/2.1.0, surfaces);
    /// S-57 <c>TSSLPT</c>, <c>TSEZNE</c>, <c>TSSCRS</c> and <c>TSSRON</c>.
    /// </summary>
    TrafficSeparationSchemePart,

    /// <summary>
    /// A place vessels lie made fast: S-101 <c>Berth</c> or <c>MooringArea</c>
    /// (FC 2.0.0/2.1.0, point, curve or surface); S-57 <c>BERTHS</c> through
    /// the translation.
    /// </summary>
    Berth,
}
