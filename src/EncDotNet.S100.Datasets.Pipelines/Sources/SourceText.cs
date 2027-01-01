using System.Collections;
using System.Collections.Frozen;
using System.Globalization;
using System.Resources;
using EncDotNet.S100.Core;

namespace EncDotNet.S100.Datasets.Pipelines;

/// <summary>
/// The words of the built-in live sources (<see cref="S100Sources"/>) as texts
/// a host can show in its user's language (#2253): their names, descriptions
/// and options, from <c>SourceText.resx</c>.
/// </summary>
/// <remarks>
/// A <see cref="SourceRegistration"/> and its options are in English, and a
/// host saves a source's name as it was, so a text is looked up by its English
/// when it's shown. Text this library didn't write, such as an add-in's, is
/// given back as it is.
/// </remarks>
public static class SourceText
{
    private static readonly ResourceManager Text = new("EncDotNet.S100.Datasets.Pipelines.SourceText", typeof(SourceText).Assembly);

    private static readonly Lazy<FrozenDictionary<string, LocalizableText>> ByEnglish = new(() =>
        (Text.GetResourceSet(CultureInfo.InvariantCulture, createIfNotExists: true, tryParents: true)
            ?? throw new MissingManifestResourceException("The live sources' text is missing."))
        .Cast<DictionaryEntry>()
        .ToFrozenDictionary(e => (string)e.Value!, e => new LocalizableText(Text, (string)e.Key), StringComparer.Ordinal));

    /// <summary>
    /// A name, description, option label or option description of a built-in
    /// live source; any other text as a <see cref="LocalizableText.Literal"/>.
    /// </summary>
    /// <param name="english">The text in English.</param>
    public static LocalizableText Of(string english)
    {
        ArgumentNullException.ThrowIfNull(english);
        return ByEnglish.Value.TryGetValue(english, out var text) ? text : LocalizableText.Literal(english);
    }
}
