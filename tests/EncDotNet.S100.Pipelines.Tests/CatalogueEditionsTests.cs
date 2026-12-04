using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Specifications;
using EncDotNet.S100.Testing.Scenarios.Writers;
using EncDotNet.S100.TestSupport;
using static EncDotNet.S100.Testing.Scenarios.Writers.S101DocumentBuilder;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// <see cref="CatalogueEditions"/> and <see cref="S101DatasetProcessor"/>: which
/// bundled S-101 catalogue edition draws a chart under each policy (design note
/// <c>catalogue-versions-ux.md</c> §8, §9).
/// </summary>
public sealed class CatalogueEditionsTests : IDisposable
{
    private static readonly SpecVersion V200 = new(2, 0, 0);
    private static readonly SpecVersion V210 = new(2, 1, 0);

    private readonly string _root = Directory.CreateTempSubdirectory("catalogue-editions-").FullName;
    private readonly FeatureCatalogueManager _features = new(Specification.TryOpenFeatureCatalogue);
    private readonly PortrayalCatalogueManager _portrayals = new();

    public CatalogueEditionsTests()
    {
        // As a host does: the latest bundled edition in the unversioned slots.
        _portrayals.SetSource("S-101", Specification.CreatePortrayalCatalogueSource("S-101"));
    }

