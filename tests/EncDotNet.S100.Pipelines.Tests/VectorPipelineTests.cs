using System.Xml;
using System.Xml.XPath;
using System.Xml.Xsl;
using EncDotNet.S100.Core;
using EncDotNet.S100.Pipelines.Vector;

namespace EncDotNet.S100.Pipelines.Tests;

public class VectorPipelineTests
{
    [Fact]
    public async Task ProcessAsync_XsltPointRule_ProducesPointInstruction()
    {
        var source = new FakeFeatureXmlSource(
            featureTypes: ["Buoy"],
            featureXml: """
                <Dataset>
                  <Feature id="1" type="Buoy">
                    <Position lat="47.6" lon="-122.3"/>
                  </Feature>
                </Dataset>
                """);

        // XSLT rule that emits a pointInstruction for each Buoy feature
        var xslt = CompileXslt("""
            <xsl:stylesheet version="1.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform">
              <xsl:template match="/">
                <displayList>
                  <xsl:for-each select="//Feature[@type='Buoy']">
                    <pointInstruction>
                      <featureReference><xsl:value-of select="@id"/></featureReference>
                      <drawingPriority>8</drawingPriority>
                      <viewingGroup>21010</viewingGroup>
                      <displayPlane>OverRadar</displayPlane>
                      <symbol reference="BOYLAT01"><rotation>0</rotation></symbol>
                    </pointInstruction>
                  </xsl:for-each>
                </displayList>
              </xsl:template>
            </xsl:stylesheet>
            """);

        var catalogue = new FakeVectorPortrayalCatalogue(
        [
            new PortrayalRule
            {
                Name = "BuoyRule",
                FileName = "BuoyRule.xsl",
                Type = PortrayalRuleType.Xslt,
                IsTopLevel = true,
            },
        ],
        xsltRules: new() { ["BuoyRule"] = xslt });

        var layer = await XsltTestPipeline.ProcessAsync(source, catalogue, TestContext.Current.CancellationToken);

        Assert.Single(layer.Instructions);
        var inst = Assert.IsType<PointInstruction>(layer.Instructions[0]);
        Assert.Equal("1", inst.FeatureReference);
        Assert.Equal(DisplayPlane.OverRadar, inst.Plane);
        Assert.Equal("BOYLAT01", inst.SymbolReference);
    }

    [Fact]
    public async Task ProcessAsync_XsltLineRule_ProducesLineInstruction()
    {
        var source = new FakeFeatureXmlSource(
            featureTypes: ["DepthContour"],
            featureXml: """
                <Dataset>
                  <Feature id="2" type="DepthContour"/>
                </Dataset>
                """);

        var xslt = CompileXslt("""
            <xsl:stylesheet version="1.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform">
              <xsl:template match="/">
                <displayList>
                  <lineInstruction>
                    <featureReference>2</featureReference>
                    <drawingPriority>4</drawingPriority>
                    <viewingGroup>23010</viewingGroup>
                    <displayPlane>UnderRadar</displayPlane>
                    <lineStyleReference reference="DEPCNT02"/>
                  </lineInstruction>
                </displayList>
              </xsl:template>
            </xsl:stylesheet>
            """);

        var catalogue = new FakeVectorPortrayalCatalogue(
        [
            new PortrayalRule
            {
                Name = "ContourRule",
                FileName = "ContourRule.xsl",
                Type = PortrayalRuleType.Xslt,
                IsTopLevel = true,
            },
        ],
        xsltRules: new() { ["ContourRule"] = xslt });

        var layer = await XsltTestPipeline.ProcessAsync(source, catalogue, TestContext.Current.CancellationToken);

        Assert.Single(layer.Instructions);
        var inst = Assert.IsType<LineInstruction>(layer.Instructions[0]);
        Assert.Equal("2", inst.FeatureReference);
        Assert.Equal(DisplayPlane.UnderRadar, inst.Plane);
        Assert.Equal("DEPCNT02", inst.LineStyleReference);
    }

