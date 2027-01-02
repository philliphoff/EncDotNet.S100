using System.Globalization;
using EncDotNet.S100.Collections.Library;
using EncDotNet.S100.Collections.Manifests;
using EncDotNet.S100.Core;

namespace EncDotNet.S100.Collections.Tests;

/// <summary>
/// The Library's shared text (#792): item tags and details, and node kind tags,
/// names and status lines, as every host reports them. The viewer's Library
/// tests cover the same text through its view models.
/// </summary>
public sealed class LibraryTextTests
{
    private static readonly Guid SourceId = Guid.NewGuid();

    private static CollectionItem Item(int? edition = null, ItemLocation? location = null) => new()
    {
        Key = "US5CA5HI",
        ProductSpec = "S-57",
        Name = "US5CA5HI",
        Edition = edition,
        Bounds = new GeoBounds(37.5, -122.5, 37.75, -122.25),
        Location = location ?? new RemoteItemLocation(new Uri("https://charts.example.test/ENCs/US5CA5HI.zip"), SizeBytes: 1_700_000),
        Properties = new Dictionary<string, string> { ["riverMiles"] = "12" },
    };

    private static LibrarySource Source(LibrarySourceState state = LibrarySourceState.Ready, params CollectionItem[] items) =>
        new(new NoaaEncFeedSource(SourceId, null, new Uri("https://charts.example.test/catalog.xml"), NoaaEncFilter.All),
            new SourceIndex(SourceId, DateTimeOffset.UnixEpoch, null, items, []),
            state);

    private static LibraryCollection Collection(LibrarySource source) =>
        new(new DatasetCollection(Guid.NewGuid(), "Bay", [source.Definition], DateTimeOffset.UnixEpoch), [source]);

    [Fact]
    public void Resources_load_and_unknown_keys_fall_back()
    {
        Assert.False(string.IsNullOrEmpty(LibraryText.Find("Library_Tag_Queued")));
        Assert.False(string.IsNullOrEmpty(LibraryText.SpecDisplayName("S-101")));
        Assert.Null(LibraryText.Find("No_Such_Key"));
    }

