namespace EncDotNet.S100.Pipelines.Vector;

/// <summary>
/// The rule language of a portrayal rule file: the engine that runs it.
/// </summary>
/// <remarks>
/// S-100 Part 9 §9-13.3.31 lists the <c>fileFormat</c> values <c>xslt</c> and
/// <c>lua</c>; catalogues in the wild write them upper-case (<c>XSLT</c>,
/// <c>LUA</c>), so <see cref="PortrayalEngineSelector.TryParseFileFormat"/>
/// compares them case-insensitively.
/// </remarks>
public enum PortrayalRuleType
{
    /// <summary>An XSLT rule applied to the dataset's FeatureXML (S-100 Part 9 §9-10).</summary>
    Xslt,

    /// <summary>A Lua rule run by the scripting engine (S-100 Part 9a §9a-10).</summary>
    Lua,
}

/// <summary>
/// One rule file of a portrayal catalogue, as the engine selection sees it: its
/// id, file, rule language and whether the catalogue marks it as a top-level
/// template.
/// </summary>
/// <remarks>
/// A catalogue may mark several files as top-level templates. S-100 Part 9
/// §9-13.3.29 makes them alternatives "which can be selected in an application
/// to allow different portrayal of the data", not passes, so
/// <see cref="PortrayalEngineSelector"/> picks exactly one of them as the entry
/// rule.
/// </remarks>
public sealed class PortrayalRule
{
    /// <summary>The rule file's identifier, from <c>ruleFile/@id</c> (S-100 Part 9 §9-13.3.29).</summary>
    public required string Name { get; init; }

    /// <summary>
    /// The rule file's name relative to the catalogue's <c>Rules/</c> folder,
    /// from <c>fileName</c> (e.g. <c>main.xsl</c> or <c>main.lua</c>).
    /// </summary>
    public required string FileName { get; init; }

    /// <summary>The rule language, from <c>fileFormat</c> (S-100 Part 9 §9-13.3.31).</summary>
    public required PortrayalRuleType Type { get; init; }

    /// <summary>
    /// Whether the catalogue marks the file <c>TopLevelTemplate</c> rather than
    /// <c>SubTemplate</c> (S-100 Part 9 §9-13.3.33), which makes it a
    /// candidate entry rule.
    /// </summary>
    public bool IsTopLevel { get; init; }
}
