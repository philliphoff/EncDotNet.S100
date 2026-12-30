using System.Globalization;
using EncDotNet.S100.Collections.Library;

namespace EncDotNet.S100.Collections.Tests;

/// <summary>The made-up language that shows which text isn't localizable or doesn't fit (#2246).</summary>
public sealed class PseudoLanguageTests
{
    private static readonly CultureInfo Pseudo = CultureInfo.GetCultureInfo(PseudoLanguage.CultureName);

    [Theory]
    [InlineData("Settings", "[Šéţţîñĝš ~~~]")]
    [InlineData("OK", "[ÖĶ~]")]
    [InlineData("{0:0.0} nm of {{1}}", "[{0:0.0} ñm öf {{1}} ~]")]
    [InlineData("See https://example.test/a or b", "[Šéé https://example.test/a öŕ b ~~]")]
    public void Localize_accents_lengthens_and_keeps_format_items(string english, string expected)
        => Assert.Equal(expected, PseudoLanguage.Localize(english, Pseudo));

    [Theory]
    [InlineData("")]
    [InlineData("{0} · {1}")]
    [InlineData("{0:dd MMM HH:mm}")]
    public void Localize_leaves_text_without_letters(string english)
        => Assert.Equal(english, PseudoLanguage.Localize(english, Pseudo));

    [Fact]
    public void Localize_leaves_other_cultures()
        => Assert.Equal("Settings", PseudoLanguage.Localize("Settings", CultureInfo.GetCultureInfo("fr-FR")));

    [Fact]
    public void Localize_groups_the_extra_length_so_that_it_wraps()
    {
        Assert.EndsWith("x ~~~~~ ~~~~~]", PseudoLanguage.Localize(new string('x', 30), Pseudo), StringComparison.Ordinal);
        Assert.EndsWith("x ~~~~~~]", PseudoLanguage.Localize(new string('x', 17), Pseudo), StringComparison.Ordinal);
    }

    [Fact]
    public void Library_text_follows_the_culture()
    {
        var english = LibraryText.Find("Library_Tag_Queued", CultureInfo.InvariantCulture);
        Assert.NotNull(english);
        Assert.Equal(PseudoLanguage.Localize(english, Pseudo), LibraryText.Find("Library_Tag_Queued", Pseudo));
        Assert.NotEqual(english, LibraryText.Find("Library_Tag_Queued", Pseudo));
        Assert.Null(LibraryText.Find("No_Such_Key", Pseudo));
    }
}