    [Fact]
    public async Task ProcessAsync_XsltAreaRule_ProducesAreaInstruction()
    {
        var source = new FakeFeatureXmlSource(
            featureTypes: ["LandArea"],
            featureXml: "<Dataset><Feature id='3' type='LandArea'/></Dataset>");

        var xslt = CompileXslt("""
            <xsl:stylesheet version="1.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform">
              <xsl:template match="/">
                <displayList>
                  <areaInstruction>
                    <featureReference>3</featureReference>
                    <drawingPriority>2</drawingPriority>
                    <viewingGroup>12410</viewingGroup>
                    <displayPlane>UnderRadar</displayPlane>
                    <areaFillReference reference="LANDF"/>
                  </areaInstruction>
                </displayList>
              </xsl:template>
            </xsl:stylesheet>
            """);

        var catalogue = new FakeVectorPortrayalCatalogue(
        [
            new PortrayalRule
            {
                Name = "LandRule",
                FileName = "LandRule.xsl",
                Type = PortrayalRuleType.Xslt,
                IsTopLevel = true,
            },
        ],
        xsltRules: new() { ["LandRule"] = xslt });

        var layer = await XsltTestPipeline.ProcessAsync(source, catalogue, TestContext.Current.CancellationToken);

        Assert.Single(layer.Instructions);
        var inst = Assert.IsType<AreaInstruction>(layer.Instructions[0]);
        Assert.Equal("3", inst.FeatureReference);
        Assert.Equal("LANDF", inst.AreaFillReference);
    }

    [Fact]
    public async Task ProcessAsync_TextInstruction_Assembled()
    {
        var source = new FakeFeatureXmlSource(
            featureTypes: ["Sounding"],
            featureXml: "<Dataset><Feature id='4' type='Sounding'/></Dataset>");

        var xslt = CompileXslt("""
            <xsl:stylesheet version="1.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform">
              <xsl:template match="/">
                <displayList>
                  <textInstruction>
                    <featureReference>4</featureReference>
                    <drawingPriority>9</drawingPriority>
                    <viewingGroup>33010</viewingGroup>
                    <displayPlane>OverRadar</displayPlane>
                    <text>12.5</text>
                    <font><size>12</size></font>
                  </textInstruction>
                </displayList>
              </xsl:template>
            </xsl:stylesheet>
            """);

        var catalogue = new FakeVectorPortrayalCatalogue(
        [
            new PortrayalRule
            {
                Name = "SoundingRule",
                FileName = "SoundingRule.xsl",
                Type = PortrayalRuleType.Xslt,
                IsTopLevel = true,
            },
        ],
        xsltRules: new() { ["SoundingRule"] = xslt });

        var layer = await XsltTestPipeline.ProcessAsync(source, catalogue, TestContext.Current.CancellationToken);

        Assert.Single(layer.Instructions);
        var inst = Assert.IsType<TextInstruction>(layer.Instructions[0]);
        Assert.Equal("4", inst.FeatureReference);
        Assert.Equal("12.5", inst.Text);
        Assert.Equal(12.0, inst.FontSize);
    }

    [Fact]
    public async Task ProcessAsync_HiddenViewingGroup_Filtered()
    {
        var source = new FakeFeatureXmlSource(
            featureTypes: ["Buoy"],
            featureXml: "<Dataset><Feature id='1' type='Buoy'/></Dataset>");

        var xslt = CompileXslt("""
            <xsl:stylesheet version="1.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform">
              <xsl:template match="/">
                <DrawingInstructions>
                  <PointInstruction id="1" priority="8" viewingGroup="21010" plane="OverRadar">
                    <Position lat="47.6" lon="-122.3"/><Symbol ref="BOYLAT01"/>
                  </PointInstruction>
                </DrawingInstructions>
              </xsl:template>
            </xsl:stylesheet>
            """);

        var viewingGroups = new ViewingGroupController();
        viewingGroups.SetVisible(21010, false);

        var catalogue = new FakeVectorPortrayalCatalogue(
        [
            new PortrayalRule { Name = "BuoyRule", FileName = "BuoyRule.xsl", Type = PortrayalRuleType.Xslt, IsTopLevel = true },
        ],
        xsltRules: new() { ["BuoyRule"] = xslt },
        viewingGroups: viewingGroups);

        var layer = await XsltTestPipeline.ProcessAsync(source, catalogue, TestContext.Current.CancellationToken);

        Assert.Empty(layer.Instructions);
    }

