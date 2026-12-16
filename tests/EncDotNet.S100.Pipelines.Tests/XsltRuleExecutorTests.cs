using System.Xml;
using System.Xml.XPath;
using System.Xml.Xsl;
using EncDotNet.S100.Core;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Pipelines.Vector.Lua;
using EncDotNet.S100.Pipelines.Vector.Xslt;

namespace EncDotNet.S100.Pipelines.Tests;

public class XsltRuleExecutorTests
{
    [Fact]
    public async Task Execute_XsltPointRule_ReturnsTypedInstruction()
    {
        var source = new FakeFeatureXmlSource(
            ["Buoy"],
            """
            <Dataset>
              <Feature id="1" type="Buoy"><Position lat="47.6" lon="-122.3"/></Feature>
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
                </displayList>
              </xsl:template>
            </xsl:stylesheet>
            """);

        var catalogue = new FakeVectorPortrayalCatalogue(
            [new PortrayalRule { Name = "BuoyRule", FileName = "BuoyRule.xsl", Type = PortrayalRuleType.Xslt, IsTopLevel = true }],
            xsltRules: new() { ["BuoyRule"] = xslt });

        var executor = new XsltRuleExecutor(source, catalogue, catalogue.Rules[0]);

        // The mariner argument is ignored by the XSLT engine; pass an explicit
        // non-default value to confirm it has no effect.
        var instructions = await executor.ExecuteAsync(new MarinerSettings { FourShades = true }, TestContext.Current.CancellationToken);

        var inst = Assert.IsType<PointInstruction>(Assert.Single(instructions));
        Assert.Equal("1", inst.FeatureReference);
    }

    [Fact]
    public async Task Execute_RunsTheEntryRuleAndCountsFeatureTypes()
    {
        var source = new FakeFeatureXmlSource(
            ["Buoy", "Light"],
            "<Dataset><Feature id='1' type='Buoy'/></Dataset>");

        var xslt = CompileXslt("""
            <xsl:stylesheet version="1.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform">
              <xsl:template match="/"><displayList/></xsl:template>
            </xsl:stylesheet>
            """);

        var main = new PortrayalRule { Name = "main", FileName = "main.xsl", Type = PortrayalRuleType.Xslt, IsTopLevel = true };
        var catalogue = new FakeVectorPortrayalCatalogue(
            [
                main,
                // A sub-template the entry rule includes; never run on its own.
                new PortrayalRule { Name = "Fog", FileName = "Fog.xsl", Type = PortrayalRuleType.Xslt },
            ],
            xsltRules: new() { ["main"] = xslt });

        var executor = new XsltRuleExecutor(source, catalogue, main);
        await executor.ExecuteAsync(MarinerSettings.Default, TestContext.Current.CancellationToken);

        Assert.Equal(2, executor.LastFeatureTypeCount);
    }

    [Fact]
    public void Execute_PreCancelledToken_Throws()
    {
        var source = new FakeFeatureXmlSource(["Buoy"], "<Dataset/>");
        var main = new PortrayalRule { Name = "main", FileName = "main.xsl", Type = PortrayalRuleType.Xslt, IsTopLevel = true };
        var catalogue = new FakeVectorPortrayalCatalogue([main]);
        var executor = new XsltRuleExecutor(source, catalogue, main);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(
            () => executor.ExecuteAsync(MarinerSettings.Default, cts.Token).GetAwaiter().GetResult());
    }

    [Fact]
    public void Constructor_LuaEntryRule_Throws()
    {
        // The engine is chosen from the catalogue (S-100 Part 9a §9a-10): the
        // XSLT executor never runs a Lua rule.
        var lua = new PortrayalRule { Name = "main", FileName = "main.lua", Type = PortrayalRuleType.Lua, IsTopLevel = true };
        var catalogue = new FakeVectorPortrayalCatalogue([lua]);

        Assert.Throws<ArgumentException>(
            () => new XsltRuleExecutor(new FakeFeatureXmlSource(["Buoy"], "<Dataset/>"), catalogue, lua));
    }

    private static XslCompiledTransform CompileXslt(string xslt)
    {
        var transform = new XslCompiledTransform();
        using var reader = XmlReader.Create(new StringReader(xslt));
        transform.Load(reader);
        return transform;
    }

    private sealed class FakeFeatureXmlSource(IReadOnlyList<string> featureTypes, string featureXml) : IFeatureXmlSource
    {
        public IReadOnlyList<string> FeatureTypesPresent { get; } = featureTypes;

        public XPathNavigator GetFeatureXml(CancellationToken cancellationToken = default) =>
            new XPathDocument(new StringReader(featureXml)).CreateNavigator();
    }

    private sealed class FakeVectorPortrayalCatalogue(
        IReadOnlyList<PortrayalRule> rules,
        Dictionary<string, XslCompiledTransform>? xsltRules = null) : IVectorPortrayalCatalogue
    {
        private readonly Dictionary<string, XslCompiledTransform> _xsltRules = xsltRules ?? new();

        public SpecRef Spec => new("S-101", default);
        public string Edition => "1.2.0";
        public ColorPalette ActivePalette => ColorPalette.Default;
        public ValueTask SwitchPaletteAsync(PaletteType type, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public IReadOnlyList<PortrayalRule> Rules { get; } = rules;
        public ViewingGroupController ViewingGroups { get; } = new();
        public DisplayModeController DisplayModes { get; } = new();
        public DisplayPlaneController DisplayPlanes { get; } = new();

        public ValueTask<XslCompiledTransform> GetCompiledRuleAsync(string ruleName, CancellationToken cancellationToken = default) =>
            new(_xsltRules.TryGetValue(ruleName, out var t) ? t : throw new KeyNotFoundException(ruleName));

        public ValueTask<IReadOnlyList<string>> GetLuaSourceNamesAsync(CancellationToken cancellationToken = default) =>
            new(Array.Empty<string>());
        public ValueTask<string?> GetLuaSourceAsync(string fileName, CancellationToken cancellationToken = default) =>
            new((string?)null);
        public IReadOnlyList<LuaContextParameter> ContextParameters => [];

        public IReadOnlyCollection<string> SymbolNames => [];

        public ValueTask<SvgSymbol> GetSymbolAsync(string symbolName, CancellationToken cancellationToken = default) =>
            new(new SvgSymbol { Name = symbolName, SvgContent = $"<svg id=\"{symbolName}\"/>" });

        public ValueTask<LineStyle> GetLineStyleAsync(string name, CancellationToken cancellationToken = default) =>
            new(new LineStyle { Name = name, Width = 1.0f, Color = "#000000" });

        public ValueTask<AreaFill> GetAreaFillAsync(string name, CancellationToken cancellationToken = default) =>
            new(new AreaFill { Name = name, Color = "#C8C8C8" });
    }
}
