using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Renderers.Mapsui;
using EncDotNet.S100.Rendering.Engine;
using EncDotNet.S100.Rendering.Scene;
using Mapsui;
using Mapsui.Layers;
using Mapsui.Styles;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// Verifies the out-of-scale-band declutter helpers on
/// <see cref="S101DatasetProcessor"/>: the band cutoff is derived from the
/// <c>DataCoverage</c> feature's <c>minimumDisplayScale</c> attribute
/// (S-101 FC §3.1.1), and the per-feature cap only ever reduces visibility.
/// </summary>
public class S101OutOfScaleBandTests
{
    private static EncDotNet.S100.Pipelines.Vector.Feature Feature(
        string featureType, long id, params (string Key, object? Value)[] attributes)
    {
        var attrs = new Dictionary<string, object?>();
        foreach (var (key, value) in attributes)
            attrs[key] = value;

        return new EncDotNet.S100.Pipelines.Vector.Feature
        {
            FeatureType = featureType,
            Id = id,
            GeometryType = GeometryType.Surface,
            Coordinates = new[] { new GeoPosition(0, 0) },
            Attributes = attrs,
        };
    }

    [Fact]
    public void Resolve_SingleDataCoverage_ReturnsMinimumDisplayScaleDenominator()
    {
        var features = new[]
        {
            Feature("DepthArea", 1),
            Feature("DataCoverage", 2, ("minimumDisplayScale", "90000")),
        };

        var result = S101DatasetProcessor.ResolveOutOfBandMinDisplayScale(features);

        Assert.NotNull(result);
        Assert.Equal(90000, result!.Value);
    }

    [Fact]
    public void Resolve_NoDataCoverage_ReturnsNull()
    {
        var features = new[] { Feature("DepthArea", 1), Feature("Sounding", 2) };

        Assert.Null(S101DatasetProcessor.ResolveOutOfBandMinDisplayScale(features));
    }

    [Fact]
    public void Resolve_DataCoverageWithoutAttribute_ReturnsNull()
    {
        var features = new[] { Feature("DataCoverage", 1) };

        Assert.Null(S101DatasetProcessor.ResolveOutOfBandMinDisplayScale(features));
    }

    [Fact]
    public void Resolve_MalformedValue_ReturnsNull()
    {
        var features = new[] { Feature("DataCoverage", 1, ("minimumDisplayScale", "not-a-number")) };

        Assert.Null(S101DatasetProcessor.ResolveOutOfBandMinDisplayScale(features));
    }

    [Fact]
    public void Resolve_NonPositiveValue_ReturnsNull()
    {
        var features = new[] { Feature("DataCoverage", 1, ("minimumDisplayScale", "0")) };

        Assert.Null(S101DatasetProcessor.ResolveOutOfBandMinDisplayScale(features));
    }

    [Fact]
    public void Resolve_MultipleDataCoverage_UsesMostPermissiveLargestDenominator()
    {
        var features = new[]
        {
            Feature("DataCoverage", 1, ("minimumDisplayScale", "45000")),
            Feature("DataCoverage", 2, ("minimumDisplayScale", "180000")),
            Feature("DataCoverage", 3, ("minimumDisplayScale", "90000")),
        };

        var result = S101DatasetProcessor.ResolveOutOfBandMinDisplayScale(features);

        Assert.NotNull(result);
        Assert.Equal(180000, result!.Value);
    }

    [Fact]
    public void Resolve_InvertedPair_UsesCoarserDenominator()
    {
        // IHO S-101 test cells 101AA00DS0006/0007/0015 declare
        // minimumDisplayScale 22000 with maximumDisplayScale 90000. Read
        // literally, the cell vanished beyond 1:22 000 instead of 1:90 000.
        var features = new[]
        {
            Feature("DataCoverage", 1,
                ("minimumDisplayScale", "22000"), ("maximumDisplayScale", "90000")),
        };

        Assert.Equal(90000, S101DatasetProcessor.ResolveOutOfBandMinDisplayScale(features));
    }

    [Fact]
    public void Resolve_WellOrderedPair_UsesMinimumDisplayScale()
    {
        var features = new[]
        {
            Feature("DataCoverage", 1,
                ("minimumDisplayScale", "90000"), ("maximumDisplayScale", "22000")),
        };

        Assert.Equal(90000, S101DatasetProcessor.ResolveOutOfBandMinDisplayScale(features));
    }

