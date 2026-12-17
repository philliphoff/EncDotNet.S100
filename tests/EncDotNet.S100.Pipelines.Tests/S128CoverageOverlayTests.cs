using EncDotNet.S100.Datasets.S128;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Pipelines.Vector.Portrayal;
using EncDotNet.S100.Pipelines.Vector.Xslt;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Specifications;
using EncDotNet.S100.TestSupport;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// S-128 product coverages draw as outlines only. The bundled catalogue is
/// byte-identical to the IHO upstream, which fills each coverage 70 % opaque on
/// <c>OVERRADAR</c>; nested products (a harbour cell inside an approach cell)
/// stacked to near-opaque over the ENC. The <see cref="S128PortrayalWorkarounds.OutlineOnly"/>
/// workaround (hook H1) serves the upstream rule wrapped in an adapter that
/// drops the fills, following upstream issue #51 and the upstream Lua port (PR #56).
/// </summary>
public sealed class S128CoverageOverlayTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("s128-overlay-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public async Task Nested_product_coverages_draw_as_outlines_only()
    {
        var instructions = await PortrayAsync(await AdaptedAsync(CreateProvider()));

        Assert.DoesNotContain(instructions, i => i is AreaInstruction);
        var outlines = instructions.OfType<LineInstruction>().ToList();
        Assert.Equal(["APPROACH", "HARBOUR"], outlines.Select(o => o.FeatureReference).Order());
        Assert.All(outlines, o =>
        {
            Assert.Equal(Vector.DisplayPlane.OverRadar, o.Plane);
            Assert.Equal(31000, o.ViewingGroup);
        });
    }

    [Fact]
    public async Task Adapter_keeps_every_upstream_instruction_except_the_coverage_fills()
    {
        // One manager, so both catalogues share the compiled-rule cache: the
        // overlay keys its compiled rules apart from the upstream ones.
        var catalogues = CreateManager();
        var upstream = await PortrayAsync(new VectorPortrayalCatalogue(catalogues.GetProvider("S-128"), "S-128"));
        var adapted = await PortrayAsync(await AdaptedAsync(catalogues.GetProvider("S-128")));

        // The bundled upstream rule still fills the coverages 70 % opaque. When a
        // catalogue refresh drops the fills, this fails: remove the workaround.
        var fills = upstream.OfType<AreaInstruction>().ToList();
        Assert.Equal(["APPROACH", "HARBOUR"], fills.Select(f => f.FeatureReference).Order());
        Assert.All(fills, f => Assert.Equal(0.30, f.Transparency));

        Assert.Equal(
            upstream.Where(i => i is not AreaInstruction).Select(Describe),
            adapted.Select(Describe));
    }

    private static string Describe(DrawingInstruction i) =>
        $"{i.GetType().Name} {i.FeatureReference} {i.Plane} vg{i.ViewingGroup} p{i.DrawingPriority}";

    private async Task<IReadOnlyList<DrawingInstruction>> PortrayAsync(VectorPortrayalCatalogue catalogue)
    {
        var dataset = S128Dataset.Open(SyntheticS128Catalogue.Write(_directory));
        var source = new FeatureXmlWriter(new GmlPortrayalDataView(dataset.Features, dataset.InformationTypes));
        var executor = new XsltRuleExecutor(source, catalogue, catalogue.SelectEngine().EntryRule);
        var layer = (IVectorLayer)await new PortrayalPipeline().ProcessAsync(executor, catalogue);
        return layer.Instructions;
    }

    [Fact]
    public async Task OutlineOnly_defect_is_still_present()
    {
        // Fails once no upstream product rule has an area instruction: delete
        // the s128.outline-only workaround and its adapter.
        var catalogue = new VectorPortrayalCatalogue(CreateProvider(), "S-128");
        var set = await PortrayalWorkaroundSet.MatchAsync(
            S128PortrayalWorkarounds.All, PortrayalWorkaroundContext.For(catalogue), TestContext.Current.CancellationToken);

        Assert.Equal(PortrayalWorkaroundStatus.Applied, Assert.Single(set.Outcomes).Status);
        Assert.True(set.Overlay.TryGetRuleFile("main", out var fileName));
        Assert.Equal("outlineOnly.xsl", fileName);
    }

    private static async Task<VectorPortrayalCatalogue> AdaptedAsync(PortrayalCatalogueProvider provider)
    {
        var catalogue = new VectorPortrayalCatalogue(provider, "S-128");
        var set = await PortrayalWorkaroundSet.MatchAsync(
            S128PortrayalWorkarounds.All, PortrayalWorkaroundContext.For(catalogue), TestContext.Current.CancellationToken);
        catalogue.ApplyOverlay(set.Overlay);
        return catalogue;
    }

    private static PortrayalCatalogueProvider CreateProvider() => CreateManager().GetProvider("S-128");

    private static PortrayalCatalogueManager CreateManager()
    {
        var catalogues = new PortrayalCatalogueManager();
        catalogues.SetSource("S-128", Specification.CreatePortrayalCatalogueSource("S-128"));
        return catalogues;
    }
}
