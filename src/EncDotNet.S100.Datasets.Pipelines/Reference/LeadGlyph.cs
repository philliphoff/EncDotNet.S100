
namespace EncDotNet.S100.Datasets.Pipelines.Reference;

/// <summary>What a Chart reference tile shows.</summary>
public enum LeadGlyphKind
{
    /// <summary>Nothing: the entry has no symbol of its own.</summary>
    None,

    /// <summary>A point symbol (<see cref="LeadGlyph.ItemId"/>).</summary>
    Symbol,

    /// <summary>
    /// An area patch in the plain colour fills' representative colour
    /// (<see cref="LeadGlyph.AreaToken"/>), as the Legend shows an area (#1650).
    /// </summary>
    Area,

    /// <summary>An area fill pattern (<see cref="LeadGlyph.ItemId"/>).</summary>
    AreaFill,

    /// <summary>A catalogue line style (<see cref="LeadGlyph.ItemId"/>).</summary>
    LineStyle,

    /// <summary>A plain line (<see cref="LeadGlyph.Pen"/>).</summary>
    Pen,

    /// <summary>
    /// Nothing, on purpose: the rules never draw the feature type, as for
    /// meta features such as Data Coverage. The tile says "Not drawn"
    /// instead of looking like a missing image (#1750).
    /// </summary>
    NotDrawn,

    /// <summary>
    /// Text only: the rules draw the feature type's name or other text but
    /// no symbol, line or fill, as for aggregates such as Deep Water Route.
    /// The tile says "Text only" (#1750).
    /// </summary>
    TextOnly,
}

