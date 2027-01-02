using System.Text;
using System.Text.RegularExpressions;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Viewer.ViewModels.Validation;

/// <summary>
/// The kinds of search token the Validation tab's search box understands
/// (validation-findings-ux D8).
/// </summary>
internal enum ValidationTokenKind
{
    /// <summary><c>rule:S58-507</c>: the finding's rule id.</summary>
    Rule,

    /// <summary><c>class:LNDRGN</c>: the finding's object class (<see cref="ValidationFinding.FeatureType"/>).</summary>
    Class,

    /// <summary><c>attribute:CATLND</c>: the finding's attribute (<see cref="ValidationFinding.Attribute"/>).</summary>
    Attribute,
}

/// <summary>
/// The Validation tab's search box, parsed (validation-findings-ux D8):
/// <c>rule:S58-507</c>, <c>class:LNDRGN</c> and <c>attribute:CATLND</c> show
/// only findings with that value, their <c>-</c> forms hide them, and the rest
/// is plain text. A value with a space is quoted (<c>class:"Own ship"</c>).
/// </summary>
/// <remarks>
/// Several tokens of one kind show findings with any of their values; every
/// <c>-</c> token hides its value. Values match ignoring case. A token with no
/// value yet (<c>rule:</c> while typing) is ignored.
/// </remarks>
internal sealed partial class ValidationSearchQuery
{
    private readonly Dictionary<ValidationTokenKind, List<string>> _included;
    private readonly Dictionary<ValidationTokenKind, List<string>> _excluded;

    private ValidationSearchQuery(
        Dictionary<ValidationTokenKind, List<string>> included,
        Dictionary<ValidationTokenKind, List<string>> excluded,
        string text)
    {
        _included = included;
        _excluded = excluded;
        Text = text;
    }

    /// <summary>The query that matches everything.</summary>
    public static ValidationSearchQuery Empty { get; } = new([], [], string.Empty);

    /// <summary>The search without its tokens, trimmed.</summary>
    public string Text { get; }

    /// <summary>Whether the query filters anything.</summary>
    public bool IsEmpty => _included.Count == 0 && _excluded.Count == 0 && Text.Length == 0;

    /// <summary>The values of the <paramref name="kind"/> tokens that show only those findings.</summary>
    public IReadOnlyList<string> Included(ValidationTokenKind kind) =>
        _included.TryGetValue(kind, out var values) ? values : [];

    /// <summary>The values of the <c>-</c><paramref name="kind"/> tokens that hide those findings.</summary>
    public IReadOnlyList<string> Excluded(ValidationTokenKind kind) =>
        _excluded.TryGetValue(kind, out var values) ? values : [];

    /// <summary>Parses <paramref name="search"/>.</summary>
    public static ValidationSearchQuery Parse(string? search)
    {
        if (string.IsNullOrWhiteSpace(search))
            return Empty;
        Dictionary<ValidationTokenKind, List<string>> included = [];
        Dictionary<ValidationTokenKind, List<string>> excluded = [];
        var text = Tokens().Replace(search, match =>
        {
            var value = Value(match);
            if (value.Length > 0)
            {
                var target = match.Groups["not"].Success ? excluded : included;
                var kind = KindOf(match.Groups["key"].Value);
                if (!target.TryGetValue(kind, out var values))
                    target[kind] = values = [];
                values.Add(value);
            }
            return string.Empty;
        });
        return new ValidationSearchQuery(included, excluded, CollapseSpaces(text));
    }

    /// <summary>
    /// Whether <paramref name="finding"/> passes the tokens and the text. The
    /// text matches the message, rule id, class, attribute, feature id or
    /// either title, ignoring case, and the message as shown or in English.
    /// </summary>
    /// <param name="finding">The finding.</param>
    /// <param name="message">The finding's message as shown.</param>
    /// <param name="title">The group's title as shown.</param>
    /// <param name="englishTitle">The rule's title in English; null when it has none.</param>
    public bool Matches(ValidationFinding finding, string? message, string? title, string? englishTitle)
    {
        ArgumentNullException.ThrowIfNull(finding);
        if (!MatchesToken(ValidationTokenKind.Rule, finding.RuleId)
            || !MatchesToken(ValidationTokenKind.Class, finding.FeatureType)
            || !MatchesToken(ValidationTokenKind.Attribute, finding.Attribute))
        {
            return false;
        }
        if (Text.Length == 0)
            return true;
        return Contains(finding.Message)
            || Contains(message)
            || Contains(finding.RuleId)
            || Contains(finding.FeatureType)
            || Contains(finding.Attribute)
            || Contains(finding.RelatedFeatureId)
            || Contains(title)
            || Contains(englishTitle);
    }

