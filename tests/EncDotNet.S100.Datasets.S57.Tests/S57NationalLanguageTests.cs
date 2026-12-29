using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Datasets.S57.Tests;

public sealed class S57NationalLanguageTests
{
    [Theory]
    [InlineData(70, "zho")]   // China
    [InlineData(72, "zho")]   // Hong Kong
    [InlineData(260, "jpn")]  // Japan
    [InlineData(190, "ell")]  // Greece
    [InlineData(170, "fra")]  // France
    public void Agency_settles_the_language(int agency, string expected)
        => Assert.Equal(expected, S57NationalLanguage.ForAgency(agency));

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(30)]    // Belgium: Dutch, French, German
    [InlineData(50)]    // Canada: French, but Inuktitut names too
    [InlineData(540)]   // United Kingdom: charts other countries' waters
    [InlineData(550)]   // United States: Hawaiian names
    [InlineData(65534)] // unknown producer
    public void Other_agencies_leave_it_undetermined(int? agency)
        => Assert.Equal("und", S57NationalLanguage.ForAgency(agency));

    /// <summary>A preferred language is held as its terminology code, so any other would never match.</summary>
    [Fact]
    public void Every_language_is_a_terminology_code_the_runtime_knows()
    {
        var languages = Enumerable.Range(0, 65536).Select(a => S57NationalLanguage.ForAgency(a)).Distinct().Where(l => l != "und").ToList();

        Assert.NotEmpty(languages);
        Assert.All(languages, language =>
        {
            Assert.True(LanguageCodes.TryNormalize(language, out var normalized));
            Assert.Equal(language, normalized);
            Assert.True(LanguageCodes.IsKnown(language), language);
        });
    }
}
