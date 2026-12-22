using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking.Watch;

namespace EncDotNet.S100.Datasets.Pipelines.Watch;

/// <summary>
/// A charted feature that matters to a shore watch, read from a loaded S-101
/// (S-401, translated S-57) or S-127 dataset into product-neutral form.
/// </summary>
/// <remarks>
/// <para>
/// Geometry keeps the feature's own primitives: <see cref="Surfaces"/> for
/// areas, <see cref="Curves"/> or <see cref="Points"/> for a calling-in
/// point charted as a line or a point. The attributes are those a watch
/// uses; an attribute the product doesn't carry is empty
/// (S-101 has no <c>callSign</c> or <c>categoryOfVessel</c> on a
/// <c>RadioCallingInPoint</c>).
/// </para>
/// </remarks>
public sealed class ChartWatchFeature
{
    /// <summary>What the feature is to the watch.</summary>
    public required ChartWatchFeatureKind Kind { get; init; }

    /// <summary>The product specification of the dataset it came from, as the dataset declares it.</summary>
    public required SpecRef Spec { get; init; }

    /// <summary>The loaded dataset's id.</summary>
    public required string DatasetId { get; init; }

    /// <summary>The feature's id in its dataset: an S-101 feature record id, or an S-127 <c>gml:id</c>.</summary>
    public required string FeatureId { get; init; }

    /// <summary>The feature type code, such as <c>RadioCallingInPoint</c>.</summary>
    public required string FeatureType { get; init; }

    /// <summary>The feature's name: <c>featureName</c>'s <c>name</c>, or S-57 <c>OBJNAM</c>; <see langword="null"/> when unnamed.</summary>
    public string? Name { get; init; }

    /// <summary>The feature's surfaces, with their holes; empty for a point or curve.</summary>
    public IReadOnlyList<SurfacePart> Surfaces { get; init; } = [];

    /// <summary>The feature's curves; empty unless it is charted as a curve.</summary>
    public IReadOnlyList<IReadOnlyList<GeoPosition>> Curves { get; init; } = [];

    /// <summary>The feature's points; empty unless it is charted as a point.</summary>
    public IReadOnlyList<GeoPosition> Points { get; init; } = [];

    /// <summary>The box round the feature's geometry.</summary>
    public required BoundingBox Bounds { get; init; }

    /// <summary>
    /// The <c>orientationValue</c> values (S-57 <c>ORIENT</c>): for a calling-in
    /// point, the direction of the line it reports across, from true north.
    /// At most two (S-127 FC 2.0.0); empty when not charted.
    /// </summary>
    public IReadOnlyList<Angle> Orientations { get; init; } = [];

    /// <summary>The <c>trafficFlow</c> (S-57 <c>TRAFIC</c>) of a calling-in point or fairway, or <see langword="null"/> when not charted.</summary>
    public TrafficFlow? TrafficFlow { get; init; }

    /// <summary>The VHF channels to call on: <c>communicationChannel</c> (S-57 <c>COMCHA</c>), as charted.</summary>
    public IReadOnlyList<string> CommunicationChannels { get; init; } = [];

    /// <summary>The call sign to call: S-127 <c>callSign</c>; <see langword="null"/> when not charted.</summary>
    public string? CallSign { get; init; }

    /// <summary>
    /// The S-127 FC 2.0.0 <c>categoryOfVessel</c> codes of the vessels that
    /// must report (1 general cargo … 17 sport fishing); empty for all.
    /// </summary>
    public IReadOnlyList<int> CategoriesOfVessel { get; init; } = [];

    /// <summary>
    /// The <c>categoryOfCargo</c> codes (S-127 FC 2.0.0 on a calling-in point,
    /// S-101 FC 2.0.0/2.1.0 on an anchorage; 7 is dangerous or hazardous);
    /// empty when not charted.
    /// </summary>
    public IReadOnlyList<int> CategoriesOfCargo { get; init; } = [];

    /// <summary>The <c>categoryOfAnchorage</c> codes (S-57 <c>CATACH</c>) of an anchorage; empty otherwise.</summary>
    public IReadOnlyList<int> CategoriesOfAnchorage { get; init; } = [];

