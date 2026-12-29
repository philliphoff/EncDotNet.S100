using System.Collections.Concurrent;
using SkiaSharp;

namespace EncDotNet.S100.Renderers.Skia;

/// <summary>
/// Finds an installed typeface for characters the label or UI font lacks, such
/// as Chinese names on a chart.
/// </summary>
/// <remarks>
/// <see cref="SKFontManager.MatchCharacter(int)"/> does this on Windows, on
/// macOS and with a <c>fontconfig</c> build of Skia. The
/// <c>SkiaSharp.NativeAssets.Linux.NoDependencies</c> build lists and opens the
/// fonts under <c>/usr/share/fonts</c>, but its <c>MatchCharacter</c> always
/// returns nothing. There, the installed families are searched in the order
/// <see cref="OrderFamilies"/> gives.
/// </remarks>
public static class FontFallback
{
    private static readonly Lazy<bool> LazyPlatformMatches = new(
        () => TryMatchCharacter('A') is not null);

    private static readonly ConcurrentDictionary<HanStyle, string[]> InstalledFamilies = new();
    private static readonly ConcurrentDictionary<string, SKTypeface?> InstalledFaces = new();
    private static readonly ConcurrentDictionary<(int Codepoint, HanStyle Style), SKTypeface?> Matches = new();

    /// <summary>
    /// Whether the platform's font manager can look a character up. When it
    /// can't, <see cref="Match"/> searches the installed families instead.
    /// </summary>
    public static bool PlatformMatchesCharacters => LazyPlatformMatches.Value;

    /// <summary>
    /// Returns an installed typeface that has <paramref name="codepoint"/>, or
    /// <see langword="null"/> when there is none. Results are cached for the
    /// life of the process, so the typeface must not be disposed.
    /// </summary>
    /// <param name="codepoint">The Unicode code point to draw.</param>
    /// <param name="style">The regional forms to prefer for Han characters when the installed families are searched.</param>
    public static SKTypeface? Match(int codepoint, HanStyle style = HanStyle.SimplifiedChinese) =>
        Matches.GetOrAdd((codepoint, style), static key =>
            TryMatchCharacter(key.Codepoint)
            ?? (PlatformMatchesCharacters ? null : Search(FamiliesFor(key.Style), Open, key.Codepoint)));

    /// <summary>
    /// The installed families in the order they are searched for
    /// <paramref name="style"/>.
    /// </summary>
    /// <param name="style">The regional forms to prefer for Han characters.</param>
    public static IReadOnlyList<string> FamiliesFor(HanStyle style) =>
        InstalledFamilies.GetOrAdd(style, static s => OrderFamilies(SKFontManager.Default.FontFamilies, s));

    /// <summary>
    /// The regional forms <paramref name="text"/> calls for. Japanese and Korean
    /// text is recognised by its kana and hangul; anything else is taken as
    /// Simplified Chinese, whose fonts usually have the traditional characters too.
    /// </summary>
    /// <param name="text">The text to draw.</param>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    public static HanStyle StyleOf(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        foreach (char c in text)
        {
            if (c is (>= '\u3041' and <= '\u30FF' and not '\u30FB') or (>= '\u31F0' and <= '\u31FF') or (>= '\uFF66' and <= '\uFF9F'))
                return HanStyle.Japanese;
            if (c is (>= '\uAC00' and <= '\uD7A3') or (>= '\u1100' and <= '\u11FF') or (>= '\u3131' and <= '\u318E'))
                return HanStyle.Korean;
        }

        return HanStyle.SimplifiedChinese;
    }

    /// <summary>
    /// Orders font families for a search: families made for
    /// <paramref name="style"/> first, then other families before those made for
    /// another region, with sans-serif before serif and monospaced ones. Hidden
    /// families, whose names start with a dot, are left out.
    /// </summary>
    internal static string[] OrderFamilies(IEnumerable<string> families, HanStyle style) =>
    [
        .. families
            .Where(f => !string.IsNullOrEmpty(f) && f[0] != '.')
            .Distinct(StringComparer.Ordinal)
            .OrderBy(f => RegionRank(f, style))
            .ThenBy(f => f.Contains("Mono", StringComparison.OrdinalIgnoreCase) ? 2 : f.Contains("Serif", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
            .ThenBy(f => f, StringComparer.Ordinal),
    ];

    /// <summary>The first of <paramref name="families"/> whose face has <paramref name="codepoint"/>.</summary>
    internal static SKTypeface? Search(IEnumerable<string> families, Func<string, SKTypeface?> open, int codepoint)
    {
        foreach (var family in families)
        {
            if (open(family) is { } face && face.ContainsGlyph(codepoint))
                return face;
        }

        return null;
    }

    private static int RegionRank(string family, HanStyle style) =>
        RegionOf(family) is not { } region ? 1 : region == style ? 0 : 2;

    // The region a family's name says it is for: "Noto Sans CJK SC", "Source Han Sans CN", "Hiragino Sans GB".
    private static HanStyle? RegionOf(string family)
    {
        if (family.StartsWith("WenQuanYi", StringComparison.OrdinalIgnoreCase))
            return HanStyle.SimplifiedChinese;

        foreach (var word in family.Split(' '))
        {
            switch (word)
            {
                case "SC" or "CN" or "GB":
                    return HanStyle.SimplifiedChinese;
                case "TC" or "TW" or "HK":
                    return HanStyle.TraditionalChinese;
                case "JP":
                    return HanStyle.Japanese;
                case "KR":
                    return HanStyle.Korean;
            }
        }

        return null;
    }

    private static SKTypeface? Open(string family) =>
        InstalledFaces.GetOrAdd(family, static f => SKFontManager.Default.MatchFamily(f, SKFontStyle.Normal));

    private static SKTypeface? TryMatchCharacter(int codepoint)
    {
        try
        {
            return SKFontManager.Default.MatchCharacter(codepoint);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
