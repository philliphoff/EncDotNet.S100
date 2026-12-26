using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.ExchangeSets;

namespace EncDotNet.S100.Cli.Infrastructure;

/// <summary>
/// One dataset discovered in an exchange set, ready to be opened as a composite
/// layer.
/// </summary>
/// <param name="Path">
/// The dataset's full path, which identifies it: in a ZIP archive, the archive's
/// path followed by the entry's (<c>/data/set.zip/S-101/cell.000</c>). Read it
/// through <paramref name="File"/>.
/// </param>
/// <param name="Spec">The detected product specification (e.g. <c>"S-101"</c>).</param>
/// <param name="File">Where to read the dataset.</param>
internal readonly record struct ResolvedExchangeSetLayer(string Path, string Spec, DatasetSourceFile File);

/// <summary>
/// Discovers the renderable datasets in an S-100 exchange set (a directory
/// containing a top-level <c>CATALOG.XML</c>, a <c>CATALOG.XML</c> file, or a
/// <c>.zip</c> archive whose root holds one), so <c>s100 render</c> can composite the whole set without
/// the user enumerating every <c>--layer</c>.
/// </summary>
/// <remarks>
/// <para>
/// S-100 Edition 5.2.1 Part 17. This is discovery + layer-list assembly on top
/// of the composite engine exposed by #402: it parses the catalogue with
/// <see cref="ExchangeCatalogueReader"/>, groups S-101 base cells and their
/// sequential updates with <see cref="S101ExchangeSetUpdatePlan"/>, and returns
/// the base/single datasets in catalogue order.
/// </para>
/// <para>
/// Carrying over the #402 composite limitations: the composite path applies
/// <b>no</b> S-101 sequential/sibling updates, so update files (and orphan
/// updates) are intentionally skipped here — only base and single cells are
/// composited. Datasets whose product specification is unsupported, whose file
/// is missing, or that declare data protection (encryption, which this CLI
/// cannot decrypt) are skipped with a warning rather than failing the whole
/// render.
/// </para>
/// <para>
/// The datasets are read through the set's <see cref="IAssetSource"/>; nothing is
/// extracted to disk. The resolution owns the source and closes it on
/// <see cref="Dispose"/>, so keep it until the datasets are no longer used.
/// </para>
/// </remarks>
internal sealed class ExchangeSetLayerResolution : IDisposable
{
    private readonly IAssetSource _source;

    private ExchangeSetLayerResolution(
        IReadOnlyList<ResolvedExchangeSetLayer> layers,
        IReadOnlyList<SkippedDataset> skipped,
        IAssetSource source)
    {
        Layers = layers;
        Skipped = skipped;
        Warnings = [.. skipped.Select(s => s.Warning)];
        _source = source;
    }

    /// <summary>The resolved renderable datasets, in catalogue order.</summary>
    public IReadOnlyList<ResolvedExchangeSetLayer> Layers { get; }

