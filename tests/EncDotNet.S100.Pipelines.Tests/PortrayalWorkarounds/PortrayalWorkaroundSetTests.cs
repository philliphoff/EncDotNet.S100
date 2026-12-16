using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using EncDotNet.S100.Core;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Pipelines.Vector.Lua;
using EncDotNet.S100.Pipelines.Vector.Portrayal;
using EncDotNet.S100.Portrayals;

namespace EncDotNet.S100.Pipelines.Tests.PortrayalWorkarounds;

/// <summary>
/// The portrayal workaround registry (encoding-independent portrayal design
/// note §6) over a synthetic XSLT catalogue: scope and defect matching, the
/// hooks H0–H5, the overlay's compiled-rule cache key, and the generic
/// case-insensitive, sub-folder include resolution every catalogue gets.
/// </summary>
public sealed class PortrayalWorkaroundSetTests : IDisposable
{
    private const string Product = "S-999";

    private readonly string _directory = Directory.CreateTempSubdirectory("workaround-pc-").FullName;

    public PortrayalWorkaroundSetTests() => WriteCatalogue(_directory);

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public async Task Match_RecordsWhyEachWorkaroundAppliesOrNot()
    {
        var catalogue = await OpenAsync();
        PortrayalWorkaround[] workarounds =
        [
            Workaround("test.applied", CatalogueMatch.Xslt(Product), Defect(present: true)),
            Workaround("test.other-product", CatalogueMatch.Xslt("S-998"), Defect(present: true)),
            Workaround("test.other-engine", CatalogueMatch.Lua(Product), Defect(present: true)),
            Workaround("test.lua-hook", CatalogueMatch.Any(Product), new EnginePreludeHook("x = 1")),
            Workaround("test.fixed", CatalogueMatch.Any(Product), Defect(present: false)),
            Workaround("test.broken-check", CatalogueMatch.Any(Product),
                new InstructionTransformHook(_ => new IdentityTransform(), (_, _) => throw new InvalidDataException("unreadable"))),
            Workaround("test.also-applied", CatalogueMatch.Any(Product), Defect(present: true)),
        ];

        var set = await PortrayalWorkaroundSet.MatchAsync(workarounds, PortrayalWorkaroundContext.For(catalogue), TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                PortrayalWorkaroundStatus.Applied,
                PortrayalWorkaroundStatus.OutOfScope,
                PortrayalWorkaroundStatus.OutOfScope,
                PortrayalWorkaroundStatus.OutOfScope,
                PortrayalWorkaroundStatus.DefectAbsent,
                PortrayalWorkaroundStatus.CheckFailed,
                PortrayalWorkaroundStatus.Applied,
            ],
            set.Outcomes.Select(o => o.Status));
        Assert.Equal("unreadable", set.Outcomes[5].Detail);
        Assert.Equal(["test.applied", "test.also-applied"], set.Applied.Select(w => w.Id));
        Assert.Equal("test.also-applied,test.applied", set.Key);
    }

    [Fact]
    public void Empty_AppliesNothing()
    {
        var view = new EmptyView();

        Assert.Empty(PortrayalWorkaroundSet.Empty.Outcomes);
        Assert.Equal(string.Empty, PortrayalWorkaroundSet.Empty.Key);
        Assert.True(PortrayalWorkaroundSet.Empty.Overlay.IsEmpty);
        Assert.Same(view, PortrayalWorkaroundSet.Empty.Decorate(view));
        Assert.Null(PortrayalWorkaroundSet.Empty.CreateInput(new PortrayalInput(view, null)));
        Assert.Empty(PortrayalWorkaroundSet.Empty.CreateTransforms(view));
    }

    [Fact]
    public async Task Upstream_IncludesResolveIgnoringCase_AndFromSubFolders()
    {
        var catalogue = await OpenAsync();

        Assert.Equal("upstream-point upstream-label", await RunAsync(catalogue));
    }

    [Fact]
    public async Task Overlay_ReplacesAnInclude_AndKeepsUpstreamCompilesApart()
    {
        var provider = await OpenProviderAsync();
        var upstream = new VectorPortrayalCatalogue(provider, Product);
        var patched = new VectorPortrayalCatalogue(provider, Product);
        var set = await MatchAsync(patched, Workaround(
            "test.point",
            CatalogueMatch.Xslt(Product),
            new CatalogueOverlayHook(
                [new CatalogueOverlayEntry("point.xsl", (_, _) => ValueTask.FromResult(Stylesheet(
                    "<xsl:template name=\"Point\">patched-point</xsl:template>")))],
                PortrayalDefectChecks.RuleFileContains("upstream-point", "point.xsl"))));
        patched.ApplyOverlay(set.Overlay);

        // Same provider, so the same compiled-rule cache: compile the patched
        // rule first, and the upstream catalogue still compiles its own.
        Assert.Equal("patched-point upstream-label", await RunAsync(patched));
        Assert.Equal("upstream-point upstream-label", await RunAsync(upstream));
        Assert.Equal(PortrayalWorkaroundStatus.Applied, Assert.Single(set.Outcomes).Status);
    }

    [Fact]
    public async Task Overlay_RuleIdServesAnAdapterThatImportsTheUpstreamRule()
    {
        var catalogue = await OpenAsync();
        var set = await MatchAsync(catalogue, Workaround(
            "test.adapter",
            CatalogueMatch.Xslt(Product),
            new CatalogueOverlayHook(
                [new CatalogueOverlayEntry("adapter.xsl", (_, _) => ValueTask.FromResult(Stylesheet(
                    "<xsl:import href=\"main.xsl\"/><xsl:template name=\"Label\">adapted-label</xsl:template>")), ruleId: "main")],
                PortrayalDefectChecks.RuleFileHash("main.xsl", Sha256(MainRule)))));
        catalogue.ApplyOverlay(set.Overlay);

        Assert.Equal("upstream-point adapted-label", await RunAsync(catalogue));
        Assert.True(catalogue.Overlay.TryGetRuleFile("MAIN", out var fileName));
        Assert.Equal("adapter.xsl", fileName);
    }

    [Fact]
    public async Task DefectChecks_SwitchTheWorkaroundOffWhenTheDefectIsGone()
    {
        var catalogue = await OpenAsync();
        var context = PortrayalWorkaroundContext.For(catalogue);
        var cancellationToken = TestContext.Current.CancellationToken;

        Assert.True(await PortrayalDefectChecks.RuleFileHash("main.xsl", Sha256(MainRule))(context, cancellationToken));
        Assert.False(await PortrayalDefectChecks.RuleFileHash("main.xsl", Sha256("<changed/>"))(context, cancellationToken));
        Assert.True(await PortrayalDefectChecks.RuleFileMissing("missing.xsl", "point.xsl")(context, cancellationToken));
        Assert.False(await PortrayalDefectChecks.RuleFileMissing("point.xsl", "main.xsl")(context, cancellationToken));
        Assert.True(await PortrayalDefectChecks.RuleFileContains("upstream-label", "point.xsl", "templates/label.xsl")(context, cancellationToken));
        Assert.False(await PortrayalDefectChecks.RuleFileContains("absent", "point.xsl")(context, cancellationToken));
        Assert.True(await PortrayalDefectChecks.AnyRuleFileContains("upstream-point")(context, cancellationToken));
        Assert.False(await PortrayalDefectChecks.AnyRuleFileContains("absent")(context, cancellationToken));
    }

    [Fact]
    public async Task ReadRuleFile_ReadsUpstreamBytes_NotTheOverlay()
    {
        var catalogue = await OpenAsync();
        catalogue.ApplyOverlay(CatalogueOverlay.Create([("point.xsl", Stylesheet(""), null)], "k"));

        var bytes = await catalogue.ReadRuleFileAsync("point.xsl", TestContext.Current.CancellationToken);

        Assert.NotNull(bytes);
        Assert.Contains("upstream-point", Encoding.UTF8.GetString(bytes));
        Assert.Null(await catalogue.ReadRuleFileAsync("missing.xsl", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task InputForm_TheFirstHookThatGivesAnInputWins()
    {
        var catalogue = await OpenAsync();
        var document = new XDocument(new XElement("Source"));
        var set = await MatchAsync(
            catalogue,
            Workaround("test.none", CatalogueMatch.Xslt(Product), new InputFormHook(_ => null)),
            Workaround("test.source", CatalogueMatch.Xslt(Product),
                new InputFormHook(input => input.SourceDocument is { } d ? new SourceDocumentFeatureXmlSource(d, input.View) : null)));

        var view = new EmptyView();
        var input = Assert.IsType<SourceDocumentFeatureXmlSource>(set.CreateInput(new PortrayalInput(view, document)));
        Assert.Equal("Source", input.GetFeatureXml(TestContext.Current.CancellationToken).SelectSingleNode("/*")?.LocalName);
        Assert.Null(set.CreateInput(new PortrayalInput(view, null)));
    }

    [Fact]
    public async Task DataViewDecorators_WrapInRegistrationOrder()
    {
        var catalogue = await OpenAsync();
        var set = await MatchAsync(
            catalogue,
            Workaround("test.first", CatalogueMatch.Any(Product), new DataViewDecoratorHook((view, _) => new NamedView(view, "first"))),
            Workaround("test.second", CatalogueMatch.Any(Product), new DataViewDecoratorHook((view, _) => new NamedView(view, "second"))));

        var decorated = Assert.IsType<NamedView>(set.Decorate(new EmptyView()));

        Assert.Equal("second", decorated.Name);
        Assert.Equal("first", Assert.IsType<NamedView>(decorated.Inner).Name);
    }

    [Fact]
    public async Task InstructionTransforms_AreBuiltForTheView()
    {
        var catalogue = await OpenAsync();
        IPortrayalDataView? seen = null;
        var set = await MatchAsync(catalogue, Workaround(
            "test.transform",
            CatalogueMatch.Any(Product),
            new InstructionTransformHook(view =>
            {
                seen = view;
                return new IdentityTransform();
            })));
        var view = new EmptyView();

        Assert.IsType<IdentityTransform>(Assert.Single(set.CreateTransforms(view)));
        Assert.Same(view, seen);
    }

    [Fact]
    public async Task ContextParameterOverride_ReplacesTheSharedBinding_WhenTheCatalogueDeclaresIt()
    {
        var catalogue = await OpenAsync();
        var shared = LuaContextParameterBindings.All;
        var declared = shared.First(b => b.DeclaredId == "SafetyContour");
        var undeclared = shared.First(b => b.DeclaredId != "SafetyContour");
        var replacement = new LuaContextParameterBinding("SafetyContour", _ => 42.0, declared.Serialize);
        var context = new PortrayalWorkaroundContext(Product, PortrayalRuleType.Lua, catalogue: catalogue);

        var set = await PortrayalWorkaroundSet.MatchAsync(
            [
                Workaround("test.override", CatalogueMatch.Lua(Product), new ContextParameterOverrideHook(replacement)),
                Workaround("test.undeclared", CatalogueMatch.Lua(Product),
                    new ContextParameterOverrideHook(new LuaContextParameterBinding(undeclared.DeclaredId, _ => 0.0, undeclared.Serialize))),
            ],
            context,
            TestContext.Current.CancellationToken);
        var bindings = set.ApplyContextParameters(shared);

        Assert.Equal(PortrayalWorkaroundStatus.DefectAbsent, set.Outcomes[1].Status);
        Assert.Equal(shared.Count, bindings.Count);
        Assert.Same(replacement, bindings.Single(b => b.DeclaredId == "SafetyContour"));
        Assert.Same(undeclared, bindings.Single(b => b.DeclaredId == undeclared.DeclaredId));
    }

    [Fact]
    public void ContextWithoutACatalogue_FailsACheckThatReadsIt()
    {
        var context = new PortrayalWorkaroundContext(Product, PortrayalRuleType.Xslt);
        var set = PortrayalWorkaroundSet.Match(
            [
                Workaround("test.reads", CatalogueMatch.Xslt(Product), new InputFormHook(_ => null,
                    (c, _) => ValueTask.FromResult(c.RequireCatalogue() is not null))),
                Workaround("test.no-check", CatalogueMatch.Xslt(Product), new InputFormHook(_ => null)),
            ],
            context);

        Assert.Equal([PortrayalWorkaroundStatus.CheckFailed, PortrayalWorkaroundStatus.Applied], set.Outcomes.Select(o => o.Status));
    }

    [Fact]
    public void CatalogueMatch_ComparesProductsIgnoringCase()
    {
        var scope = CatalogueMatch.Lua("S-101", "S-401");

        Assert.True(scope.Matches("s-401", PortrayalRuleType.Lua));
        Assert.False(scope.Matches("S-401", PortrayalRuleType.Xslt));
        Assert.False(scope.Matches("S-57", PortrayalRuleType.Lua));
        Assert.True(CatalogueMatch.Any("S-129").Matches("S-129", PortrayalRuleType.Xslt));
        Assert.Throws<ArgumentException>(() => CatalogueMatch.Xslt());
    }

    [Fact]
    public void FileSystemSource_FindsAPathIgnoringCase()
    {
        var source = FileSystemAssetSource.Create(_directory);

        Assert.Equal("Rules/Templates/Label.xsl", source.FindPathIgnoringCase("rules/templates/LABEL.xsl"));
        Assert.Null(source.FindPathIgnoringCase("Rules/missing.xsl"));
    }

    [Fact]
    public async Task ZipSource_FindsAPathIgnoringCase_AndTheProviderOpensIt()
    {
        var zipPath = Path.Combine(_directory, "..", Path.GetFileName(_directory) + ".zip");
        try
        {
            ZipFile.CreateFromDirectory(_directory, zipPath);
            using var source = ZipAssetSource.Create(zipPath);

            Assert.Equal("Rules/Point.xsl", source.FindPathIgnoringCase("rules/point.XSL"));
            var provider = await PortrayalCatalogueProvider.OpenAsync(source, cancellationToken: TestContext.Current.CancellationToken);
            await using var stream = await provider.FetchRuleAsync("point.xsl", TestContext.Current.CancellationToken);
            Assert.True(stream.CanRead);
        }
        finally
        {
            File.Delete(zipPath);
        }
    }

    // ── Synthetic catalogue ─────────────────────────────────────────────

    private const string MainRule = """
        <?xml version="1.0" encoding="UTF-8"?>
        <xsl:stylesheet version="1.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform">
          <xsl:include href="point.xsl"/>
          <xsl:include href="./templates/label.xsl"/>
          <xsl:output method="text"/>
          <xsl:template match="/"><xsl:call-template name="Point"/><xsl:text> </xsl:text><xsl:call-template name="Label"/></xsl:template>
        </xsl:stylesheet>
        """;

    // main.xsl names point.xsl (stored Point.xsl) and templates/label.xsl
    // (stored Templates/Label.xsl, not declared), as catalogues authored on a
    // case-insensitive file system do.
    private static void WriteCatalogue(string directory)
    {
        var rules = Directory.CreateDirectory(Path.Combine(directory, "Rules"));
        var templates = Directory.CreateDirectory(Path.Combine(rules.FullName, "Templates"));
        File.WriteAllText(Path.Combine(directory, "portrayal_catalogue.xml"), $"""
            <?xml version="1.0" encoding="utf-8"?>
            <pc:portrayalCatalog version="1.0.0" productId="{Product}" xmlns:pc="http://www.iho.int/S100PortrayalCatalog/5.2">
              <pixmaps/><colorProfiles/><symbols/><styleSheets/><lineStyles/><areaFills/><fonts/>
              <viewingGroups/><foundationMode/><viewingGroupLayers/><displayModes/><displayPlanes/>
              <context>
                <parameter id="SafetyContour"><type>Real</type><default>30.0</default></parameter>
              </context>
              <rules>
                <ruleFile id="main"><fileName>main.xsl</fileName><fileType>Rule</fileType><fileFormat>XSLT</fileFormat><ruleType>TopLevelTemplate</ruleType></ruleFile>
                <ruleFile id="point"><fileName>point.xsl</fileName><fileType>Rule</fileType><fileFormat>XSLT</fileFormat><ruleType>SubTemplate</ruleType></ruleFile>
              </rules>
            </pc:portrayalCatalog>
            """);
        File.WriteAllText(Path.Combine(rules.FullName, "main.xsl"), MainRule);
        File.WriteAllBytes(Path.Combine(rules.FullName, "Point.xsl"), Stylesheet("<xsl:template name=\"Point\">upstream-point</xsl:template>"));
        File.WriteAllBytes(Path.Combine(templates.FullName, "Label.xsl"), Stylesheet("<xsl:template name=\"Label\">upstream-label</xsl:template>"));
    }

    private static byte[] Stylesheet(string body) => Encoding.UTF8.GetBytes(
        $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><xsl:stylesheet version=\"1.0\" xmlns:xsl=\"http://www.w3.org/1999/XSL/Transform\">{body}</xsl:stylesheet>");

    private static string Sha256(string text) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private Task<PortrayalCatalogueProvider> OpenProviderAsync() =>
        PortrayalCatalogueProvider.OpenAsync(FileSystemAssetSource.Create(_directory), cancellationToken: TestContext.Current.CancellationToken);

    private async Task<VectorPortrayalCatalogue> OpenAsync() => new(await OpenProviderAsync(), Product);

    private static async Task<string> RunAsync(VectorPortrayalCatalogue catalogue)
    {
        var transform = await catalogue.GetCompiledRuleAsync("main", TestContext.Current.CancellationToken);
        using var input = XmlReader.Create(new StringReader("<Dataset/>"));
        using var output = new StringWriter();
        transform.Transform(input, null, output);
        return output.ToString().Trim();
    }

    private static ValueTask<PortrayalWorkaroundSet> MatchAsync(VectorPortrayalCatalogue catalogue, params PortrayalWorkaround[] workarounds) =>
        PortrayalWorkaroundSet.MatchAsync(workarounds, PortrayalWorkaroundContext.For(catalogue), TestContext.Current.CancellationToken);

    private static PortrayalWorkaround Workaround(string id, CatalogueMatch scope, PortrayalHook hook) =>
        new(id, "A test defect.", null, scope, ["test"], hook);

    // A hook for either engine whose defect is, or isn't, present.
    private static PortrayalHook Defect(bool present) =>
        new DataViewDecoratorHook((view, _) => view, (_, _) => ValueTask.FromResult(present));

    private sealed class IdentityTransform : IDrawingInstructionTransform
    {
        public IReadOnlyList<DrawingInstruction> Transform(IReadOnlyList<DrawingInstruction> instructions) => instructions;
    }

    private sealed class NamedView(IPortrayalDataView inner, string name) : EmptyView
    {
        public IPortrayalDataView Inner { get; } = inner;

        public string Name { get; } = name;
    }

    private class EmptyView : IPortrayalDataView
    {
        public ReadOnlySpan<int> FeatureHandles => [];

        public ReadOnlySpan<int> InformationHandles => [];

        public bool IsFeature(int handle) => false;

        public string GetCode(int handle) => throw new ArgumentOutOfRangeException(nameof(handle));

        public string GetExternalId(int handle) => throw new ArgumentOutOfRangeException(nameof(handle));

        public bool TryGetHandle(string externalId, out int handle)
        {
            handle = -1;
            return false;
        }

        public IReadOnlyList<string> GetSimpleAttribute(int handle, string? attributePath, string attributeCode) => [];

        public int GetComplexAttributeCount(int handle, string? attributePath, string attributeCode) => 0;

        public void VisitAttributes(int handle, IPortrayalAttributeVisitor visitor) { }

        public IReadOnlyList<PortrayalAssociation> GetAssociations(int handle) => [];

        public IReadOnlyList<SpatialAssociation> GetSpatialAssociations(int featureHandle) => [];

        public IReadOnlyList<SpatialMask> GetMasks(int featureHandle) => [];

        public SpatialRecord? GetSpatial(SpatialId id) => null;

        public ReadOnlySpan<int> GetFeaturesUsingSpatial(SpatialId id) => [];
    }
}
