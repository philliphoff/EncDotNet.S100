using System.Collections.Frozen;
using System.Globalization;

namespace EncDotNet.S100.Pipelines;

/// <summary>
/// ISO 639-2 language codes as S-100 portrayal catalogues take them: the
/// terminology (/T) codes, e.g. <c>fra</c>, <c>deu</c>, which S-100 Edition
/// 5.2.1 and the S-101 portrayal catalogues specify for the
/// <c>NationalLanguage</c> and <c>PreferredLanguage</c> context parameters.
/// The twenty bibliographic (/B) codes that differ, e.g. <c>fre</c>,
/// <c>ger</c>, are accepted as aliases.
/// </summary>
public static class LanguageCodes
{
    // ISO 639-2 §2: the languages with a bibliographic code that differs
    // from the terminology code.
    private static readonly FrozenDictionary<string, string> BibliographicToTerminology = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["alb"] = "sqi",
        ["arm"] = "hye",
        ["baq"] = "eus",
        ["bur"] = "mya",
        ["chi"] = "zho",
        ["cze"] = "ces",
        ["dut"] = "nld",
        ["fre"] = "fra",
        ["geo"] = "kat",
        ["ger"] = "deu",
        ["gre"] = "ell",
        ["ice"] = "isl",
        ["mac"] = "mkd",
        ["mao"] = "mri",
        ["may"] = "msa",
        ["per"] = "fas",
        ["rum"] = "ron",
        ["slo"] = "slk",
        ["tib"] = "bod",
        ["wel"] = "cym",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly Lazy<FrozenSet<string>> Known = new(LoadKnown);

    /// <summary>
    /// Normalises a code: trimmed, lower case, and a bibliographic code
    /// mapped to its terminology code (<c>"FRE"</c> → <c>"fra"</c>).
    /// </summary>
    /// <param name="value">The code as typed.</param>
    /// <param name="code">The terminology code; empty when <paramref name="value"/> isn't three ASCII letters.</param>
    /// <returns>True when <paramref name="value"/> is three ASCII letters.</returns>
    public static bool TryNormalize(string? value, out string code)
    {
        code = string.Empty;
        var trimmed = value?.Trim();
        if (trimmed is not { Length: 3 } || !trimmed.All(char.IsAsciiLetter))
            return false;
        var lower = trimmed.ToLowerInvariant();
        code = BibliographicToTerminology.GetValueOrDefault(lower, lower);
        return true;
    }

    /// <summary>
    /// The terminology code for a bibliographic one, e.g. <c>fra</c> for
    /// <c>fre</c>; null when <paramref name="code"/> isn't one of the twenty
    /// bibliographic codes that differ.
    /// </summary>
    /// <param name="code">A three-letter code, any case.</param>
    public static string? TerminologyFor(string? code) =>
        code is null ? null : BibliographicToTerminology.GetValueOrDefault(code.Trim().ToLowerInvariant());

    /// <summary>
    /// Whether <paramref name="code"/> names a language this runtime knows
    /// by its ISO 639-2 code (the neutral cultures'
    /// <see cref="CultureInfo.ThreeLetterISOLanguageName"/>), after
    /// normalisation, so a typing mistake such as <c>frn</c> is caught.
    /// </summary>
    /// <param name="code">The code, any case; a bibliographic alias counts.</param>
    public static bool IsKnown(string? code) =>
        TryNormalize(code, out var normalized) && Known.Value.Contains(normalized);

    private static FrozenSet<string> LoadKnown()
    {
        var codes = CultureInfo.GetCultures(CultureTypes.NeutralCultures)
            .Select(c => c.ThreeLetterISOLanguageName)
            // "ivl" is the invariant culture's placeholder, not a language.
            .Where(c => c is { Length: 3 } && c != "ivl" && c.All(char.IsAsciiLetterLower))
            .Concat(BibliographicToTerminology.Values);
        return codes.ToFrozenSet(StringComparer.Ordinal);
    }
}
