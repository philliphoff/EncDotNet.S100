using EncDotNet.S100.DataModel;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Renderers.Mapsui;
using Mapsui.Styles;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// Verifies that <see cref="MapsuiDisplayListRenderer.RenderFeatures"/>
/// propagates <see cref="TextInstruction.FontSlant"/> and
/// <see cref="TextInstruction.FontWeight"/> onto Mapsui <see cref="LabelStyle.Font"/>.
/// </summary>
public sealed class MapsuiTextStyleTests
{
    private sealed class PointGeometryProvider : IFeatureGeometryProvider
    {
        public FeatureGeometry? GetGeometry(string featureReference) => new()
        {
            Type = GeometryType.Point,
            Coordinates = [new GeoPosition(47.6, -122.3)],
        };
    }

    [Theory]
    [InlineData(TextFontWeight.Light, TextFontSlant.Upright, false, false)]
    [InlineData(TextFontWeight.Medium, TextFontSlant.Upright, false, false)]
    [InlineData(TextFontWeight.Bold, TextFontSlant.Upright, true, false)]
    [InlineData(TextFontWeight.Light, TextFontSlant.Italics, false, true)]
    [InlineData(TextFontWeight.Medium, TextFontSlant.Italics, false, true)]
    [InlineData(TextFontWeight.Bold, TextFontSlant.Italics, true, true)]
    public void RenderFeatures_PropagatesFontWeightAndSlant(
        TextFontWeight weight, TextFontSlant slant, bool expectedBold, bool expectedItalic)
    {
        var renderer = new MapsuiDisplayListRenderer { Palette = ColorPalette.Default };
        var instructions = new DrawingInstruction[]
        {
            new TextInstruction
            {
                FeatureReference = "T1",
                Text = "Channel",
                FontSize = 10,
                FontWeight = weight,
                FontSlant = slant,
            },
        };

        var feature = Assert.Single(renderer.RenderFeatures(instructions, new PointGeometryProvider()));
        var style = Assert.IsType<LabelStyle>(Assert.Single(feature.Styles));

        Assert.Equal(expectedBold, style.Font.Bold);
        Assert.Equal(expectedItalic, style.Font.Italic);
    }
}
