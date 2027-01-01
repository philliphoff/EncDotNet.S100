using EncDotNet.S100.Features;

namespace EncDotNet.S100.Datasets.Pipelines.Reference;

/// <summary>
/// Puts a rule's conditions into words with the feature catalogue's labels,
/// such as "Simplified symbols is on · Colour is red · Beacon shape is a
/// stake, pole, perch or post" (symbol dictionary design note §4.3, §4.5).
/// </summary>
/// <remarks>
/// Chart reference's Drawn with uses it now; the Reference tab and Object
/// information's Why this symbol will reuse it. The names and values come
/// from the <see cref="ChartReferenceIndex"/>'s attribute and display
/// setting entries, so they follow the catalogue; a code the index doesn't
/// know is shown as it is.
/// </remarks>
public static partial class RuleConditionText
{
    /// <summary>What separates conditions that must all hold.</summary>
    public const string Separator = " · ";

    /// <summary>
    /// The conditions in words, joined by <see cref="Separator"/>. Equality
    /// tests of one attribute's consecutive indices, as in
    /// <c>colour[1] == 3 and colour[2] == 4</c>, read as one: "Colour is red, green".
    /// </summary>
    /// <param name="conditions">The conditions, outermost first.</param>
    /// <param name="index">The index whose entries name the attributes, values and settings.</param>
    /// <param name="includeGeometry">Whether to include tests of the feature's geometry.</param>
    /// <param name="wording">The words to use, in the language they are wanted in; English when <see langword="null"/>.</param>
    /// <returns>The sentence, or an empty string when there is nothing to say.</returns>
    public static string Describe(IEnumerable<RuleCondition> conditions, ChartReferenceIndex index, bool includeGeometry = true, RuleConditionWording? wording = null) =>
        TermText.Join(Separator, DescribeParts(conditions, index, includeGeometry, wording)).Text;

    /// <summary>
    /// The conditions in words as <see cref="Describe(IEnumerable{RuleCondition}, ChartReferenceIndex, bool, RuleConditionWording?)"/>
    /// says them, one part per condition that must hold, with the names of
    /// attributes, listed values, display settings and feature types as
    /// terms (R8, #1651): in "Colour is red", "Colour" names the attribute
    /// and "red" its listed value.
    /// </summary>
    /// <param name="conditions">The conditions, outermost first.</param>
    /// <param name="index">The index whose entries name the attributes, values and settings.</param>
    /// <param name="includeGeometry">Whether to include tests of the feature's geometry.</param>
    /// <param name="wording">The words to use, in the language they are wanted in; English when <see langword="null"/>.</param>
    /// <returns>The parts, none empty.</returns>
    public static IReadOnlyList<TermText> DescribeParts(IEnumerable<RuleCondition> conditions, ChartReferenceIndex index, bool includeGeometry = true, RuleConditionWording? wording = null)
    {
        wording ??= RuleConditionWording.English;
        ArgumentNullException.ThrowIfNull(conditions);
        ArgumentNullException.ThrowIfNull(index);

        var parts = new List<TermText>();
        var list = conditions.Where(c => includeGeometry || c.Kind != RuleConditionKind.Primitive).ToList();
        for (int i = 0; i < list.Count; i++)
        {
            var condition = list[i];
            if (IsIndexedEquality(condition))
            {
                // colour[1] == 3, colour[2] == 4, colour[3] == 3: the bands in order.
                var run = new List<RuleCondition> { condition };
                while (i + 1 < list.Count
                    && IsIndexedEquality(list[i + 1])
                    && string.Equals(list[i + 1].Subject, condition.Subject, StringComparison.OrdinalIgnoreCase)
                    && list[i + 1].Index == run[^1].Index + 1)
                {
                    run.Add(list[++i]);
                }

                if (run.Count > 1)
                {
                    var attribute = Attribute(index, condition.Subject);
                    parts.Add(Format(
                        wording.Is,
                        AttributeName(attribute, condition.Subject),
                        TermText.Join(", ", run.Select(c => ValueLabel(attribute, c.Value)))));
                    continue;
                }
            }

            // An expression read as "a · b" is two parts.
            parts.AddRange(DescribeTerms(condition, index, wording).Split(Separator));
        }

        return parts;
    }

    /// <summary>One condition in words.</summary>
    /// <param name="condition">The condition.</param>
    /// <param name="index">The index whose entries name the attributes, values and settings.</param>
    /// <param name="wording">The words to use; English when <see langword="null"/>.</param>
    /// <returns>The condition as a short sentence without a full stop.</returns>
    public static string Describe(RuleCondition condition, ChartReferenceIndex index, RuleConditionWording? wording = null) =>
        DescribeTerms(condition, index, wording).Text;