    [Fact]
    public async Task ExecuteRulesAsync_ThenApplyDisplayFilters_MatchesProcessAsync_AsDisplayStateChanges()
    {
        // A host keeps the unfiltered rule output and re-filters it when only
        // the ECDIS display state changes; that must equal a full re-run.
        var source = new FakeFeatureXmlSource(
            featureTypes: ["Buoy"],
            featureXml: "<Dataset><Feature id='1' type='Buoy'/></Dataset>");

        var xslt = CompileXslt("""
            <xsl:stylesheet version="1.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform">
              <xsl:template match="/">
                <displayList>
                  <pointInstruction>
                    <featureReference>1</featureReference>
                    <viewingGroup>21010</viewingGroup>
                    <displayPlane>OverRadar</displayPlane>
                    <drawingPriority>24</drawingPriority>
                    <symbol reference="BOYLAT01"/>
                  </pointInstruction>
                  <pointInstruction>
                    <featureReference>1</featureReference>
                    <viewingGroup>21010</viewingGroup>
                    <viewingGroup>90020</viewingGroup>
                    <displayPlane>UnderRadar</displayPlane>
                    <drawingPriority>8</drawingPriority>
                    <symbol reference="INFORM01"/>
                  </pointInstruction>
                  <lineInstruction>
                    <featureReference>1</featureReference>
                    <viewingGroup>23010</viewingGroup>
                    <displayPlane>UnderRadar</displayPlane>
                    <drawingPriority>8</drawingPriority>
                    <lineStyleReference reference="DEPCNT02"/>
                  </lineInstruction>
                </displayList>
              </xsl:template>
            </xsl:stylesheet>
            """);

        var viewingGroups = new ViewingGroupController();
        var catalogue = new FakeVectorPortrayalCatalogue(
        [
            new PortrayalRule { Name = "BuoyRule", FileName = "BuoyRule.xsl", Type = PortrayalRuleType.Xslt, IsTopLevel = true },
        ],
        xsltRules: new() { ["BuoyRule"] = xslt },
        viewingGroups: viewingGroups);

        var pipeline = XsltTestPipeline.Create(source, catalogue);
        var ct = TestContext.Current.CancellationToken;
        var unfiltered = await pipeline.ExecuteRulesAsync(cancellationToken: ct);
        Assert.Equal(3, unfiltered.Count);

        async Task AssertSameAsProcess()
        {
            var expected = (await pipeline.ProcessAsync(catalogue, cancellationToken: ct)).Instructions;
            var actual = VectorPipeline.ApplyDisplayFilters(unfiltered, catalogue);
            Assert.Equal(
                expected.Select(Describe).ToArray(),
                actual.Select(Describe).ToArray());
        }

        await AssertSameAsProcess();
        viewingGroups.SetVisible(90020, false);
        await AssertSameAsProcess();
        catalogue.DisplayPlanes.SetVisible(DisplayPlane.UnderRadar, false);
        await AssertSameAsProcess();
        viewingGroups.SetVisible(90020, true);
        catalogue.DisplayPlanes.SetVisible(DisplayPlane.UnderRadar, true);
        viewingGroups.SetVisible(21010, false);
        await AssertSameAsProcess();

        static string Describe(DrawingInstruction i) =>
            $"{i.GetType().Name}:{i.Plane}:{i.DrawingPriority}:{i.ViewingGroup}";
    }

    [Fact]
    public void RuleOutputDependsOnDisplayMode_OnlyForXsltRules()
    {
        var lua = new FakeVectorPortrayalCatalogue(
        [
            new PortrayalRule { Name = "main", FileName = "main.lua", Type = PortrayalRuleType.Lua, IsTopLevel = true },
        ]);
        var xslt = new FakeVectorPortrayalCatalogue(
        [
            new PortrayalRule { Name = "BuoyRule", FileName = "BuoyRule.xsl", Type = PortrayalRuleType.Xslt, IsTopLevel = true },
        ]);

        Assert.False(VectorPipeline.RuleOutputDependsOnDisplayMode(lua));
        Assert.True(VectorPipeline.RuleOutputDependsOnDisplayMode(xslt));
    }

