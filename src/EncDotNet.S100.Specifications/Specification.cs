using System.Collections.Frozen;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using EncDotNet.S100.Core;

namespace EncDotNet.S100.Specifications;

/// <summary>
/// Provides access to bundled S-100 specification assets (Feature Catalogues and Portrayal Catalogues).
/// </summary>
/// <remarks>
/// A product's catalogues are bundled either directly under
/// <c>content/&lt;SXXX&gt;/{fc,pc}</c> (a single, unversioned pair) or under one
/// folder per catalogue version, <c>content/&lt;SXXX&gt;/&lt;M.m.c&gt;/{fc,pc}</c>.
/// Members that take no version open the latest bundled version; the
/// <see cref="SpecVersion"/> overloads open a specific one. See
/// <see cref="GetCatalogueVersions(string)"/>.
/// </remarks>
public static partial class Specification
{
    private static readonly Assembly ResourceAssembly = typeof(Specification).Assembly;
    private const string ContentPrefix = "EncDotNet.S100.Specifications.content";

    // MSBuild turns each segment of a version folder name into a valid
    // identifier when it names the embedded resource, so content/S101/2.1.0/pc
    // is embedded as "content.S101._2._1._0.pc". Product folder names (S101)
    // are already valid identifiers.
    [GeneratedRegex(@"^EncDotNet\.S100\.Specifications\.content\.(?<product>S\d+)\._(?<major>\d+)\._(?<minor>\d+)\._(?<clar>\d+)\.(?:fc|pc)\.", RegexOptions.CultureInvariant)]
    private static partial Regex VersionedResourceName();