    /// <summary>
    /// Human-readable warnings for datasets that were discovered but skipped
    /// (unsupported spec, missing file, orphan update, or data-protected).
    /// </summary>
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>The datasets that were discovered but skipped, with why (issue #1583); <see cref="Warnings"/> are their warnings.</summary>
    public IReadOnlyList<SkippedDataset> Skipped { get; }

    /// <summary>
    /// Resolves the renderable datasets in the exchange set at
    /// <paramref name="path"/>.
    /// </summary>
    /// <param name="path">
    /// A directory containing a top-level <c>CATALOG.XML</c>, a <c>CATALOG.XML</c>
    /// file, or a <c>.zip</c> archive whose root holds one.
    /// </param>
    /// <param name="only">
    /// When non-empty, restricts the result to datasets whose detected product
    /// specification (case-insensitive, e.g. <c>S101</c> or <c>S-101</c>) is in
    /// the set; other supported datasets are silently omitted.
    /// </param>
    /// <returns>The resolution (which the caller owns and must dispose).</returns>
    /// <exception cref="FileNotFoundException">No catalogue was found.</exception>
    public static ExchangeSetLayerResolution Resolve(string path, IReadOnlySet<string>? only = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        var (source, cataloguePath, kind) = ExchangeSetInput.Open(path);
        try
        {
            var root = kind == "catalogue"
                ? Path.GetDirectoryName(Path.GetFullPath(path)) ?? Path.GetFullPath(".")
                : Path.GetFullPath(path);
            ExchangeCatalogue catalogue;
            using (var stream = source.OpenAsync(cataloguePath).GetAwaiter().GetResult())
                catalogue = ExchangeCatalogueReader.Read(stream);

            var layers = new List<ResolvedExchangeSetLayer>();
            var skipped = new List<SkippedDataset>();
            var plan = S101ExchangeSetUpdatePlan.Build(catalogue.CurrentDatasets);

            foreach (var item in plan)
            {
                var metadata = item.Base;
                var relativePath = metadata.RelativePath;

                // The composite path applies no S-101 updates, so an update with
                // no base in this set has nothing to attach to and is dropped.
                if (item.Kind == S101LoadItemKind.OrphanUpdate)
                {
                    skipped.Add(new SkippedDataset(
                        Path.GetFullPath(Path.Combine(root, relativePath)),
                        SkippedDatasetKind.Unsupported,
                        "Skipped: an S-101 update with no base cell in the exchange set.",
                        $"Skipped orphan S-101 update (no base cell in set): {relativePath}"));
                    continue;
                }

                // This CLI has no decryption keys, so a data-protected dataset
                // cannot be opened; skip it visibly rather than failing the set.
                if (metadata.DataProtection)
                {
                    skipped.Add(SkippedDataset.Protected(Path.GetFullPath(Path.Combine(root, relativePath)), relativePath));
                    continue;
                }

                var absolutePath = Path.GetFullPath(Path.Combine(root, relativePath));
                if (FindFile(source, relativePath) is not { } storedPath)
                {
                    skipped.Add(SkippedDataset.Missing(absolutePath, relativePath));
                    continue;
                }

                // Prefer the catalogue's declared product specification; fall
                // back to content sniffing when the catalogue omits it (common
                // for ISO 8211 / HDF5 sets), so such datasets are not spuriously
                // reported as unsupported.
                var spec = DatasetPipelineFactory.MapProductSpecificationToSpec(metadata.ProductSpecification)
                    ?? DatasetPipelineFactory.DetectProductSpecFromSource(source, storedPath);
                if (spec is null)
                {
                    skipped.Add(SkippedDataset.Unrecognized(absolutePath, relativePath, new DatasetSourceFile(source, storedPath)));
                    continue;
                }

                if (only is { Count: > 0 } && !only.Contains(NormalizeSpec(spec)))
                    continue;

                layers.Add(new ResolvedExchangeSetLayer(absolutePath, spec, new DatasetSourceFile(source, storedPath)));
            }

            return new ExchangeSetLayerResolution(layers, skipped, source);
        }
        catch
        {
            source.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Normalizes a spec token to the comparison form used for <c>--only</c>:
    /// upper-cased with hyphens removed (so <c>S-101</c> and <c>s101</c> match).
    /// </summary>
    public static string NormalizeSpec(string spec) =>
        spec.Replace("-", string.Empty, StringComparison.Ordinal).ToUpperInvariant();

    /// <summary>
    /// The path <paramref name="source"/> stores <paramref name="relativePath"/>
    /// under, or <see langword="null"/> when it has no such file or the path
    /// leads outside the exchange set.
    /// </summary>
    private static string? FindFile(IAssetSource source, string relativePath)
    {
        // An archive matches names ignoring case, as extracting it on Windows or macOS would.
        if (source is not FileSystemAssetSource folder)
            return source.FindPathIgnoringCase(relativePath);

        var full = Path.GetFullPath(Path.Combine(folder.RootPath, relativePath));
        return full.StartsWith(Path.TrimEndingDirectorySeparator(folder.RootPath) + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            && File.Exists(full)
                ? relativePath
                : null;
    }

    /// <inheritdoc />
    public void Dispose() => _source.Dispose();
}
