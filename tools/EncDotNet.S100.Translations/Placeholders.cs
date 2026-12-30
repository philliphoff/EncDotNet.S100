using System.Text;
using System.Text.RegularExpressions;

namespace EncDotNet.S100.Translations;

/// <summary>The format items (<c>{0:0.0}</c>) of a text.</summary>
internal static partial class Placeholders
{
    /// <summary>
    /// The different format items in <paramref name="text"/>;
    /// <see langword="null"/> when it isn't a valid composite format.
    /// </summary>
    /// <param name="text">The text.</param>
    public static IReadOnlySet<string>? Find(string text)
    {
        try
        {
            CompositeFormat.Parse(text);
        }
        catch (FormatException)
        {
            return null;
        }

        return Item().Matches(text).Select(m => m.Value).Where(m => m is not ("{{" or "}}")).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Whether <paramref name="item"/> is the number of a plural text, <c>{0}</c>.</summary>
    /// <param name="item">The format item.</param>
    public static bool IsNumber(string item) => Number().IsMatch(item);

    [GeneratedRegex(@"\{\{|\}\}|\{[^{}]*\}", RegexOptions.CultureInvariant)]
    private static partial Regex Item();

    [GeneratedRegex(@"^\{0\s*[,:}]", RegexOptions.CultureInvariant)]
    private static partial Regex Number();
}
