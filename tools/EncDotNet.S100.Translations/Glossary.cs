using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace EncDotNet.S100.Translations;

/// <summary>A term whose meaning a translator has to know, and that is translated the same way everywhere.</summary>
/// <param name="Term">The English term.</param>
/// <param name="Meaning">What it means in SoundCharts, in our own words.</param>
/// <param name="Forms">Other spellings, short forms and inflections. A plural in <c>s</c> or <c>es</c> needs none.</param>
internal sealed record GlossaryTerm(string Term, string Meaning, IReadOnlyList<string>? Forms = null);

/// <summary>Text that is the same in every language.</summary>
/// <param name="Reason">What it is.</param>
/// <param name="Words">The words, as they are written.</param>
/// <param name="Pattern">A regular expression for text that can't be listed.</param>
internal sealed record KeptText(string Reason, IReadOnlyList<string>? Words = null, string? Pattern = null);

/// <summary>A glossary term as a translator gets it.</summary>
/// <param name="Term">The English term.</param>
/// <param name="Meaning">What it means.</param>
/// <param name="Translation">Its translation, once one is chosen.</param>
internal sealed record ListedTerm(string Term, string Meaning, string? Translation = null);

/// <summary>The content of <c>glossary.json</c>.</summary>
/// <param name="Terms">The terms.</param>
/// <param name="Keep">The text not to translate.</param>
/// <param name="Styles">How to write each language, by its tag, where well-made programs differ.</param>
internal sealed record GlossaryContent(
    IReadOnlyList<GlossaryTerm> Terms, IReadOnlyList<KeptText> Keep, IReadOnlyDictionary<string, string>? Styles = null);

/// <summary>Reads and writes <c>glossary.json</c> and the chosen terms of each language.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true,
    WriteIndented = true,
    NewLine = "\n")]
[JsonSerializable(typeof(GlossaryContent))]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class GlossaryJson : JsonSerializerContext
{
    private static GlossaryJson? _readable;

    /// <summary>JSON that keeps accents readable.</summary>
    public static GlossaryJson Readable
        => _readable ??= new(new JsonSerializerOptions(Default.Options) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
}

/// <summary>The terms and the text not to translate, found in an English string.</summary>
internal sealed partial class Glossary
{
    /// <summary>Where the glossary is, from the root of the repository.</summary>
    public const string RelativePath = "tools/EncDotNet.S100.Translations/glossary.json";

    /// <summary>A glossary with nothing in it.</summary>
    public static readonly Glossary Empty = new(new([], []));

    private readonly Dictionary<string, GlossaryTerm> _terms = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<string, string>> _translations = new(StringComparer.Ordinal);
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

        if (JsonSerializer.Deserialize(File.ReadAllText(path), GlossaryJson.Default.GlossaryContent) is not { } content)
            return Empty;

        var glossary = new Glossary(content);
        foreach (var file in Directory.EnumerateFiles(Path.GetDirectoryName(path) ?? "", "glossary.*.json"))
        {
            var language = Path.GetExtension(Path.GetFileNameWithoutExtension(file))[1..];
            if (JsonSerializer.Deserialize(File.ReadAllText(file), GlossaryJson.Default.DictionaryStringString) is { } translations)
                glossary.SetTranslations(language, translations);
        }

        return glossary;
    }

    /// <summary>The chosen translation of <paramref name="term"/>, or <see langword="null"/>.</summary>
    /// <param name="term">The term, as <see cref="GlossaryTerm.Term"/>.</param>
    /// <param name="language">The language tag.</param>
    public string? Translation(string term, string language)
        => _translations.GetValueOrDefault(language)?.GetValueOrDefault(term);

    /// <summary>How to write <paramref name="language"/>, such as how to address the user, or <see langword="null"/>.</summary>
    /// <param name="language">The language tag.</param>
    public string? Style(string language) => Content.Styles?.GetValueOrDefault(language);

    /// <summary>Uses these translations of the terms in one language, instead of any it had.</summary>
    /// <param name="language">The language tag.</param>
    /// <param name="translations">The translations by term.</param>
    public void SetTranslations(string language, IReadOnlyDictionary<string, string> translations)
        => _translations[language] = new(translations, StringComparer.Ordinal);

    /// <summary>Writes the chosen terms of a language beside the glossary, in the glossary's order.</summary>
    /// <param name="root">The repository.</param>
    /// <param name="language">The language tag.</param>
    public void SaveTranslations(string root, string language)
    {
        var chosen = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var term in Content.Terms)
        {
            if (Translation(term.Term, language) is { } translation)
                chosen.Add(term.Term, translation);
        }

        var path = Path.ChangeExtension(Path.Combine(root, RelativePath), $".{language}.json");
        File.WriteAllText(path, JsonSerializer.Serialize(chosen, GlossaryJson.Readable.DictionaryStringString) + "\n");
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
                .Select(t => new ListedTerm(t.Term, t.Meaning, Translation(t.Term, language))),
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
