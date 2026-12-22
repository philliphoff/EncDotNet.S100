using System.Xml.Linq;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Pipelines.Vector.Portrayal;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Specifications;

namespace EncDotNet.S100.Datasets.S412.Tests;

/// <summary>
/// Runs S-412 features through the bundled draft portrayal catalogue's XSLT
/// rules, as the vector pipeline does.
/// </summary>
public class S412PortrayalCatalogueTests
{
    private static FeatureXmlWriter CreateFeatureXml(S412Dataset dataset) =>
        new(new GmlPortrayalDataView(dataset.Features, dataset.InformationTypes));

    // The catalogue with the S-412 workarounds matched and applied, as the
    // pipeline opens it.
    private static async Task<VectorPortrayalCatalogue> OpenCatalogueAsync()
    {
        var provider = await PortrayalCatalogueProvider.OpenAsync(
            Specification.CreatePortrayalCatalogueSource("S-412"),
            cancellationToken: TestContext.Current.CancellationToken);
        var catalogue = new VectorPortrayalCatalogue(provider, "S-412");
        var set = await PortrayalWorkaroundSet.MatchAsync(
            S412PortrayalWorkarounds.All, PortrayalWorkaroundContext.For(catalogue), TestContext.Current.CancellationToken);
        catalogue.ApplyOverlay(set.Overlay);
        return catalogue;
    }

    private static async Task<XDocument> PortrayAsync(string file)
    {
        var catalogue = await OpenCatalogueAsync();
        var rule = catalogue.SelectEngine().EntryRule;
        var transform = await catalogue.GetCompiledRuleAsync(rule.Name, TestContext.Current.CancellationToken);

        var source = CreateFeatureXml(S412Dataset.Open(file));
        var displayList = new XDocument();
        var input = source.GetFeatureXml(TestContext.Current.CancellationToken);
        using (var writer = displayList.CreateWriter())
        {
            transform.Transform(input, null, writer);
        }

        return displayList;
    }

    // The fill colour each feature's areaInstruction uses.
    private static Dictionary<string, string> FillColours(XDocument displayList) =>
        displayList.Root!.Elements("areaInstruction").ToDictionary(
            a => a.Element("featureReference")!.Value,
            a => a.Descendants("color").Single().Value);

    [Fact]
    public void Catalogue_IsBundled()
    {
        Assert.Contains("S-412", Specification.AvailableSpecs);
        Assert.True(Specification.HasPortrayalCatalogue("S-412"));
        using var fc = Specification.TryOpenFeatureCatalogue("S-412");
        Assert.NotNull(fc);
    }

    [Fact]
    public async Task Sample_StormForceWind_IsOrange()
    {
        var displayList = await PortrayAsync(S412DatasetReaderTests.SampleFile);

        Assert.Equal(new Dictionary<string, string> { ["ID1"] = "WXORG" }, FillColours(displayList));
    }

    [Fact]
    public async Task Synthetic_EveryWarningTypeHasItsOwnStyle()
    {
        var displayList = await PortrayAsync(S412DatasetReaderTests.SyntheticFile);

        // No feature falls back to the default rule (a QUESMRK1 symbol).
        Assert.Empty(displayList.Root!.Elements("pointInstruction"));
        Assert.Equal(
            new Dictionary<string, string>
            {
                ["WIND1"] = "WXYLW",
                ["WAVE1"] = "WXSTB",
                ["VIS1"] = "WXGRY",
                ["TS1"] = "WXBRN",
                ["ICE1"] = "WXHPK",
            },
            FillColours(displayList));
    }

    [Fact]
    public async Task WaveHeightRule_DefectIsStillPresent()
    {
        // The draft catalogue (upstream 1e4fe55) has no
        // SignificantWaveHeightWarning.xsl, so the s412.wave-height-rule
        // workaround serves a corrected WaveHeightWarning.xsl in its place.
        // When this fails, a refreshed catalogue ships the rule: delete the
        // workaround and its row in content/S412/README.md.
        var catalogue = await OpenCatalogueAsync();
        var set = await PortrayalWorkaroundSet.MatchAsync(
            S412PortrayalWorkarounds.All, PortrayalWorkaroundContext.For(catalogue), TestContext.Current.CancellationToken);

        Assert.Equal(PortrayalWorkaroundStatus.Applied, Assert.Single(set.Outcomes).Status);
        var upstream = await catalogue.ReadRuleFileAsync("WaveHeightWarning.xsl", TestContext.Current.CancellationToken);
        Assert.NotNull(upstream);
        Assert.Contains("match=\"WaveHeightWarning[", System.Text.Encoding.Latin1.GetString(upstream));
    }

    [Fact]
    public void WaveHeightRule_RenamesTheMatchAndThreshold()
    {
        var upstream = System.Text.Encoding.Latin1.GetBytes(
            "<xsl:template match=\"WaveHeightWarning[@x]\"><xsl:if test=\"a\" waveHeightWarningThreshold=\"1\"/></xsl:template>");

        var renamed = System.Text.Encoding.Latin1.GetString(S412PortrayalWorkarounds.RenameWaveHeightRule(upstream));

        Assert.Contains("match=\"SignificantWaveHeightWarning[", renamed);
        Assert.Contains(" significantWaveHeightWarningThreshold=", renamed);
        Assert.Equal(renamed, System.Text.Encoding.Latin1.GetString(
            S412PortrayalWorkarounds.RenameWaveHeightRule(System.Text.Encoding.Latin1.GetBytes(renamed))));
    }
}
