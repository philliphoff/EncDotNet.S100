using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Core.Tests;

/// <summary>
/// The ordered chart-text languages (S-101 PC 2.1.0 <c>PreferredLanguage</c>)
/// and ISO 639-2 code normalisation (design note
/// <c>catalogue-versions-ux.md</c> D14).
/// </summary>
public sealed class PreferredLanguagesTests
{
    [Theory]
    [InlineData("fra", "fra")]
    [InlineData(" FRE ", "fra")]
    [InlineData("ger", "deu")]
    [InlineData("chi", "zho")]
    [InlineData("dut", "nld")]
    [InlineData("eng", "eng")]
    public void Codes_are_normalised_to_the_terminology_code(string typed, string expected)
    {
        Assert.True(LanguageCodes.TryNormalize(typed, out var code));
        Assert.Equal(expected, code);
        Assert.True(LanguageCodes.IsKnown(typed));
    }

    [Theory]
    [InlineData("")]
    [InlineData("fr")]
    [InlineData("fran")]
    [InlineData("f1a")]
    public void Anything_but_three_letters_is_refused(string typed)
    {
        Assert.False(LanguageCodes.TryNormalize(typed, out var code));
        Assert.Empty(code);
        Assert.False(LanguageCodes.IsKnown(typed));
    }

    [Fact]
    public void Three_letters_that_name_no_language_are_not_known()
    {
        Assert.True(LanguageCodes.TryNormalize("qqq", out _));
        Assert.False(LanguageCodes.IsKnown("qqq"));
        Assert.Equal("fra", LanguageCodes.TerminologyFor("FRE"));
        Assert.Null(LanguageCodes.TerminologyFor("fra"));
    }

    [Fact]
    public void A_list_keeps_order_drops_repeats_and_compares_by_value()
    {
        var languages = PreferredLanguages.Of("fre", "eng", "fra", "", null);

        Assert.Equal(["fra", "eng"], languages);
        Assert.Equal("fra", languages.First);
        Assert.Equal("fra,eng", languages.ToString());
        Assert.Equal(PreferredLanguages.Of("fra", "eng"), languages);
        Assert.Equal(PreferredLanguages.Of("fra", "eng").GetHashCode(), languages.GetHashCode());
        Assert.NotEqual(PreferredLanguages.Of("eng", "fra"), languages);
        Assert.Same(PreferredLanguages.Empty, PreferredLanguages.Of());
        Assert.Null(PreferredLanguages.Empty.First);
        Assert.Throws<ArgumentException>(() => PreferredLanguages.Of("french"));
    }

    [Fact]
    public void Parse_reads_what_ToString_writes_and_mariner_settings_keep_value_equality()
    {
        Assert.True(PreferredLanguages.TryParse(" fra , ger ", out var parsed));
        Assert.Equal(PreferredLanguages.Of("fra", "deu"), parsed);
        Assert.True(PreferredLanguages.TryParse(parsed.ToString(), out var again));
        Assert.Equal(parsed, again);
        Assert.False(PreferredLanguages.TryParse("fra,french", out _));

        Assert.Equal(
            MarinerSettings.Default with { PreferredLanguages = PreferredLanguages.Of("fra") },
            MarinerSettings.Default with { PreferredLanguages = PreferredLanguages.Of("FRE") });
    }

    [Theory]
    [InlineData("zho", "eng,zho", 1)]
    [InlineData("ZHO", "eng,zho", 1)]
    [InlineData("zho", "eng,und", 1)]        // und stands for the national language
    [InlineData("zho,eng", "eng,und", 1)]    // … ahead of English ranked lower
    [InlineData("eng,zho", "eng,und", 0)]
    [InlineData("zho,jpn", "und,jpn", 1)]    // a label beats und
    [InlineData("eng", "und", -1)]
    [InlineData("jpn", "eng,zho", -1)]
    [InlineData("", "eng,und", -1)]
    public void BestMatch_ReadsUndAsNationalText(string preferred, string languages, int expected)
    {
        Assert.True(PreferredLanguages.TryParse(preferred, out var list));

        Assert.Equal(expected, list.BestMatch(languages.Split(',')));
    }
}