    /// <summary>One condition in words, with its names as terms (R8, #1651).</summary>
    /// <param name="condition">The condition.</param>
    /// <param name="index">The index whose entries name the attributes, values and settings.</param>
    /// <param name="wording">The words to use; English when <see langword="null"/>.</param>
    /// <returns>The condition as a short sentence without a full stop.</returns>
    public static TermText DescribeTerms(RuleCondition condition, ChartReferenceIndex index, RuleConditionWording? wording = null)
    {
        wording ??= RuleConditionWording.English;
        ArgumentNullException.ThrowIfNull(condition);
        ArgumentNullException.ThrowIfNull(index);

        switch (condition.Kind)
        {
            case RuleConditionKind.Attribute:
                {
                    var attribute = Attribute(index, condition.Subject);
                    var name = AttributeName(attribute, condition.Subject);
                    var value = WithArticle(wording, attribute, ValueLabel(attribute, condition.Value));
                    return Compare(wording, condition.Operator, name, value);
                }

            case RuleConditionKind.ContextParameter:
                {
                    var name = SettingName(index, condition.Subject);
                    return Compare(wording, condition.Operator, name, condition.Value ?? string.Empty);
                }

            case RuleConditionKind.FeatureType:
                {
                    var name = index.TryGet(new ReferenceKey(index.Spec, ReferenceKind.FeatureType, condition.Value ?? string.Empty), out var entry)
                        ? TermText.Term(entry.Name, entry.Key)
                        : TermText.Plain(condition.Value);
                    return Compare(wording, condition.Operator, wording.FeatureType, name);
                }

            case RuleConditionKind.Primitive:
                return Compare(wording, condition.Operator, wording.Geometry, Geometry(condition.Value, wording));

            case RuleConditionKind.Otherwise:
                return wording.Otherwise;

            default:
                // A test the reader couldn't break down: read the common Lua
                // forms with the catalogue's names; never show the code (#1650).
                return Expression(condition.Text, condition.Operator == ConditionOperator.DoesNotHold, index, wording)
                    ?? (condition.Operator == ConditionOperator.DoesNotHold
                        ? wording.ExpressionFails
                        : wording.Expression);
        }
    }

    /// <summary>
    /// A geometric primitive's name for the mariner: <c>Point</c> as
    /// "point", <c>Curve</c> as "line", <c>Surface</c> as "area".
    /// </summary>
    /// <param name="primitive">The primitive as the rules name it.</param>
    /// <param name="wording">The words to use; English when <see langword="null"/>.</param>
    /// <returns>The name, or the primitive as given when it isn't one of these.</returns>
    public static string Geometry(string? primitive, RuleConditionWording? wording = null) => primitive?.ToLowerInvariant() switch
    {
        "point" => (wording ?? RuleConditionWording.English).PointGeometry,
        "multipoint" => (wording ?? RuleConditionWording.English).MultiPointGeometry,
        "curve" or "line" => (wording ?? RuleConditionWording.English).CurveGeometry,
        "surface" or "area" => (wording ?? RuleConditionWording.English).SurfaceGeometry,
        _ => primitive ?? string.Empty,
    };

    private static TermText Compare(RuleConditionWording wording, ConditionOperator op, TermText subject, TermText value) => op switch
    {
        ConditionOperator.Equal => Format(wording.Is, subject, value),
        ConditionOperator.NotEqual => Format(wording.IsNot, subject, value),
        ConditionOperator.LessThan => Format(wording.LessThan, subject, value),
        ConditionOperator.LessThanOrEqual => Format(wording.AtMost, subject, value),
        ConditionOperator.GreaterThan => Format(wording.GreaterThan, subject, value),
        ConditionOperator.GreaterThanOrEqual => Format(wording.AtLeast, subject, value),
        ConditionOperator.Present => Format(wording.Given, subject),
        ConditionOperator.Absent => Format(wording.NotGiven, subject),
        ConditionOperator.IsTrue => Format(wording.On, subject),
        ConditionOperator.IsFalse => Format(wording.Off, subject),
        ConditionOperator.DoesNotHold => Format(wording.IsNot, subject, value),
        _ => Format(wording.Is, subject, value),
    };

    private static bool IsIndexedEquality(RuleCondition c) =>
        c is { Kind: RuleConditionKind.Attribute, Operator: ConditionOperator.Equal, Index: not null };

