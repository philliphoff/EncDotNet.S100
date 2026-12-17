using EncDotNet.S100.DataModel;
using EncDotNet.S100.Tracking.Watch;

namespace EncDotNet.S100.DynamicSources.Ais;

/// <summary>
/// A vessel where it last reported, as <see cref="ReportingMonitor.Observe"/>
/// takes it, from <see cref="AggregatedAisFeatureSource.GetReportedVessels"/>.
/// </summary>
/// <param name="Vessel">The vessel, with the name, length and ship type it sends.</param>
/// <param name="Position">Its last reported position.</param>
/// <param name="ReportedAt">When it was there.</param>
public sealed record ReportedVessel(ReportingVessel Vessel, GeoPosition Position, DateTimeOffset ReportedAt);
