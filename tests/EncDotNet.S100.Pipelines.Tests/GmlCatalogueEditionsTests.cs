using System.Runtime.CompilerServices;
using System.Text;
using EncDotNet.S100.Core;
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Interoperability;
using EncDotNet.S100.Features;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Specifications;
using EncDotNet.S100.TestSupport;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// A GML product chooses its catalogue edition per dataset through
/// <see cref="CatalogueEditions"/>, as S-101 does (issue #2083). S-122 bundles
/// one edition, so these tests add a synthetic older edition, 1.0.0: the
/// bundled 2.0.0 catalogues with their declared versions rewritten.
/// </summary>
public sealed class GmlCatalogueEditionsTests : IDisposable
{
    private static readonly SpecVersion V100 = new(1, 0, 0);
    private static readonly SpecVersion V200 = new(2, 0, 0);

    private readonly string _root = Directory.CreateTempSubdirectory("gml-catalogue-editions-").FullName;
    private readonly FeatureCatalogueManager _features = new(Specification.TryOpenFeatureCatalogue);
    private readonly PortrayalCatalogueManager _portrayals = new();

    public GmlCatalogueEditionsTests()
    {
        // As a host does: the latest bundled edition in the unversioned slot.
        _portrayals.SetSource("S-122", Specification.CreatePortrayalCatalogueSource("S-122"));
    }