    [Fact]
    public void Resolve_MaximumDisplayScaleOnly_ReturnsNull()
    {
        var features = new[] { Feature("DataCoverage", 1, ("maximumDisplayScale", "22000")) };

        Assert.Null(S101DatasetProcessor.ResolveOutOfBandMinDisplayScale(features));
    }

    [Fact]
    public void Resolve_MinimumDisplayScaleOnNonDataCoverage_IsIgnored()
    {
        var features = new[] { Feature("DepthArea", 1, ("minimumDisplayScale", "90000")) };

        Assert.Null(S101DatasetProcessor.ResolveOutOfBandMinDisplayScale(features));
    }

    [Fact]
    public void ResolveMaximum_UsesFinestDenominatorAcrossCoverages()
    {
        var features = new[]
        {
            Feature("DataCoverage", 1, ("minimumDisplayScale", "22000"), ("maximumDisplayScale", "12000")),
            Feature("DataCoverage", 2, ("minimumDisplayScale", "22000"), ("maximumDisplayScale", "3500")),
            Feature("DepthArea", 3, ("maximumDisplayScale", "1000")),
        };

        Assert.Equal(3500, S101DatasetProcessor.ResolveCellMaximumDisplayScale(features));
    }

    [Fact]
    public void ResolveMaximum_InvertedPair_UsesFinerDenominator()
    {
        // IC-ENC 101GB0040242C declares minimumDisplayScale 22000 with
        // maximumDisplayScale 45000.
        var features = new[]
        {
            Feature("DataCoverage", 1, ("minimumDisplayScale", "22000"), ("maximumDisplayScale", "45000")),
        };

        Assert.Equal(22000, S101DatasetProcessor.ResolveCellMaximumDisplayScale(features));
    }

    [Fact]
    public void ResolveCellRank_BreaksEqualMinimumsByMaximum()
    {
        // IC-ENC Cowes: berthing 101GB00602793 over harbour 101GB00502038.
        var berthing = S101DatasetProcessor.ResolveCellRank(
            [Feature("DataCoverage", 1, ("minimumDisplayScale", "22000"), ("maximumDisplayScale", "3500"))]);
        var harbour = S101DatasetProcessor.ResolveCellRank(
            [Feature("DataCoverage", 1, ("minimumDisplayScale", "22000"), ("maximumDisplayScale", "12000"))]);

        Assert.Equal(new CellRank(22000, 3500), berthing);
        Assert.True(CellScaleRanking.IsFiner(berthing, harbour));
    }

    [Fact]
    public void ResolveCellRank_RanksAConvertedCellByItsOptimumDisplayScale()
    {
        // S-57 → S-101 conversion (S-65 Annex B §2.2.6) writes the compilation
        // scale as optimumDisplayScale and no minimumDisplayScale. Unranked, a
        // converted 1:3 500 000 overview tied with a 1:12 000 harbour cell, and
        // the overview's land masked Swinomish Channel.
        var harbour = S101DatasetProcessor.ResolveCellRank(
            [Feature("DataCoverage", 1, ("optimumDisplayScale", "12000"), ("maximumDisplayScale", "1000"))]);
        var overview = S101DatasetProcessor.ResolveCellRank(
        [
            Feature("DataCoverage", 1, ("optimumDisplayScale", "3500000")),
            Feature("DataCoverage", 2, ("optimumDisplayScale", "10000000")),
        ]);

        Assert.Equal(new CellRank(12000), harbour);
        Assert.Equal(new CellRank(3500000), overview);
        Assert.True(CellScaleRanking.IsFiner(harbour, overview));
    }

    [Fact]
    public void ResolveCellOverlapCutoffScale_IsTheWindowOfTheS57Original()
    {
        // A converted cell's S-57 original stays drawn out to the larger of
        // CSCL and its largest SCAMIN; the converted cell (optimumDisplayScale
        // and scaleMinimum, S-65 Annex B §2.2.6) keeps hiding coarser cells as far.
        Assert.Equal(45000, S101DatasetProcessor.ResolveCellOverlapCutoffScale(
        [
            Feature("DataCoverage", 1, ("optimumDisplayScale", "12000")),
            Feature("SoundingDatum", 2, ("scaleMinimum", "45000")),
            Feature("Landmark", 3, ("scaleMinimum", "22000")),
        ]));
        Assert.Equal(12000, S101DatasetProcessor.ResolveCellOverlapCutoffScale(
        [
            Feature("DataCoverage", 1, ("optimumDisplayScale", "12000")),
            Feature("Landmark", 2, ("scaleMinimum", "8000")),
        ]));
    }

