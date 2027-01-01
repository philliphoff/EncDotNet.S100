using System.Globalization;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.Datasets.Weather;
using EncDotNet.S100.Interoperability;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Renderers.Mapsui;
using EncDotNet.S100.TestSupport;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// The words the libraries draw on the map and put in legends (#2253): English
/// unless the host asks for another language, and a stored tile of one
/// language is never drawn in another.
/// </summary>
public sealed class MapTextLanguageTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Marks the words: a list (a line of parts) has none of its own.
    private static string Mark(LocalizableText text)
    {
        var format = text.IsList ? text.GetFormat(CultureInfo.InvariantCulture) : $"[{text.GetFormat(CultureInfo.InvariantCulture)}]";
        return string.Format(CultureInfo.InvariantCulture, format, [.. text.Values.Select(v => v is LocalizableText t ? Mark(t) : v)]);
    }

    private static Task<VectorPortrayalResult> Ian(Func<LocalizableText, string>? localize) =>
        new TropicalCycloneDatasetProcessor(TropicalCycloneFixtures.IanForecast).BuildVectorPortrayalAsync(
            new RenderContext { Localize = localize }, Ct);

    private static string[] StormTexts(VectorPortrayalResult result) =>
        [.. result.SubLayers.SelectMany(l => l.Instructions).Where(i => i.FeatureReference == "AL092022").OfType<TextInstruction>().Select(t => t.Text)];

    [Fact]
    public async Task A_storm_s_labels_are_in_the_language_the_host_asks_for()
    {
        var english = StormTexts(await Ian(null));
        var shown = StormTexts(await Ian(Mark));

        Assert.Equal("HURRICANE IAN · 105 kt · 952 hPa", english[0]);
        Assert.Equal("[[HURRICANE] IAN] · 105 kt · 952 hPa", shown[0]);
        Assert.StartsWith("Adv 20 · issued ", english[1], StringComparison.Ordinal);
        Assert.StartsWith("[Adv 20] · [issued ", shown[1], StringComparison.Ordinal);
    }

    [Fact]
    public void The_text_without_a_context_is_English()
    {
        var text = TropicalCycloneStyle.ForecastTrackName;

        Assert.Equal("Forecast track", ((RenderContext?)null).TextOf(text));
        Assert.Equal("Forecast track", new RenderContext().TextOf(text));
        Assert.Equal("[Forecast track]", new RenderContext { Localize = Mark }.TextOf(text));
        Assert.Null(new RenderContext { Localize = Mark }.TextOf(null));
    }

    [Fact]
    public void A_map_s_presentation_passes_the_language_on()
    {
        var state = MapPresentationState.Default.WithLocalize(Mark).WithDisplayTimeZone(TimeZoneInfo.Utc);

        var context = state.ApplyTo(new RenderContext(), new SpecRef("TC", default));

        Assert.Equal("[Past track]", context.TextOf(TropicalCycloneStyle.PastTrackName));
    }

    [Fact]
    public async Task A_stored_tile_of_another_language_is_not_drawn()
    {
        var english = await Ian(null);
        var shown = await Ian(Mark);

        Assert.Equal(Key(english), Key(await Ian(null)));
        Assert.NotEqual(Key(english), Key(shown));

        static string? Key(VectorPortrayalResult result) =>
            new MapsuiDisplayListRenderer { Palette = result.Palette, ContentScope = "ds:1", Product = "TC" }
                .DiskCacheKey(result.SubLayers.Single(l => l.LayerKey == TropicalCycloneStyle.TrackLayerKey).Instructions).StyleStateHash;
    }

    [Fact]
    public async Task Legend_rows_and_layer_names_can_be_asked_for_in_another_language_and_stay_English()
    {
        var track = (await Ian(Mark)).SubLayers.Single(l => l.LayerKey == TropicalCycloneStyle.TrackLayerKey);

        Assert.Equal("Tropical cyclone track", track.LegendTitle);
        Assert.Equal("[Tropical cyclone track]", Mark(track.LegendTitleText!));
        Assert.StartsWith("Tropical cyclone track: ", track.LayerName, StringComparison.Ordinal);
        Assert.Equal(track.Legend!.Select(r => r.Label), track.Legend!.Select(r => r.LabelText.ToString()));
        Assert.All(track.Legend!, r => Assert.StartsWith("[", Mark(r.LabelText), StringComparison.Ordinal));
    }

    [Fact]
    public void A_sub_layer_s_legend_keeps_its_texts_when_grouped()
    {
        var text = TropicalCycloneStyle.PastTrackName;
        var layer = new VectorSubLayer
        {
            LayerKey = "weather.test",
            LayerName = "Past track: file",
            Instructions = [],
            Plane = S98DisplayPlane.OtherChartOverlays,
            Legend = [new SwatchLegendEntry("#000000", text)],
            LegendCaptionText = text,
            LegendTitleText = text,
        };

        var legend = Assert.Single(ProductLegends.Build([SubLayerLegend.Of(layer, "GRIB2")!]));

        Assert.Equal("Past track", legend.Caption);
        var group = Assert.Single(legend.Groups);
        Assert.Equal(("Past track", text), (group.Title, group.TitleText));
        Assert.Equal(new SwatchLegendEntry("#000000", text), Assert.Single(group.Rows));
        Assert.NotEqual<LegendEntry>(new SwatchLegendEntry("#000000", "Past track"), group.Rows[0]);
    }
}
