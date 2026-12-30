using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Rendering.Scene;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// Tests for <see cref="S101SafconLabelMerger"/> contour-label knockout
/// opt-in and propagation through <see cref="VectorSceneBuilder"/> and
/// <see cref="VectorSceneSerializer"/>.
/// </summary>
public class S101SafconLabelMergerTests
{
    private static PointInstruction SafconDigit(string featureRef, string symbol, double? linePlacementPosition) => new()
    {
        FeatureReference = featureRef,
        SymbolReference = symbol,
        ViewingGroup = 33020,
        AdditionalViewingGroups = [90031],
        DrawingPriority = 15,
        LinePlacementPosition = linePlacementPosition,
    };

    [Fact]
    public void Merge_LinePlacedSafconRun_SetsKnockoutLineWithoutSolidHalo()
    {
        var merged = S101SafconLabelMerger.Merge(
        [
            SafconDigit("contour-1", "SAFCON22", 0.5),
            SafconDigit("contour-1", "SAFCON10", 0.5),
        ]);

        var text = Assert.IsType<TextInstruction>(Assert.Single(merged));
        Assert.Equal("20", text.Text);
        Assert.Equal(0.5, text.LinePlacementPosition);
        Assert.True(text.KnockoutLine);
        Assert.Null(text.HaloColor);
    }

    [Fact]
    public void Merge_NonLinePlacedSafconRun_LeavesKnockoutLineFalse()
    {
        var merged = S101SafconLabelMerger.Merge(
        [
            SafconDigit("feat-1", "SAFCON05", linePlacementPosition: null),
        ]);

        var text = Assert.IsType<TextInstruction>(Assert.Single(merged));
        Assert.Equal("5", text.Text);
        Assert.False(text.KnockoutLine);
    }

    [Fact]
    public void VectorSceneBuilder_AndSerializer_RoundTripKnockoutLine()
    {
        var geometry = new DictionaryGeometryProvider(new Dictionary<string, FeatureGeometry>
        {
            ["contour-1"] = new FeatureGeometry
            {
                Type = GeometryType.Curve,
                Coordinates = [new GeoPosition(50.0, -1.0), new GeoPosition(50.0, -0.9)],
            },
            ["plain-1"] = new FeatureGeometry
            {
                Type = GeometryType.Point,
                Coordinates = [new GeoPosition(50.0, -0.95)],
            },
        });

        var builder = new VectorSceneBuilder { ResolveColor = static _ => new RgbaColor(0, 0, 0, 255) };
        var scene = builder.Build(
        [
            new TextInstruction
            {
                FeatureReference = "contour-1",
                Text = "20",
                LinePlacementPosition = 0.5,
                KnockoutLine = true,
            },
            new TextInstruction
            {
                FeatureReference = "plain-1",
                Text = "Note",
                KnockoutLine = false,
            },
        ],
        geometry);

        var texts = scene.Ops.OfType<TextPaintOp>().ToList();
        Assert.Equal(2, texts.Count);
        Assert.True(texts.Single(t => t.FeatureReference == "contour-1").KnockoutLine);
        Assert.False(texts.Single(t => t.FeatureReference == "plain-1").KnockoutLine);

        var restored = VectorSceneSerializer.Deserialize(VectorSceneSerializer.Serialize(scene));
        var restoredTexts = restored.Ops.OfType<TextPaintOp>().ToList();
        Assert.Equal(2, restoredTexts.Count);
        Assert.True(restoredTexts.Single(t => t.FeatureReference == "contour-1").KnockoutLine);
        Assert.False(restoredTexts.Single(t => t.FeatureReference == "plain-1").KnockoutLine);
    }

    private sealed class DictionaryGeometryProvider(IReadOnlyDictionary<string, FeatureGeometry> geometries) : IFeatureGeometryProvider
    {
        public FeatureGeometry? GetGeometry(string featureReference) =>
            geometries.GetValueOrDefault(featureReference);
    }
}
