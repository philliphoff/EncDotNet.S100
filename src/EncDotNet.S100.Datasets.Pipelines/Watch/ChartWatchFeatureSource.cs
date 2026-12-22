using System.Globalization;
using System.Runtime.CompilerServices;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Datasets.S127;
using EncDotNet.S100.Features;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking.Watch;

namespace EncDotNet.S100.Datasets.Pipelines.Watch;

/// <summary>
/// Finds the charted features a shore watch uses in loaded datasets: VTS
/// areas and ship reporting services a watch area can be made from,
/// reporting (calling-in) points, anchorages, fairways, traffic separation
/// scheme parts and berths.
/// </summary>
/// <remarks>
/// <para>
/// <b>S-101</b> (FC 2.0.0 and 2.1.0, which agree on these codes), and S-401
/// and translated S-57 cells, which load as S-101:
/// <c>VesselTrafficServiceArea</c>, <c>RadioCallingInPoint</c>,
/// <c>AnchorageArea</c>, <c>Fairway</c>, <c>Berth</c>, <c>MooringArea</c>, and the TSS parts
/// <c>TrafficSeparationSchemeLanePart</c>, <c>SeparationZoneOrLine</c>
/// (surfaces only), <c>TrafficSeparationSchemeCrossing</c> and
/// <c>TrafficSeparationSchemeRoundabout</c>. Attributes are read from the
/// feature records, which keep every value of a multi-valued attribute; a
/// translated S-57 cell's acronyms (<c>OBJNAM</c>, <c>ORIENT</c>,
/// <c>TRAFIC</c>, <c>COMCHA</c>, <c>CATACH</c>) are read where the S-101
/// codes are absent.
/// </para>
/// <para>
/// <b>S-127</b> (FC 2.0.0): <c>VesselTrafficServiceArea</c> and
/// <c>ShipReportingService</c> (surfaces, whose <c>consistsOf</c> role names
/// their <c>RadioCallingInPoint</c>s through the
/// <c>TrafficControlServiceAggregation</c> association), and
/// <c>RadioCallingInPoint</c> as a point or a curve with
/// <c>orientationValue</c> (0..2), <c>trafficFlow</c>,
/// <c>communicationChannel</c>, <c>callSign</c>, <c>categoryOfVessel</c> and
/// <c>categoryOfCargo</c>. FC 2.0.0 has no <c>ShipReportingServiceArea</c>;
/// <c>ShipReportingService</c> is its ship reporting area.
/// </para>
/// <para>
/// Each dataset's features are read the first time they are asked for and
/// kept as long as the dataset, so a new source over mostly the same datasets
/// reads only the new ones. It is safe to call from several threads at once.
/// Datasets of other products are ignored.
/// </para>
/// </remarks>
public sealed class ChartWatchFeatureSource
{
    private const double SamePointMetres = 50;

    private static readonly ConditionalWeakTable<LoadedDataset, Lazy<IReadOnlyList<ChartWatchFeature>>> Read = [];

    private readonly IReadOnlyList<LoadedDataset> _datasets;
    private readonly Lazy<IReadOnlyList<ChartWatchFeature>> _features;

