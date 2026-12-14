namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// The chart feature a watch area was made from, so a host can find it again
/// (select it, show its Object information) and tell drawn areas from charted
/// ones.
/// </summary>
/// <param name="DatasetId">The loaded dataset's id, as the host's dataset catalog gives it.</param>
/// <param name="FeatureId">The feature's id in that dataset: an S-101 feature record id, or an S-127 <c>gml:id</c>.</param>
/// <param name="FeatureType">The feature type code, such as <c>VesselTrafficServiceArea</c>.</param>
public sealed record WatchFeatureLink(string DatasetId, string FeatureId, string FeatureType);