    [Theory]
    [InlineData(90020, new[] { "BOYLAT01" })]
    [InlineData(21010, new string[0])]
    public async Task ProcessAsync_MultipleViewingGroups_HiddenWhenAnyGroupHidden(
        int hiddenGroup, string[] expectedSymbols)
    {
        // S-100 Part 9 §9-11.1.3: an instruction with several viewing groups
        // is disabled when any of them is disabled. The Part 9 XML
        // viewingGroup element is 1..*.
        var source = new FakeFeatureXmlSource(
            featureTypes: ["Buoy"],
            featureXml: "<Dataset><Feature id='1' type='Buoy'/></Dataset>");

        var xslt = CompileXslt("""
            <xsl:stylesheet version="1.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform">
              <xsl:template match="/">
                <displayList>
                  <pointInstruction>
                    <featureReference>1</featureReference>
                    <viewingGroup>21010</viewingGroup>
                    <drawingPriority>8</drawingPriority>
                    <symbol reference="BOYLAT01"/>
                  </pointInstruction>
                  <pointInstruction>
                    <featureReference>1</featureReference>
                    <viewingGroup>21010</viewingGroup>
                    <viewingGroup>90020</viewingGroup>
                    <drawingPriority>24</drawingPriority>
                    <symbol reference="INFORM01"/>
                  </pointInstruction>
                </displayList>
              </xsl:template>
            </xsl:stylesheet>
            """);

        var viewingGroups = new ViewingGroupController();
        viewingGroups.SetVisible(hiddenGroup, false);

        var catalogue = new FakeVectorPortrayalCatalogue(
        [
            new PortrayalRule { Name = "BuoyRule", FileName = "BuoyRule.xsl", Type = PortrayalRuleType.Xslt, IsTopLevel = true },
        ],
        xsltRules: new() { ["BuoyRule"] = xslt },
        viewingGroups: viewingGroups);

        var layer = await XsltTestPipeline.ProcessAsync(source, catalogue, TestContext.Current.CancellationToken);

        Assert.Equal(
            expectedSymbols,
            layer.Instructions.OfType<PointInstruction>().Select(p => p.SymbolReference).ToArray());
    }

    [Fact]
    public async Task ProcessAsync_MixedTypes_SortedByPlane_Priority_TypeOrder()
    {
        var source = new FakeFeatureXmlSource(
            featureTypes: ["Buoy", "DepthArea", "DepthContour", "Sounding"],
            featureXml: "<Dataset/>");

        // Emit all four types in a single XSLT (different priorities/planes)
        var xslt = CompileXslt("""
            <xsl:stylesheet version="1.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform">
              <xsl:template match="/">
                <displayList>
                  <pointInstruction>
                    <featureReference>buoy</featureReference>
                    <drawingPriority>5</drawingPriority>
                    <viewingGroup>21010</viewingGroup>
                    <displayPlane>OverRadar</displayPlane>
                    <symbol reference="BOYLAT01"/>
                  </pointInstruction>
                  <areaInstruction>
                    <featureReference>area</featureReference>
                    <drawingPriority>5</drawingPriority>
                    <viewingGroup>13010</viewingGroup>
                    <displayPlane>OverRadar</displayPlane>
                    <areaFillReference reference="DEPARE"/>
                  </areaInstruction>
                  <lineInstruction>
                    <featureReference>contour</featureReference>
                    <drawingPriority>5</drawingPriority>
                    <viewingGroup>23010</viewingGroup>
                    <displayPlane>OverRadar</displayPlane>
                    <lineStyleReference reference="DEPCNT02"/>
                  </lineInstruction>
                  <textInstruction>
                    <featureReference>sounding</featureReference>
                    <drawingPriority>5</drawingPriority>
                    <viewingGroup>33010</viewingGroup>
                    <displayPlane>OverRadar</displayPlane>
                    <text>12.5</text>
                  </textInstruction>
                  <pointInstruction>
                    <featureReference>under_point</featureReference>
                    <drawingPriority>3</drawingPriority>
                    <viewingGroup>21010</viewingGroup>
                    <displayPlane>UnderRadar</displayPlane>
                    <symbol reference="BOYLAT01"/>
                  </pointInstruction>
                </displayList>
              </xsl:template>
            </xsl:stylesheet>
            """);

        var catalogue = new FakeVectorPortrayalCatalogue(
        [
            new PortrayalRule { Name = "All", FileName = "All.xsl", Type = PortrayalRuleType.Xslt, IsTopLevel = true },
        ],
        xsltRules: new() { ["All"] = xslt });

        var layer = await XsltTestPipeline.ProcessAsync(source, catalogue, TestContext.Current.CancellationToken);

        Assert.Equal(5, layer.Instructions.Count);

        // First: UnderRadar, priority 3
        Assert.Equal(DisplayPlane.UnderRadar, layer.Instructions[0].Plane);
        Assert.IsType<PointInstruction>(layer.Instructions[0]);

        // Then OverRadar priority 5, sorted: area(0) < line(1) < point(2) < text(3)
        Assert.IsType<AreaInstruction>(layer.Instructions[1]);
        Assert.IsType<LineInstruction>(layer.Instructions[2]);
        Assert.IsType<PointInstruction>(layer.Instructions[3]);
        Assert.IsType<TextInstruction>(layer.Instructions[4]);
    }