    private ChartWatchFeatureSource(IReadOnlyList<LoadedDataset> datasets)
    {
        _datasets = datasets;
        _features = new Lazy<IReadOnlyList<ChartWatchFeature>>(
            () => [.. datasets.SelectMany(FeaturesOf)], LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>Builds the source from a catalog snapshot.</summary>
    /// <param name="datasets">The loaded datasets, such as <see cref="IDatasetCatalog.Datasets"/>.</param>
    /// <returns>The source.</returns>
    public static ChartWatchFeatureSource FromDatasets(IEnumerable<LoadedDataset> datasets)
    {
        ArgumentNullException.ThrowIfNull(datasets);
        return new ChartWatchFeatureSource(datasets.OrderBy(d => d.Id.Value, StringComparer.Ordinal).ToList());
    }

    /// <summary>Every watch feature, by dataset id and then in each dataset's order.</summary>
    public IReadOnlyList<ChartWatchFeature> Features => _features.Value;

    /// <summary>The watch features whose bounds overlap a box.</summary>
    /// <param name="extent">The box, such as a watch area's <see cref="WatchArea.Bounds"/>.</param>
    /// <param name="kind">Only features of this kind, or <see langword="null"/> for all.</param>
    /// <returns>The features.</returns>
    public IReadOnlyList<ChartWatchFeature> Near(BoundingBox extent, ChartWatchFeatureKind? kind = null)
    {
        ArgumentNullException.ThrowIfNull(extent);
        return _features.Value.Where(f => (kind is null || f.Kind == kind) && Overlaps(f.Bounds, extent)).ToList();
    }

    /// <summary>
    /// The watch features that reach into a watch area: some point, curve
    /// vertex or exterior-ring vertex of theirs is inside it.
    /// </summary>
    /// <remarks>
    /// For a calling-in point this is the reporting point the area's
    /// reporting lines come from (design note <c>vts-watch-ux.md</c>, P4).
    /// </remarks>
    /// <param name="area">The watch area.</param>
    /// <param name="kind">Only features of this kind, or <see langword="null"/> for all.</param>
    /// <returns>The features.</returns>
    public IReadOnlyList<ChartWatchFeature> In(WatchArea area, ChartWatchFeatureKind? kind = null)
    {
        ArgumentNullException.ThrowIfNull(area);
        return Near(area.Bounds, kind).Where(f => f.Positions().Any(area.Contains)).ToList();
    }

    /// <summary>
    /// The limits a new watch area starts at, from the water it covers:
    /// <see cref="WatchLimits.Harbour"/> when it reaches into an anchorage
    /// area or a fairway, or lies inside one, since those are confined
    /// waters; otherwise <see cref="WatchLimits.Standard"/>.
    /// </summary>
    /// <remarks>
    /// The shore watch design note (<c>vts-watch-ux.md</c>, P3) has a new area
    /// drawn over a harbour start at Harbour. The charts have no single
    /// harbour feature that every product carries, so anchorages and fairways
    /// stand for it. The operator can change the limits afterwards.
    /// </remarks>
    /// <param name="area">The new watch area.</param>
    /// <returns>The limits to start at.</returns>
    public WatchLimits SuggestLimits(WatchArea area)
    {
        ArgumentNullException.ThrowIfNull(area);
        foreach (var feature in Near(area.Bounds))
        {
            if (feature.Kind is not (ChartWatchFeatureKind.AnchorageArea or ChartWatchFeatureKind.Fairway))
            {
                continue;
            }

            if (feature.Positions().Any(area.Contains)
                || (feature.Surfaces.Count > 0 && area.Surfaces.Any(s => s.ExteriorRing.Any(p => GeoGeometry.Contains(feature.Surfaces, p)))))
            {
                return WatchLimits.Harbour;
            }
        }

        return WatchLimits.Standard;
    }

    /// <summary>
    /// The anchorages, fairways, traffic separation scheme parts and berths an
    /// <see cref="AnchorWatch"/> of some areas checks vessels against (design
    /// note <c>vts-watch-ux.md</c>, P5).
    /// </summary>
    /// <remarks>
    /// Reads only the datasets that reach the areas. An anchorage charted as a
    /// point is left out, since nothing says how far it reaches.
    /// </remarks>
    /// <param name="areas">The watch areas.</param>
    /// <returns>The charted areas whose bounds overlap a watch area's.</returns>
    public AnchorGrounds GetAnchorGrounds(WatchAreaSet areas)
    {
        ArgumentNullException.ThrowIfNull(areas);
        BoundingBox[] boxes = [.. areas.Areas.Select(a => a.Bounds)];
        var features = _datasets
            .Where(d => d.Data is S101DatasetData && boxes.Any(b => Overlaps(d.Bounds, b)))
            .SelectMany(FeaturesOf)
            .Where(f => boxes.Any(b => Overlaps(f.Bounds, b)))
            .ToLookup(f => f.Kind);
        return new AnchorGrounds
        {
            Anchorages = [.. features[ChartWatchFeatureKind.AnchorageArea].Select(ToGround).OfType<AnchorGround>()],
            Fairways =
            [
                .. features[ChartWatchFeatureKind.Fairway].Select(ToGround).OfType<AnchorGround>(),
                .. features[ChartWatchFeatureKind.TrafficSeparationSchemePart].Select(ToGround).OfType<AnchorGround>(),
            ],
            Berths = [.. features[ChartWatchFeatureKind.Berth].Select(f =>
                new AnchorBerth(f.Surfaces, [.. f.Curves, .. f.Points.Select(p => new[] { p })]))],
        };
    }

    // A ring a cell gives too few vertices for encloses nothing.
    private static AnchorGround? ToGround(ChartWatchFeature feature)
    {
        SurfacePart[] surfaces = [.. feature.Surfaces.Where(s => s.ExteriorRing.Count >= 3)];
        return surfaces.Length == 0 ? null : new AnchorGround(feature.Name, surfaces);
    }

    /// <summary>
    /// A watch area with the reporting lines of the charted calling-in points
    /// in it (design note <c>vts-watch-ux.md</c>, P4) added after its own.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The calling-in points are those <see cref="In"/> finds and, for an area
    /// made from an S-127 service area, those that service consists of
    /// (S-127 FC 2.0.0 <c>TrafficControlServiceAggregation</c>), which may lie
    /// just outside it.
    /// </para>
    /// <para>
    /// A point the area already has a line for is left alone, so the
    /// operator's changes stay. So is one charted twice, as by two cells or by
    /// an ENC and an S-127 dataset: within 50 m of another, with the same
    /// <c>trafficFlow</c> and <c>orientationValue</c>.
    /// </para>
    /// </remarks>
    /// <param name="area">The watch area.</param>
    /// <returns>The area with the new lines, or <paramref name="area"/> itself when there are none.</returns>
    public WatchArea AddReportingLines(WatchArea area)
    {
        ArgumentNullException.ThrowIfNull(area);
        var found = In(area, ChartWatchFeatureKind.RadioCallingInPoint);
        if (area.Source is { } source)
        {
            found = [.. found.Union(_features.Value.Where(f =>
                f.Kind == ChartWatchFeatureKind.RadioCallingInPoint
                && f.DatasetId == source.DatasetId
                && f.ComponentOfId == source.FeatureId))];
        }

        var lines = area.ReportingLines.ToList();
        foreach (var feature in found)
        {
            if (lines.Any(l => l.Source == feature.Link))
            {
                continue;
            }

            foreach (var line in feature.ToReportingLines())
            {
                if (!lines.Any(l => l.Id == line.Id || IsSameCallingInPoint(l, line)))
                {
                    lines.Add(line);
                }
            }
        }

        return lines.Count == area.ReportingLines.Count ? area : new WatchArea(area) { ReportingLines = lines };
    }

    // Two points at one place may report opposite ways, so the direction counts.
    private static bool IsSameCallingInPoint(ReportingLine a, ReportingLine b) =>
        a.Source is not null
        && a.TrafficFlow == b.TrafficFlow
        && a.Directions.Select(d => Math.Round(d.Normalized().TotalDegrees))
            .SequenceEqual(b.Directions.Select(d => Math.Round(d.Normalized().TotalDegrees)))
        && Wgs84Geodesy.GeodesicDistanceMetres(a.Midpoint, b.Midpoint) <= SamePointMetres;

    /// <summary>A watch feature by its dataset and feature ids, such as a picked feature's.</summary>
    /// <param name="datasetId">The loaded dataset's id.</param>
    /// <param name="featureId">The feature's id in it.</param>
    /// <returns>The feature, or <see langword="null"/> when it isn't one a watch uses.</returns>
    public ChartWatchFeature? Find(string datasetId, string featureId)
    {
        ArgumentNullException.ThrowIfNull(datasetId);
        ArgumentNullException.ThrowIfNull(featureId);
        return _features.Value.FirstOrDefault(f =>
            string.Equals(f.DatasetId, datasetId, StringComparison.Ordinal)
            && string.Equals(f.FeatureId, featureId, StringComparison.Ordinal));
    }

    /// <summary>The kind of an S-101 feature type to a watch, or <see langword="null"/> when a watch doesn't use it.</summary>
    /// <param name="featureType">The S-101 FC 2.0.0/2.1.0 feature type code.</param>
    /// <param name="geometry">The feature's geometry: a <c>SeparationZoneOrLine</c> counts only as a surface.</param>
    /// <returns>The kind, or <see langword="null"/>.</returns>
    internal static ChartWatchFeatureKind? ClassifyS101(string featureType, S100GeometryType geometry) => featureType switch
    {
        "VesselTrafficServiceArea" => ChartWatchFeatureKind.VesselTrafficServiceArea,
        "RadioCallingInPoint" => ChartWatchFeatureKind.RadioCallingInPoint,
        "AnchorageArea" => ChartWatchFeatureKind.AnchorageArea,
        "Fairway" => ChartWatchFeatureKind.Fairway,
        "TrafficSeparationSchemeLanePart" or "TrafficSeparationSchemeCrossing" or "TrafficSeparationSchemeRoundabout"
            => ChartWatchFeatureKind.TrafficSeparationSchemePart,
        "Berth" or "MooringArea" => ChartWatchFeatureKind.Berth,
        "SeparationZoneOrLine" when geometry == S100GeometryType.Surface => ChartWatchFeatureKind.TrafficSeparationSchemePart,
        _ => null,
    };

    /// <summary>The kind of an S-127 feature type to a watch, or <see langword="null"/> when a watch doesn't use it.</summary>
    /// <param name="featureType">The S-127 FC 2.0.0 feature type code.</param>
    /// <returns>The kind, or <see langword="null"/>.</returns>
    internal static ChartWatchFeatureKind? ClassifyS127(string featureType) => featureType switch
    {
        "VesselTrafficServiceArea" => ChartWatchFeatureKind.VesselTrafficServiceArea,
        "ShipReportingService" => ChartWatchFeatureKind.ShipReportingService,
        "RadioCallingInPoint" => ChartWatchFeatureKind.RadioCallingInPoint,
        _ => null,
    };

    private static IReadOnlyList<ChartWatchFeature> FeaturesOf(LoadedDataset dataset) => Read.GetValue(
        dataset,
        static d => new Lazy<IReadOnlyList<ChartWatchFeature>>(() => ReadFeatures(d), LazyThreadSafetyMode.ExecutionAndPublication)).Value;

    private static List<ChartWatchFeature> ReadFeatures(LoadedDataset dataset)
    {
        var result = new List<ChartWatchFeature>();
        switch (dataset.Data)
        {
            case S101DatasetData s101:
                ReadS101(dataset, s101.Dataset, result);
                break;
            case S127DatasetData s127:
                ReadS127(dataset, s127.Model, result);
                break;
        }

        return result;
    }

    // ── S-101 ────────────────────────────────────────────────────────

    private static void ReadS101(LoadedDataset dataset, S101Dataset cell, List<ChartWatchFeature> result)
    {
        var document = cell.Document;
        Dictionary<uint, S101FeatureRecord>? records = null;
        foreach (var feature in new S101VectorSource(cell).GetFeatures())
        {
            IS100Feature geometry = feature;
            if (ClassifyS101(feature.FeatureType, geometry.GeometryType) is not { } kind)
            {
                continue;
            }

            var surfaces = geometry.Surfaces;
            var curves = geometry.Curves;
            var points = geometry.Points;
            if (surfaces.Count == 0 && curves.Count == 0 && points.Count == 0)
            {
                continue;
            }

            // Calling-in points are points or curves; the rest are areas (an anchorage may be a point, a berth any).
            if (kind is not (ChartWatchFeatureKind.RadioCallingInPoint or ChartWatchFeatureKind.AnchorageArea or ChartWatchFeatureKind.Berth)
                && surfaces.Count == 0)
            {
                continue;
            }

            records ??= document.Features.GroupBy(f => f.RecordId).ToDictionary(g => g.Key, g => g.First());
            var rows = records.TryGetValue((uint)feature.Id, out var record) ? CatalogRouteAreaSource.Rows(document, record) : [];
            result.Add(new ChartWatchFeature
            {
                Kind = kind,
                Spec = dataset.Spec,
                DatasetId = dataset.Id.Value,
                FeatureId = feature.Id.ToString(CultureInfo.InvariantCulture),
                FeatureType = feature.FeatureType,
                Name = CatalogRouteAreaSource.Name(rows),
                Surfaces = surfaces,
                Curves = surfaces.Count > 0 ? [] : curves,
                Points = surfaces.Count > 0 || curves.Count > 0 ? [] : points,
                Bounds = BoundsOf(surfaces, curves, points),
                Orientations = Numbers(Values(rows, "orientationValue", "ORIENT")).Select(Angle.FromDegrees).ToList(),
                TrafficFlow = Flow(Values(rows, "trafficFlow", "TRAFIC")),
                CommunicationChannels = Values(rows, "communicationChannel", "COMCHA"),
                CategoriesOfCargo = Codes(Values(rows, "categoryOfCargo")),
                CategoriesOfAnchorage = kind == ChartWatchFeatureKind.AnchorageArea ? Codes(Values(rows, "categoryOfAnchorage", "CATACH")) : [],
            });
        }
    }

    // Every top-level value of the first code present; S-57 lists ("7,8")
    // and COMCHA's channel lists ("16;12") are split.
    private static List<string> Values(List<CatalogRouteAreaSource.Row> rows, params string[] codes)
    {
        foreach (var code in codes)
        {
            var values = rows
                .Where(r => r.Parent == 0 && r.Code == code)
                .SelectMany(r => code.Length == 6 && code.All(char.IsUpper)
                    ? r.Value.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    : [r.Value.Trim()])
                .Where(v => v.Length > 0)
                .ToList();
            if (values.Count > 0)
            {
                return values;
            }
        }

        return [];
    }

    // ── S-127 ────────────────────────────────────────────────────────

    private static void ReadS127(LoadedDataset dataset, S127Dataset model, List<ChartWatchFeature> result)
    {
        var watched = model.Features
            .Select(f => (Feature: f, Kind: ClassifyS127(f.FeatureType)))
            .Where(x => x.Kind is not null)
            .ToList();

        // An area's consistsOf names its parts; a part's componentOf names its area.
        var parentOf = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (feature, _) in watched)
        {
            foreach (var reference in feature.References)
            {
                if (reference.Role == "consistsOf")
                {
                    parentOf.TryAdd(reference.TargetId, feature.Id);
                }
            }
        }

        foreach (var (feature, kind) in watched)
        {
            if (kind is not { } watchKind)
            {
                continue;
            }

            var (surfaces, curves, points) = Geometry(feature);
            if (surfaces.Count == 0 && (watchKind != ChartWatchFeatureKind.RadioCallingInPoint || (curves.Count == 0 && points.Count == 0)))
            {
                continue;
            }

            var componentOf = feature.References.FirstOrDefault(r => r.Role == "componentOf")?.TargetId
                ?? parentOf.GetValueOrDefault(feature.Id);
            result.Add(new ChartWatchFeature
            {
                Kind = watchKind,
                Spec = dataset.Spec,
                DatasetId = dataset.Id.Value,
                FeatureId = feature.Id,
                FeatureType = feature.FeatureType,
                Name = S127Name(feature),
                Surfaces = surfaces,
                Curves = curves,
                Points = points,
                Bounds = BoundsOf(surfaces, curves, points),
                Orientations = Numbers(S127Values(feature, "orientationValue")).Select(Angle.FromDegrees).ToList(),
                TrafficFlow = Flow(S127Values(feature, "trafficFlow")),
                CommunicationChannels = S127Values(feature, "communicationChannel"),
                CallSign = S127Values(feature, "callSign").FirstOrDefault(),
                CategoriesOfVessel = Codes(S127Values(feature, "categoryOfVessel")),
                CategoriesOfCargo = Codes(S127Values(feature, "categoryOfCargo")),
                ComponentIds = feature.References.Where(r => r.Role == "consistsOf").Select(r => r.TargetId).ToList(),
                ComponentOfId = componentOf,
            });
        }
    }

    private static (IReadOnlyList<SurfacePart>, IReadOnlyList<IReadOnlyList<GeoPosition>>, IReadOnlyList<GeoPosition>) Geometry(S127Feature feature) =>
        feature.GeometryType switch
        {
            S100GeometryType.Surface when feature.ExteriorRing.Count >= 3 =>
                ([new SurfacePart(feature.ExteriorRing, feature.InteriorRings)], [], []),
            S100GeometryType.Curve => ([], feature.Curves.Where(c => c.Count >= 2).ToList(), []),
            S100GeometryType.Point => ([], [], feature.Points),
            _ => ([], [], []),
        };

    private static List<string> S127Values(S127Feature feature, string code) =>
        feature.Attributes.GetValues(code).Select(v => v.Trim()).Where(v => v.Length > 0).ToList();

    private static string? S127Name(S127Feature feature)
    {
        foreach (var complex in feature.Attributes.GetComplex("featureName"))
        {
            if (complex.SubAttributes.TryGetValue("name", out var name)
                && !string.IsNullOrWhiteSpace(name))
            {
                return name.Trim();
            }
        }

        return null;
    }

    // ── Shared ───────────────────────────────────────────────────────

    private static List<double> Numbers(List<string> values) =>
        values
            .Select(v => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : (double?)null)
            .OfType<double>()
            .ToList();

    private static List<int> Codes(List<string> values) =>
        values
            .Select(v => int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : (int?)null)
            .OfType<int>()
            .Distinct()
            .ToList();

    private static TrafficFlow? Flow(List<string> values) =>
        Codes(values) is [var code, ..] && Enum.IsDefined(typeof(TrafficFlow), code) ? (TrafficFlow)code : null;

    private static BoundingBox BoundsOf(
        IReadOnlyList<SurfacePart> surfaces,
        IReadOnlyList<IReadOnlyList<GeoPosition>> curves,
        IReadOnlyList<GeoPosition> points)
    {
        var positions = surfaces.SelectMany(s => s.ExteriorRing).Concat(curves.SelectMany(c => c)).Concat(points).ToList();
        return GeoGeometry.Bounds(positions);
    }

    // Box overlap, allowing for boxes that cross the antimeridian (west east of east).
    private static bool Overlaps(BoundingBox a, BoundingBox b)
    {
        if (a.SouthLatitude > b.NorthLatitude || a.NorthLatitude < b.SouthLatitude)
        {
            return false;
        }

        return Intervals(a).Any(x => Intervals(b).Any(y => x.West <= y.East && x.East >= y.West));
    }

    private static IEnumerable<(double West, double East)> Intervals(BoundingBox box)
    {
        if (box.WestLongitude <= box.EastLongitude)
        {
            yield return (box.WestLongitude, box.EastLongitude);
        }
        else
        {
            yield return (box.WestLongitude, 180);
            yield return (-180, box.EastLongitude);
        }
    }
}