/// <summary>
/// The glyph a Chart reference row shows on its tile (#1637): for a
/// feature type, the one <see cref="For(FeatureTypeEntry, ChartReferenceIndex, bool)"/>
/// chooses; for a portrayal item, the item itself.
/// </summary>
/// <param name="Kind">What the tile shows.</param>
/// <param name="Key">
/// The key a glyph cache holds it under: the item's own key for a
/// symbol, line style or area fill, so feature types that lead with the same
/// symbol share its glyph; the feature type's key for area patches and plain lines.
/// </param>
/// <param name="ItemId">The symbol, line style or area fill id, or <see langword="null"/>.</param>
/// <param name="Tokens">The colour tokens of <see cref="LeadGlyphKind.Area"/>, in order.</param>
/// <param name="Pen">The plain line of <see cref="LeadGlyphKind.Pen"/>.</param>
public sealed record LeadGlyph(
    LeadGlyphKind Kind,
    ReferenceKey Key,
    string? ItemId = null,
    IReadOnlyList<string>? Tokens = null,
    PenUse? Pen = null)
{
    /// <summary>The most colour tokens an <see cref="LeadGlyphKind.Area"/> glyph keeps.</summary>
    public const int MaxColours = 6;

    /// <summary>
    /// The colour an <see cref="LeadGlyphKind.Area"/> patch is filled with:
    /// the middle of <see cref="Tokens"/> after leaving out <c>NODTA</c>
    /// ("no data") and <c>DEPDW</c> (deep water, the tile's own colour, so a
    /// patch in it wouldn't show). Depth Area's shades give a blue
    /// (<c>DEPVS</c>); a single token is used as it is.
    /// </summary>
    public string? AreaToken
    {
        get
        {
            if (Tokens is not { Count: > 0 } tokens)
                return null;
            var shades = tokens.Where(t => !string.Equals(t, "NODTA", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(t, "DEPDW", StringComparison.OrdinalIgnoreCase)).ToList();
            return shades.Count == 0 ? tokens[0] : shades[(shades.Count - 1) / 2];
        }
    }

    /// <summary>
    /// The catalogue's default symbols, the magenta <c>?</c> a rule draws when
    /// nothing else fits. A feature type never leads with one.
    /// </summary>
    public static IReadOnlySet<string> DefaultSymbols { get; } =
        new HashSet<string>(["BCNDEF13", "QUESMRK1"], StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Whether a <see cref="LeadGlyphKind.Symbol"/> is a member of a symbol
    /// family the rule assembles from a computed value, such as a sounding's
    /// or a depth contour label's digits, rather than a symbol of its own.
    /// </summary>
    public bool IsFamilyMember { get; init; }

    /// <summary>Whether the tile shows artwork.</summary>
    public bool HasGlyph => Kind is not (LeadGlyphKind.None or LeadGlyphKind.NotDrawn or LeadGlyphKind.TextOnly);

    /// <summary>
    /// Whether the tile shows a label instead of artwork, because the rules
    /// draw no symbol, line or fill for the feature type:
    /// <see cref="LeadGlyphKind.NotDrawn"/> or <see cref="LeadGlyphKind.TextOnly"/>.
    /// </summary>
    public bool ShowsLabel => Kind is LeadGlyphKind.NotDrawn or LeadGlyphKind.TextOnly;

    /// <summary>
    /// The lead glyph of a feature type, in order of preference: its own point
    /// symbol, never the default <c>?</c>; else its colour fills as an area patch;
    /// else its area fill pattern; else its line; else a symbol of a family
    /// the rule assembles, such as a sounding's digits; else nothing.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Uses the feature type's own rule makes come before uses from a shared
    /// rule (<see cref="RuleUse.ViaRule"/>): every step is tried on its own
    /// rule first. Of the shared rule's uses, those that don't depend on an
    /// attribute value (such as Depth Area's depth shades) come before those
    /// that do (such as its restriction symbols). Among symbols, those whose
    /// display setting conditions hold now come first, so Lateral Beacon
    /// leads with <c>BCNLAT21</c> when Simplified symbols is on and with the
    /// paper chart branch's first symbol, <c>BCNTOW30</c>, when it is off.
    /// Otherwise the rule's order decides: the first case wins.
    /// </para>
    /// <para>
    /// A line feature type (one whose only primitive is <c>curve</c>) leads
    /// with its line whatever the tier, and of plain lines a solid one comes
    /// first, so Depth Contour leads with its solid <c>DEPCN</c> line and not
    /// with the safety contour label <c>SAFCON01</c> draws for one contour
    /// only (#1750). A symbol family's member leads only when nothing else
    /// does, as for Sounding.
    /// </para>
    /// <para>
    /// A feature type whose rules draw no symbol, line or fill is
    /// <see cref="LeadGlyphKind.TextOnly"/> when they draw text, such as Deep
    /// Water Route's name, and <see cref="LeadGlyphKind.NotDrawn"/> otherwise,
    /// such as Data Coverage.
    /// </para>
    /// </remarks>
    /// <param name="feature">The feature type.</param>
    /// <param name="index">The index the feature type belongs to, which holds its items.</param>
    /// <param name="simplifiedSymbols">Whether Simplified symbols is on.</param>
    /// <returns>The lead glyph.</returns>
    public static LeadGlyph For(FeatureTypeEntry feature, ChartReferenceIndex index, bool simplifiedSymbols)
    {
        ArgumentNullException.ThrowIfNull(feature);
        ArgumentNullException.ThrowIfNull(index);

        if (!feature.IsPortrayed)
            return new LeadGlyph(feature.DrawsText ? LeadGlyphKind.TextOnly : LeadGlyphKind.NotDrawn, feature.Key);

        if (IsLineType(feature))
        {
            for (int tier = 0; tier < Tiers; tier++)
            {
                if (Line(feature, index, tier) is { } line)
                    return line;
            }
        }

        for (int tier = 0; tier < Tiers; tier++)
        {
            var symbol = Symbol(feature, index, tier, simplifiedSymbols, families: false);
            if (symbol is not null)
                return new LeadGlyph(LeadGlyphKind.Symbol, new ReferenceKey(index.Spec, ReferenceKind.Symbol, symbol), symbol);

            if (feature.ColorFills.Any(f => Tier(f) == tier))
            {
                // The fills of every tier, this one's first: Depth Area's own
                // NODTA, then the shades its shared rule draws.
                var tokens = feature.ColorFills
                    .OrderBy(f => Tier(f) == tier ? 0 : 1)
                    .Select(f => f.Token)
                    .Distinct(StringComparer.Ordinal)
                    .Take(MaxColours)
                    .ToList();
                return new LeadGlyph(LeadGlyphKind.Area, feature.Key, Tokens: tokens);
            }

            var fill = feature.Uses.FirstOrDefault(u => u.ItemKind == ReferenceKind.AreaFill && !u.IsFamily && Tier(u) == tier);
            if (fill is not null)
                return new LeadGlyph(LeadGlyphKind.AreaFill, new ReferenceKey(index.Spec, ReferenceKind.AreaFill, fill.ItemId), fill.ItemId);

            if (Line(feature, index, tier) is { } line)
                return line;
        }

        // Composed glyphs last: a sounding's digits, a contour's label.
        for (int tier = 0; tier < Tiers; tier++)
        {
            var member = Symbol(feature, index, tier, simplifiedSymbols, families: true);
            if (member is not null)
            {
                return new LeadGlyph(LeadGlyphKind.Symbol, new ReferenceKey(index.Spec, ReferenceKind.Symbol, member), member)
                {
                    IsFamilyMember = true,
                };
            }
        }

        return new LeadGlyph(LeadGlyphKind.None, feature.Key);
    }

    /// <summary>
    /// Whether <paramref name="feature"/> is a line feature type: its only
    /// permitted primitive is <c>curve</c>.
    /// </summary>
    /// <param name="feature">The feature type.</param>
    public static bool IsLineType(FeatureTypeEntry feature)
    {
        ArgumentNullException.ThrowIfNull(feature);
        return feature.PermittedPrimitives.Count > 0
            && feature.PermittedPrimitives.All(p => string.Equals(p, "curve", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The glyph of a portrayal item: the item itself, or for a family its
    /// first member.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns>The glyph.</returns>
    public static LeadGlyph For(PortrayalItemEntry item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var spec = item.Key.Spec;
        if (item.IsFamily)
        {
            return item.Members.Count > 0
                ? new LeadGlyph(LeadGlyphKind.Symbol, new ReferenceKey(spec, ReferenceKind.Symbol, item.Members[0]), item.Members[0]) { IsFamilyMember = true }
                : new LeadGlyph(LeadGlyphKind.None, item.Key);
        }

        var kind = item.Key.Kind switch
        {
            ReferenceKind.Symbol => LeadGlyphKind.Symbol,
            ReferenceKind.LineStyle => LeadGlyphKind.LineStyle,
            ReferenceKind.AreaFill => LeadGlyphKind.AreaFill,
            _ => LeadGlyphKind.None,
        };
        return new LeadGlyph(kind, item.Key, kind == LeadGlyphKind.None ? null : item.Code);
    }

    private const int Tiers = 3;

    // A catalogue line style, else a plain line, solid before dashed.
    private static LeadGlyph? Line(FeatureTypeEntry feature, ChartReferenceIndex index, int tier)
    {
        var style = feature.Uses.FirstOrDefault(u => u.ItemKind == ReferenceKind.LineStyle && !u.IsFamily && Tier(u) == tier);
        if (style is not null)
            return new LeadGlyph(LeadGlyphKind.LineStyle, new ReferenceKey(index.Spec, ReferenceKind.LineStyle, style.ItemId), style.ItemId);

        var pen = feature.Pens
            .Where(p => Tier(p) == tier)
            .OrderBy(p => string.Equals(p.Dash, "solid", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .FirstOrDefault();
        return pen is null ? null : new LeadGlyph(LeadGlyphKind.Pen, feature.Key, Pen: pen);
    }

    private static string? Symbol(FeatureTypeEntry feature, ChartReferenceIndex index, int tier, bool simplifiedSymbols, bool families) =>
        feature.Uses
            .Where(u => u.ItemKind == ReferenceKind.Symbol && u.IsFamily == families && Tier(u) == tier)
            .Select((u, order) => (Use: u, Order: order))
            .OrderBy(x => Contradicts(x.Use, simplifiedSymbols) ? 1 : 0)
            .ThenBy(x => x.Order)
            .Select(x => SymbolId(x.Use, index))
            .FirstOrDefault(id => id is not null && !DefaultSymbols.Contains(id));

    // 0: the feature type's own rule; 1: a shared rule, whatever the
    // attributes; 2: a shared rule, for some attribute values only.
    private static int Tier(RuleUse use)
    {
        if (use.ViaRule is null)
            return 0;
        return use.Conditions.Any(c => c.Kind is RuleConditionKind.Attribute or RuleConditionKind.Expression or RuleConditionKind.Otherwise)
            ? 2
            : 1;
    }

    private static bool Contradicts(RuleUse use, bool simplifiedSymbols) =>
        use.Conditions.Any(c =>
            c.Kind == RuleConditionKind.ContextParameter
            && string.Equals(c.Subject, "SimplifiedSymbols", StringComparison.OrdinalIgnoreCase)
            && (c.Operator == ConditionOperator.IsTrue) != simplifiedSymbols
            && c.Operator is ConditionOperator.IsTrue or ConditionOperator.IsFalse);

    private static string? SymbolId(SymbolUse use, ChartReferenceIndex index)
    {
        if (!use.IsFamily)
            return use.ItemId;
        return index.TryGet(new ReferenceKey(index.Spec, ReferenceKind.Symbol, use.ItemId), out var entry)
            && entry is PortrayalItemEntry { Members.Count: > 0 } family
                ? family.Members[0]
                : null;
    }
}
