using System.Globalization;

namespace EncDotNet.S100.Collections.Library;

/// <summary>
/// Which plural form a whole number takes in a language, by the plural
/// categories of the Unicode CLDR: <c>zero</c>, <c>one</c>, <c>two</c>,
/// <c>few</c>, <c>many</c> and <c>other</c>.
/// </summary>
/// <remarks>
/// Languages without a rule of their own here use the English one: <c>one</c>
/// for 1, else <c>other</c>. Check that before adding a language.
/// </remarks>
public static class PluralRules
{
    /// <summary>The category every language has, used when a text lacks a more specific form.</summary>
    public const string Other = "other";

    private const string Zero = "zero";
    private const string One = "one";
    private const string Two = "two";
    private const string Few = "few";
    private const string Many = "many";

    /// <summary>The plural category of <paramref name="count"/> in <paramref name="culture"/>'s language.</summary>
    /// <param name="count">The number; its sign is ignored.</param>
    /// <param name="culture">The language of the text.</param>
    public static string Category(long count, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        var n = (ulong)Math.Abs((decimal)count);
        var (tens, hundreds) = (n % 10, n % 100);
        return culture.TwoLetterISOLanguageName switch
        {
            "ja" or "zh" or "ko" or "vi" or "th" or "id" or "ms" or "lo" or "my" or "km" => Other,
            "pt" when culture.Name == "pt-PT" => n == 1 ? One : Other,
            "fr" or "pt" or "hy" or "hi" or "bn" or "fa" or "gu" => n <= 1 ? One : Other,
            "ru" or "uk" or "be" => EndsInOne() ? One : EndsInTwoToFour() ? Few : Many,
            "hr" or "sr" or "bs" => EndsInOne() ? One : EndsInTwoToFour() ? Few : Other,
            "pl" => n == 1 ? One : EndsInTwoToFour() ? Few : Many,
            "cs" or "sk" => n == 1 ? One : n is >= 2 and <= 4 ? Few : Other,
            "sl" => hundreds switch { 1 => One, 2 => Two, 3 or 4 => Few, _ => Other },
            "lt" => hundreds is >= 11 and <= 19 || tens == 0 ? Other : tens == 1 ? One : Few,
            "lv" => hundreds is >= 11 and <= 19 || tens == 0 ? Zero : tens == 1 ? One : Other,
            "ro" => n == 1 ? One : n == 0 || hundreds is >= 1 and <= 19 ? Few : Other,
            "is" or "mk" => EndsInOne() ? One : Other,
            "he" => n switch { 1 => One, 2 => Two, _ => Other },
            "ar" => n switch
            {
                0 => Zero,
                1 => One,
                2 => Two,
                _ => hundreds switch { >= 3 and <= 10 => Few, >= 11 => Many, _ => Other },
            },
            _ => n == 1 ? One : Other,
        };

        bool EndsInOne() => tens == 1 && hundreds != 11;
        bool EndsInTwoToFour() => tens is >= 2 and <= 4 && hundreds is not (>= 12 and <= 14);
    }
}