    private static readonly Lazy<FrozenDictionary<string, IReadOnlyList<SpecVersion>>> VersionIndex =
        new(BuildVersionIndex, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>
    /// Product specifications that have bundled assets in this assembly.
    /// </summary>
    public static IReadOnlyList<string> AvailableSpecs { get; } = ["S-101", "S-102", "S-104", "S-111", "S-122", "S-124", "S-125", "S-127", "S-128", "S-129", "S-131", "S-201", "S-401", "S-411", "S-412", "S-421"];

    /// <summary>
    /// Strongly-typed view of <see cref="AvailableSpecs"/>. Each entry has its
    /// canonical name (e.g. "S-101") and a default <see cref="SpecVersion"/>
    /// of <c>0.0.0</c>, signaling "edition unspecified". The folders bundled
    /// catalogues live in record catalogue versions, not product specification
    /// editions; see <see cref="GetCatalogueVersions(string)"/>, or parse the
    /// bundled Feature or Portrayal Catalogue and inspect its <c>CatalogueRef</c>.
    /// </summary>
    public static IReadOnlyList<SpecRef> AvailableSpecRefs { get; } =
        AvailableSpecs.Select(name => new SpecRef(name, default)).ToList().AsReadOnly();

    /// <summary>
    /// Returns the catalogue versions bundled for a product specification, in
    /// ascending order.
    /// </summary>
    /// <param name="productSpec">The product specification identifier (e.g. "S-101").</param>
    /// <returns>
    /// The bundled versions, oldest first; the last entry is the one the
    /// unversioned members open. Empty when the product's catalogues are
    /// bundled without a version folder, or when nothing is bundled for it.
    /// </returns>
    /// <remarks>
    /// A version names a Feature Catalogue and Portrayal Catalogue pair
    /// published together (S-100 Edition 5.2.1 Part 5 §5.2 and Part 9 §9-13
    /// carry each catalogue's own <c>versionNumber</c>). Product specification
    /// editions are tracked separately by <see cref="SpecRef"/>.
    /// </remarks>
    public static IReadOnlyList<SpecVersion> GetCatalogueVersions(string productSpec)
    {
        ArgumentException.ThrowIfNullOrEmpty(productSpec);
        return VersionIndex.Value.TryGetValue(Normalize(productSpec), out var versions) ? versions : [];
    }

    /// <summary>
    /// Returns the latest catalogue version bundled for a product
    /// specification, or <see langword="null"/> when its catalogues are bundled
    /// without a version folder (or not at all).
    /// </summary>
    /// <param name="productSpec">The product specification identifier (e.g. "S-101").</param>
    public static SpecVersion? GetLatestCatalogueVersion(string productSpec)
    {
        var versions = GetCatalogueVersions(productSpec);
        return versions.Count == 0 ? null : versions[^1];
    }

    /// <summary>
    /// Opens the latest bundled Feature Catalogue XML for the given product specification as a readable stream.
    /// </summary>
    /// <param name="productSpec">The product specification identifier (e.g. "S-101", "S-102", "S-104", "S-111").</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A stream containing the Feature Catalogue XML.</returns>
    public static Task<Stream> OpenFeatureCatalogueAsync(string productSpec, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(productSpec);

        using var source = CreateAssetSource(productSpec, null, "fc");
        return source.OpenAsync("FeatureCatalogue.xml", cancellationToken);
    }

    /// <summary>
    /// Opens a specific bundled version of a product's Feature Catalogue XML.
    /// </summary>
    /// <param name="productSpec">The product specification identifier (e.g. "S-101").</param>
    /// <param name="version">A version listed by <see cref="GetCatalogueVersions(string)"/>.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A stream containing the Feature Catalogue XML.</returns>
    /// <exception cref="BundledCatalogueNotFoundException">The version is not bundled.</exception>
    public static Task<Stream> OpenFeatureCatalogueAsync(string productSpec, SpecVersion version, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(productSpec);
        RequireVersion(productSpec, version);

        using var source = CreateAssetSource(productSpec, version, "fc");
        return source.OpenAsync("FeatureCatalogue.xml", cancellationToken);
    }

    /// <summary>
    /// Synchronous sibling of <see cref="TryOpenFeatureCatalogueAsync(string, CancellationToken)"/>.
    /// </summary>
    /// <remarks>
    /// SYNC BRIDGE: bundled FC streams come from <c>EmbeddedAssetSource</c>,
    /// which is backed by an in-process resource read and therefore has
    /// no real async work. This sync facade lets the many sync callers
    /// (validator constructors, viewer init paths, listed-value indexes)
    /// open the catalogue without each chasing async-up-the-stack.
    /// </remarks>
    public static Stream? TryOpenFeatureCatalogue(string productSpec)
    {
        ArgumentException.ThrowIfNullOrEmpty(productSpec);
        return TryOpen(CreateAssetSource(productSpec, null, "fc"), "FeatureCatalogue.xml");
    }

    /// <summary>
    /// Tries to open a specific bundled version of a product's Feature Catalogue XML.
    /// </summary>
    /// <param name="productSpec">The product specification identifier (e.g. "S-101").</param>
    /// <param name="version">The catalogue version.</param>
    /// <returns>A stream containing the Feature Catalogue XML, or null if that version is not bundled.</returns>
    public static Stream? TryOpenFeatureCatalogue(string productSpec, SpecVersion version)
    {
        ArgumentException.ThrowIfNullOrEmpty(productSpec);
        return IsBundled(productSpec, version)
            ? TryOpen(CreateAssetSource(productSpec, version, "fc"), "FeatureCatalogue.xml")
            : null;
    }

    /// <summary>
    /// Tries to open the latest bundled Feature Catalogue XML for the given product specification.
    /// Returns null if no bundled catalogue is available.
    /// </summary>
    /// <param name="productSpec">The product specification identifier (e.g. "S-101", "S-102", "S-104", "S-111").</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A stream containing the Feature Catalogue XML, or null if not found.</returns>
    public static async Task<Stream?> TryOpenFeatureCatalogueAsync(string productSpec, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(productSpec);

        try
        {
            var source = CreateAssetSource(productSpec, null, "fc");
            return await source.OpenAsync("FeatureCatalogue.xml", cancellationToken).ConfigureAwait(false);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// Returns true if a bundled Feature Catalogue exists for the given product specification.
    /// </summary>
    public static bool HasFeatureCatalogue(string productSpec)
    {
        ArgumentException.ThrowIfNullOrEmpty(productSpec);
        return HasResource(productSpec, null, "fc", "FeatureCatalogue.xml");
    }

    /// <summary>
    /// Returns true if the given version of a product's Feature Catalogue is bundled.
    /// </summary>
    public static bool HasFeatureCatalogue(string productSpec, SpecVersion version)
    {
        ArgumentException.ThrowIfNullOrEmpty(productSpec);
        return IsBundled(productSpec, version) && HasResource(productSpec, version, "fc", "FeatureCatalogue.xml");
    }

    /// <summary>
    /// Creates an <see cref="IAssetSource"/> rooted at the latest bundled
    /// Feature Catalogue directory for the given product specification. The
    /// source is wrapped in a <see cref="CachingAssetSource"/> so repeated
    /// reads of <c>FeatureCatalogue.xml</c> are served from memory after the
    /// first read.
    /// </summary>
    /// <param name="productSpec">The product specification identifier (e.g. "S-101", "S-102").</param>
    /// <returns>An asset source for the bundled Feature Catalogue contents.</returns>
    /// <remarks>
    /// This parallels <see cref="CreatePortrayalCatalogueSource(string)"/>
    /// and lets callers register the bundled FC with
    /// <c>FeatureCatalogueManager.SetSource</c> so the parse cache can be
    /// preceded by an asset-bytes cache. See S-100 Edition 5.2.1 Part 4 §6
    /// for the Feature Catalogue model.
    /// </remarks>
    public static IAssetSource CreateFeatureCatalogueSource(string productSpec)
    {
        ArgumentException.ThrowIfNullOrEmpty(productSpec);
        return new CachingAssetSource(CreateAssetSource(productSpec, null, "fc"));
    }

    /// <summary>
    /// Creates an <see cref="IAssetSource"/> rooted at a specific bundled
    /// version of a product's Feature Catalogue directory.
    /// </summary>
    /// <param name="productSpec">The product specification identifier (e.g. "S-101").</param>
    /// <param name="version">A version listed by <see cref="GetCatalogueVersions(string)"/>.</param>
    /// <exception cref="BundledCatalogueNotFoundException">The version is not bundled.</exception>
    public static IAssetSource CreateFeatureCatalogueSource(string productSpec, SpecVersion version)
    {
        ArgumentException.ThrowIfNullOrEmpty(productSpec);
        RequireVersion(productSpec, version);
        return new CachingAssetSource(CreateAssetSource(productSpec, version, "fc"));
    }

    /// <summary>
    /// Returns true if a bundled Portrayal Catalogue exists for the given product specification.
    /// </summary>
    public static bool HasPortrayalCatalogue(string productSpec)
    {
        ArgumentException.ThrowIfNullOrEmpty(productSpec);
        return HasResource(productSpec, null, "pc", "portrayal_catalogue.xml");
    }

    /// <summary>
    /// Returns true if the given version of a product's Portrayal Catalogue is bundled.
    /// </summary>
    public static bool HasPortrayalCatalogue(string productSpec, SpecVersion version)
    {
        ArgumentException.ThrowIfNullOrEmpty(productSpec);
        return IsBundled(productSpec, version) && HasResource(productSpec, version, "pc", "portrayal_catalogue.xml");
    }

    /// <summary>
    /// Creates an <see cref="IAssetSource"/> rooted at the latest bundled
    /// Portrayal Catalogue directory for the given product specification.
    /// </summary>
    /// <param name="productSpec">The product specification identifier (e.g. "S-101", "S-102", "S-111").</param>
    /// <returns>An asset source for the Portrayal Catalogue contents.</returns>
    public static IAssetSource CreatePortrayalCatalogueSource(string productSpec)
    {
        ArgumentException.ThrowIfNullOrEmpty(productSpec);

        // Wrap the embedded source in a caching decorator so repeated
        // reads of the same Portrayal Catalogue asset (Lua source, XSLT
        // templates, SVG symbols, palette XML; see S-100 Edition 5.2.1
        // Part 9 §3) are served from memory after the first read.
        return new CachingAssetSource(CreateAssetSource(productSpec, null, "pc"));
    }

    /// <summary>
    /// Creates an <see cref="IAssetSource"/> rooted at a specific bundled
    /// version of a product's Portrayal Catalogue directory.
    /// </summary>
    /// <param name="productSpec">The product specification identifier (e.g. "S-101").</param>
    /// <param name="version">A version listed by <see cref="GetCatalogueVersions(string)"/>.</param>
    /// <exception cref="BundledCatalogueNotFoundException">The version is not bundled.</exception>
    public static IAssetSource CreatePortrayalCatalogueSource(string productSpec, SpecVersion version)
    {
        ArgumentException.ThrowIfNullOrEmpty(productSpec);
        RequireVersion(productSpec, version);
        return new CachingAssetSource(CreateAssetSource(productSpec, version, "pc"));
    }

    private static string Normalize(string productSpec) => productSpec.Replace("-", "");

    private static bool IsBundled(string productSpec, SpecVersion version)
    {
        var versions = GetCatalogueVersions(productSpec);
        for (var i = 0; i < versions.Count; i++)
        {
            if (versions[i] == version) return true;
        }

        return false;
    }

    private static void RequireVersion(string productSpec, SpecVersion version)
    {
        if (!IsBundled(productSpec, version))
        {
            throw new BundledCatalogueNotFoundException(productSpec, version, GetCatalogueVersions(productSpec));
        }
    }

    private static Stream? TryOpen(EmbeddedAssetSource source, string fileName)
    {
        try
        {
            return source.OpenAsync(fileName).GetAwaiter().GetResult();
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }

    private static bool HasResource(string productSpec, SpecVersion? version, string subfolder, string fileName) =>
        ResourceAssembly.GetManifestResourceInfo($"{ResourcePrefix(productSpec, version, subfolder)}.{fileName}") is not null;

    private static EmbeddedAssetSource CreateAssetSource(string productSpec, SpecVersion? version, string subfolder) =>
        EmbeddedAssetSource.Create(ResourceAssembly, ResourcePrefix(productSpec, version, subfolder));

    private static string ResourcePrefix(string productSpec, SpecVersion? version, string subfolder)
    {
        // Normalize "S-111" → "S111" to match the content directory names.
        string normalized = Normalize(productSpec);

        // No version asked for: the latest version folder, or the
        // unversioned folder when the product has none.
        version ??= GetLatestCatalogueVersion(normalized);

        return version is { } v
            ? string.Create(CultureInfo.InvariantCulture, $"{ContentPrefix}.{normalized}._{v.Major}._{v.Minor}._{v.Clarification}.{subfolder}")
            : $"{ContentPrefix}.{normalized}.{subfolder}";
    }

    private static FrozenDictionary<string, IReadOnlyList<SpecVersion>> BuildVersionIndex()
    {
        var found = new Dictionary<string, SortedSet<SpecVersion>>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in ResourceAssembly.GetManifestResourceNames())
        {
            var match = VersionedResourceName().Match(name);
            if (!match.Success) continue;

            var version = new SpecVersion(
                int.Parse(match.Groups["major"].ValueSpan, CultureInfo.InvariantCulture),
                int.Parse(match.Groups["minor"].ValueSpan, CultureInfo.InvariantCulture),
                int.Parse(match.Groups["clar"].ValueSpan, CultureInfo.InvariantCulture));

            var product = match.Groups["product"].Value;
            if (!found.TryGetValue(product, out var set))
            {
                set = [];
                found[product] = set;
            }

            set.Add(version);
        }

        return found.ToFrozenDictionary(
            kv => kv.Key,
            kv => (IReadOnlyList<SpecVersion>)kv.Value.ToArray(),
            StringComparer.OrdinalIgnoreCase);
    }
}
