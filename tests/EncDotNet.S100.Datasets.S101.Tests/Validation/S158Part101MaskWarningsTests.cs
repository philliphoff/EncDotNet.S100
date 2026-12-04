using EncDotNet.S100.Datasets.S101.Validation;
using EncDotNet.S100.Validation;
using static EncDotNet.S100.Datasets.S101.Tests.Validation.S101Fixture;

namespace EncDotNet.S100.Datasets.S101.Tests.Validation;

/// <summary>
/// The S-158:101 Ed 1.1.0 Warning checks on masked curves (the feature record
/// MASK field): <c>101_0017</c> and <c>101_2002</c> (issue #1826).
/// </summary>
public sealed class S158Part101MaskWarningsTests
{
    private static S101MaskedSpatialType Mask(uint curve, S101MaskIndicator indicator) => new(120, curve, indicator, S101UpdateInstruction.Insert);

    // The clean cell's surfaces all lie on the data limit, its coverage
    // curve, and mask it as truncated; this replaces those masks.
    private static void MaskCleanSurfaces(S101Fixture f, S101MaskIndicator? indicator)
    {
        foreach (var d in f.Features.Where(d => d.Masks.Count > 0))
        {
            d.Masks.Clear();
            if (indicator is { } i) d.Masks.Add(Mask(f.CoverageCurve, i));
        }
    }

    [Fact]
    public void Check0017_CleanCellWithMaskedLimit_HasNoFinding()
    {
        Assert.Empty(Clean().Run(S101DatasetRules.DataLimitCurvesMasked));
    }

    [Theory]
    [InlineData(null, 3)]
    [InlineData(S101MaskIndicator.SuppressPortrayal, 3)]
    [InlineData(S101MaskIndicator.TruncatedByDatasetLimit, 0)]
    public void Check0017_SurfaceOnLimitNotMaskedAsTruncated(S101MaskIndicator? indicator, int expected)
    {
        // NavigationalSystemOfMarks, DepthArea and QualityOfBathymetricData
        // share the coverage curve; DataCoverage itself is left out.
        var f = Clean();
        MaskCleanSurfaces(f, indicator);
        var findings = f.Run(S101DatasetRules.DataLimitCurvesMasked);
        Assert.Equal(expected, findings.Count);
        Assert.All(findings, x => Assert.Equal(ValidationSeverity.Warning, x.Severity));
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void Check0017_OwnCurveAlongTheLimit(bool masked, int expected)
    {
        // A land area with its own curve along the south edge of the coverage:
        // the curve lies on the limit even though it isn't the coverage curve.
        var f = Clean();
        var south = f.Curve((0, 0.2), (0, 0.4));
        var rest = f.Curve((0, 0.4), (0.1, 0.4), (0.1, 0.2), (0, 0.2));
        var land = f.Add("LandArea", Surf(f.Surface(south, rest)));
        if (masked) land.Masks.Add(Mask(south, S101MaskIndicator.TruncatedByDatasetLimit));
        Assert.Equal(expected, f.Run(S101DatasetRules.DataLimitCurvesMasked).Count);
    }

    [Fact]
    public void Check0017_InteriorSurface_HasNoFinding()
    {
        var f = Clean();
        f.Add("LandArea", Surf(f.Square(0.4, 0.4, 0.6, 0.6)));
        Assert.Empty(f.Run(S101DatasetRules.DataLimitCurvesMasked));
    }

    [Fact]
    public void Check0017_MaskedCompositeCurveCoversItsComponents()
    {
        var f = Clean();
        var south = f.Curve((0, 0.2), (0, 0.4));
        var composite = f.Composite(south);
        var rest = f.Curve((0, 0.4), (0.1, 0.4), (0.1, 0.2), (0, 0.2));
        var land = f.Add("LandArea", Surf(f.Surface(south, rest)));
        land.Masks.Add(new S101MaskedSpatialType(125, composite, S101MaskIndicator.TruncatedByDatasetLimit, S101UpdateInstruction.Insert));
        Assert.Empty(f.Run(S101DatasetRules.DataLimitCurvesMasked));
    }

    [Theory]
    [InlineData(S101MaskIndicator.SuppressPortrayal, true, 1)]
    [InlineData(S101MaskIndicator.TruncatedByDatasetLimit, true, 1)]
    [InlineData(S101MaskIndicator.SuppressPortrayal, false, 0)]
    public void Check2002_InteriorSurfaceFullyMasked(S101MaskIndicator indicator, bool all, int expected)
    {
        var f = Clean();
        var north = f.Curve((0.6, 0.4), (0.6, 0.6), (0.4, 0.6));
        var south = f.Curve((0.4, 0.6), (0.4, 0.4), (0.6, 0.4));
        var seabed = f.Add("SeabedArea", Surf(f.Surface(north, south)), ("natureOfSurface", "4"));
        seabed.Masks.Add(Mask(north, indicator));
        if (all) seabed.Masks.Add(Mask(south, indicator));
        var findings = f.Run(S101DatasetRules.SurfaceNotFullyMasked);
        Assert.Equal(expected, findings.Count);
        Assert.All(findings, x => Assert.Equal(ValidationSeverity.Warning, x.Severity));
    }

    [Fact]
    public void Check2002_FullyMaskedSurfaceOnTheLimit_HasNoFinding()
    {
        var f = Clean();
        Assert.Empty(f.Run(S101DatasetRules.SurfaceNotFullyMasked));
    }
}
