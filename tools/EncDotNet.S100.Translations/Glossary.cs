using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace EncDotNet.S100.Translations;

/// <summary>A term whose meaning a translator has to know, and that is translated the same way everywhere.</summary>
/// <param name="Term">The English term.</param>
/// <param name="Meaning">What it means in SoundCharts, in our own words.</param>
/// <param name="Forms">Other spellings, short forms and inflections. A plural in <c>s</c> or <c>es</c> needs none.</param>
/// <param name="Translations">The translation by language tag, once one is chosen.</param>
internal sealed record GlossaryTerm(
    string Term, string Meaning, IReadOnlyList<string>? Forms = null, IReadOnlyDictionary<string, string>? Translations = null);

/// <summary>Text that is the same in every language.</summary>
/// <param name="Reason">What it is.</param>
/// <param name="Words">The words, as they are written.</param>
/// <param name="Pattern">A regular expression for text that can't be listed.</param>
internal sealed record KeptText(string Reason, IReadOnlyList<string>? Words = null, string? Pattern = null);

/// <summary>A glossary term as a translator gets it.</summary>
/// <param name="Term">The English term.</param>
/// <param name="Meaning">What it means.</param>
/// <param name="Translation">Its translation, once one is chosen.</param>
internal sealed record ListedTerm(string Term, string Meaning, string? Translation);

/// <summary>The content of <c>glossary.json</c>.</summary>
/// <param name="Terms">The terms.</param>
/// <param name="Keep">The text not to translate.</param>
internal sealed record GlossaryContent(IReadOnlyList<GlossaryTerm> Terms, IReadOnlyList<KeptText> Keep);

/// <summary>Reads <c>glossary.json</c>.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(GlossaryContent))]
internal sealed partial class GlossaryJson : JsonSerializerContext;

/// <summary>The terms and the text not to translate, found in an English string.</summary>
internal sealed partial class Glossary
{
    /// <summary>Where the glossary is, from the root of the repository.</summary>
    public const string RelativePath = "tools/EncDotNet.S100.Translations/glossary.json";

    /// <summary>A glossary with nothing in it.</summary>
    public static readonly Glossary Empty = new(new([], []));

    private readonly Dictionary<string, GlossaryTerm> _terms = new(StringComparer.OrdinalIgnoreCase);
    private readonly Regex _term;
    private readonly Regex _keep;

    /// <summary>Creates a glossary.</summary>
    /// <param name="content">The terms and the text not to translate.</param>
    /// <exception cref="InvalidDataException">A term or form is in it twice.</exception>
    public Glossary(GlossaryContent content)
    {
        Content = content;
        foreach (var term in content.Terms)
        {
            foreach (var form in (term.Forms ?? []).Prepend(term.Term))
            {
                if (!_terms.TryAdd(form, term))
                    throw new InvalidDataException($"'{form}' is in the glossary more than once.");
            }
        }

        // The longest first, so that "own ship" isn't also found as "ship".
        _term = Words(_terms.Keys.OrderByDescending(f => f.Length).Select(Regex.Escape), "(?:e?s)?", RegexOptions.IgnoreCase);
        _keep = Words(
            content.Keep.SelectMany(k => k.Words ?? []).OrderByDescending(w => w.Length).Select(Regex.Escape)
                .Concat(content.Keep.Select(k => k.Pattern).OfType<string>()),
            "s?", RegexOptions.None);
    }

    /// <summary>What it was made from.</summary>
    public GlossaryContent Content { get; }

    /// <summary>Loads the glossary of a repository, or an empty one when it has none.</summary>
    /// <param name="root">The repository.</param>
    public static Glossary Load(string root)
    {
        var path = Path.Combine(root, RelativePath);
        if (!File.Exists(path))
            return Empty;

        using var stream = File.OpenRead(path);
        return JsonSerializer.Deserialize(stream, GlossaryJson.Default.GlossaryContent) is { } content ? new(content) : Empty;
    }

    /// <summary>The terms in <paramref name="english"/>, in the order they are in it.</summary>
    /// <param name="english">The English text.</param>
    /// <param name="language">The language tag, for the translations.</param>
    public IReadOnlyList<ListedTerm> FindTerms(string english, string language)
        =>
        [
            .. _term.Matches(WithoutFormats(english))
                .Select(m => _terms[m.Groups["text"].Value])
                .Distinct()
                .Select(t => new ListedTerm(t.Term, t.Meaning, t.Translations?.GetValueOrDefault(language))),
        ];

    /// <summary>The text in <paramref name="english"/> that isn't translated, in the order it is in it.</summary>
    /// <param name="english">The English text.</param>
    public IReadOnlyList<string> FindKept(string english)
        => [.. _keep.Matches(WithoutFormats(english)).Select(m => m.Groups["text"].Value).Distinct(StringComparer.Ordinal)];

    private static Regex Words(IEnumerable<string> alternatives, string ending, RegexOptions options)
    {
        var any = string.Join('|', alternatives);
        // An empty alternative would match everywhere.
        return new($@"(?<!\w)(?<text>{(any.Length == 0 ? "(?!)" : any)}){ending}(?!\w)", options | RegexOptions.CultureInvariant);
    }

    // "{0:N0} m" has a unit, not the word "N0".
    private static string WithoutFormats(string english) => FormatItem().Replace(english, "{}");

    [GeneratedRegex(@"\{[^{}]*\}")]
    private static partial Regex FormatItem();
}
