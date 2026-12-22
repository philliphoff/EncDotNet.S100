using System.Xml.Linq;
using EncDotNet.S100.Core;
using EncDotNet.S100.Specifications;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// Tests for the version-aware members of <see cref="Specification"/>: every
/// product's catalogues are bundled per edition under
/// <c>content/&lt;SXXX&gt;/&lt;M.m.c&gt;/{fc,pc}</c>.
/// </summary>
public class SpecificationCatalogueVersionTests
{
    private static readonly SpecVersion NotBundled = new(99, 0, 0);

    [Fact]
    public void S101_lists_its_bundled_versions_oldest_first()
    {
        var versions = Specification.GetCatalogueVersions("S-101");

        Assert.Contains(new SpecVersion(2, 0, 0), versions);
        Assert.Equal(versions.Order(), versions);
        Assert.Equal(versions[^1], Specification.GetLatestCatalogueVersion("S-101"));
    }

    [Fact]
    public void Product_names_are_accepted_with_or_without_the_hyphen()
    {
        Assert.Equal(Specification.GetCatalogueVersions("S-101"), Specification.GetCatalogueVersions("S101"));
    }

    [Fact]
    public void Every_product_is_bundled_in_an_edition_folder()
    {
        foreach (var spec in Specification.AvailableSpecs)
        {
            Assert.NotEmpty(Specification.GetCatalogueVersions(spec));
            Assert.True(Specification.HasFeatureCatalogue(spec), spec);
        }

        Assert.Equal([new SpecVersion(3, 0, 0)], Specification.GetCatalogueVersions("S-102"));
        Assert.True(Specification.HasPortrayalCatalogue("S-102"));
        Assert.True(Specification.HasPortrayalCatalogue("S-102", new SpecVersion(3, 0, 0)));
    }

    [Fact]
    public async Task The_unversioned_members_open_the_latest_version()
    {
        var latest = Specification.GetLatestCatalogueVersion("S-101");
        Assert.NotNull(latest);

        using var unversioned = Specification.CreatePortrayalCatalogueSource("S-101");
        using var versioned = Specification.CreatePortrayalCatalogueSource("S-101", latest.Value);
        Assert.Equal(
            await ReadAllAsync(unversioned, "portrayal_catalogue.xml"),
            await ReadAllAsync(versioned, "portrayal_catalogue.xml"));

        await using var fc = Specification.TryOpenFeatureCatalogue("S-101");
        await using var fcVersioned = Specification.TryOpenFeatureCatalogue("S-101", latest.Value);
        Assert.NotNull(fc);
        Assert.NotNull(fcVersioned);
        Assert.Equal(await ReadAllAsync(fc), await ReadAllAsync(fcVersioned));
    }

    [Fact]
    public void A_version_that_is_not_bundled_is_reported_as_missing()
    {
        Assert.False(Specification.HasPortrayalCatalogue("S-101", NotBundled));
        Assert.False(Specification.HasFeatureCatalogue("S-101", NotBundled));
        Assert.Null(Specification.TryOpenFeatureCatalogue("S-101", NotBundled));

        var ex = Assert.Throws<BundledCatalogueNotFoundException>(
            () => Specification.CreatePortrayalCatalogueSource("S-101", NotBundled));
        Assert.Equal(NotBundled, ex.Version);
        Assert.Equal(Specification.GetCatalogueVersions("S-101"), ex.BundledVersions);

        Assert.Throws<BundledCatalogueNotFoundException>(
            () => Specification.CreateFeatureCatalogueSource("S-102", new SpecVersion(1, 0, 0)));
    }

    /// <summary>
    /// The edition folder a catalogue pair is bundled in must match the Feature
    /// Catalogue's <c>versionNumber</c> (S-100 Part 5), which names the product
    /// edition. The Portrayal Catalogue's <c>version</c> attribute (S-100 Part 9)
    /// is versioned on its own (S-127 PC 2.0, S-201 PC 1.0 and S-412 PC 1.0 go
    /// with FC 2.0.0, 2.0.0 and 1.1.0), so it is only checked where the two are
    /// published together, as for S-101.
    /// </summary>
    [Fact]
    public async Task Each_version_folder_holds_catalogues_of_that_version()
    {
        foreach (var spec in Specification.AvailableSpecs)
        {
            foreach (var version in Specification.GetCatalogueVersions(spec))
            {
                await using (var fc = Specification.TryOpenFeatureCatalogue(spec, version))
                {
                    Assert.NotNull(fc);
                    var doc = await XDocument.LoadAsync(fc, LoadOptions.None, TestContext.Current.CancellationToken);
                    var declared = doc.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "versionNumber")?.Value;
                    Assert.Equal(version, SpecVersion.Parse(declared ?? ""));
                }

                if (Specification.GetCatalogueVersions(spec).Count < 2 || !Specification.HasPortrayalCatalogue(spec, version))
                    continue;

                using var pc = Specification.CreatePortrayalCatalogueSource(spec, version);
                await using var pcStream = await pc.OpenAsync("portrayal_catalogue.xml", TestContext.Current.CancellationToken);
                var pcDoc = await XDocument.LoadAsync(pcStream, LoadOptions.None, TestContext.Current.CancellationToken);
                Assert.Equal(version, SpecVersion.Parse(pcDoc.Root?.Attribute("version")?.Value ?? ""));
            }
        }
    }

    private static async Task<byte[]> ReadAllAsync(IAssetSource source, string path)
    {
        await using var stream = await source.OpenAsync(path, TestContext.Current.CancellationToken);
        return await ReadAllAsync(stream);
    }

    private static async Task<byte[]> ReadAllAsync(Stream stream)
    {
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, TestContext.Current.CancellationToken);
        return buffer.ToArray();
    }
}
