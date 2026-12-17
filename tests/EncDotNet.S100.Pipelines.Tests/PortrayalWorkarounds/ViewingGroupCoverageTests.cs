using System.Text;
using EncDotNet.S100.Core;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Portrayals;

namespace EncDotNet.S100.Pipelines.Tests.PortrayalWorkarounds;

/// <summary>
/// <see cref="ViewingGroupCoverage"/> and the H1 catalogue-document overlay
/// (encoding-independent portrayal design note §6) over a synthetic Lua
/// catalogue whose display modes leave out the groups its rules draw in
/// (S-100 Part 9 §9-11.1.3, §9-13.3.12 to §9-13.3.18).
/// </summary>
public sealed class ViewingGroupCoverageTests : IDisposable
{
    private const string Product = "S-998";

    private readonly string _directory = Directory.CreateTempSubdirectory("viewing-group-pc-").FullName;

    public ViewingGroupCoverageTests() => WriteCatalogue(_directory);

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void ScanLua_FindsLiteralGroupsAndSkipsComments()
    {
        const string source = """
            -- ViewingGroup:11111 in a comment
            --[[ ViewingGroup:22222 in a block comment ]]
            local viewingGroup = 31020
            local textViewingGroup = 11
            if viewingGroup == 4 then end
            featurePortrayal:AddInstructions('ViewingGroup:21010;DrawingPriority:15')
            featurePortrayal:AddInstructions('ViewingGroup:' .. viewingGroup .. ',90020;DrawingPriority:24')
            PortrayFeatureName(feature, featurePortrayal, contextParameters, 32, 24, viewingGroup, nil, 'x')
            featurePortrayal:AddTextInstruction(EncodeString(label, '%s'), 21, 24, viewingGroup, priority)
            featurePortrayal:AddTextInstruction(EncodeString(label, '%s'), textViewingGroup, 24, viewingGroup, priority)
            """;

        Assert.Equal([11, 21, 32, 21010, 31020, 90020], ViewingGroupCoverage.ScanLua(source));
    }

