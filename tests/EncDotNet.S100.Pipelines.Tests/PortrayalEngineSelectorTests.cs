using EncDotNet.S100.Pipelines.Vector;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// Engine and entry-rule selection from a catalogue's rule files (S-100 Part 9
/// §9-13.3.29, §9-13.3.31; Part 9a §9a-10, §9a-13).
/// </summary>
public sealed class PortrayalEngineSelectorTests
{
    private static PortrayalRule Rule(string id, string fileName, PortrayalRuleType type, bool topLevel = true) =>
        new() { Name = id, FileName = fileName, Type = type, IsTopLevel = topLevel };

    [Theory]
    [InlineData("XSLT", PortrayalRuleType.Xslt)]
    [InlineData("xslt", PortrayalRuleType.Xslt)]
    [InlineData(" Xslt ", PortrayalRuleType.Xslt)]
    [InlineData("LUA", PortrayalRuleType.Lua)]
    [InlineData("lua", PortrayalRuleType.Lua)]
    [InlineData("Lua", PortrayalRuleType.Lua)]
    public void TryParseFileFormat_IsCaseInsensitive(string value, PortrayalRuleType expected)
    {
        Assert.True(PortrayalEngineSelector.TryParseFileFormat(value, out var type));
        Assert.Equal(expected, type);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("XML")]
    public void TryParseFileFormat_RejectsOtherFormats(string? value)
    {
        Assert.False(PortrayalEngineSelector.TryParseFileFormat(value, out _));
    }

    [Fact]
    public void Select_AllLua_PicksLuaAndMain()
    {
        var selection = PortrayalEngineSelector.Select(
        [
            Rule("S100Scripting", "S100Scripting.lua", PortrayalRuleType.Lua, topLevel: false),
            Rule("main", "main.lua", PortrayalRuleType.Lua),
        ]);

        Assert.Equal(PortrayalRuleType.Lua, selection.Engine);
        Assert.Equal("main.lua", selection.EntryRule.FileName);
    }

    [Fact]
    public void Select_MixedFormats_Throws()
    {
        var ex = Assert.Throws<PortrayalCatalogueLoadException>(() => PortrayalEngineSelector.Select(
        [
            Rule("main", "main.lua", PortrayalRuleType.Lua),
            Rule("extra", "extra.xsl", PortrayalRuleType.Xslt, topLevel: false),
        ]));

        Assert.Contains("§9a-10", ex.Message, StringComparison.Ordinal);
        Assert.Contains("extra.xsl", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Select_NoRules_Throws()
    {
        Assert.Throws<PortrayalCatalogueLoadException>(() => PortrayalEngineSelector.Select([]));
    }

    [Fact]
    public void Select_DefaultEntryRule_WinsOverMain()
    {
        var selection = PortrayalEngineSelector.Select(
        [
            Rule("main", "main.xsl", PortrayalRuleType.Xslt),
            Rule("26", "main_PaperChart.xsl", PortrayalRuleType.Xslt),
        ],
        "main_PaperChart");

        Assert.Equal("main_PaperChart.xsl", selection.EntryRule.FileName);
    }

    [Theory]
    [InlineData("26")]
    [InlineData("MAIN_PAPERCHART")]
    [InlineData("main_PaperChart.xsl")]
    public void Select_DefaultEntryRule_MatchesIdFileNameOrStem(string defaultEntryRule)
    {
        var selection = PortrayalEngineSelector.Select(
        [
            Rule("26", "main_PaperChart.xsl", PortrayalRuleType.Xslt),
            Rule("27", "main_Other.xsl", PortrayalRuleType.Xslt),
        ],
        defaultEntryRule);

        Assert.Equal("26", selection.EntryRule.Name);
    }

    [Fact]
    public void Select_DefaultEntryRuleTheCatalogueLacks_FallsBack()
    {
        var selection = PortrayalEngineSelector.Select(
            [Rule("main", "main.xsl", PortrayalRuleType.Xslt)],
            "main_PaperChart");

        Assert.Equal("main", selection.EntryRule.Name);
    }

    [Fact]
    public void Select_DefaultEntryRuleMustBeTopLevel()
    {
        var selection = PortrayalEngineSelector.Select(
        [
            Rule("main", "main.xsl", PortrayalRuleType.Xslt),
            Rule("sub", "sub.xsl", PortrayalRuleType.Xslt, topLevel: false),
        ],
        "sub");

        Assert.Equal("main", selection.EntryRule.Name);
    }

    [Fact]
    public void Select_MainRule_AmongManyTopLevelRules()
    {
        var selection = PortrayalEngineSelector.Select(
        [
            Rule("seaice", "seaice.xsl", PortrayalRuleType.Xslt),
            Rule("MAINRULE", "mainRule.xsl", PortrayalRuleType.Xslt),
            Rule("icebrg", "icebrg.xsl", PortrayalRuleType.Xslt),
        ]);

        Assert.Equal("MAINRULE", selection.EntryRule.Name);
    }

    [Fact]
    public void Select_OnlyTopLevelRule_IsTheEntry()
    {
        var selection = PortrayalEngineSelector.Select(
        [
            Rule("5", "main_Simplified.xsl", PortrayalRuleType.Xslt),
            Rule("6", "RouteWaypoint.xsl", PortrayalRuleType.Xslt, topLevel: false),
        ]);

        Assert.Equal("5", selection.EntryRule.Name);
    }

    [Fact]
    public void Select_SeveralTopLevelRulesAndNoMain_ThrowsListingCandidates()
    {
        var ex = Assert.Throws<PortrayalCatalogueLoadException>(() => PortrayalEngineSelector.Select(
        [
            Rule("a", "a.xsl", PortrayalRuleType.Xslt),
            Rule("b", "b.xsl", PortrayalRuleType.Xslt),
        ]));

        Assert.Contains("'a' (a.xsl)", ex.Message, StringComparison.Ordinal);
        Assert.Contains("'b' (b.xsl)", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Select_NoTopLevelRule_Throws()
    {
        var ex = Assert.Throws<PortrayalCatalogueLoadException>(() => PortrayalEngineSelector.Select(
            [Rule("sub", "sub.xsl", PortrayalRuleType.Xslt, topLevel: false)]));

        Assert.Contains("TopLevelTemplate", ex.Message, StringComparison.Ordinal);
    }
}
