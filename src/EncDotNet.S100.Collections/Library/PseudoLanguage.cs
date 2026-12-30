using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace EncDotNet.S100.Collections.Library;

/// <summary>
/// A made-up language for testing a translated UI (#2246): the English text
/// with accented letters, about 40% longer, in brackets. Text that still looks
/// English didn't come from a resource table; text missing its closing bracket
/// doesn't fit a longer language.
/// </summary>
/// <remarks>
/// It is a UI culture like any other (<see cref="CultureName"/>), but it has no
/// resource file: <see cref="Localize"/> makes the text from the English one
/// when a string is looked up, so it never goes out of date.
/// </remarks>
public static partial class PseudoLanguage
{
    /// <summary>The culture name, the one Windows uses for its pseudo-locale.</summary>
    public const string CultureName = "qps-ploc";

    private const string Plain = "AaBCcDdEeGgHhIiJjKkLlNnOoRrSsTtUuWwYyZz";
    private const string Accented = "ÅåßÇçÐðÉéĜĝĤĥÎîĴĵĶķĻļÑñÖöŔŕŠšŢţÛûŴŵÝýŽž";

    /// <summary>Whether <paramref name="culture"/> is the pseudo-language.</summary>
    /// <param name="culture">The culture to test.</param>
    public static bool Is(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        return string.Equals(culture.Name, CultureName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// <paramref name="value"/> in the pseudo-language when
    /// <paramref name="culture"/> is that language, otherwise unchanged.
    /// </summary>
    /// <remarks>
    /// Format items (<c>{0:0.0}</c>), escaped braces and web addresses are kept.
    /// Text with no letters of its own, such as <c>{0} · {1}</c>, is unchanged.
    /// </remarks>
    /// <param name="value">The English text, which may be a composite format.</param>
    /// <param name="culture">The culture the text is looked up for.</param>
    public static string Localize(string value, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!Is(culture))
            return value;

        var text = new StringBuilder("[");
        var letters = 0;
        var position = 0;
        foreach (Match kept in Kept().Matches(value))
        {
            Accent(value.AsSpan(position, kept.Index - position));
            text.Append(kept.Value);
            position = kept.Index + kept.Length;
        }

        Accent(value.AsSpan(position));
        if (letters == 0)
            return value;

        // In groups, so that the extra length wraps as words do.
        var extra = (int)Math.Ceiling(letters * 0.4);
        for (var i = 0; i < extra; i++)
            text.Append(i % 6 == 0 && i < extra - 1 ? ' ' : '~');
        return text.Append(']').ToString();

        void Accent(ReadOnlySpan<char> part)
        {
            foreach (var c in part)
            {
                letters += char.IsLetter(c) ? 1 : 0;
                var index = Plain.IndexOf(c, StringComparison.Ordinal);
                text.Append(index < 0 ? c : Accented[index]);
            }
        }
    }

    [GeneratedRegex(@"\{\{|\}\}|\{\d+[^{}]*\}|https?://\S*", RegexOptions.CultureInvariant)]
    private static partial Regex Kept();
}
