using EncDotNet.S100.Collections.Library;

namespace EncDotNet.S100.Translations;

/// <summary>What an entry of a translation is made from.</summary>
/// <param name="Key">The translated entry's name, which has the plural category of its own language.</param>
/// <param name="English">The English text, for a plural form other than <c>one</c> the English <c>_other</c>.</param>
/// <param name="Comment">The note to translators, if there is one.</param>
/// <param name="Required">The format items the translation must have.</param>
/// <param name="Allowed">The format items it may have; <see langword="null"/> when the English isn't a valid format, so nothing can be checked.</param>
/// <param name="NeedsNumber">Whether it must say which number it is about, in any format it may have.</param>
/// <param name="IsOptional">Whether it is only a fallback, which nothing needs once the other forms are there.</param>
internal sealed record SourceText(
    string Key, string English, string? Comment, IReadOnlySet<string> Required, IReadOnlySet<string>? Allowed, bool NeedsNumber = false, bool IsOptional = false)
{
    /// <summary>What the comment of a safety-relevant English text starts with.</summary>
    public const string SafetyMark = "Safety:";

    private static readonly IReadOnlySet<string> None = new HashSet<string>();

    private const string OneSuffix = "_one";
    private const string OtherSuffix = "_other";

    /// <summary>For a plural text, its name without the category and the category; otherwise <see langword="null"/>.</summary>
    public (string Name, string Category)? Plural { get; init; }

    /// <summary>Whether a wrong translation could endanger a vessel, so a person should approve it. A machine translation is shown until then.</summary>
    public bool IsSafety => Comment?.TrimStart().StartsWith(SafetyMark, StringComparison.Ordinal) == true;

    /// <summary>The entries a translation of <paramref name="english"/> has.</summary>
    /// <param name="english">The English entries.</param>
    /// <param name="forms">The plural forms of the language.</param>
    public static IEnumerable<SourceText> For(IEnumerable<ResourceEntry> english, PluralForms forms)
    {
        var entries = english.ToDictionary(e => e.Key, StringComparer.Ordinal);
        foreach (var entry in entries.Values)
        {
            if (entry.Key.EndsWith(OneSuffix, StringComparison.Ordinal) && entries.ContainsKey(entry.Key[..^OneSuffix.Length] + OtherSuffix))
                continue;

            if (entry.Key.EndsWith(OtherSuffix, StringComparison.Ordinal)
                && entries.TryGetValue(entry.Key[..^OtherSuffix.Length] + OneSuffix, out var one))
            {
                foreach (var category in forms.Categories)
                    yield return ForCategory(entry.Key[..^OtherSuffix.Length], category, one, entry, forms);
                // PluralText falls back to this form in every language, and
                // Polish, say, has no whole number that takes it.
                if (!forms.Categories.Contains(PluralRules.Other))
                    yield return ForCategory(entry.Key[..^OtherSuffix.Length], PluralRules.Other, one, entry, forms) with { IsOptional = true };
                continue;
            }

            var items = Placeholders.Find(entry.Value);
            yield return new(entry.Key, entry.Value, entry.Comment, items ?? None, items);
        }
    }

    private static SourceText ForCategory(string name, string category, ResourceEntry one, ResourceEntry other, PluralForms forms)
    {
        var source = category == "one" ? one : other;
        // The note may be on either form, and both forms are as safety-relevant.
        var comment = new[] { source.Comment, one.Comment, other.Comment }
            .OfType<string>()
            .OrderByDescending(c => c.TrimStart().StartsWith(SafetyMark, StringComparison.Ordinal))
            .FirstOrDefault();
        var key = $"{name}_{category}";
        if (Placeholders.Find(source.Value) is not { } items || Placeholders.Find(other.Value) is not { } otherItems)
            return new(key, source.Value, comment, None, null) { Plural = (name, category) };

        // "one" is 1 in English but also 21 in Russian and 0 in French, where
        // the text has to say which number it is.
        return new(
            key,
            source.Value,
            comment,
            items.Where(i => !Placeholders.IsNumber(i)).ToHashSet(StringComparer.Ordinal),
            items.Concat(otherItems).ToHashSet(StringComparer.Ordinal),
            NeedsNumber: !forms.IsOneNumber(category) && otherItems.Any(Placeholders.IsNumber))
        { Plural = (name, category) };
    }
}
