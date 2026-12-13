using EncDotNet.S100.Validation;
using NetTopologySuite.Geometries.Prepared;

namespace EncDotNet.S100.Datasets.S101.Validation;

// S-158:101 Ed 1.1.0 Warning checks on masked curves (the feature record
// MASK field, S-100 Part 10a), issue #1826.
public static partial class S101DatasetRules
{
    /// <summary>
    /// <c>S158-101-101_0017</c> (Warning; S-101 PS §4.8.3): a curve of a
    /// surface feature that lies on the data limit (the boundary of the
    /// DataCoverage surfaces) is masked as truncated by the dataset limit
    /// (<c>MASK</c> <c>MIND</c> 1). DataCoverage itself is left out: its
    /// boundary is the data limit.
    /// </summary>
    public static IValidationRule<S101DatasetView> DataLimitCurvesMasked { get; } = Check(
        "101_0017", "Surface curves on the data limit are masked as truncated",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            var onLimit = DataLimitCurves(index);
            var findings = new List<ValidationFinding>();
            foreach (var f in MaskableSurfaces(view))
            {
                var truncated = MaskedCurves(index, f, S101MaskIndicator.TruncatedByDatasetLimit);
                var unmasked = SurfaceCurves(index, f).Where(c => onLimit(c) && (truncated is null || !truncated.Contains(c))).ToList();
                if (unmasked.Count > 0)
                {
                    findings.Add(rule.Finding(view, f,
                        $"{Describe(f)} has {Count(unmasked.Count, "curve")} on the data limit not masked as truncated by it (MASK MIND 1): {CurveList(unmasked)}."));
                }
            }
            return findings;
        });

    /// <summary>
    /// <c>S158-101-101_2002</c> (Warning; S-101 Annex B §5.1.33): a surface
    /// feature that doesn't touch the data limit doesn't have every curve of
    /// its boundary masked (<c>MASK</c> <c>MIND</c> 1 or 2), which would leave
    /// it with no boundary to portray.
    /// </summary>
    public static IValidationRule<S101DatasetView> SurfaceNotFullyMasked { get; } = Check(
        "101_2002", "A surface away from the data limit doesn't have all its curves masked",
        (view, rule) =>
        {
            var index = S101ValidationIndex.For(view);
            Func<uint, bool>? onLimit = null;
            var findings = new List<ValidationFinding>();
            foreach (var f in MaskableSurfaces(view))
            {
                if (f.Raw.Masks.Count == 0) continue;
                var masked = MaskedCurves(index, f, indicator: null);
                var curves = SurfaceCurves(index, f);
                if (masked is null || curves.Count == 0 || !curves.All(masked.Contains)) continue;
                onLimit ??= DataLimitCurves(index);
                if (curves.Any(onLimit)) continue;
                findings.Add(rule.Finding(view, f,
                    $"{Describe(f)} has every curve of its boundary masked ({Count(curves.Count, "curve")}) but doesn't touch the data limit."));
            }
            return findings;
        });

    /// <summary>The checks on masked curves, in check-id order.</summary>
    private static IValidationRule<S101DatasetView>[] S158Part101MaskWarningRules =>
    [
        DataLimitCurvesMasked,
        SurfaceNotFullyMasked,
    ];

    /// <summary>The features with a surface primitive, DataCoverage aside.</summary>
    private static IEnumerable<S101FeatureView> MaskableSurfaces(S101DatasetView view)
        => view.Features.Where(f => S101ValidationIndex.PrimitiveOf(f) == S101Primitive.Surface
            && !string.Equals(f.FeatureTypeAcronym, "DataCoverage", StringComparison.OrdinalIgnoreCase));

    /// <summary>The distinct curve segments (RCNM 120) of a feature's surfaces.</summary>
    private static HashSet<uint> SurfaceCurves(S101ValidationIndex index, S101FeatureView feature)
    {
        var curves = new HashSet<uint>();
        foreach (var (curve, _) in index.Segments(feature)) curves.Add(curve);
        return curves;
    }

    /// <summary>
    /// The curve segments a feature masks with <paramref name="indicator"/>
    /// (any indicator when <see langword="null"/>), a masked composite curve
    /// standing for its components; <see langword="null"/> when there are none.
    /// </summary>
    private static HashSet<uint>? MaskedCurves(S101ValidationIndex index, S101FeatureView feature, S101MaskIndicator? indicator)
    {
        HashSet<uint>? curves = null;
        foreach (var mask in feature.Raw.Masks)
        {
            if (indicator is { } wanted ? mask.Indicator != wanted : mask.Indicator == S101MaskIndicator.None) continue;
            foreach (var (curve, _) in index.Segments(mask.RecordName, mask.RecordId, reverse: false)) (curves ??= []).Add(curve);
        }
        return curves;
    }

    /// <summary>
    /// Whether a curve segment lies on the data limit, the boundary of the
    /// DataCoverage surfaces, within the 1/CMF tolerance. The answer for each
    /// curve is cached with the index, since surfaces share their curves.
    /// </summary>
    private static Func<uint, bool> DataLimitCurves(S101ValidationIndex index) => index.Memo("data-limit-curves", () =>
    {
        var boundary = index.SurfaceUnion("DataCoverage").Boundary;
        if (boundary.IsEmpty) return (Func<uint, bool>)(_ => false);
        var near = PreparedGeometryFactory.Prepare(boundary.Buffer(S101ValidationIndex.Tolerance));
        var cache = new Dictionary<uint, bool>();
        return curve =>
        {
            if (!cache.TryGetValue(curve, out var on))
                cache[curve] = on = index.CurveLine(curve) is { } line && near.Covers(line);
            return on;
        };
    });

    private static string Count(int n, string noun) => n == 1 ? $"1 {noun}" : $"{n} {noun}s";

    private static string CurveList(List<uint> curves)
        => curves.Count <= 5 ? string.Join(", ", curves.Order()) : string.Join(", ", curves.Order().Take(5)) + ", …";
}