    public void Dispose()
    {
        _portrayals.Dispose();
        _features.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void A_chart_is_validated_against_its_own_editions_feature_catalogue()
    {
        Assert.Equal(new SpecRef("S-101", V200), CatalogueEditions.ValidationFeatureCatalogue("S-101", V200));
        Assert.Equal(new SpecRef("S-101", V200), CatalogueEditions.ValidationFeatureCatalogue("S-101", new SpecVersion(2, 0, 1)));
        Assert.Equal(new SpecRef("S-101", default), CatalogueEditions.ValidationFeatureCatalogue("S-101", V210));
        Assert.Equal(new SpecRef("S-101", default), CatalogueEditions.ValidationFeatureCatalogue("S-101", null));
    }

    [Fact]
    public void A_converted_chart_keeps_its_classes_when_validated()
    {
        // Drawn with 2.1.0, which renamed SweptArea; S-158 checks it against FC 2.0.0.
        var processor = Open("2.0.0", "SweptArea", editions: null);
        Assert.True(processor.CatalogueEdition.IsConverted);

        var report = processor.Validate(null);

        Assert.NotNull(report);
        Assert.DoesNotContain(report.Findings, f => f.RuleId == "S158-100-100_0001" && f.Message.Contains("SweptArea", StringComparison.Ordinal));
    }

    [Fact]
    public void Without_a_policy_service_a_chart_is_drawn_with_the_latest_edition()
    {
        var processor = Open("2.0.0", "SweptArea", editions: null);

        Assert.Equal(new CatalogueEditionChoice(V210, V200, CatalogueEditionReason.Latest), processor.CatalogueEdition);
        Assert.True(processor.CatalogueEdition.IsConverted);
        Assert.Equal(V210, processor.VersionAssessment?.Catalogue?.Version);
    }

    [Fact]
    public void A_pinned_edition_draws_with_its_own_portrayal_catalogue()
    {
        var editions = new CatalogueEditions(_features, _portrayals);
        editions.SetPolicy("S-101", CatalogueEditionPolicy.Pin(V200));

        var processor = Open("2.1.0", "HighConfidenceDepthArea", editions);

        Assert.Equal(CatalogueEditionReason.Pinned, processor.CatalogueEdition.Reason);
        Assert.True(processor.CatalogueEdition.IsOlderThanChart);
        Assert.Equal(V200, processor.VersionAssessment?.Catalogue?.Version);
    }

    [Fact]
    public void An_older_edition_slot_reads_that_edition_even_with_a_name_resolver()
    {
        // The manager's name-only resolver answers for the latest edition; it
        // must not stand in for the 2.0.0 slot.
        _ = new CatalogueEditions(_features, _portrayals);

        Assert.Equal("2.0.0", _features.GetCatalogue(new SpecRef("S-101", V200))?.VersionNumber);
        Assert.Equal("2.1.0", _features.GetCatalogue("S-101")?.VersionNumber);
    }

    [Theory]
    [InlineData("2.0.0", "2.0.0", CatalogueEditionReason.MatchedChart)]
    [InlineData("2.0.1", "2.0.0", CatalogueEditionReason.MatchedChart)]
    [InlineData("2.1.0", "2.1.0", CatalogueEditionReason.MatchedChart)]
    [InlineData("1.2.0", "2.1.0", CatalogueEditionReason.MatchFallback)]
    [InlineData("", "2.1.0", CatalogueEditionReason.NoDeclaredEdition)]
    public void Match_draws_each_chart_with_its_own_edition(string declared, string drawnWith, CatalogueEditionReason reason)
    {
        var editions = new CatalogueEditions(_features, _portrayals);
        editions.SetPolicy("S-101", CatalogueEditionPolicy.MatchChart);

        var processor = Open(declared, "DepthArea", editions);

        Assert.Equal(SpecVersion.Parse(drawnWith), processor.CatalogueEdition.Edition);
        Assert.Equal(reason, processor.CatalogueEdition.Reason);
        Assert.Equal(SpecVersion.Parse(drawnWith), processor.VersionAssessment?.Catalogue?.Version);
    }

    [Fact]
    public async Task A_chart_drawn_with_an_older_edition_is_drawn_as_is()
    {
        // Under a 2.0.0 pin a 2.1.0-only feature type has no rule: it gets the
        // default symbol (design note §9.2). Under Latest it draws normally.
        var ct = TestContext.Current.CancellationToken;
        var editions = new CatalogueEditions(_features, _portrayals);

        var latest = await SymbolsAsync(Open("2.1.0", "HighConfidenceDepthArea", editions), ct);
        editions.SetPolicy("S-101", CatalogueEditionPolicy.Pin(V200));
        var pinned = await SymbolsAsync(Open("2.1.0", "HighConfidenceDepthArea", editions), ct);

        Assert.Contains("SWPARE51", latest);
        Assert.DoesNotContain("QUESMRK1", latest);
        Assert.Contains("QUESMRK1", pinned);
    }

    [Fact]
    public async Task The_portrayal_cache_scope_names_the_catalogues_that_draw()
    {
        var ct = TestContext.Current.CancellationToken;
        var editions = new CatalogueEditions(_features, _portrayals);

        var latest = await Open("2.0.0", "DepthArea", editions).BuildVectorPortrayalAsync(new RenderContext(), ct);
        editions.SetPolicy("S-101", CatalogueEditionPolicy.Pin(V200));
        var pinned = await Open("2.0.0", "DepthArea", editions).BuildVectorPortrayalAsync(new RenderContext(), ct);

        Assert.NotNull(latest.ContentScope);
        Assert.NotNull(pinned.ContentScope);
        Assert.NotEqual(latest.ContentScope, pinned.ContentScope);
        Assert.DoesNotContain("fc:none", latest.ContentScope);
        Assert.DoesNotContain("pc:none", pinned.ContentScope);
    }

    [Fact]
    public void A_custom_catalogue_draws_instead_of_the_chosen_edition_for_its_kind()
    {
        var editions = new CatalogueEditions(_features, _portrayals);
        editions.SetPolicy("S-101", CatalogueEditionPolicy.Pin(V200));
        editions.SetOverride("S-101", featureCatalogue: false, portrayalCatalogue: true);

        var selection = editions.Select("S-101", V210);

        Assert.Equal(V200, selection.Choice.Edition);
        Assert.Equal(new SpecRef("S-101", default), selection.PortrayalCatalogue);
        Assert.Equal(new SpecRef("S-101", V200), selection.FeatureCatalogue);
    }

    [Fact]
    public void Setting_a_policy_raises_PolicyChanged_once_per_change()
    {
        var editions = new CatalogueEditions(_features, _portrayals);
        var raised = new List<SpecRef>();
        editions.PolicyChanged += (_, e) => raised.Add(e.Spec);

        editions.SetPolicy("S101", CatalogueEditionPolicy.MatchChart);
        editions.SetPolicy("S-101", CatalogueEditionPolicy.MatchChart);
        editions.SetPolicy("S-101", CatalogueEditionPolicy.Latest);

        Assert.Equal([new SpecRef("S-101", default), new SpecRef("S-101", default)], raised);
        Assert.Equal(CatalogueEditionPolicy.Latest, editions.GetPolicy("S-101"));
    }

    [Fact]
    public void A_policy_without_a_product_applies_to_every_versioned_product()
    {
        var editions = new CatalogueEditions(_features, _portrayals);

        editions.SetPolicy(CatalogueEditionPolicy.MatchChart);

        Assert.Contains("S-101", CatalogueEditions.VersionedProducts);
        Assert.DoesNotContain("S-401", CatalogueEditions.VersionedProducts);
        Assert.Equal(CatalogueEditionPolicy.MatchChart, editions.GetPolicy("S-101"));
        Assert.Equal(CatalogueEditionPolicy.Latest, editions.GetPolicy("S-401"));
    }

    [Fact]
    public void A_product_with_one_bundled_edition_is_not_versioned()
    {
        var editions = new CatalogueEditions(_features, _portrayals);
        editions.SetPolicy("S-401", CatalogueEditionPolicy.Pin(V200));

        var selection = editions.Select("S-401", new SpecVersion(1, 3, 0));

        Assert.Equal(CatalogueEditionReason.NotVersioned, selection.Choice.Reason);
        Assert.Equal(new SpecRef("S-401", default), selection.PortrayalCatalogue);
    }

    [Fact]
    public void A_picked_feature_of_a_converted_chart_says_what_drew_it_and_what_the_chart_encodes()
    {
        // D10: drawn with 2.1.0, the 2.0.0 type kept as the chart's edition names it.
        var editions = new CatalogueEditions(_features, _portrayals);
        var processor = Open("2.0.0", "SweptArea", editions);

        var info = processor.GetFeatureInfo(FeatureRef(processor));

        Assert.NotNull(info);
        Assert.Equal("SweptArea", info.FeatureType);
        Assert.Equal("High Confidence Depth Area", info.FeatureTypeName);
        Assert.Equal(new FeatureEditionInfo(V210, V200, "SweptArea", "Swept Area"), info.Edition);
    }

    [Fact]
    public void A_listed_value_the_drawing_edition_removed_is_kept_and_marked()
    {
        // categoryOfRestrictedArea 21 (Dredging Area) is in FC 2.0.0, not 2.1.0.
        var editions = new CatalogueEditions(_features, _portrayals);
        var processor = Open("2.0.0", "RestrictedArea", editions, [new FeatureAttribute("categoryOfRestrictedArea", "21")]);

        var info = processor.GetFeatureInfo(FeatureRef(processor));

        Assert.NotNull(info);
        Assert.Equal(new FeatureEditionInfo(V210, V200), info.Edition);
        var row = Assert.Single(info.Attributes, a => a.Code == "categoryOfRestrictedArea");
        Assert.True(row.IsNotInEdition);
        Assert.Equal("Dredging Area", row.DisplayValue);
        Assert.DoesNotContain(info.Attributes, a => a.Code != "categoryOfRestrictedArea" && a.IsNotInEdition);
        Assert.Equal(1, processor.ValuesNotInEdition);
    }

    [Fact]
    public void A_chart_drawn_with_its_own_edition_counts_no_values_not_in_edition()
    {
        // Only a converted chart is counted: 2.1.0 drawing a 2.1.0 chart drops
        // nothing, even a value that edition doesn't list.
        var editions = new CatalogueEditions(_features, _portrayals);
        var matched = Open("2.1.0", "RestrictedArea", editions, [new FeatureAttribute("categoryOfRestrictedArea", "21")]);

        Assert.Equal(0, matched.ValuesNotInEdition);
    }

    [Fact]
    public void A_chart_drawn_with_its_own_edition_has_no_conversion_facts()
    {
        var editions = new CatalogueEditions(_features, _portrayals);
        var processor = Open("2.1.0", "HighConfidenceDepthArea", editions);

        var info = processor.GetFeatureInfo(FeatureRef(processor));

        Assert.Equal(new FeatureEditionInfo(V210), info?.Edition);
        Assert.DoesNotContain(info?.Attributes ?? [], a => a.IsNotInEdition);
    }

    private static string FeatureRef(S101DatasetProcessor processor) =>
        processor.HitTestFeatures(50.05, 0.05, 100).First().FeatureRef;

    private static async Task<IReadOnlyList<string?>> SymbolsAsync(S101DatasetProcessor processor, CancellationToken ct)
    {
        var result = await processor.BuildVectorPortrayalAsync(new RenderContext(), ct);
        return [.. result.SubLayers.SelectMany(l => l.Instructions).OfType<PointInstruction>().Select(p => p.SymbolReference)];
    }

    // A cell declaring productEdition with one surface feature of featureType.
    private S101DatasetProcessor Open(
        string productEdition, string featureType, CatalogueEditions? editions, FeatureAttribute[]? attributes = null)
    {
        var builder = new S101DocumentBuilder(agency: 550, subdivision: 1);
        builder.AddSurface(
            featureType,
            [new GeoPosition(50.0, 0.0), new GeoPosition(50.1, 0.0), new GeoPosition(50.1, 0.1), new GeoPosition(50.0, 0.1), new GeoPosition(50.0, 0.0)],
            [],
            attributes ?? [FeatureAttribute.Number("depthRangeMinimumValue", 10), FeatureAttribute.Number("depthRangeMaximumValue", 20)]);
        var name = $"101AA00E{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}.000";
        var document = builder.Build(new S101DatasetIdentification
        {
            RecordName = 10,
            RecordId = 1,
            EncodingSpecification = "S-100 Part 10a",
            EncodingSpecificationEdition = "5.2",
            ProductSpecification = "INT.IHO.S-101.2.0",
            ProductSpecificationEdition = productEdition,
            ApplicationProfile = "1",
            DatasetName = name,
            DatasetTitle = "Synthetic edition cell",
            DatasetReferenceDate = "20260101",
            DatasetLanguage = "eng",
            DatasetAbstract = "SYNTHETIC test data. Not for navigation.",
            DatasetEdition = "1",
        });
        var path = Path.Combine(_root, name);
        S101DocumentWriter.WriteToFile(path, document);
        return new S101DatasetProcessor(path, _portrayals, TestLuaEngine.Create(), _features, catalogueEditions: editions);
    }
}
