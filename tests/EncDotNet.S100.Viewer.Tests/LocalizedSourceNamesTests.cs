using System.Globalization;
using EncDotNet.S100.Collections;
using EncDotNet.S100.Collections.KnownSources;
using EncDotNet.S100.Collections.Library;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Mcp;
using EncDotNet.S100.Viewer.Library;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Sources;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>Online catalogues, live sources and MCP toolsets in the app's language (#2253); names the user gave stay.</summary>
[Collection(nameof(ProductRegistryDefaultCollection))]
public sealed class LocalizedSourceNamesTests : IDisposable
{
    private readonly CultureInfo _before = Strings.Culture;
    private readonly CultureInfo _threadBefore = CultureInfo.CurrentUICulture;

    public LocalizedSourceNamesTests()
    {
        Strings.Culture = CultureInfo.GetCultureInfo("qps-ploc");
        CultureInfo.CurrentUICulture = Strings.Culture;
    }

    public void Dispose()
    {
        Strings.Culture = _before;
        CultureInfo.CurrentUICulture = _threadBefore;
    }

    private static bool IsTranslated(string? text) => text is not null && text.StartsWith('[') && text.EndsWith(']');

    [Fact]
    public void The_directory_shows_translated_words_keeps_its_order_and_finds_English_names()
    {
        var vm = TestCatalogueDirectory.Create(KnownCatalogueSources.All);

        Assert.All(vm.Entries, e => Assert.True(IsTranslated(e.Name), e.Name));
        Assert.All(vm.Entries.Where(e => e.HasNote), e => Assert.True(IsTranslated(e.Note), e.Note));
        Assert.All(vm.Entries, e => Assert.True(IsTranslated(e.Place), e.Place));
        Assert.Equal("noaa-enc", vm.Entries[0].Source.Id);
        Assert.StartsWith("NOAA Office of Coast Survey · [", vm.Entries[0].ProviderAndPlace, StringComparison.Ordinal);
        Assert.All(vm.Rows.Where(r => r.IsHeaderText), r => Assert.StartsWith("[", r.GroupTitle, StringComparison.Ordinal));

        var austria = vm.Entries.Single(e => e.Source.Id == "chartcatalogs-at-ienc");
        Assert.True(austria.Matches("Danube"));
        Assert.True(austria.Matches("europe"));
        Assert.True(austria.Matches(austria.Place!));
    }

    [Fact]
    public void A_live_source_is_shown_translated_and_known_by_its_English_name()
    {
        var entry = DatasetEntry.ForSource(S100Sources.NdbcObservations);

        Assert.Equal("NDBC observations", entry.DisplayName);
        Assert.True(IsTranslated(entry.ShownName));
        Assert.Equal("NDBC observations", Strings.InEnglish(() => entry.ShownName));
        Assert.Equal("europe.000", new DatasetEntry("/tmp/europe.000", "S-101").ShownName);
    }

    [Fact]
    public void A_live_feed_the_user_renamed_keeps_its_name()
    {
        var feed = new LiveFeedSource(Guid.NewGuid(), S100Sources.NdbcObservations.DisplayName, S100Sources.NdbcObservationsId);

        Assert.True(IsTranslated(NameOf(feed)));
        Assert.Equal("NDBC observations", Strings.InEnglish(() => NameOf(feed)));
        Assert.Equal("Buoys", NameOf(feed with { DisplayName = "Buoys" }));

        static string NameOf(LiveFeedSource feed)
        {
            var source = new LibrarySource(feed, null, LibrarySourceState.Ready);
            return LibrarySourceNames.NameOf(source, new LibraryCollection(
                new DatasetCollection(Guid.NewGuid(), "Live feeds", [feed], DateTimeOffset.UnixEpoch), [source]));
        }
    }

    [Fact]
    public void A_live_sources_settings_are_translated()
    {
        foreach (var field in SourceOptionsForm.Fields(S100Sources.AisStream))
        {
            var option = new LiveFeedOptionViewModel(field, string.Empty, hasSavedSecret: false, environmentSet: false);
            Assert.True(IsTranslated(option.Name), option.Name);
            Assert.True(IsTranslated(option.Description), option.Description);
        }

        var input = Assert.Single(SourceOptionsForm.Fields(S100Sources.NmeaWeather), f => f.Required);
        Assert.Contains(Services.LocalizedText.OfSource(input.Label), SourceStatus.NeedsSettings(input).Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_toolset_has_a_translated_summary_and_its_name_stays()
    {
        foreach (var toolset in McpToolsets.All)
        {
            var option = new McpToolsetOptionViewModel(toolset, isEnabled: true, () => { });
            Assert.True(IsTranslated(option.Summary), toolset.Name);
            Assert.Equal(toolset.Name, option.Name);
            // The English the app shows is what a client is told.
            Assert.Equal(toolset.Summary, Strings.InEnglish(() => Strings.McpToolsetSummary(toolset.Name)));
        }
    }
}