    [Fact]
    public async Task FindUnshown_ListsEmittedGroupsNoModeOrChartTextHolds()
    {
        var catalogue = await OpenAsync();

        var unshown = await ViewingGroupCoverage.FindUnshownAsync(catalogue, TestContext.Current.CancellationToken);

        // 38010 is in the layer, 99 in the Chart text layer.
        Assert.Equal([11, 31020], unshown);
        Assert.True(await PortrayalDefectChecks.ViewingGroupsOutsideDisplayModes()(
            PortrayalWorkaroundContext.For(catalogue), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CatalogueDocumentOverlay_AppliesToLua_AndRebindsTheActiveMode()
    {
        var catalogue = await OpenAsync();
        catalogue.DisplayModes.SetActive("StandardDisplay");
        Assert.False(catalogue.ViewingGroups.IsVisible(31020));

        var set = await PortrayalWorkaroundSet.MatchAsync(
            [new PortrayalWorkaround(
                "test.layer",
                "A test defect.",
                null,
                CatalogueMatch.Any(Product),
                ["test"],
                new CatalogueOverlayHook(
                    [ViewingGroupCoverage.AddUnshownGroupsToLayer("1")],
                    PortrayalDefectChecks.ViewingGroupsOutsideDisplayModes()))],
            PortrayalWorkaroundContext.For(catalogue),
            TestContext.Current.CancellationToken);
        catalogue.ApplyOverlay(set.Overlay);

        Assert.Equal(["test.layer"], set.Applied.Select(w => w.Id));
        var document = Assert.IsType<PortrayalCatalogue>(set.Overlay.Document);
        Assert.Empty(set.Overlay.Files);
        Assert.Equal(["38010", "11", "31020"], document.ViewingGroupLayers.Single(l => l.Id == "1").ViewingGroupIds);
        Assert.Contains(document.ViewingGroups, g => g.Id == "31020");
        Assert.Single(document.ViewingGroups, g => g.Id == "11");

        // The active mode now shows the groups; the rules still come from upstream.
        Assert.True(catalogue.ViewingGroups.IsVisible(31020));
        Assert.True(catalogue.ViewingGroups.IsVisible(11));
        Assert.Same(document.ViewingGroupLayers, catalogue.Document.ViewingGroupLayers);
        Assert.Equal(2, catalogue.Document.RuleFiles.Count);
        Assert.Empty(ViewingGroupCoverage.ScanLua("featurePortrayal:AddInstructions('ViewingGroup:31020')").Except(ViewingGroupCoverage.Shown(catalogue.Document)));

        catalogue.DisplayModes.SetActive("DisplayBase");
        Assert.True(catalogue.ViewingGroups.IsVisible(31020));
    }

    [Fact]
    public void CatalogueOverlayHook_NeedsXsltOnlyForRuleFiles()
    {
        var document = new CatalogueOverlayEntry("Portrayal_Catalogue.xml", (_, _) => ValueTask.FromResult(Array.Empty<byte>()));
        var rule = new CatalogueOverlayEntry("main.xsl", (_, _) => ValueTask.FromResult(Array.Empty<byte>()));

        Assert.True(document.IsCatalogueDocument);
        Assert.Null(new CatalogueOverlayHook([document]).RequiredEngine);
        Assert.Equal(PortrayalRuleType.Xslt, new CatalogueOverlayHook([document, rule]).RequiredEngine);
        Assert.Equal(PortrayalRuleType.Xslt, new CatalogueOverlayHook([]).RequiredEngine);
    }

    [Fact]
    public void AddToLayer_ThrowsForAMissingLayer()
    {
        var bytes = File.ReadAllBytes(Path.Combine(_directory, "portrayal_catalogue.xml"));

        Assert.Throws<InvalidOperationException>(() => ViewingGroupCoverage.AddToLayer(bytes, "missing", [1]));
    }

    private static void WriteCatalogue(string directory)
    {
        var rules = Directory.CreateDirectory(Path.Combine(directory, "Rules"));
        File.WriteAllText(Path.Combine(directory, "portrayal_catalogue.xml"), $"""
            <?xml version="1.0" encoding="utf-8"?>
            <pc:portrayalCatalog version="1.0.0" productId="{Product}" xmlns:pc="http://www.iho.int/S100PortrayalCatalog/5.2">
              <pixmaps/><colorProfiles/><symbols/><styleSheets/><lineStyles/><areaFills/><fonts/>
              <viewingGroups>
                <viewingGroup id="11"><description><name>Text</name></description></viewingGroup>
                <viewingGroup id="38010"><description><name>Stations</name></description></viewingGroup>
              </viewingGroups>
              <foundationMode/>
              <viewingGroupLayers>
                <viewingGroupLayer id="1"><description><name>Display Base</name></description><viewingGroup>38010</viewingGroup></viewingGroupLayer>
                <viewingGroupLayer id="2"><description><name>Chart text</name></description><viewingGroup>99</viewingGroup></viewingGroupLayer>
              </viewingGroupLayers>
              <displayModes>
                <displayMode id="DisplayBase"><description><name>Base</name></description><viewingGroupLayer>1</viewingGroupLayer></displayMode>
                <displayMode id="StandardDisplay"><description><name>Standard</name></description><viewingGroupLayer>1</viewingGroupLayer></displayMode>
              </displayModes>
              <displayPlanes/>
              <rules>
                <ruleFile id="main"><fileName>main.lua</fileName><fileType>Rule</fileType><fileFormat>LUA</fileFormat><ruleType>TopLevelTemplate</ruleType></ruleFile>
                <ruleFile id="Station"><fileName>Station.lua</fileName><fileType>Rule</fileType><fileFormat>LUA</fileFormat><ruleType>SubTemplate</ruleType></ruleFile>
              </rules>
            </pc:portrayalCatalog>
            """);
        File.WriteAllText(Path.Combine(rules.FullName, "main.lua"), "-- entry\n", Encoding.UTF8);
        File.WriteAllText(Path.Combine(rules.FullName, "Station.lua"), """
            function Station(feature, featurePortrayal, contextParameters)
                local viewingGroup = 31020
                local textViewingGroup = 11
                featurePortrayal:AddInstructions('ViewingGroup:38010;DrawingPriority:16')
                featurePortrayal:AddInstructions('ViewingGroup:99;DrawingPriority:16')
                return viewingGroup
            end
            """, Encoding.UTF8);
    }

    private Task<PortrayalCatalogueProvider> OpenProviderAsync() =>
        PortrayalCatalogueProvider.OpenAsync(FileSystemAssetSource.Create(_directory), cancellationToken: TestContext.Current.CancellationToken);

    private async Task<VectorPortrayalCatalogue> OpenAsync() => new(await OpenProviderAsync(), Product);
}
