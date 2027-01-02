using System.Collections;
using System.Globalization;
using System.Resources;
using EncDotNet.S100.Core;

namespace EncDotNet.S100.Collections.Library;

/// <summary>
/// The Library's user-visible text (<c>LibraryText.resx</c>): item tags and
/// details, source status lines and names, shared by every host so the viewer's
/// Library panel and an MCP host describe items in the same words (#792).
/// </summary>
/// <remarks>
/// Lookups use <see cref="CultureInfo.CurrentUICulture"/>; a host that keeps
/// its own UI culture passes it to <see cref="Find"/>. Hosts with their own
/// string tables fall back to this one for the Library's keys.
/// </remarks>
public static class LibraryText
{
    private static readonly ResourceManager Resources =
        new("EncDotNet.S100.Collections.Library.LibraryText", typeof(LibraryText).Assembly);

    /// <summary>The language the text is written in, before translation.</summary>
    public static CultureInfo English { get; } = CultureInfo.GetCultureInfo("en");

    /// <summary>The string named <paramref name="name"/>, or <see langword="null"/> when there is none.</summary>
    /// <param name="name">The resource key, e.g. <c>Library_Tag_Queued</c>.</param>
    /// <param name="culture">The culture to look up; <see cref="CultureInfo.CurrentUICulture"/> when null.</param>
    public static string? Find(string name, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(name);
        culture ??= CultureInfo.CurrentUICulture;
        return Resources.GetString(name, culture) is { } value ? PseudoLanguage.Localize(value, culture) : null;
    }

    /// <summary>
    /// Reads the Library's text in English, for logs and the MCP tools, whatever
    /// language the host is in. Only for reading: a name that
    /// <paramref name="read"/> saved would stay in English.
    /// </summary>
    /// <param name="read">Builds the text. It runs now, on this thread.</param>
    /// <returns>What <paramref name="read"/> returned.</returns>
    public static T InEnglish<T>(Func<T> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        var culture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = English;
            return read();
        }
        finally
        {
            CultureInfo.CurrentUICulture = culture;
        }
    }

    /// <summary>The English text of every entry whose name starts with <paramref name="prefix"/>, by name.</summary>
    /// <param name="prefix">What the names start with.</param>
    internal static IEnumerable<KeyValuePair<string, string>> EnglishEntries(string prefix)
    {
        foreach (DictionaryEntry entry in Resources.GetResourceSet(CultureInfo.InvariantCulture, createIfNotExists: true, tryParents: true)
            ?? throw new MissingManifestResourceException("The Library's text is missing."))
        {
            if (entry is { Key: string name, Value: string text } && name.StartsWith(prefix, StringComparison.Ordinal))
                yield return new(name, text);
        }
    }

    /// <summary>The string named <paramref name="name"/>, or the name itself when there is none.</summary>
    internal static string Get(string name) => Find(name) ?? name;

    /// <summary>An error as a short status line says it: what's wrong, and the code to search for.</summary>
    /// <param name="error">The error.</param>
    internal static string Describe(CodedError error)
    {
        var culture = CultureInfo.CurrentUICulture;
        var text = PseudoLanguage.Localize(error.Code.GetMessage(culture), culture);
        return $"{string.Format(CultureInfo.CurrentCulture, text, [.. error.Values])} ({error.Code})";
    }

    /// <summary>The text named <paramref name="name"/> about a number of things.</summary>
    /// <param name="name">The resource key without its plural category, e.g. <c>Library_StatusLine_Updates</c>.</param>
    /// <param name="culture">The culture to look up; <see cref="CultureInfo.CurrentUICulture"/> when null.</param>
    public static PluralText Plural(string name, CultureInfo? culture = null) =>
        new(Resources, name, culture ?? CultureInfo.CurrentUICulture);

    /// <summary>The curated product title for a spec code ("S-101" → "Electronic Navigational Chart"), or null.</summary>
    /// <param name="spec">The product specification code.</param>
    public static string? SpecDisplayName(string spec) =>
        string.IsNullOrEmpty(spec) ? null : Find("SpecName_" + spec.Replace("-", string.Empty, StringComparison.Ordinal));

    /// <summary>The curated label for an item property key ("riverMiles" → "River miles"), or null.</summary>
    /// <param name="key">The property key.</param>
    public static string? PropertyLabel(string key) =>
        string.IsNullOrEmpty(key) ? null : Find("Library_Property_" + key);
}
