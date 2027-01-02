using System.Globalization;
using EncDotNet.S100.Collections.KnownSources;
using EncDotNet.S100.Collections.Library;
using EncDotNet.S100.Collections.Weather;

namespace EncDotNet.S100.Collections.Tests;

/// <summary>The words of the built-in online catalogues in the UI's language, and English where they're kept (#2253).</summary>
public sealed class KnownSourceTextTests : IDisposable
{
    private readonly CultureInfo _before = CultureInfo.CurrentUICulture;

    public KnownSourceTextTests() => CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(PseudoLanguage.CultureName);

    public void Dispose() => CultureInfo.CurrentUICulture = _before;

    private static KnownCatalogueSource Known(string id) => KnownCatalogueSources.Find(id) ?? throw new InvalidOperationException(id);

    private static LibraryCollection In(CollectionSource source, string name = "Mine") => new(
        new DatasetCollection(Guid.NewGuid(), name, [source], DateTimeOffset.UnixEpoch),
        [new LibrarySource(source, null, LibrarySourceState.Ready)]);

    private static string NameIn(LibraryCollection collection) => LibraryNodeText.SourceName(collection.Sources[0], collection);

    private static bool IsTranslated(string? text) => text is not null && text.StartsWith('[') && text.EndsWith(']');

    /// <summary>Names of services and models with no words to translate.</summary>
    private static readonly string[] NamesOnly = ["GFS", "GFS-Wave"];

    [Fact]
    public void Every_word_of_the_built_in_list_can_be_translated()
    {
        var texts = KnownCatalogueSources.All.SelectMany(s => new[] { s.Name, s.Note }
            .Concat(s.Region)
            .Concat(s.Models.Select(m => m.Name))
            .Concat(s.Weather is { } w ? w.Parameters.SelectMany(p => new[] { p.Name, p.Level }).Concat(w.Datasets.Select(d => d.Name)).Append(w.ModelName) : []))
            .OfType<string>()
            .Append(KnownCatalogueSources.SecomRegistryRegion)
            .Except(NamesOnly)
            .ToArray();

        Assert.True(texts.Length > 100);
        Assert.DoesNotContain(texts, t => !IsTranslated(KnownSourceText.Of(t)));
        // And back: no entry is left over from a text the list no longer has.
        var unused = LibraryText.EnglishEntries("KnownSource_").Select(e => e.Value)
            .Except(texts).Except(KnownCatalogueSources.All.Select(s => s.Provider));
        Assert.Empty(unused);
    }

    [Fact]
    public void An_organisations_name_stays_and_the_list_itself_is_English()
    {
        var noaa = Known("noaa-enc");

        Assert.Equal("NOAA Office of Coast Survey", KnownSourceText.Provider(noaa));
        Assert.True(IsTranslated(KnownSourceText.Provider(Known("chartcatalogs-at-ienc"))));
        Assert.Equal("NOAA ENC — all U.S. waters", noaa.Name);
        Assert.Equal(noaa.Name, LibraryText.InEnglish(() => KnownSourceText.Name(noaa)));
    }

    [Fact]
    public void A_catalogue_the_user_added_keeps_its_words()
    {
        var mine = KnownCatalogueSources.FromUrl(new Uri("https://charts.example.test/catalog.xml"), KnownCatalogueFormat.NoaaEnc, "Europe");

        Assert.Equal("Europe", KnownSourceText.Name(mine));
        Assert.Equal("charts.example.test", KnownSourceText.Provider(mine));
        Assert.Null(KnownSourceText.Note(mine));
    }

    [Fact]
    public void A_source_saved_under_the_catalogues_name_is_shown_translated_and_a_users_name_is_not()
    {
        var known = Known("usace-ienc-rivers");
        var saved = new UsaceIencFeedSource(Guid.NewGuid(), known.Name, known.CatalogUri, UsaceIencFilter.All);

        Assert.Equal(KnownSourceText.Name(known), NameIn(In(saved)));
        Assert.Equal(known.Name, LibraryText.InEnglish(() => NameIn(In(saved))));
        Assert.Equal("Ohio River", NameIn(In(saved with { DisplayName = "Ohio River" })));
        Assert.Equal(known.Name, saved.DisplayName);
    }

    [Fact]
    public async Task Adding_a_catalogue_saves_its_English_name_and_suggests_a_translated_collection_name()
    {
        var known = Known("noaa-nomads-gfswave");
        var draft = LibrarySourceDraft.ForCatalogue(known, new LibraryCatalogueReaders
        {
            Weather = (_, _) => Task.FromResult(new WeatherServiceSummary(DateTimeOffset.UnixEpoch, 1)),
        })!;
        Assert.Null(await draft.LoadAsync(TestContext.Current.CancellationToken));

        Assert.True(IsTranslated(draft.Title));
        Assert.Equal(draft.Title, draft.SuggestedName);
        Assert.Equal(known.Name, draft.Build().DisplayName);
        Assert.All(draft.Groups.Single(g => g.Options.Any(o => o.Value.StartsWith(":HTSGW", StringComparison.Ordinal))).Options,
            o => Assert.True(IsTranslated(o.Label), o.Label));
    }

    [Fact]
    public void A_weather_items_title_is_translated_and_a_providers_is_not()
    {
        var known = Known("hycom-ncss-currents");
        var service = known.Weather!;
        var feed = new WeatherFeedSource(Guid.NewGuid(), null, known.CatalogUri, service, new WeatherSelection([], [], null, [], []));
        var dataset = service.Datasets[0].Name;
        var item = new CollectionItem { Key = "k", ProductSpec = "NetCDF", Name = "k", Location = new LocalItemLocation("/tmp", "k.nc", [], null), Title = dataset };

        string? Title(string title, CollectionSource source, string? pinned = null) => KnownSourceText.ItemTitle(
            item with { Title = title, Properties = pinned is null ? item.Properties : new Dictionary<string, string> { [WeatherRuns.PinnedProperty] = pinned } }, source);

        Assert.True(IsTranslated(Title(dataset, feed)));
        var west = Title(dataset + WeatherFeedIndexer.WestTitleSuffix, feed);
        Assert.True(IsTranslated(west));
        Assert.Contains(KnownSourceText.Of(dataset), west, StringComparison.Ordinal);
        Assert.Equal(KnownSourceText.Of(service.ModelName!) + " 2027-01-01 00Z", Title(service.ModelName + " 2027-01-01 00Z", feed, "true"));
        Assert.Equal("A provider's own title", Title("A provider's own title", feed));
        Assert.Equal("Europe", Title("Europe", new LocalFolderSource(Guid.NewGuid(), null, "/tmp")));
        Assert.Equal(dataset + WeatherFeedIndexer.WestTitleSuffix,
            LibraryText.InEnglish(() => Title(dataset + WeatherFeedIndexer.WestTitleSuffix, feed)));
    }
}