    private bool MatchesToken(ValidationTokenKind kind, string? value)
    {
        foreach (var excluded in Excluded(kind))
        {
            if (string.Equals(excluded, value, StringComparison.OrdinalIgnoreCase))
                return false;
        }
        var included = Included(kind);
        if (included.Count == 0)
            return true;
        foreach (var candidate in included)
        {
            if (string.Equals(candidate, value, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private bool Contains(string? value) =>
        value is not null && value.Contains(Text, StringComparison.CurrentCultureIgnoreCase);

    /// <summary>
    /// The search with a token for <paramref name="value"/> added (the row
    /// menu's Show only / Hide). Showing only a value replaces the other
    /// tokens of its kind that show; either way, an opposite token for the
    /// same value goes, and a token already there isn't repeated. The plain
    /// text is kept, after the tokens.
    /// </summary>
    public static string WithToken(string? search, ValidationTokenKind kind, string value, bool showOnly)
    {
        ArgumentException.ThrowIfNullOrEmpty(value);
        var query = Parse(search);
        var included = query._included.ToDictionary(p => p.Key, p => new List<string>(p.Value));
        var excluded = query._excluded.ToDictionary(p => p.Key, p => new List<string>(p.Value));
        if (showOnly)
        {
            included[kind] = [value];
            if (excluded.TryGetValue(kind, out var hidden))
                hidden.RemoveAll(v => string.Equals(v, value, StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            if (included.TryGetValue(kind, out var shown))
                shown.RemoveAll(v => string.Equals(v, value, StringComparison.OrdinalIgnoreCase));
            if (!excluded.TryGetValue(kind, out var hidden))
                excluded[kind] = hidden = [];
            if (!hidden.Any(v => string.Equals(v, value, StringComparison.OrdinalIgnoreCase)))
                hidden.Add(value);
        }

        var builder = new StringBuilder();
        foreach (var k in Enum.GetValues<ValidationTokenKind>())
        {
            Append(builder, included, k, negated: false);
            Append(builder, excluded, k, negated: true);
        }
        if (query.Text.Length > 0)
            builder.Append(query.Text);
        return builder.ToString().TrimEnd();
    }

    private static void Append(StringBuilder builder, Dictionary<ValidationTokenKind, List<string>> tokens, ValidationTokenKind kind, bool negated)
    {
        if (!tokens.TryGetValue(kind, out var values))
            return;
        foreach (var value in values)
        {
            if (negated)
                builder.Append('-');
            builder.Append(KeyOf(kind)).Append(':');
            builder.Append(value.Contains(' ', StringComparison.Ordinal) ? $"\"{value}\"" : value);
            builder.Append(' ');
        }
    }

    private static string KeyOf(ValidationTokenKind kind) => kind switch
    {
        ValidationTokenKind.Rule => "rule",
        ValidationTokenKind.Class => "class",
        _ => "attribute",
    };

    private static ValidationTokenKind KindOf(string key) => key.ToLowerInvariant() switch
    {
        "rule" => ValidationTokenKind.Rule,
        "class" => ValidationTokenKind.Class,
        _ => ValidationTokenKind.Attribute,
    };

    private static string Value(Match match) =>
        (match.Groups["quoted"].Success ? match.Groups["quoted"].Value : match.Groups["bare"].Value).Trim();

    private static string CollapseSpaces(string text) => Spaces().Replace(text, " ").Trim();

    [GeneratedRegex(@"(?<=^|\s)(?<not>-)?(?<key>rule|class|attribute):(?:""(?<quoted>[^""]*)""?|(?<bare>\S*))\s*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Tokens();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