    private static AttributeEntry? Attribute(ChartReferenceIndex index, string? code) =>
        code is { Length: > 0 } && index.TryGet(new ReferenceKey(index.Spec, ReferenceKind.Attribute, code), out var entry)
            ? entry as AttributeEntry
            : null;

    /// <summary>An attribute's name as a term, in sentence case; a code the catalogue doesn't name, in words.</summary>
    /// <param name="attribute">The attribute's entry, or <see langword="null"/>.</param>
    /// <param name="code">The attribute code, for one without an entry.</param>
    /// <returns>The name.</returns>
    public static TermText AttributeName(AttributeEntry? attribute, string? code) =>
        attribute is not null ? TermText.Term(SentenceCase(attribute.Name), attribute.Key) : Words(code);

    // A code the catalogue doesn't name, in words: "depthRangeMinimumValue"
    // reads "Depth range minimum value".
    private static string Words(string? code)
    {
        if (string.IsNullOrEmpty(code))
            return string.Empty;
        var words = System.Text.RegularExpressions.Regex.Replace(code, "(?<=[a-z0-9])(?=[A-Z])", " ").Replace('_', ' ').ToLowerInvariant();
        return char.ToUpperInvariant(words[0]) + words[1..];
    }

    /// <summary>A display setting's name as a term, in sentence case; an id the index doesn't hold, as it is.</summary>
    /// <param name="index">The index.</param>
    /// <param name="id">The context parameter id.</param>
    /// <returns>The name.</returns>
    public static TermText SettingName(ChartReferenceIndex index, string? id) =>
        id is { Length: > 0 } && index.TryGet(new ReferenceKey(index.Spec, ReferenceKind.DisplaySetting, id), out var entry)
            ? TermText.Term(SentenceCase(entry.Name), entry.Key)
            : TermText.Plain(id);

    /// <summary>
    /// A listed value's label in running text, as a term: "Red" as "red", and
    /// "Stake, Pole, Perch, Post" as "stake, pole, perch or post". A code the
    /// attribute doesn't list stays as it is. The label is the catalogue's own,
    /// so it is the same in every language.
    /// </summary>
    /// <param name="attribute">The attribute's entry, or <see langword="null"/>.</param>
    /// <param name="value">One listed value's code.</param>
    /// <returns>The label.</returns>
    public static TermText ValueLabel(AttributeEntry? attribute, string? value)
    {
        if (value is null)
            return TermText.Empty;
        ListedValue? listed = attribute?.ListedValues.FirstOrDefault(v => v.Code == value);
        if (listed is null)
            return value;

        var words = listed.Label.Split(' ');
        for (int w = 0; w < words.Length; w++)
            words[w] = LowerUnlessAcronym(words[w]);
        var label = string.Join(' ', words);
        int last = label.LastIndexOf(", ", StringComparison.Ordinal);
        if (last >= 0)
            label = label[..last] + " or " + label[(last + 2)..];
        return TermText.Term(label, attribute!.Key, value);
    }

    // "Beacon shape is a withy", "Category of landmark is a tower": a
    // listed value that names a thing takes an article; a colour or a
    // number doesn't. Only in English: what article another language needs
    // depends on a word the catalogue gives in English.
    private static TermText WithArticle(RuleConditionWording wording, AttributeEntry? attribute, TermText value)
    {
        if (!wording.IsEnglish || attribute is null || attribute.ListedValues.Count == 0 || value.IsEmpty)
            return value;
        var name = attribute.Name.ToLowerInvariant();
        bool names = name.EndsWith("shape", StringComparison.Ordinal)
            || name.StartsWith("category of", StringComparison.Ordinal)
            || name.StartsWith("type of", StringComparison.Ordinal);
        if (!names)
            return value;
        return Format(
            "aeiou".Contains(char.ToLowerInvariant(value.Text[0]), StringComparison.Ordinal)
                ? "an {0}"
                : "a {0}",
            value);
    }

    /// <summary>"Beacon Shape" as "Beacon shape"; acronyms such as "RADAR" keep their capitals.</summary>
    /// <param name="name">A catalogue name.</param>
    /// <returns>The name in sentence case.</returns>
    public static string SentenceCase(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var words = name.Split(' ');
        for (int w = 1; w < words.Length; w++)
            words[w] = LowerUnlessAcronym(words[w]);
        return string.Join(' ', words);
    }

    // Each part of "Water/Submerged" on its own, so the pair isn't taken for an acronym.
    private static string LowerUnlessAcronym(string word) =>
        string.Join('/', word.Split('/').Select(part => part.Count(char.IsUpper) > 1 ? part : part.ToLowerInvariant()));

    private static TermText Format(string format, params object[] args) => TermText.Format(format, args);
}
