using System.Globalization;
using System.Resources;

namespace EncDotNet.S100.Collections.Library;

/// <summary>
/// Text about a number of things, with a form for each plural category its
/// language has: <c>"1 dataset"</c> and <c>"5 datasets"</c>.
/// </summary>
/// <remarks>
/// The forms are resources named after the text and the category
/// (<see cref="PluralRules"/>): English has <c>Name_one</c> and
/// <c>Name_other</c>, and a Polish translation adds <c>Name_few</c> and
/// <c>Name_many</c>. In every form <c>{0}</c> is the number. A translation
/// without the form a number needs uses its own <c>Name_other</c>; one
/// without the text at all uses the English form.
/// </remarks>
public sealed class PluralText
{
    private readonly ResourceManager _resources;
    private readonly string _name;
    private readonly CultureInfo _culture;

    /// <summary>Creates the text.</summary>
    /// <param name="resources">Where its forms are.</param>
    /// <param name="name">The resource names without the category.</param>
    /// <param name="culture">The language to show it in.</param>
    public PluralText(ResourceManager resources, string name, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(resources);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(culture);
        _resources = resources;
        _name = name;
        _culture = culture;
    }

    /// <summary>The text for <paramref name="count"/>, with numbers in the current culture.</summary>
    /// <param name="count">The number, <c>{0}</c> in the text.</param>
    /// <param name="others">The values of <c>{1}</c> onwards.</param>
    public string Format(long count, params object?[] others)
    {
        ArgumentNullException.ThrowIfNull(others);
        return string.Format(CultureInfo.CurrentCulture, Form(count), [count, .. others]);
    }

    /// <summary>The composite format for <paramref name="count"/>.</summary>
    private string Form(long count)
    {
        // The rule has to be that of the language the text is in, which is
        // English where a translation is missing: French counts 0 as "one".
        // Once a string was looked up in a language with no table, the resource
        // manager gives the English table for it, so that one doesn't count.
        var neutral = _resources.GetResourceSet(CultureInfo.InvariantCulture, createIfNotExists: true, tryParents: false);
        for (var culture = _culture; !culture.Equals(CultureInfo.InvariantCulture); culture = culture.Parent)
        {
            if (_resources.GetResourceSet(culture, createIfNotExists: true, tryParents: false) is { } translated
                && !ReferenceEquals(translated, neutral)
                && (translated.GetString(Key(PluralRules.Category(count, culture))) ?? translated.GetString(Key(PluralRules.Other))) is { } text)
            {
                return text;
            }
        }

        return _resources.GetString(Key(PluralRules.Category(count, CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture) is { } english
            ? PseudoLanguage.Localize(english, _culture)
            : _name;
    }

    private string Key(string category) => $"{_name}_{category}";
}
