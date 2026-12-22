namespace EncDotNet.S100.Pipelines.Vector;

/// <summary>
/// The engine a vector portrayal catalogue runs on and the one rule file that
/// starts it, chosen by <see cref="PortrayalEngineSelector.Select"/>.
/// </summary>
/// <param name="Engine">
/// The rule language every rule file of the catalogue is written in: XSLT
/// (S-100 Part 9 §9-10) or Lua (Part 9a §9a-10).
/// </param>
/// <param name="EntryRule">
/// The top-level rule the engine starts from. For Lua it is the file that
/// defines <c>PortrayalMain</c> (Part 9a §9a-13), for XSLT the template
/// transformed against the dataset's FeatureXML.
/// </param>
public sealed record PortrayalEngineSelection(PortrayalRuleType Engine, PortrayalRule EntryRule);

/// <summary>
/// Chooses a vector portrayal catalogue's engine from the <c>fileFormat</c> of
/// its rule files, and the one entry rule that engine runs.
/// </summary>
/// <remarks>
/// <para>
/// <b>Engine.</b> A catalogue whose rule files are all <c>lua</c> runs on the
/// Lua engine, one whose rule files are all <c>xslt</c> on the XSLT engine.
/// A catalogue mixing the two is invalid: Part 9a replaces the XSLT rules
/// rather than adding to them ("The XSLT processing described in Part 9 clause
/// 9-10 is replaced with Lua", §9a-10; "The 'Rules' folder XSLT contents … are
/// replaced with Lua script files", §9a-13), and the two engines take different
/// input (one FeatureXML document against host callbacks).
/// </para>
/// <para>
/// <b>Entry rule.</b> Part 9 §9-13.3.29 lets a catalogue mark several rule
/// files top-level, as alternatives "which can be selected in an application to
/// allow different portrayal of the data". Catalogues also mark helper files
/// top-level (S-411 marks all 41 of its rule files). The selector runs exactly
/// one, the first of: the product's default entry rule, the top-level rule
/// whose id is <c>main</c> or <c>mainRule</c>, and the only top-level rule.
/// </para>
/// </remarks>
public static class PortrayalEngineSelector
{
    /// <summary>
    /// The ids a catalogue gives its conventional entry rule, compared
    /// case-insensitively: <c>main</c> (every Lua catalogue, Part 9a §9a-13,
    /// and most XSLT catalogues) and <c>mainRule</c> (S-411).
    /// </summary>
    public static IReadOnlyList<string> ConventionalEntryRuleIds { get; } = ["main", "mainRule"];

    /// <summary>
    /// Reads a rule file's <c>fileFormat</c> (S-100 Part 9 §9-13.3.31) as a
    /// rule language, case-insensitively: <c>xslt</c> or <c>lua</c>.
    /// </summary>
    /// <param name="fileFormat">The <c>fileFormat</c> value, e.g. <c>XSLT</c> or <c>lua</c>.</param>
    /// <param name="type">The rule language, when recognised.</param>
    /// <returns><see langword="true"/> when the value names a rule language.</returns>
    public static bool TryParseFileFormat(string? fileFormat, out PortrayalRuleType type)
    {
        var value = fileFormat?.Trim();
        if (string.Equals(value, "xslt", StringComparison.OrdinalIgnoreCase))
        {
            type = PortrayalRuleType.Xslt;
            return true;
        }

        if (string.Equals(value, "lua", StringComparison.OrdinalIgnoreCase))
        {
            type = PortrayalRuleType.Lua;
            return true;
        }

        type = default;
        return false;
    }

    /// <summary>
    /// Chooses the engine and entry rule for a catalogue's rules.
    /// </summary>
    /// <param name="rules">Every rule file of the catalogue.</param>
    /// <param name="defaultEntryRule">
    /// The product's default entry rule (<c>PortrayalProfile.EntryRule</c>),
    /// matched case-insensitively against each top-level rule's id, file name
    /// and file name without extension; <see langword="null"/> for none. A
    /// default the catalogue doesn't have is passed over, so a custom
    /// catalogue still loads.
    /// </param>
    /// <returns>The engine and entry rule.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="rules"/> is <see langword="null"/>.</exception>
    /// <exception cref="PortrayalCatalogueLoadException">
    /// The catalogue has no rule files, mixes Lua and XSLT rule files, or has
    /// no top-level rule the selection rules can pick; the message lists the
    /// files or candidates.
    /// </exception>
    public static PortrayalEngineSelection Select(IReadOnlyList<PortrayalRule> rules, string? defaultEntryRule = null)
    {
        ArgumentNullException.ThrowIfNull(rules);

        if (rules.Count == 0)
            throw new PortrayalCatalogueLoadException("The portrayal catalogue declares no rule files.");

        var engine = rules[0].Type;
        if (rules.Any(r => r.Type != engine))
        {
            throw new PortrayalCatalogueLoadException(
                "The portrayal catalogue mixes Lua and XSLT rule files, which S-100 Part 9a §9a-10 and §9a-13 don't allow. "
                + $"Lua: {Describe(rules.Where(r => r.Type == PortrayalRuleType.Lua))}. "
                + $"XSLT: {Describe(rules.Where(r => r.Type == PortrayalRuleType.Xslt))}.");
        }

        var topLevel = rules.Where(r => r.IsTopLevel).ToList();
        var entry = FindDefault(topLevel, defaultEntryRule)
            ?? topLevel.FirstOrDefault(r => ConventionalEntryRuleIds.Contains(r.Name, StringComparer.OrdinalIgnoreCase))
            ?? (topLevel.Count == 1 ? topLevel[0] : null);

        if (entry is null)
        {
            throw new PortrayalCatalogueLoadException(topLevel.Count == 0
                ? "The portrayal catalogue marks no rule file as a TopLevelTemplate (S-100 Part 9 §9-13.3.33), so it has no entry rule."
                : "The portrayal catalogue has several top-level rules and none is the product's default or named "
                    + $"'main' or 'mainRule' (S-100 Part 9 §9-13.3.29). Candidates: {Describe(topLevel)}.");
        }

        return new PortrayalEngineSelection(engine, entry);
    }

    private static PortrayalRule? FindDefault(IReadOnlyList<PortrayalRule> topLevel, string? defaultEntryRule)
    {
        if (string.IsNullOrWhiteSpace(defaultEntryRule))
            return null;

        return topLevel.FirstOrDefault(r =>
            string.Equals(r.Name, defaultEntryRule, StringComparison.OrdinalIgnoreCase)
            || string.Equals(r.FileName, defaultEntryRule, StringComparison.OrdinalIgnoreCase)
            || string.Equals(Path.GetFileNameWithoutExtension(r.FileName), defaultEntryRule, StringComparison.OrdinalIgnoreCase));
    }

    private static string Describe(IEnumerable<PortrayalRule> rules) =>
        string.Join(", ", rules.Select(r => $"'{r.Name}' ({r.FileName})"));
}
