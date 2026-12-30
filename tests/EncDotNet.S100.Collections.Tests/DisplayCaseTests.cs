using System.Globalization;
using EncDotNet.S100.Collections.Library;

namespace EncDotNet.S100.Collections.Tests;

/// <summary>Capitals by the language of the text (#2252).</summary>
public class DisplayCaseTests
{
    [Theory]
    [InlineData("en", "Shipping line", "SHIPPING LINE")]
    [InlineData("tr", "Gemi bilgisi", "GEMİ BİLGİSİ")]
    [InlineData("tr", "Kıyı", "KIYI")]
    [InlineData("el", "Ύψος πλοίου", "ΥΨΟΣ ΠΛΟΙΟΥ")]
    [InlineData("el", "Προϊόντα", "ΠΡΟΪΟΝΤΑ")]
    [InlineData("el", "Café S-101", "CAFÉ S-101")]
    [InlineData("cs", "Příliv", "PŘÍLIV")]
    [InlineData("en", "", "")]
    public void Capitals_follow_the_language(string language, string text, string expected)
        => Assert.Equal(expected, DisplayCase.ToUpper(text, CultureInfo.GetCultureInfo(language)));

    [Fact]
    public void The_first_letter_follows_the_language()
    {
        var turkish = CultureInfo.GetCultureInfo("tr");
        Assert.Equal("İlk", DisplayCase.UpperFirst("ilk", turkish));
        Assert.Equal("ılık", DisplayCase.LowerFirst("Ilık", turkish));
        Assert.Equal("endet in 5 Tagen", DisplayCase.LowerFirst("Endet in 5 Tagen", CultureInfo.GetCultureInfo("de")));
        Assert.Equal("", DisplayCase.UpperFirst("", turkish));
        Assert.Equal("", DisplayCase.LowerFirst("", turkish));
    }

    [Fact]
    public void The_language_is_the_texts_and_not_the_one_for_numbers()
    {
        var (culture, uiCulture) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            Assert.Equal("SHIP", DisplayCase.ToUpper("ship"));
            Assert.Equal("SHIP", new LibraryDetailGroup("Ship", []).Header);
            Assert.Equal("Inland", NavigationPurposes.Name("inland"));

            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("tr");
            Assert.Equal("GEMİ", new LibraryDetailGroup("Gemi", []).Header);
            Assert.Equal("Inland", NavigationPurposes.Name("inland"));
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (culture, uiCulture);
        }
    }
}
