using System.Globalization;
using EncDotNet.S100.Collections.Library;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>The libraries' own texts in the UI language. Elsewhere (logs, MCP, the CLI) they're in English.</summary>
internal static class LocalizedText
{
    /// <summary>A built-in live source's name, description or option text in the UI language; any other text as it is.</summary>
    /// <param name="english">The text in English, as the source's registration has it.</param>
    public static string OfSource(string english) => Of(SourceText.Of(english));

    /// <summary>A library's text in the UI language.</summary>
    /// <param name="text">The text.</param>
    public static string Of(LocalizableText text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var format = FormatOf(text);
        return text.Values.IsEmpty
            ? format
            : string.Format(CultureInfo.CurrentCulture, format, [.. text.Values.Select(v => v is LocalizableText t ? Of(t) : v)]);
    }

    /// <summary>Whether the UI language has its own words for a text. Without a translation the text is in English.</summary>
    /// <param name="text">The text.</param>
    public static bool IsTranslated(LocalizableText text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return FormatOf(text) != text.GetFormat(CultureInfo.InvariantCulture);
    }

    // Only the library's own words are marked in the pseudo language: a list
    // and the values in a text are checked on their own.
    private static string FormatOf(LocalizableText text)
    {
        var format = text.GetFormat(Strings.Culture);
        return text.IsList ? format : PseudoLanguage.Localize(format, Strings.Culture);
    }
}
