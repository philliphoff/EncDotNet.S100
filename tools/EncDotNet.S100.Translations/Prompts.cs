using System.Globalization;

namespace EncDotNet.S100.Translations;

/// <summary>The instructions for a translation service.</summary>
internal static class Prompts
{
    /// <summary>How to choose the translations of glossary terms.</summary>
    /// <param name="culture">The language to translate into.</param>
    public static string Terms(CultureInfo culture) => $"""
        {Introduction(culture)}

        You get the glossary: a JSON array of English terms with what each one means in SoundCharts. Choose the one translation of each that the whole program will use.

        - Use the word that mariners, the national hydrographic office and ship's equipment in this language use. Don't translate word for word.
        - Where they use the English word or abbreviation, use that.
        - Give the plain dictionary form, in lower case unless the language or the name needs a capital. Give only the translation: no alternatives, notes or brackets.
        - Give terms that people could confuse different translations, such as alarm, warning and caution, or course, heading and bearing.

        Answer with every id once.
        """;

    /// <summary>How to translate strings.</summary>
    /// <param name="culture">The language to translate into.</param>
    /// <param name="style">How to write the language, from the glossary. Strings are asked about in separate questions, which would each choose their own.</param>
    public static string Strings(CultureInfo culture, string? style) => $"""
        {Introduction(culture)}

        You get JSON with the "strings" to translate and what helps you do it. Translate the "english" of each string.

        - Write what a native speaker would expect in a well-made desktop program: natural, brief, and following the language's own rules for capitals, punctuation, quotation marks and spacing. Space on the screen is limited, so prefer the shorter of two good translations.{(style is null ? "" : $"\n- {style}")}
        - The "note" explains the string. Follow it, and don't translate it. The "key" shows where the string is used.
        - When a note starts with "Safety:", a wrong translation could endanger a ship. Be exact, even if it reads less smoothly. Never make the text sound safer, more certain, newer or more complete than the English.
        - Copy every placeholder, such as {"{0}"} or {"{0:0.0}"}, exactly as it is, including what follows the colon. You can put them in another order. Doubled braces stay doubled.
        - Use the translation given in "terms", inflected as the sentence needs. A term's meaning tells you whether the word is used in that sense here; if it isn't, translate it as the sentence needs.
        - Leave the text in "keep" as it is.
        - Text in capitals stays in capitals. Keep line breaks, and arrows and other symbols.
        - A string with "plural" is one plural form of a text. Write it for the numbers given.
        - "previous" is the translation of an earlier version of the English. Keep its wording where it still fits.
        - "nearby" has strings used close to these. Don't translate them. Use the same words as their translations.

        Answer with every id in "strings" once.
        """;

    private static string Introduction(CultureInfo culture)
        => $"You translate SoundCharts from English into {culture.EnglishName} ({culture.NativeName}, language tag {culture.Name}). "
            + "SoundCharts is a desktop program that shows electronic nautical charts, with weather, tides, ship positions, route planning and safety checks. "
            + "Its users are mariners and people who work with nautical charts.";
}
