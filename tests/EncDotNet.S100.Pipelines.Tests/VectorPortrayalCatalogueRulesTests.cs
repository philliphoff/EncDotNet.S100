using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Specifications;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// <see cref="VectorPortrayalCatalogue.Rules"/> built from the catalogue's
/// <c>ruleFile</c> entries (S-100 Part 9 §9-13.3.29, §9-13.3.31, §9-13.3.33),
/// and the engine every bundled vector catalogue selects through its
/// <see cref="PortrayalProfile"/>.
/// </summary>
public sealed class VectorPortrayalCatalogueRulesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("vector-pc-rules-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private async Task<VectorPortrayalCatalogue> OpenAsync(params (string Id, string File, string Format, string RuleType)[] rules)
    {
        var entries = string.Concat(rules.Select(r =>
            $"<ruleFile id=\"{r.Id}\"><fileName>{r.File}</fileName><fileType>Rule</fileType>"
            + $"<fileFormat>{r.Format}</fileFormat>"
            + $"<ruleType>{r.RuleType}</ruleType></ruleFile>"));
        await File.WriteAllTextAsync(
            Path.Combine(_dir, "portrayal_catalogue.xml"),
            "<pc:portrayalCatalog version=\"1.0\" productId=\"TEST\" xmlns:pc=\"http://www.iho.int/S100PortrayalCatalog/5.2\">"
            + $"<rules>{entries}</rules></pc:portrayalCatalog>",
            TestContext.Current.CancellationToken);

        var provider = await PortrayalCatalogueProvider.OpenAsync(
            FileSystemAssetSource.Create(_dir), cancellationToken: TestContext.Current.CancellationToken);
        return new VectorPortrayalCatalogue(provider, "S-122");
    }

    [Fact]
    public async Task Rules_ReadFileFormatCaseInsensitively()
    {
        var catalogue = await OpenAsync(
            ("main", "main.xsl", "xslt", "TopLevelTemplate"),
            ("sub", "sub.xsl", "XSLT", "SubTemplate"));

        Assert.All(catalogue.Rules, r => Assert.Equal(PortrayalRuleType.Xslt, r.Type));
        Assert.Equal([true, false], catalogue.Rules.Select(r => r.IsTopLevel));
        Assert.Equal("main", catalogue.SelectEngine().EntryRule.Name);
    }

    [Fact]
    public async Task Rules_UnrecognisedFormat_FallsBackToTheFileExtension()
    {
        var catalogue = await OpenAsync(("main", "main.lua", "Script", "TopLevelTemplate"));

        var rule = Assert.Single(catalogue.Rules);
        Assert.Equal(PortrayalRuleType.Lua, rule.Type);
        Assert.Equal("main.lua", rule.FileName);
    }

    [Fact]
    public async Task Rules_UnknownFormat_Throws()
    {
        var catalogue = await OpenAsync(("main", "main.txt", "TEXT", "TopLevelTemplate"));

        Assert.Throws<PortrayalCatalogueLoadException>(() => catalogue.Rules);
    }

    [Fact]
    public async Task SelectEngine_MixedFormats_Throws()
    {
        var catalogue = await OpenAsync(
            ("main", "main.lua", "LUA", "TopLevelTemplate"),
            ("sub", "sub.xsl", "XSLT", "SubTemplate"));

        Assert.Throws<PortrayalCatalogueLoadException>(() => catalogue.SelectEngine());
    }

    [Theory]
    [InlineData("S-101", PortrayalRuleType.Lua, "main.lua")]
    [InlineData("S-401", PortrayalRuleType.Lua, "main.lua")]
    [InlineData("S-122", PortrayalRuleType.Lua, "main.lua")]
    [InlineData("S-123", PortrayalRuleType.Lua, "main.lua")]
    [InlineData("S-124", PortrayalRuleType.Xslt, "main.xsl")]
    [InlineData("S-127", PortrayalRuleType.Lua, "main.lua")]
    [InlineData("S-129", PortrayalRuleType.Xslt, "main.xsl")]
    [InlineData("S-131", PortrayalRuleType.Lua, "main.lua")]
    [InlineData("S-201", PortrayalRuleType.Xslt, "main_PaperChart.xsl")]
    [InlineData("S-421", PortrayalRuleType.Xslt, "main_Simplified.xsl")]
    public async Task BundledCatalogue_SelectsItsEngineAndEntryRule(string spec, PortrayalRuleType engine, string entryFile)
    {
        var registration = S100Products.All.Single(r => r.Spec == spec);
        var profile = Assert.IsType<PortrayalProfile>(registration.PortrayalProfile);
        var provider = await PortrayalCatalogueProvider.OpenAsync(
            Specification.CreatePortrayalCatalogueSource(spec), cancellationToken: TestContext.Current.CancellationToken);

        var selection = profile.SelectEngine(profile.OpenCatalogue(provider, spec));

        Assert.Equal(engine, selection.Engine);
        Assert.Equal(entryFile, selection.EntryRule.FileName, ignoreCase: true);
    }

    [Fact]
    public async Task S127Catalogue_FetchesARuleFileListedWithOtherCasing()
    {
        // The S-127 2.0.0 catalogue lists ISPSCodeSecurityLevel.lua; the
        // upstream file is Rules/IspsCodeSecurityLevel.lua. The bundled
        // assets resolve it case-insensitively (byte-identical upstream).
        var provider = await PortrayalCatalogueProvider.OpenAsync(
            Specification.CreatePortrayalCatalogueSource("S-127"), cancellationToken: TestContext.Current.CancellationToken);

        await using var stream = await provider.FetchRuleAsync("ISPSCodeSecurityLevel.lua", TestContext.Current.CancellationToken);
        using var reader = new StreamReader(stream);

        Assert.Contains("function ISPSCodeSecurityLevel(", await reader.ReadToEndAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task S411Profile_AppliesTheAdapterOverlay_AndSelectsMainRule()
    {
        var provider = await PortrayalCatalogueProvider.OpenAsync(
            Specification.CreatePortrayalCatalogueSource("S-411"), cancellationToken: TestContext.Current.CancellationToken);

        var catalogue = PortrayalProfiles.S411.OpenCatalogue(provider, "S-411");
        var workarounds = await PortrayalProfiles.S411.MatchWorkaroundsAsync(catalogue, null, TestContext.Current.CancellationToken);

        Assert.Equal(["s411.adapter-main-rule", "s411.source-gml-input"], workarounds.Applied.Select(w => w.Id).Order());
        Assert.Same(workarounds.Overlay, catalogue.Overlay);
        Assert.True(catalogue.Overlay.Files.ContainsKey("main.xsl"));
        Assert.True(catalogue.Rules.Count(r => r.IsTopLevel) > 1);
        Assert.Equal("mainRule", PortrayalProfiles.S411.SelectEngine(catalogue).EntryRule.Name);
    }

    [Fact]
    public async Task DefaultProfile_OpensAVectorPortrayalCatalogueForTheProduct()
    {
        var provider = await PortrayalCatalogueProvider.OpenAsync(
            Specification.CreatePortrayalCatalogueSource("S-122"), cancellationToken: TestContext.Current.CancellationToken);

        var catalogue = PortrayalProfile.Default.OpenCatalogue(provider, "S-122");

        Assert.Equal(typeof(VectorPortrayalCatalogue), catalogue.GetType());
        Assert.Equal("S-122", catalogue.Spec.Name);
        Assert.Null(PortrayalProfile.Default.EntryRule);
        Assert.Same(Vector.Lua.LuaContextParameterBindings.All, PortrayalProfile.Default.ContextParameterBindings);
    }
}