    [Fact]
    public async Task ProcessAsync_HiddenDisplayPlane_FiltersInstructions()
    {
        // Two features: one on UnderRadar, one on OverRadar
        var source = new FakeFeatureXmlSource(
            featureTypes: ["Buoy", "DepthArea"],
            featureXml: """
                <Dataset>
                  <Feature id="1" type="Buoy">
                    <Position lat="47.6" lon="-122.3"/>
                  </Feature>
                  <Feature id="2" type="DepthArea">
                    <Polygon>
                      <Exterior>47.0 -123.0 47.1 -123.0 47.1 -122.9 47.0 -123.0</Exterior>
                    </Polygon>
                  </Feature>
                </Dataset>
                """);

        var xslt = CompileXslt("""
            <xsl:stylesheet version="1.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform">
              <xsl:template match="/">
                <displayList>
                  <xsl:for-each select="//Feature[@type='Buoy']">
                    <pointInstruction>
                      <featureReference><xsl:value-of select="@id"/></featureReference>
                      <drawingPriority>8</drawingPriority>
                      <viewingGroup>21010</viewingGroup>
                      <displayPlane>OverRadar</displayPlane>
                      <symbol reference="BOYLAT01"><rotation>0</rotation></symbol>
                    </pointInstruction>
                  </xsl:for-each>
                  <xsl:for-each select="//Feature[@type='DepthArea']">
                    <areaInstruction>
                      <featureReference><xsl:value-of select="@id"/></featureReference>
                      <drawingPriority>3</drawingPriority>
                      <viewingGroup>13010</viewingGroup>
                      <displayPlane>UnderRadar</displayPlane>
                      <areaFillReference reference="DEPARE01"/>
                    </areaInstruction>
                  </xsl:for-each>
                </displayList>
              </xsl:template>
            </xsl:stylesheet>
            """);

        var catalogue = new FakeVectorPortrayalCatalogue(
        [
            new PortrayalRule
            {
                Name = "MixedRule",
                FileName = "MixedRule.xsl",
                Type = PortrayalRuleType.Xslt,
                IsTopLevel = true,
            },
        ],
        xsltRules: new() { ["MixedRule"] = xslt });

        // Hide OverRadar — should filter out the Buoy point
        catalogue.DisplayPlanes.SetVisible(DisplayPlane.OverRadar, false);

        var layer = await XsltTestPipeline.ProcessAsync(source, catalogue, TestContext.Current.CancellationToken);

        // Only the UnderRadar area should remain
        Assert.Single(layer.Instructions);
        var inst = Assert.IsType<AreaInstruction>(layer.Instructions[0]);
        Assert.Equal("2", inst.FeatureReference);
        Assert.Equal(DisplayPlane.UnderRadar, inst.Plane);
    }

    [Fact]
    public async Task ProcessAsync_RunsOnlyTheEntryRule()
    {
        // S-100 Part 9 §9-13.3.29: the entry rule pulls in its sub-templates;
        // a SubTemplate rule file is never run on its own.
        var source = new FakeFeatureXmlSource(
            featureTypes: ["Buoy"],
            featureXml: "<Dataset><Feature id='1' type='Buoy'/></Dataset>");

        static XslCompiledTransform Emit(string featureReference) => CompileXslt($"""
            <xsl:stylesheet version="1.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform">
              <xsl:template match="/">
                <displayList>
                  <pointInstruction>
                    <featureReference>{featureReference}</featureReference>
                    <drawingPriority>8</drawingPriority>
                    <viewingGroup>21010</viewingGroup>
                    <displayPlane>OverRadar</displayPlane>
                    <symbol reference="BOYLAT01"/>
                  </pointInstruction>
                </displayList>
              </xsl:template>
            </xsl:stylesheet>
            """);

        var catalogue = new FakeVectorPortrayalCatalogue(
        [
            new PortrayalRule { Name = "Buoy", FileName = "Buoy.xsl", Type = PortrayalRuleType.Xslt },
            new PortrayalRule { Name = "main", FileName = "main.xsl", Type = PortrayalRuleType.Xslt, IsTopLevel = true },
        ],
        xsltRules: new() { ["Buoy"] = Emit("from-sub-template"), ["main"] = Emit("from-entry-rule") });

        var layer = await XsltTestPipeline.ProcessAsync(source, catalogue, TestContext.Current.CancellationToken);

        Assert.Equal("from-entry-rule", Assert.Single(layer.Instructions).FeatureReference);
    }

