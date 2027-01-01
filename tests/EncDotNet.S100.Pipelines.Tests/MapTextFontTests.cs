using System.Runtime.CompilerServices;
using System.Text;
using System.Xml.Linq;
using EncDotNet.S100.Renderers.Skia;
using SkiaSharp;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// The translated words drawn on the map have glyphs (#2253): in the font
/// shipped with the renderer for every alphabet, and in the platform's own
/// fonts for Japanese, Korean and Chinese.
/// </summary>
public sealed class MapTextFontTests
{
    private static readonly Dictionary<string, HanStyle> EastAsian = new(StringComparer.Ordinal)
    {
        ["ja"] = HanStyle.Japanese,
        ["ko"] = HanStyle.Korean,
        ["zh-Hans"] = HanStyle.SimplifiedChinese,
    };

    public static TheoryData<string> Languages =>
        [.. Directory.EnumerateFiles(Path.Combine(Source(), "EncDotNet.S100.Viewer", "Resources"), "Strings.*.resx")
            .Select(f => Path.GetFileNameWithoutExtension(f)["Strings.".Length..])
            .Order(StringComparer.Ordinal)];

    [Theory]
    [MemberData(nameof(Languages))]
    public void Every_letter_drawn_on_the_map_has_a_glyph(string language)
    {
        var letters = Letters(language);
        Assert.NotEmpty(letters);

        if (EastAsian.TryGetValue(language, out var style))
        {
            Assert.SkipWhen(FontFallback.PreferredFamiliesFor(style).Count == 0, $"No {style} font is installed here.");
            Assert.DoesNotContain(letters, c => FontFallback.Match(c, style) is null);
            return;
        }

        using var stream = typeof(FontFallback).Assembly.GetManifestResourceStream("EncDotNet.S100.Renderers.Skia.Assets.Fonts.OpenSans-Regular.ttf");
        using var shipped = SKTypeface.FromStream(stream);
        Assert.Equal("", string.Concat(letters.Where(c => !shipped.ContainsGlyph(c)).Select(char.ConvertFromUtf32)));
    }

    // The words the libraries draw, and the app's own words for the map.
    private static HashSet<int> Letters(string language) =>
        [.. Values(Path.Combine(Source(), "EncDotNet.S100.Datasets.Weather", $"WeatherText.{language}.resx"), _ => true)
            .Concat(Values(
                Path.Combine(Source(), "EncDotNet.S100.Viewer", "Resources", $"Strings.{language}.resx"),
                key => key.StartsWith("Map_", StringComparison.Ordinal)))
            .SelectMany(v => v.EnumerateRunes())
            .Where(r => !Rune.IsWhiteSpace(r) && !Rune.IsControl(r))
            .Select(r => r.Value)];

    private static IEnumerable<string> Values(string path, Func<string, bool> take) =>
        File.Exists(path)
            ? XDocument.Load(path).Root!.Elements("data").Where(d => take(d.Attribute("name")!.Value)).Select(d => d.Element("value")!.Value)
            : [];

    private static string Source([CallerFilePath] string source = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!, "..", "..", "src"));
}