    [Fact]
    public void Text_is_read_in_English_only_inside_the_call()
    {
        var before = CultureInfo.CurrentUICulture;
        try
        {
            var host = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("qps-ploc");

            var english = LibraryText.InEnglish(() => LibraryText.Find("Library_Tag_Queued"));

            Assert.Equal(LibraryText.Find("Library_Tag_Queued", LibraryText.English), english);
            Assert.NotEqual(LibraryText.Find("Library_Tag_Queued"), english);
            Assert.Throws<InvalidOperationException>(() => LibraryText.InEnglish<string>(() => throw new InvalidOperationException()));
            Assert.Same(host, CultureInfo.CurrentUICulture);
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }

    [Theory]
    [InlineData("signature", "valid")]
    [InlineData("signature", "invalid")]
    [InlineData("signature", "unsigned")]
    [InlineData("signature", "not checked (unknown algorithm)")]
    [InlineData("signature", "not checked (data encrypted)")]
    [InlineData("signature", "trusted")]
    [InlineData("signature", "trusted (MCP root)")]
    [InlineData("signature", "signer not trusted")]
    [InlineData("signature", "signer trust not checked")]
    [InlineData("signature", "signer certificate revoked")]
    [InlineData("signature", "revocation not checked")]
    [InlineData("signature", "signer certificate expired")]
    [InlineData("protection", "encrypted")]
    [InlineData("contents", "no current datasets: every dataset in it is cancelled")]
    [InlineData("bulletin", "forecast")]
    [InlineData("bulletin", "analysis")]
    [InlineData("basin", "Atlantic")]
    [InlineData("basin", "East Pacific")]
    [InlineData("basin", "Central Pacific")]
    public void A_value_the_Library_words_is_saved_in_English_and_shown_in_the_host_s_language(string key, string saved)
    {
        Assert.Equal(saved, LibraryText.InEnglish(() => LibraryTextFormat.PropertyValue(key, saved)));
        InPseudo(() => Assert.StartsWith("[", LibraryTextFormat.PropertyValue(key, saved), StringComparison.Ordinal));
    }

    [Fact]
    public void Several_signature_results_are_each_translated_and_other_values_stay_as_they_are() => InPseudo(() =>
    {
        var shown = LibraryTextFormat.PropertyValue("signature", "valid · trusted (MCP root) · revocation not checked").Split(" · ");

        Assert.Equal(3, shown.Length);
        Assert.All(shown, part => Assert.StartsWith("[", part, StringComparison.Ordinal));
        Assert.Contains("MCP root", shown[1], StringComparison.Ordinal);
        Assert.Equal("valid", LibraryTextFormat.PropertyValue("description", "valid"));
    });

    [Theory]
    [InlineData("navigationPurpose", "Navigation purpose")]
    [InlineData("secomVersion", "Secom version")]
    [InlineData("signature", "Signature")]
    [InlineData("intensityKnots", "Intensity knots")]
    [InlineData("validTo", "Valid to")]
    public void A_field_s_name_is_translated_and_its_English_is_as_before(string key, string english)
    {
        Assert.Equal(english, LibraryText.InEnglish(() => LibraryTextFormat.PropertyLabel(key)));
        InPseudo(() => Assert.StartsWith("[", LibraryTextFormat.PropertyLabel(key), StringComparison.Ordinal));
    }

    [Fact]
    public async Task What_s_wrong_with_a_manifest_is_shown_in_the_host_s_language_and_its_error_stays_English()
    {
        var path = Path.Combine(Path.GetTempPath(), $"manifest-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(path, "{ \"format\": \"encdotnet-s100-collection\", \"version\": 1, \"name\": \"X\", \"groups\": [] }", TestContext.Current.CancellationToken);
        try
        {
            var error = Assert.Throws<CollectionManifestException>(() => CollectionManifest.ReadFile(path));
            var english = Assert.Single(error.Problems, p => p.Path == "groups");

            Assert.Equal("groups: at least one group is required.", english.ToString());
            InPseudo(() => Assert.StartsWith("groups: [", LibraryText.Get(english.ToText()), StringComparison.Ordinal));
            InPseudo(() => Assert.Equal("groups: at least one group is required.", english.ToString()));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static void InPseudo(Action check)
    {
        var before = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("qps-ploc");
            check();
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }

    [Fact]
    public void An_outdated_item_is_tagged_with_the_edition_online()
    {
        var item = Item(edition: 46);
        var tags = LibraryItemText.Tags(new LibraryItemTextInput(item, Source(), LibraryAvailability.Outdated, item));

        var tag = Assert.Single(tags);
        Assert.Equal(LibraryTagKind.Update, tag.Kind);
        Assert.Contains("46", tag.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_failed_download_is_tagged_and_its_error_detailed()
    {
        var item = Item();
        var failed = new LibraryDownloadItemStatus(LibraryDownloadItemState.Failed, 0, null, new CodedError(ConnectionErrors.ServerError, "charts.example.com", "503 ServiceUnavailable"));
        var input = new LibraryItemTextInput(item, Source(), LibraryAvailability.Online, item) { Download = failed };

        Assert.Contains(LibraryItemText.Tags(input), t => t.Kind == LibraryTagKind.Failed);
        var source = LibraryItemText.Details(input).Single(g => g.Fields.Any(f => f.Value.Contains("503 ServiceUnavailable. (SND3009)", StringComparison.Ordinal)));
        Assert.Contains(source.Fields, f => f.Label == "River miles" && f.Value == "12");
    }

    [Fact]
    public void Details_group_product_coverage_and_source()
    {
        var item = Item(edition: 3);
        var groups = LibraryItemText.Details(new LibraryItemTextInput(item, Source(), LibraryAvailability.Online, item) { CollectionName = "Bay" });

        Assert.Equal(3, groups.Count);  // no Forecast group for a chart
        Assert.All(groups, g => Assert.NotEmpty(g.Fields));
        Assert.Contains(groups.SelectMany(g => g.Fields), f => f.Value == "37°45.000'N  122°15.000'W" && f.IsMono);
        Assert.Contains(groups.SelectMany(g => g.Fields), f => f.CopyValue == "https://charts.example.test/ENCs/US5CA5HI.zip");
    }

    [Fact]
    public void A_live_feed_that_needs_settings_says_so()
    {
        var feed = new LiveFeedSource(Guid.NewGuid(), null, "ais.aisstream");
        var source = new LibrarySource(feed, null, LibrarySourceState.Ready);
        var collection = new LibraryCollection(new DatasetCollection(Guid.NewGuid(), "Live feeds", [feed], DateTimeOffset.UnixEpoch), [source]);
        var needs = new Indexing.FeedHealth(DateTimeOffset.UnixEpoch, null, DateTimeOffset.UnixEpoch, null) { Needs = "Key needed" };

        Assert.Equal(("Key needed", LibraryNodeStatusKind.Warning),
            LibraryNodeText.Status(new LibraryNodeStatusInput(collection, [source]) { Health = _ => needs }));
        Assert.Equal((null, LibraryNodeStatusKind.None),
            LibraryNodeText.Status(new LibraryNodeStatusInput(collection, [source]) { Health = _ => null }));
    }

    [Fact]
    public void Nodes_are_named_tagged_and_given_a_status()
    {
        var source = Source(LibrarySourceState.Indexing);
        var collection = Collection(source);

        Assert.Equal("WEB", LibraryNodeText.KindOf(source.Definition));
        Assert.Equal("WEB", LibraryNodeText.KindOf(collection));
        Assert.Equal(LibraryText.Find("Library_NoaaFeed"), LibraryNodeText.SourceName(source, collection));

        var (line, kind) = LibraryNodeText.Status(new LibraryNodeStatusInput(collection, collection.Sources));
        Assert.Equal(LibraryNodeStatusKind.Busy, kind);
        Assert.Equal(LibraryText.Find("Library_Status_Indexing"), line);
    }

    [Fact]
    public void A_shared_feed_url_keeps_only_the_end_of_its_token()
    {
        Assert.Equal(
            "http://bridge-pc:8100/••••3f9a/feed.json",
            LibraryTextFormat.MaskToken(new Uri("http://bridge-pc:8100/0123456789abcdef3f9a/feed.json")));
    }

    [Fact]
    public void Every_declared_item_status_has_its_own_text()
    {
        Assert.Null(LibraryItemText.ItemStatus(CollectionItemStatus.Unknown));
        foreach (var status in Enum.GetValues<CollectionItemStatus>().Where(s => s != CollectionItemStatus.Unknown))
        {
            Assert.NotNull(LibraryText.Find($"Library_ItemStatus_{status}"));
            Assert.Equal(LibraryText.Find($"Library_ItemStatus_{status}"), LibraryItemText.ItemStatus(status));
        }
    }
}
