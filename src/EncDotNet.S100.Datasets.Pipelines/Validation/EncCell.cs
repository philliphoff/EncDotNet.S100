using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Features;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines.Vector;

namespace EncDotNet.S100.Datasets.Pipelines.Validation;

/// <summary>What the S-158:98 rules read from an S-101 cell.</summary>
internal sealed class EncCell
{
    private readonly S101Dataset _dataset;
    private readonly ILookup<string, Feature> _features;
    private readonly Lazy<IReadOnlyList<S101ChartedSounding>> _soundings;

    public EncCell(IndexedDataset owner, S101DatasetData data)
    {
        Owner = owner;
        _dataset = data.Dataset;
        var features = new S101VectorSource(_dataset).GetFeatures();
        _features = features.ToLookup(f => f.FeatureType, StringComparer.Ordinal);
        _soundings = new(() => S101ChartedSounding.Read(_dataset.Document));
        Rank = S101DatasetProcessor.ResolveCellRank(features, data.CompilationScale);
        Coverages =
        [
            .. features.Where(f => CoverageAreaResolver.Resolve([f]).Count > 0).Select(f => new EncCoverage(
                SurfacesOf(f), Scale(f, "minimumDisplayScale"), Scale(f, "optimumDisplayScale"), Scale(f, "maximumDisplayScale"))),
        ];
        Extent = GeoExtent.Of(owner.Source.Dataset.Bounds);
        if (Coverages.Count == 0)
        {
            var b = owner.Source.Dataset.Bounds;
            Coverages =
            [
                new EncCoverage(
                    [new SurfacePart(
                    [
                        new(b.SouthLatitude, b.WestLongitude), new(b.SouthLatitude, b.EastLongitude),
                        new(b.NorthLatitude, b.EastLongitude), new(b.NorthLatitude, b.WestLongitude),
                    ], [])],
                    null, null, null),
            ];
        }

        CoverageSurfaces = [.. Coverages.SelectMany(c => c.Surfaces)];
        SoundingDatums =
        [
            .. Features(SoundingDatumResolver.FeatureType)
                .Select(f => SoundingDatumResolver.TryReadCode(f, out var code) ? (f, code) : ((Feature, int)?)null)
                .OfType<(Feature, int)>(),
        ];
    }

    public IndexedDataset Owner { get; }

    public string Id => Owner.Id;

    public GeoExtent Extent { get; }

    /// <summary>The cell's scale, as display and route checks rank it.</summary>
    public CellRank? Rank { get; }

    /// <summary>The <c>DataCoverage</c> areas, or the cell's bounds when it has none.</summary>
    public IReadOnlyList<EncCoverage> Coverages { get; }

    public IReadOnlyList<SurfacePart> CoverageSurfaces { get; }

    /// <summary>The <c>SoundingDatum</c> areas and their vertical datum codes.</summary>
    public IReadOnlyList<(Feature Area, int Code)> SoundingDatums { get; }

    public IReadOnlyList<S101ChartedSounding> Soundings => _soundings.Value;

    public IEnumerable<Feature> Features(params string[] types) => types.SelectMany(t => _features[t]);

    public IEnumerable<Feature> AllFeatures => _features.SelectMany(g => g);

    public static IReadOnlyList<SurfacePart> SurfacesOf(Feature feature) => ((IS100Feature)feature).Surfaces;

    /// <summary>A numeric attribute, wherever it is in the feature, or <see langword="null"/>.</summary>
    public static double? Number(Feature feature, string attribute) =>
        feature.Attributes.TryGetValue(attribute, out var raw) && ChartedDepthResolver.TryReadMeters(raw, out var value) ? value : null;

    private static int? Scale(Feature feature, string attribute) =>
        Number(feature, attribute) is { } value && value is > 0 and <= int.MaxValue ? (int)value : null;
}

/// <summary>One <c>DataCoverage</c> of an ENC, with its display scale denominators.</summary>
internal sealed record EncCoverage(IReadOnlyList<SurfacePart> Surfaces, int? Minimum, int? Optimum, int? Maximum)
{
    public ScaleRange Scales => ScaleRange.Of(Minimum, Optimum, Maximum);
}

/// <summary>
/// The scales a coverage is meant for, as denominators: from the optimum
/// display scale (the maximum, when there's no optimum) to the minimum
/// (S-101 Ed 2.0.0 §4.5.3). A missing end is open.
/// </summary>
internal readonly record struct ScaleRange(double Finest, double Coarsest)
{
    public static ScaleRange Of(int? minimum, int? optimum, int? maximum) =>
        new(optimum ?? maximum ?? 0, minimum ?? double.PositiveInfinity);

    /// <summary>Whether two ranges share more than an end.</summary>
    public bool Overlaps(ScaleRange other) =>
        this == other || Math.Max(Finest, other.Finest) < Math.Min(Coarsest, other.Coarsest);
}
