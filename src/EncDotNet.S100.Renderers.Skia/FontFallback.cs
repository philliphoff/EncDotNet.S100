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
/// <para>
/// On macOS that lookup ignores the language, and gives Japanese text a Chinese
/// font for its kanji and a Japanese one for its kana. Chinese, Japanese and
/// Korean characters are therefore looked for in the platform's own fonts for
/// the language first (<see cref="PreferredFamiliesFor"/>).
/// </para>
/// </remarks>
public static class FontFallback
{
    private static readonly Lazy<bool> LazyPlatformMatches = new(
        () => TryMatchCharacter('A', HanStyle.SimplifiedChinese) is not null);

    private static readonly ConcurrentDictionary<HanStyle, string[]> InstalledFamilies = new();
    private static readonly ConcurrentDictionary<HanStyle, string[]> PreferredFamilies = new();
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
    /// <param name="style">The language whose fonts and Han character forms to prefer.</param>
    public static SKTypeface? Match(int codepoint, HanStyle style = HanStyle.SimplifiedChinese) =>
        Matches.GetOrAdd((codepoint, style), static key =>
            PlatformMatchesCharacters
                ? (IsEastAsian(key.Codepoint) ? Search(PreferredFamiliesFor(key.Style), Open, key.Codepoint) : null)
                    ?? TryMatchCharacter(key.Codepoint, key.Style)
                : Search(FamiliesFor(key.Style), Open, key.Codepoint));

    /// <summary>
    /// The sans-serif families macOS and Windows supply for
    /// <paramref name="style"/> that are installed, best first. Empty on Linux,
    /// where <see cref="FamiliesFor"/> orders whatever is installed.
    /// </summary>
    /// <param name="style">The language to find fonts for.</param>
    public static IReadOnlyList<string> PreferredFamiliesFor(HanStyle style) =>
        PreferredFamilies.GetOrAdd(style, static s =>
        {
            var installed = SKFontManager.Default.FontFamilies.ToHashSet(StringComparer.OrdinalIgnoreCase);
            return [.. PlatformFamilies(s).Where(installed.Contains)];
        });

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
    /// <paramref name="otherwise"/>.
    /// </summary>
    /// <param name="text">The text to draw.</param>
    /// <param name="otherwise">
    /// The forms for text that doesn't settle it, such as a name in Han characters
    /// only. Simplified Chinese fonts usually have the traditional characters too.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    public static HanStyle StyleOf(string text, HanStyle otherwise = HanStyle.SimplifiedChinese)
    {
        ArgumentNullException.ThrowIfNull(text);

        foreach (char c in text)
        {
            if (c is (>= '\u3041' and <= '\u30FF' and not '\u30FB') or (>= '\u31F0' and <= '\u31FF') or (>= '\uFF66' and <= '\uFF9F'))
                return HanStyle.Japanese;
            if (c is (>= '\uAC00' and <= '\uD7A3') or (>= '\u1100' and <= '\u11FF') or (>= '\u3131' and <= '\u318E'))
                return HanStyle.Korean;
        }

        return otherwise;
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

    /// <summary>
    /// Whether <paramref name="codepoint"/> is a Han character, kana, hangul, or
    /// the punctuation and full-width forms used with them.
    /// </summary>
    internal static bool IsEastAsian(int codepoint) => codepoint
        is (>= 0x1100 and <= 0x11FF)
        or (>= 0x2E80 and <= 0x9FFF)
        or (>= 0xA960 and <= 0xA97F)
        or (>= 0xAC00 and <= 0xD7FF)
        or (>= 0xF900 and <= 0xFAFF)
        or (>= 0xFE30 and <= 0xFE4F)
        or (>= 0xFF00 and <= 0xFFEF)
        or (>= 0x20000 and <= 0x3FFFF);

    // macOS's family, then Windows's.
    private static string[] PlatformFamilies(HanStyle style) => style switch
    {
        HanStyle.Japanese => ["Hiragino Sans", "Yu Gothic UI", "Yu Gothic", "Meiryo UI", "Meiryo"],
        HanStyle.Korean => ["Apple SD Gothic Neo", "Malgun Gothic"],
        HanStyle.TraditionalChinese => ["PingFang TC", "Microsoft JhengHei UI", "Microsoft JhengHei"],
        _ => ["PingFang SC", "Microsoft YaHei UI", "Microsoft YaHei"],
    };

    private static string LanguageTag(HanStyle style) => style switch
    {
        HanStyle.Japanese => "ja",
        HanStyle.Korean => "ko",
        HanStyle.TraditionalChinese => "zh-Hant",
        _ => "zh-Hans",
    };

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

    private static SKTypeface? TryMatchCharacter(int codepoint, HanStyle style)
    {
        try
        {
            return IsEastAsian(codepoint)
                ? SKFontManager.Default.MatchCharacter(null, SKFontStyle.Normal, [LanguageTag(style)], codepoint)
                : SKFontManager.Default.MatchCharacter(codepoint);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