    #region Helpers


    private static XslCompiledTransform CompileXslt(string xslt)
    {
        var transform = new XslCompiledTransform();
        using var reader = XmlReader.Create(new StringReader(xslt));
        transform.Load(reader);
        return transform;
    }

    #endregion

    #region Cancellation

    [Fact]
    public async Task ProcessAsync_PreCancelledToken_ThrowsWithoutTouchingSource()
    {
        var source = new ThrowingFeatureXmlSource();
        var catalogue = new FakeVectorPortrayalCatalogue(
            [new PortrayalRule { Name = "main", FileName = "main.xsl", Type = PortrayalRuleType.Xslt, IsTopLevel = true }]);
        var pipeline = XsltTestPipeline.Create(source, catalogue);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => pipeline.ProcessAsync(catalogue, cancellationToken: cts.Token));

        Assert.False(source.WasQueried);
    }

    private sealed class ThrowingFeatureXmlSource : IFeatureXmlSource
    {
        public bool WasQueried { get; private set; }

        public IReadOnlyList<string> FeatureTypesPresent { get; } = [];

        public XPathNavigator GetFeatureXml(CancellationToken cancellationToken = default)
        {
            WasQueried = true;
            return new XPathDocument(new StringReader("<Dataset/>")).CreateNavigator();
        }
    }

    #endregion

    #region Fakes

    private sealed class FakeFeatureXmlSource : IFeatureXmlSource
    {
        private readonly string _featureXml;

        public FakeFeatureXmlSource(IReadOnlyList<string> featureTypes, string featureXml)
        {
            FeatureTypesPresent = featureTypes;
            _featureXml = featureXml;
        }

        public IReadOnlyList<string> FeatureTypesPresent { get; }

        public XPathNavigator GetFeatureXml(CancellationToken cancellationToken = default) =>
            new XPathDocument(new StringReader(_featureXml)).CreateNavigator();
    }

    private sealed class FakeVectorPortrayalCatalogue : IVectorPortrayalCatalogue
    {
        private readonly Dictionary<string, XslCompiledTransform> _xsltRules;

        public FakeVectorPortrayalCatalogue(
            IReadOnlyList<PortrayalRule> rules,
            Dictionary<string, XslCompiledTransform>? xsltRules = null,
            ViewingGroupController? viewingGroups = null)
        {
            Rules = rules;
            _xsltRules = xsltRules ?? new();
            ViewingGroups = viewingGroups ?? new ViewingGroupController();
        }

        public SpecRef Spec => new("S-101", default);
        public string Edition => "1.2.0";
        public ColorPalette ActivePalette => ColorPalette.Default;
        public ValueTask SwitchPaletteAsync(PaletteType type, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public IReadOnlyList<PortrayalRule> Rules { get; }
        public ViewingGroupController ViewingGroups { get; }

        public DisplayModeController DisplayModes { get; } = new();

        public DisplayPlaneController DisplayPlanes { get; } = new();

        public ValueTask<XslCompiledTransform> GetCompiledRuleAsync(string ruleName, CancellationToken cancellationToken = default) =>
            new(_xsltRules.TryGetValue(ruleName, out var t) ? t : throw new KeyNotFoundException(ruleName));

        public ValueTask<IReadOnlyList<string>> GetLuaSourceNamesAsync(CancellationToken cancellationToken = default) =>
            new(Array.Empty<string>());

        public ValueTask<string?> GetLuaSourceAsync(string fileName, CancellationToken cancellationToken = default) =>
            new((string?)null);

        public IReadOnlyList<EncDotNet.S100.Pipelines.Vector.Lua.LuaContextParameter> ContextParameters => [];

        public IReadOnlyCollection<string> SymbolNames => [];

        public ValueTask<SvgSymbol> GetSymbolAsync(string symbolName, CancellationToken cancellationToken = default) =>
            new(new SvgSymbol { Name = symbolName, SvgContent = $"<svg id=\"{symbolName}\"/>" });

        public ValueTask<LineStyle> GetLineStyleAsync(string name, CancellationToken cancellationToken = default) =>
            new(new LineStyle { Name = name, Width = 1.0f, Color = "#000000" });

        public ValueTask<AreaFill> GetAreaFillAsync(string name, CancellationToken cancellationToken = default) =>
            new(new AreaFill { Name = name, Color = "#C8C8C8" });
    }

    #endregion
}
