using System.Globalization;
using EncDotNet.S100.Core;

namespace EncDotNet.S100.Specifications;

/// <summary>
/// Thrown when a caller asks <see cref="Specification"/> for a catalogue
/// version that is not bundled for the product.
/// </summary>
public sealed class BundledCatalogueNotFoundException : Exception
{
    /// <summary>
    /// Creates the exception for a product and the version that was asked for.
    /// </summary>
    /// <param name="productSpec">The product specification identifier as given (e.g. "S-101").</param>
    /// <param name="version">The catalogue version that was asked for.</param>
    /// <param name="bundledVersions">The versions that are bundled for the product.</param>
    public BundledCatalogueNotFoundException(string productSpec, SpecVersion version, IReadOnlyList<SpecVersion> bundledVersions)
        : base(BuildMessage(productSpec, version, bundledVersions))
    {
        ProductSpec = productSpec;
        Version = version;
        BundledVersions = bundledVersions;
    }

    /// <summary>The product specification identifier as given.</summary>
    public string ProductSpec { get; }

    /// <summary>The catalogue version that was asked for.</summary>
    public SpecVersion Version { get; }

    /// <summary>The catalogue versions bundled for the product, oldest first.</summary>
    public IReadOnlyList<SpecVersion> BundledVersions { get; }

    private static string BuildMessage(string productSpec, SpecVersion version, IReadOnlyList<SpecVersion> bundledVersions) =>
        bundledVersions.Count == 0
            ? string.Create(CultureInfo.InvariantCulture, $"No versioned catalogues are bundled for {productSpec}; version {version} is not available.")
            : string.Create(CultureInfo.InvariantCulture, $"Catalogue version {version} is not bundled for {productSpec}. Bundled versions: {string.Join(", ", bundledVersions)}.");
}