    /// <summary>
    /// The features this one consists of: for an S-127 service area, the
    /// <see cref="FeatureId"/>s its <c>consistsOf</c> role names (S-127 FC
    /// 2.0.0 <c>TrafficControlServiceAggregation</c>), in the same dataset.
    /// </summary>
    public IReadOnlyList<string> ComponentIds { get; init; } = [];

    /// <summary>
    /// The feature this one is part of: for an S-127 calling-in point, its
    /// service area's <see cref="FeatureId"/> (role <c>componentOf</c>, or the
    /// area's <c>consistsOf</c>); <see langword="null"/> otherwise.
    /// </summary>
    public string? ComponentOfId { get; init; }

    /// <summary>The link a watch area made from this feature keeps.</summary>
    public WatchFeatureLink Link => new(DatasetId, FeatureId, FeatureType);

    /// <summary>
    /// A watch area made from the feature: its surfaces, named after it, at
    /// <see cref="WatchLimits.Standard"/>, linked back to it.
    /// </summary>
    /// <param name="id">The area's id, or <see langword="null"/> for <c>"{DatasetId}/{FeatureId}"</c>.</param>
    /// <returns>The area, or <see langword="null"/> when the feature has no surface (a point anchorage, a calling-in point).</returns>
    public WatchArea? ToWatchArea(string? id = null)
    {
        if (Surfaces.Count == 0)
        {
            return null;
        }

        return new WatchArea(id ?? $"{DatasetId}/{FeatureId}", Name ?? FeatureType, Surfaces) { Source = Link };
    }

    /// <summary>
    /// The reporting lines of a calling-in point (design note
    /// <c>vts-watch-ux.md</c>, P4): one per curve, solid, and one per point,
    /// across its first <see cref="Orientations"/> value, half a nautical mile
    /// each side, with <see cref="ReportingLine.IsFromPoint"/> set.
    /// </summary>
    /// <remarks>
    /// Each line takes the feature's name (or its type), its
    /// <see cref="Orientations"/> as <see cref="ReportingLine.Directions"/>,
    /// <see cref="TrafficFlow"/>, <see cref="CommunicationChannels"/>,
    /// <see cref="CallSign"/> and <see cref="Link"/>, and the rule
    /// <see cref="ChartReportingRules.FromCategories"/> makes from
    /// <see cref="CategoriesOfVessel"/> and <see cref="CategoriesOfCargo"/>.
    /// </remarks>
    /// <param name="id">The id of the first line, or <see langword="null"/> for <c>"{DatasetId}/{FeatureId}"</c>; later lines add <c>"#2"</c>, <c>"#3"</c> and so on.</param>
    /// <returns>The lines; empty unless <see cref="Kind"/> is <see cref="ChartWatchFeatureKind.RadioCallingInPoint"/>.</returns>
    public IReadOnlyList<ReportingLine> ToReportingLines(string? id = null)
    {
        if (Kind != ChartWatchFeatureKind.RadioCallingInPoint)
        {
            return [];
        }

        var baseId = id ?? $"{DatasetId}/{FeatureId}";
        var name = Name ?? FeatureType;
        var rule = ChartReportingRules.FromCategories(CategoriesOfVessel, CategoriesOfCargo);
        Angle? orientation = Orientations.Count > 0 ? Orientations[0] : null;
        var lines = new List<ReportingLine>();
        string NextId() => lines.Count == 0 ? baseId : $"{baseId}#{lines.Count + 1}";
        ReportingLine Complete(ReportingLine line) => new(line)
        {
            Directions = Orientations,
            TrafficFlow = TrafficFlow,
            Rule = rule,
            CommunicationChannels = CommunicationChannels,
            CallSign = CallSign,
            Source = Link,
        };

        foreach (var curve in Curves)
        {
            if (curve.Count >= 2)
            {
                lines.Add(Complete(new ReportingLine(NextId(), name, curve)));
            }
        }

        foreach (var point in Points)
        {
            lines.Add(Complete(ReportingLine.FromPoint(NextId(), name, point, orientation)));
        }

        return lines;
    }

    /// <summary>Every position of the feature's geometry: points, curve vertices and exterior-ring vertices.</summary>
    internal IEnumerable<GeoPosition> Positions() =>
        Points.Concat(Curves.SelectMany(c => c)).Concat(Surfaces.SelectMany(s => s.ExteriorRing));
}
