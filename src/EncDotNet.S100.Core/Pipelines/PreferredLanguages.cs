using System.Collections;

namespace EncDotNet.S100.Pipelines;

/// <summary>
/// An ordered list of ISO 639-2/T language codes for chart text, most
/// preferred first (S-101 Portrayal Catalogue 2.1.0 context parameter
/// <c>PreferredLanguage</c>, a comma-separated list tried in order). Earlier
/// catalogues take one language (<c>NationalLanguage</c>), the
/// <see cref="First"/>. Compared by value, so <see cref="MarinerSettings"/>
/// keeps value equality.
/// </summary>
public sealed class PreferredLanguages : IReadOnlyList<string>, IEquatable<PreferredLanguages>
{
    private readonly string[] _codes;

    private PreferredLanguages(string[] codes) => _codes = codes;

    /// <summary>No preference: the catalogue's declared default language applies.</summary>
    public static PreferredLanguages Empty { get; } = new([]);

    /// <summary>
    /// Creates a list from codes in order. Each is normalised (lower case, a
    /// bibliographic code mapped to its terminology code, see
    /// <see cref="LanguageCodes.TryNormalize"/>); blanks and repeats are
    /// dropped.
    /// </summary>
    /// <param name="codes">Three-letter ISO 639-2 codes, most preferred first.</param>
    /// <returns>The list.</returns>
    /// <exception cref="ArgumentException">A code isn't three ASCII letters.</exception>
    public static PreferredLanguages Of(IEnumerable<string?> codes)
    {
        ArgumentNullException.ThrowIfNull(codes);
        var list = new List<string>();
        foreach (var value in codes)
        {
            if (string.IsNullOrWhiteSpace(value))
                continue;
            if (!LanguageCodes.TryNormalize(value, out var code))
                throw new ArgumentException($"'{value}' isn't a three-letter ISO 639-2 language code.", nameof(codes));
            if (!list.Contains(code))
                list.Add(code);
        }

        return list.Count == 0 ? Empty : new PreferredLanguages([.. list]);
    }

    /// <inheritdoc cref="Of(IEnumerable{string})"/>
    public static PreferredLanguages Of(params string?[] codes) => Of((IEnumerable<string?>)codes);

    /// <summary>Parses a comma-separated list, e.g. <c>"fra,eng"</c>, as <see cref="ToString"/> writes it.</summary>
    /// <param name="value">The list; blank for <see cref="Empty"/>.</param>
    /// <param name="languages">The list.</param>
    /// <returns>False when an entry isn't three ASCII letters.</returns>
    public static bool TryParse(string? value, out PreferredLanguages languages)
    {
        languages = Empty;
        if (string.IsNullOrWhiteSpace(value))
            return true;
        var parts = value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (!parts.All(p => LanguageCodes.TryNormalize(p, out _)))
            return false;
        languages = Of(parts);
        return true;
    }

    /// <summary>The most preferred language, or null when the list is empty.</summary>
    public string? First => _codes.Length > 0 ? _codes[0] : null;

    /// <summary>
    /// The text to show of several in different languages: the first in the most
    /// preferred language. Text labelled <c>und</c> (ISO 639-2 undetermined) is
    /// national text whose language the producer didn't state, so it stands for
    /// a preferred language other than English that no label matches, and comes
    /// before English text ranked lower.
    /// </summary>
    /// <param name="languages">Each text's ISO 639-2 language code; null when it has none.</param>
    /// <returns>The index of the text, or -1 when none is in a preferred language.</returns>
    public int BestMatch(IReadOnlyList<string?> languages)
    {
        ArgumentNullException.ThrowIfNull(languages);
        var wantsNational = false;
        foreach (var code in _codes)
        {
            var isEnglish = code == "eng";
            if (isEnglish && wantsNational && IndexOf("und") is >= 0 and var national)
                return national;
            if (IndexOf(code) is >= 0 and var index)
                return index;
            wantsNational |= !isEnglish;
        }

        return wantsNational ? IndexOf("und") : -1;

        int IndexOf(string code)
        {
            for (var i = 0; i < languages.Count; i++)
            {
                if (string.Equals(languages[i], code, StringComparison.OrdinalIgnoreCase))
                    return i;
            }

            return -1;
        }
    }

    /// <inheritdoc />
    public int Count => _codes.Length;

    /// <inheritdoc />
    public string this[int index] => _codes[index];

    /// <summary>The codes joined with commas, e.g. <c>"fra,eng"</c>; empty for <see cref="Empty"/>.</summary>
    public override string ToString() => string.Join(',', _codes);

    /// <inheritdoc />
    public bool Equals(PreferredLanguages? other) =>
        other is not null && _codes.AsSpan().SequenceEqual(other._codes);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as PreferredLanguages);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var code in _codes)
            hash.Add(code, StringComparer.Ordinal);
        return hash.ToHashCode();
    }

    /// <inheritdoc />
    public IEnumerator<string> GetEnumerator() => ((IEnumerable<string>)_codes).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
