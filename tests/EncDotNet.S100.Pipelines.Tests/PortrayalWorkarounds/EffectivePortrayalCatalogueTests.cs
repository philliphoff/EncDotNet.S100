using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Reference;
using EncDotNet.S100.Features;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Specifications;

namespace EncDotNet.S100.Pipelines.Tests.PortrayalWorkarounds;

/// <summary>
/// <see cref="PortrayalCatalogueManager.GetEffectiveCatalogueAsync"/> with
/// <see cref="ProductRegistry.ResolveEffectiveCatalogueAsync"/> (#2117): the
/// upstream catalogue with the catalogue overlay (hook H1) of the workarounds
/// that apply, as the dataset processors draw with it (S-100 Part 9
/// §9-13.3.12 to §9-13.3.18).
/// </summary>
public sealed class EffectivePortrayalCatalogueTests : IDisposable
{
    private const string S123Workaround = "s123.viewing-group-layer";

    private readonly PortrayalCatalogueManager _manager = new(ProductRegistry.Default.ResolveEffectiveCatalogueAsync);

    public void Dispose() => _manager.Dispose();

    [Fact]
    public async Task S123_effective_catalogue_declares_and_shows_the_rule_groups()
    {
        _manager.SetSource("S-123", Specification.CreatePortrayalCatalogueSource("S-123"));

        var effective = await _manager.GetEffectiveCatalogueAsync(new SpecRef("S-123", default), TestContext.Current.CancellationToken);

        Assert.Equal(["11", "38010"], effective.Upstream.ViewingGroups.Select(g => g.Id).Order(StringComparer.Ordinal));
        Assert.Superset(
            new HashSet<string>(StringComparer.Ordinal) { "11", "32", "21010", "31020", "38010", "90020", "90021", "90022" },
            effective.Document.ViewingGroups.Select(g => g.Id).ToHashSet(StringComparer.Ordinal));
        foreach (var mode in new[] { "DisplayBase", "StandardDisplay", "OtherInformation" })
        {
            Assert.Superset(
                new HashSet<int> { 11, 32, 21010, 31020, 38010, 90020, 90021, 90022 },
                new HashSet<int>(DisplayModeMembership.Resolve(effective.Document, mode)));
        }

        Assert.Equal(S123Workaround, effective.Workarounds.Key);
        // 11 is declared upstream (only left out of every layer), so it isn't "added".
        Assert.Equal(
            ["21010", "31020", "32", "90020", "90021", "90022"],
            effective.AddedViewingGroups.Keys.Order(StringComparer.Ordinal));
        Assert.All(effective.AddedViewingGroups.Values, ids => Assert.Equal([S123Workaround], ids));
    }

    [Fact]
    public async Task Effective_catalogue_is_cached_and_rebuilt_when_the_catalogue_is_replaced()
    {
        var spec = new SpecRef("S-123", default);
        _manager.SetSource(spec, Specification.CreatePortrayalCatalogueSource("S-123"));

        var first = _manager.GetEffectiveCatalogue("S-123");
        Assert.Same(first, await _manager.GetEffectiveCatalogueAsync(spec, TestContext.Current.CancellationToken));

        _manager.SetSource(spec, Specification.CreatePortrayalCatalogueSource("S-123"));

        Assert.NotSame(first, _manager.GetEffectiveCatalogue("S-123"));
    }

    [Theory]
    [InlineData("S-122")] // no workarounds
    [InlineData("S-101")] // workarounds, none of which replaces portrayal_catalogue.xml
    public async Task Effective_catalogue_without_a_document_overlay_is_the_upstream_one(string product)
    {
        _manager.SetSource(product, Specification.CreatePortrayalCatalogueSource(product));

        var effective = await _manager.GetEffectiveCatalogueAsync(new SpecRef(product, default), TestContext.Current.CancellationToken);

        Assert.Same(_manager.GetProvider(product).Catalogue, effective.Upstream);
        Assert.Same(effective.Upstream, effective.Document);
        Assert.Empty(effective.AddedViewingGroups);
    }

    [Fact]
    public async Task Manager_without_a_resolver_serves_the_upstream_catalogue()
    {
        using var manager = new PortrayalCatalogueManager();
        manager.SetSource("S-123", Specification.CreatePortrayalCatalogueSource("S-123"));

        var effective = await manager.GetEffectiveCatalogueAsync(new SpecRef("S-123", default), TestContext.Current.CancellationToken);

        Assert.Same(manager.GetProvider("S-123").Catalogue, effective.Document);
        Assert.Empty(effective.Workarounds.Applied);
    }

    [Fact]
    public void Effective_catalogue_of_an_unregistered_spec_throws_like_GetProvider()
    {
        Assert.Throws<InvalidOperationException>(() => _manager.GetEffectiveCatalogue("S-123"));
    }

    [Fact]
    public async Task Chart_reference_places_S123_groups_in_the_overlay_display_modes()
    {
        var spec = new SpecRef("S-123", default);
        _manager.SetSource(spec, Specification.CreatePortrayalCatalogueSource("S-123"));
        var provider = _manager.GetProvider(spec);
        var effective = await _manager.GetEffectiveCatalogueAsync(spec, TestContext.Current.CancellationToken);
        FeatureCatalogue? features;
        using (var stream = Specification.TryOpenFeatureCatalogue("S-123"))
        {
            features = stream is null ? null : FeatureCatalogueReader.Read(stream);
        }

        var upstream = await ChartReferenceIndex.BuildAsync(spec, features, provider, cancellationToken: TestContext.Current.CancellationToken);
        var overlaid = await ChartReferenceIndex.BuildAsync(spec, features, provider, effective.Document, TestContext.Current.CancellationToken);

        // Upstream, the groups the rules draw in belong to no display mode.
        var upstreamGroups = Groups(upstream, "31020");
        Assert.NotEmpty(upstreamGroups);
        Assert.All(upstreamGroups, g => Assert.Null(g.DisplayModeId));

        // With the overlay, they're in the layer every mode lists, and named.
        var overlaidGroups = Groups(overlaid, "31020");
        Assert.NotEmpty(overlaidGroups);
        Assert.All(overlaidGroups, g =>
        {
            Assert.Contains(g.DisplayModeId, new[] { "DisplayBase", "StandardDisplay", "OtherInformation" });
            Assert.Equal("Viewing group 31020", g.Name);
        });
        Assert.Contains(overlaid.FeatureTypes, f => f.PrimaryViewingGroup is { Id: "31020", DisplayModeId: not null });
    }

    private static List<ViewingGroupInfo> Groups(ChartReferenceIndex index, string id) =>
        [.. index.FeatureTypes.SelectMany(f => f.ViewingGroups).Select(u => u.ViewingGroup).Where(g => g.Id == id)];
}