    [Fact]
    public void ResolveCellOverlapCutoffScale_IsNullWithAMinimumDisplayScaleOrNoOptimum()
    {
        // A native cell's cutoff is its minimumDisplayScale window.
        Assert.Null(S101DatasetProcessor.ResolveCellOverlapCutoffScale(
        [
            Feature("DataCoverage", 1, ("optimumDisplayScale", "12000"), ("minimumDisplayScale", "22000")),
            Feature("Landmark", 2, ("scaleMinimum", "45000")),
        ]));
        Assert.Null(S101DatasetProcessor.ResolveCellOverlapCutoffScale(
            [Feature("Landmark", 1, ("scaleMinimum", "45000"))]));
    }

    private sealed class PointGeometry : IFeatureGeometryProvider
    {
        public FeatureGeometry? GetGeometry(string featureReference) => new()
        {
            Type = GeometryType.Point,
            Coordinates = [new GeoPosition(50.72, -1.29)],
        };
    }

    /// <summary>
    /// A tiled layer is drawn and picked from its bound scene, so the cap must
    /// land on the scene's ops: a missing SCAMIN inherits it, a looser one is
    /// tightened to it, and a tighter one is kept.
    /// </summary>
    [Theory]
    [InlineData(null, 90000.0)]
    [InlineData(200000.0, 90000.0)]
    [InlineData(45000.0, 45000.0)]
    public void Cap_TiledLayer_LandsOnTheBoundScene(double? scaleMinimum, double expected)
    {
        var layer = new MapsuiDisplayListRenderer
        {
            Palette = ColorPalette.Default,
            OutOfBandMinDisplayScale = 90000,
            Options = new S100MapsuiOptions { SceneMode = VectorSceneMode.Tiled },
        }.Render(
            [new PointInstruction { FeatureReference = "f1", SymbolReference = "SYM01", ScaleMinimum = scaleMinimum }],
            new PointGeometry());

        Assert.Empty(Assert.IsAssignableFrom<MemoryLayer>(layer).Features);
        Assert.True(S100VectorTileRenderer.TryGetPartitionedScene(layer, out _, out var overlay));
        var op = Assert.IsType<PointPaintOp>(Assert.Single(overlay.Ops));
        Assert.Equal(expected, op.ScaleMinimum);
    }

    // The single-surface arm still picks through Mapsui features, so the cap
    // is stamped onto their styles as well (ApplyOutOfScaleBandCap).
    private static IFeature PointWithMaxVisible(double maxVisible)
    {
        var feature = new PointFeature(0, 0);
        feature.Styles.Add(new SymbolStyle { MaxVisible = maxVisible });
        return feature;
    }

    [Fact]
    public void Cap_DefaultUnboundedVisibility_IsCappedToBand()
    {
        var feature = PointWithMaxVisible(double.MaxValue);

        MapsuiDatasetRenderer.ApplyOutOfScaleBandCap(new[] { feature }, 25.2);

        Assert.Equal(25.2, GetMaxVisible(feature), 6);
    }

    [Fact]
    public void Cap_TighterScaminLimit_IsPreserved()
    {
        var feature = PointWithMaxVisible(10.0);

        MapsuiDatasetRenderer.ApplyOutOfScaleBandCap(new[] { feature }, 25.2);

        Assert.Equal(10.0, GetMaxVisible(feature), 6);
    }

    [Fact]
    public void Cap_LooserScaminLimit_IsReducedToBand()
    {
        var feature = PointWithMaxVisible(100.0);

        MapsuiDatasetRenderer.ApplyOutOfScaleBandCap(new[] { feature }, 25.2);

        Assert.Equal(25.2, GetMaxVisible(feature), 6);
    }

    [Fact]
    public void Cap_NonPositiveSentinel_IsLeftUntouched()
    {
        var feature = PointWithMaxVisible(0.0);

        MapsuiDatasetRenderer.ApplyOutOfScaleBandCap(new[] { feature }, 25.2);

        Assert.Equal(0.0, GetMaxVisible(feature), 6);
    }

    private static double GetMaxVisible(IFeature feature)
    {
        foreach (var style in feature.Styles)
            return style.MaxVisible;
        return double.NaN;
    }
}