    public void Dispose()
    {
        _portrayals.Dispose();
        _features.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void A_product_with_one_bundled_edition_is_drawn_as_before()
    {
        var editions = new CatalogueEditions(_features, _portrayals);
        editions.SetPolicy("S-122", CatalogueEditionPolicy.Pin(V100));

        var processor = Open("1.0.0", editions);

        Assert.Equal(new CatalogueEditionChoice(null, V100, CatalogueEditionReason.NotVersioned), processor.CatalogueEdition);
        Assert.Equal(V200, processor.VersionAssessment?.Catalogue?.Version);
    }

    [Fact]
    public void Latest_draws_an_older_dataset_with_the_newest_edition()
    {
        var processor = Open("1.0.0", WithOlderEdition());

        Assert.Equal(new CatalogueEditionChoice(V200, V100, CatalogueEditionReason.Latest), processor.CatalogueEdition);
        Assert.True(processor.CatalogueEdition.IsConverted);
        Assert.Equal(V200, processor.VersionAssessment?.Catalogue?.Version);
    }

    [Fact]
    public void A_pinned_edition_draws_with_its_own_catalogues()
    {
        var editions = WithOlderEdition();
        editions.SetPolicy("S-122", CatalogueEditionPolicy.Pin(V100));

        var processor = Open("2.0.0", editions);

        Assert.Equal(new CatalogueEditionChoice(V100, V200, CatalogueEditionReason.Pinned), processor.CatalogueEdition);
        Assert.True(processor.CatalogueEdition.IsOlderThanChart);
        Assert.Equal(V100, processor.VersionAssessment?.Catalogue?.Version);
    }

    [Theory]
    [InlineData("1.0.0", "1.0.0", CatalogueEditionReason.MatchedChart)]
    [InlineData("2.0.0", "2.0.0", CatalogueEditionReason.MatchedChart)]
    [InlineData("3.0.0", "2.0.0", CatalogueEditionReason.MatchFallback)]
    public void Match_draws_each_dataset_with_its_own_edition(string declared, string drawnWith, CatalogueEditionReason reason)
    {
        var editions = WithOlderEdition();
        editions.SetPolicy("S-122", CatalogueEditionPolicy.MatchChart);

        var processor = Open(declared, editions);

        Assert.Equal(SpecVersion.Parse(drawnWith), processor.CatalogueEdition.Edition);
        Assert.Equal(reason, processor.CatalogueEdition.Reason);
        Assert.Equal(SpecVersion.Parse(drawnWith), processor.VersionAssessment?.Catalogue?.Version);
    }

    [Fact]
    public void A_custom_portrayal_catalogue_draws_instead_of_the_pinned_edition()
    {
        var editions = WithOlderEdition();
        editions.SetPolicy("S-122", CatalogueEditionPolicy.Pin(V100));
        editions.SetOverride("S-122", featureCatalogue: false, portrayalCatalogue: true);

        var processor = Open("2.0.0", editions);

        // The choice still names the pinned edition; the custom (here the
        // unversioned 2.0.0) portrayal catalogue draws.
        Assert.Equal(V100, processor.CatalogueEdition.Edition);
        Assert.Equal(V200, processor.VersionAssessment?.Catalogue?.Version);
        Assert.Equal(new SpecRef("S-122", V100), editions.Select("S-122", V200).FeatureCatalogue);
    }

    [Fact]
    public async Task The_content_scope_names_the_catalogues_that_draw()
    {
        var ct = TestContext.Current.CancellationToken;
        var editions = WithOlderEdition();

        var latest = await Open("2.0.0", editions).BuildVectorPortrayalAsync(new RenderContext(), ct);
        editions.SetPolicy("S-122", CatalogueEditionPolicy.Pin(V100));
        var pinned = await Open("2.0.0", editions).BuildVectorPortrayalAsync(new RenderContext(), ct);

        Assert.NotNull(latest.ContentScope);
        Assert.NotNull(pinned.ContentScope);
        Assert.NotEqual(latest.ContentScope, pinned.ContentScope);
        Assert.DoesNotContain("fc:none", latest.ContentScope);
        Assert.DoesNotContain("fc:none", pinned.ContentScope);
    }

    [Fact]
    public void Every_bundled_edition_is_offered_by_default()
    {
        var editions = new CatalogueEditions(_features, _portrayals);

        foreach (var spec in Specification.AvailableSpecs)
            Assert.Equal(Specification.GetCatalogueVersions(spec), editions.GetEditions(spec));
        Assert.Contains(CatalogueEditionBundle.Bundled, b => b.Product == "S-122" && b.Version == V200);
        Assert.Contains(CatalogueEditionBundle.Bundled, b => b.Product == "S-104" && b.PortrayalCatalogue is null);
    }

    [Fact]
    public void An_edition_listed_twice_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => new CatalogueEditions(
            _features, _portrayals, [.. CatalogueEditionBundle.Bundled, CatalogueEditionBundle.Bundled[0]]));
    }

    [Fact]
    public void The_pipeline_factory_hands_the_editions_to_GML_processors()
    {
        var editions = WithOlderEdition();
        editions.SetPolicy("S-122", CatalogueEditionPolicy.Pin(V100));
        var factory = new DatasetPipelineFactory(
            _portrayals,
            TestLuaEngine.Create(),
            new ProjNetCrsTransformFactory(),
            _features,
            new DisplayPlaneAuthorityProvider(),
            catalogueEditions: editions);

        var processor = factory.CreateProcessor(Write("2.0.0"));

        var editioned = Assert.IsAssignableFrom<ICatalogueEditionProcessor>(processor);
        Assert.Equal(V100, editioned.CatalogueEdition.Edition);
    }

    [Fact]
    public void The_Lua_GML_product_S131_draws_with_a_pinned_edition()
    {
        _portrayals.SetSource("S-131", Specification.CreatePortrayalCatalogueSource("S-131"));
        var editions = WithOlderEdition("S-131");
        editions.SetPolicy("S-131", CatalogueEditionPolicy.Pin(V100));

        var processor = new S131DatasetProcessor(
            SamplePath("S131", "harbour_surface.gml"), _portrayals, new DisplayPlaneAuthorityProvider(), _features, editions, TestLuaEngine.Create());

        Assert.Equal(new CatalogueEditionChoice(V100, null, CatalogueEditionReason.Pinned), processor.CatalogueEdition);
        Assert.Equal(V100, processor.VersionAssessment?.Catalogue?.Version);
    }

    // The bundled editions plus 1.0.0 of product: its 2.0.0 catalogues, declaring 1.0.0.
    private CatalogueEditions WithOlderEdition(string product = "S-122") => new(
        _features,
        _portrayals,
        [
            .. CatalogueEditionBundle.Bundled,
            new CatalogueEditionBundle(
                product,
                V100,
                () => new RewritingAssetSource(
                    Specification.CreateFeatureCatalogueSource(product), "FeatureCatalogue.xml", "versionNumber>2.0.0<", "versionNumber>1.0.0<"),
                () => new RewritingAssetSource(
                    Specification.CreatePortrayalCatalogueSource(product), "portrayal_catalogue.xml", "version=\"2.0.0\"", "version=\"1.0.0\"")),
        ]);

    private S122DatasetProcessor Open(string productEdition, CatalogueEditions? editions) =>
        new(Write(productEdition), _portrayals, new DisplayPlaneAuthorityProvider(), _features, editions, TestLuaEngine.Create());

    // The S-122 sample, declaring productEdition. Its S-100 GML namespace is
    // moved to 5.0, where GmlDatasetIdentification reads productEdition.
    private string Write(string productEdition)
    {
        var text = File.ReadAllText(SamplePath("S122", "122TESTDATASET.gml"))
            .Replace("xmlns:S100=\"http://www.iho.int/s100gml/1.0\"", "xmlns:S100=\"http://www.iho.int/s100gml/5.0\"", StringComparison.Ordinal)
            .Replace(
                "<S100:productEdition>1.0</S100:productEdition>",
                $"<S100:productEdition>{productEdition}</S100:productEdition>",
                StringComparison.Ordinal);
        var path = Path.Combine(_root, $"{Guid.NewGuid():N}.gml");
        File.WriteAllText(path, text);
        return path;
    }

    private static string SamplePath(string product, string file, [CallerFilePath] string callerFilePath = "") =>
        Path.Combine(Path.GetDirectoryName(callerFilePath) ?? ".", "..", "datasets", product, file);

    // Serves one file with its first occurrence of a string replaced.
    private sealed class RewritingAssetSource(IAssetSource inner, string file, string find, string replace) : IAssetSource
    {
        public async Task<Stream> OpenAsync(string relativePath, CancellationToken cancellationToken = default)
        {
            var stream = await inner.OpenAsync(relativePath, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(relativePath, file, StringComparison.OrdinalIgnoreCase))
                return stream;

            string text;
            using (var reader = new StreamReader(stream))
                text = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            var at = text.IndexOf(find, StringComparison.Ordinal);
            Assert.True(at >= 0, $"{file} doesn't contain {find}");
            return new MemoryStream(Encoding.UTF8.GetBytes(string.Concat(text.AsSpan(0, at), replace, text.AsSpan(at + find.Length))));
        }

        public void Dispose() => inner.Dispose();

        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
