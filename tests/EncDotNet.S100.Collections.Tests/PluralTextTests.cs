using System.Collections;
using System.Globalization;
using System.Resources;
using EncDotNet.S100.Collections.Library;

namespace EncDotNet.S100.Collections.Tests;

/// <summary>Plural forms by language (#2247).</summary>
public class PluralTextTests
{
    [Theory]
    [InlineData("en", "other", 0, 2, 11, 21)]
    [InlineData("en", "one", 1, -1)]
    [InlineData("de", "one", 1)]
    [InlineData("fr", "one", 0, 1)]
    [InlineData("fr-CA", "other", 2, 21)]
    [InlineData("pt-BR", "one", 0, 1)]
    [InlineData("pt-PT", "other", 0, 2)]
    [InlineData("pl", "one", 1)]
    [InlineData("pl", "few", 2, 4, 22, 104)]
    [InlineData("pl", "many", 0, 5, 12, 14, 21, 112)]
    [InlineData("ru", "one", 1, 21, 101)]
    [InlineData("ru", "few", 2, 24)]
    [InlineData("ru", "many", 0, 5, 11, 12, 111)]
    [InlineData("hr", "one", 1, 21)]
    [InlineData("hr", "other", 0, 5, 11)]
    [InlineData("cs", "few", 2, 4)]
    [InlineData("cs", "other", 0, 5, 22)]
    [InlineData("sl", "two", 2, 102)]
    [InlineData("sl", "few", 3, 104)]
    [InlineData("lt", "one", 1, 21)]
    [InlineData("lt", "few", 2, 29)]
    [InlineData("lt", "other", 0, 10, 11, 19)]
    [InlineData("lv", "zero", 0, 10, 11, 20)]
    [InlineData("lv", "one", 1, 21)]
    [InlineData("ro", "few", 0, 2, 19, 101)]
    [InlineData("ro", "other", 20, 100)]
    [InlineData("ar", "zero", 0)]
    [InlineData("ar", "two", 2)]
    [InlineData("ar", "few", 3, 10, 103)]
    [InlineData("ar", "many", 11, 99)]
    [InlineData("ar", "other", 100, 102)]
    [InlineData("he", "two", 2)]
    [InlineData("ja", "other", 0, 1, 2)]
    public void Numbers_take_their_languages_category(string language, string category, params int[] counts)
        => Assert.All(counts, n => Assert.Equal(category, PluralRules.Category(n, CultureInfo.GetCultureInfo(language))));

    [Theory]
    [InlineData("en", 1, "1 cell in A")]
    [InlineData("en", 3, "3 cells in A")]
    [InlineData("pl", 1, "1 komórka w A")]
    [InlineData("pl", 3, "3 komórki w A")]
    [InlineData("pl-PL", 3, "3 komórki w A")]
    // Polish has no "many" form here, so its own "other" stands in.
    [InlineData("pl", 5, "5 komórek w A")]
    // Untranslated: English text by the English rule, though French counts 0 as "one".
    [InlineData("fr", 0, "0 cells in A")]
    public void The_text_follows_the_number(string language, int count, string expected)
        => Assert.Equal(expected, new PluralText(new Table(), "Cells", CultureInfo.GetCultureInfo(language)).Format(count, "A"));

    [Fact]
    public void The_pseudo_language_uses_the_English_forms()
    {
        var text = new PluralText(new Table(), "Cells", CultureInfo.GetCultureInfo(PseudoLanguage.CultureName));

        Assert.StartsWith("[1 ", text.Format(1, "A"), StringComparison.Ordinal);
        Assert.NotEqual(text.Format(1, "A").Length, text.Format(2, "A").Length);
    }

    // Looking up a string makes the resource manager keep the English table
    // for a language it has none for. English text still has to follow the
    // English rule (Russian counts 21 as "one"), and to be accented in the
    // made-up language.
    [Theory]
    [InlineData("ru")]
    [InlineData(PseudoLanguage.CultureName)]
    public void A_language_without_a_table_uses_the_English_forms_after_a_lookup(string language)
    {
        var culture = CultureInfo.GetCultureInfo(language);
        Assert.NotNull(LibraryText.Find("Library_Tag_Queued", culture));

        var english = LibraryText.Plural("Library_StatusLine_Updates", CultureInfo.InvariantCulture).Format(21);

        Assert.Equal(PseudoLanguage.Localize(english, culture), LibraryText.Plural("Library_StatusLine_Updates", culture).Format(21));
    }

    [Fact]
    public void A_missing_text_shows_its_name()
        => Assert.Equal("Missing", new PluralText(new Table(), "Missing", CultureInfo.InvariantCulture).Format(1));

    /// <summary>English and Polish forms, without satellite assemblies.</summary>
    private sealed class Table : ResourceManager
    {
        private static readonly ResourceSet English = new(new Reader(new()
        {
            ["Cells_one"] = "{0} cell in {1}",
            ["Cells_other"] = "{0} cells in {1}",
        }));

        private static readonly ResourceSet Polish = new(new Reader(new()
        {
            ["Cells_one"] = "{0} komórka w {1}",
            ["Cells_few"] = "{0} komórki w {1}",
            ["Cells_other"] = "{0} komórek w {1}",
        }));

        public override ResourceSet? GetResourceSet(CultureInfo culture, bool createIfNotExists, bool tryParents)
            => culture.Name == "pl" ? Polish : null;

        public override string? GetString(string name, CultureInfo? culture) => English.GetString(name);
    }

    private sealed class Reader(Dictionary<string, object> entries) : IResourceReader
    {
        public IDictionaryEnumerator GetEnumerator() => entries.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        public void Close()
        {
        }

        public void Dispose()
        {
        }
    }
}
