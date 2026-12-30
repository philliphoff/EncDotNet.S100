using System.Globalization;
using System.Text;

namespace EncDotNet.S100.Collections.Library;

/// <summary>
/// Changes the capitals of text shown to the user by the rules of the language
/// it is in, <see cref="CultureInfo.CurrentUICulture"/>.
/// <see cref="CultureInfo.CurrentCulture"/> is how the user writes numbers and
/// dates, and can be another language: Turkish text needs "i" to become "İ" on
/// an English system, and English text needs "I" on a Turkish one.
/// </summary>
/// <remarks>Not for text that is English whatever the language, such as codes and catalogue names.</remarks>
public static class DisplayCase
{
    /// <summary><paramref name="text"/> in capitals. Greek loses its accents, as it does in print.</summary>
    /// <param name="text">The text.</param>
    /// <param name="culture">The language of the text; <see cref="CultureInfo.CurrentUICulture"/> when null.</param>
    public static string ToUpper(string text, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        culture ??= CultureInfo.CurrentUICulture;
        var upper = text.ToUpper(culture);
        return culture.TwoLetterISOLanguageName == "el" ? WithoutGreekAccents(upper) : upper;
    }

    /// <summary><paramref name="text"/> with a capital first letter.</summary>
    /// <param name="text">The text.</param>
    /// <param name="culture">The language of the text; <see cref="CultureInfo.CurrentUICulture"/> when null.</param>
    public static string UpperFirst(string text, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Length == 0 ? text : char.ToUpper(text[0], culture ?? CultureInfo.CurrentUICulture) + text[1..];
    }

    /// <summary>
    /// <paramref name="text"/> with a small first letter, to follow other text.
    /// The rest stays, such as the capitals of German nouns.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="culture">The language of the text; <see cref="CultureInfo.CurrentUICulture"/> when null.</param>
    public static string LowerFirst(string text, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Length == 0 ? text : char.ToLower(text[0], culture ?? CultureInfo.CurrentUICulture) + text[1..];
    }

    // "Ύψος" is "ΥΨΟΣ" in capitals, but "Ϊ" keeps its two dots.
    private static string WithoutGreekAccents(string upper)
    {
        const char acute = '\u0301';
        var result = new StringBuilder(upper.Length);
        foreach (var letter in upper)
        {
            result.Append(letter is >= '\u0370' and <= '\u03FF'
                ? letter.ToString().Normalize(NormalizationForm.FormD).Replace(acute.ToString(), "", StringComparison.Ordinal)
                    .Normalize(NormalizationForm.FormC)
                : letter);
        }

        return result.ToString();
    }
}
