using System.Collections;
using System.Globalization;
using System.Resources;
using System.Text;
using Avalonia.Media;
using EncDotNet.S100.Renderers.Skia;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// The viewer's UI font is the bundled Inter on every platform. Without a
/// default family name Avalonia uses the platform's default typeface, which on
/// Linux is Skia's fontconfig fallback (often DejaVu Serif).
/// </summary>
public sealed class DefaultFontTests
{
    [Fact]
    public void Font_options_name_the_bundled_Inter()
    {
        Assert.Equal("fonts:Inter#Inter", ViewerCommand.CreateFontOptions().DefaultFamilyName);
    }

    /// <summary>
    /// Skia's Linux build can't look a character up, so without fallbacks a
    /// Chinese name in Object Information is drawn as boxes (#2283).
    /// </summary>
    [Fact]
    public void Installed_families_are_fallbacks_only_where_the_platform_cannot_match_characters()
    {
        var fallbacks = ViewerCommand.CreateFontOptions().FontFallbacks;

        if (EncDotNet.S100.Renderers.Skia.FontFallback.PlatformMatchesCharacters)
            Assert.Equal(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName is "ja" or "ko" or "zh", fallbacks is not null);
        else
            Assert.NotNull(fallbacks);

        var listed = ViewerCommand.CreateFontFallbacks(["Noto Sans CJK SC", "DejaVu Sans"]);
        Assert.Equal(["Noto Sans CJK SC", "DejaVu Sans"], listed.Select(f => f.FontFamily.Name));
        Assert.All(listed, f => Assert.True(f.UnicodeRange.IsInRange('测')));
    }

    /// <summary>
    /// macOS gives Japanese text a Chinese font for its kanji and a Japanese one
    /// for its kana (#2252).
    /// </summary>
    [Theory]
    [InlineData("ja", HanStyle.Japanese)]
    [InlineData("ko", HanStyle.Korean)]
    [InlineData("zh-Hans", HanStyle.SimplifiedChinese)]
    public void An_East_Asian_UI_lists_the_fonts_the_platform_has_for_it(string culture, HanStyle style)
    {
        var fallbacks = ViewerCommand.CreateEastAsianFallbacks(CultureInfo.GetCultureInfo(culture));

        Assert.NotNull(fallbacks);
        Assert.Equal(
            EncDotNet.S100.Renderers.Skia.FontFallback.PreferredFamiliesFor(style), fallbacks.Select(f => f.FontFamily.Name));
        Assert.All(fallbacks, f =>
        {
            Assert.True(f.UnicodeRange.IsInRange('海') && f.UnicodeRange.IsInRange('あ') && f.UnicodeRange.IsInRange('해'));
            Assert.False(f.UnicodeRange.IsInRange('→') || f.UnicodeRange.IsInRange('A'));
        });
    }

    [Fact]
    public void Other_languages_leave_fonts_to_the_platform() =>
        Assert.Null(ViewerCommand.CreateEastAsianFallbacks(CultureInfo.GetCultureInfo("nb")));

    [AvaloniaFact]
    public void The_UI_finds_an_installed_font_for_Chinese()
    {
        Assert.SkipUnless(EncDotNet.S100.Renderers.Skia.FontFallback.Match('测') is not null, "No installed font has Chinese characters.");

        Assert.True(FontManager.Current.TryMatchCharacter(
            '测', FontStyle.Normal, FontWeight.Normal, FontStretch.Normal, null, CultureInfo.InvariantCulture, out var match));
        Assert.True(FontManager.Current.TryGetGlyphTypeface(match, out var glyphs));
        Assert.True(glyphs.CharacterToGlyphMap.ContainsGlyph('测'));
    }

    [Theory]
    [InlineData("en", HanStyle.SimplifiedChinese)]
    [InlineData("zh-Hans", HanStyle.SimplifiedChinese)]
    [InlineData("zh-Hant", HanStyle.TraditionalChinese)]
    [InlineData("zh-TW", HanStyle.TraditionalChinese)]
    [InlineData("ja", HanStyle.Japanese)]
    [InlineData("ko-KR", HanStyle.Korean)]
    public void Han_characters_take_the_forms_of_the_UI_language(string culture, HanStyle expected) =>
        Assert.Equal(expected, ViewerCommand.HanStyleFor(CultureInfo.GetCultureInfo(culture)));

    [AvaloniaFact]
    public void The_default_font_family_is_Inter()
    {
        var fonts = FontManager.Current;

        Assert.Equal("Inter", fonts.DefaultFontFamily.Name);
        Assert.True(fonts.TryGetGlyphTypeface(new Typeface(FontFamily.Default), out var glyphs));
        Assert.Equal("Inter", glyphs.FamilyName);
    }

    /// <summary>
    /// A character Inter lacks is drawn from whatever fallback font the platform
    /// picks, which differs between macOS, Windows and Linux (on Linux a "▾"
    /// came out as a stack of bars). UI text uses only characters Inter has.
    /// </summary>
    [AvaloniaFact]
    public void Every_UI_string_uses_only_characters_Inter_has()
    {
        Assert.True(FontManager.Current.TryGetGlyphTypeface(new Typeface(FontFamily.Default), out var inter));
        var resources = new ResourceManager("EncDotNet.S100.Viewer.Resources.Strings", typeof(ViewerCommand).Assembly)
            .GetResourceSet(CultureInfo.InvariantCulture, createIfNotExists: true, tryParents: true);
        Assert.NotNull(resources);

        var missing = new List<string>();
        foreach (DictionaryEntry entry in resources)
        {
            if (entry.Value is not string text)
                continue;
            foreach (var rune in text.EnumerateRunes())
            {
                if (rune.Value < 0x80 || Rune.IsControl(rune) || Rune.IsWhiteSpace(rune))
                    continue;
                if (!inter.CharacterToGlyphMap.ContainsGlyph(rune.Value))
                    missing.Add($"{entry.Key}: U+{rune.Value:X4} '{rune}'");
            }
        }

        Assert.Empty(missing);
    }
}
