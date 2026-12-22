using EncDotNet.S100.Core;
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.DynamicSources;
using EncDotNet.S100.Datasets.Pipelines.Interoperability;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Renderers.Mapsui;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using Mapsui;
using Mapsui.Projections;
using Mapsui.Rendering.Skia;
using SkiaSharp;

namespace EncDotNet.S100.Viewer.Tests.DynamicSources.Ais;

/// <summary>An input's vessel, all the way to the map.</summary>
public sealed class AisInputMapTests
{
    [Fact]
    public async Task A_vessel_from_the_sample_add_in_is_drawn()
    {
        var ct = TestContext.Current.CancellationToken;
        S100MapsuiRendering.Register();
        await using var context = new AisInputsTestContext();
        context.AddSampleAddin(allow: true);
        context.Start();

        // Loaded before anything is received, as in SoundCharts.
        var processor = Assert.IsType<DynamicSourceProcessor>(AisSource.Registration().Create(new SourceCreationContext()));
        var layer = Assert.IsType<AggregatedAisFeatureSource>(AisSource.SourceOf(processor)?.Inner);
        using var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var session = new MapsuiDatasetLayerSession(
            new MapsuiLayerBands(map),
            owner,
            new MapsuiDatasetRenderer(new ProjNetCrsTransformFactory()),
            new InteroperabilityAuthorityProvider(new InteroperabilityAuthority()));
        var id = new MapDatasetId(AisSource.Id);
        Assert.True(owner.TryRegister(id, processor));
        session.SetDataset(new MapDataset(id, "AIS", new DatasetMetadata { Spec = processor.Spec }, isVisible: true, isActive: true));
        await session.RenderAsync(id, MapPresentationState.Default, ct);
        map.Navigator.SetSize(400, 400);
        var (x, y) = SphericalMercator.FromLonLat(-122.42, 37.80);
        map.Navigator.CenterOnAndZoomTo(new MPoint(x, y), resolution: 100);
        Assert.Equal(0, DrawnPixels(map));

        context.Registry.AttachAggregate(layer);
        context.Session.Attach(layer);
        layer.Start();
        await context.WaitForAsync("sample.ais.simulator", i => i.State == AisInputState.Receiving, ct);

        // The session draws the source again when it changes.
        for (var tries = 0; tries < 100 && DrawnPixels(map) == 0; tries++)
        {
            await Task.Delay(100, ct);
        }

        Assert.InRange(DrawnPixels(map), 20, 20_000);
    }

    private static int DrawnPixels(Map map)
    {
        using var stream = new MapRenderer().RenderToBitmapStream(map);
        stream.Position = 0;
        using var bitmap = SKBitmap.Decode(stream);
        var background = bitmap.GetPixel(0, 0);
        return bitmap.Pixels.Count(p => p != background);
    }
}
