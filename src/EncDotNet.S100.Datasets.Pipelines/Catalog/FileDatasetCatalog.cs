using System.Security.Cryptography;
using EncDotNet.S100.Hdf5;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Scripting;

namespace EncDotNet.S100.Datasets.Pipelines.Catalog;

/// <summary>
/// One dataset file to load into a <see cref="FileDatasetCatalog"/>.
/// </summary>
/// <param name="Id">Stable identifier for the dataset within the catalog session.</param>
/// <param name="Spec">
/// The detected product specification name (e.g. <c>"S-101"</c>,
/// <c>"S-102"</c>), typically from <c>DatasetPipelineFactory.DetectProductSpec</c>.
/// </param>
/// <param name="Path">
/// Filesystem path to the dataset file (absolute, or relative to the current working directory).
/// With a <paramref name="SourceFile"/> it only identifies the dataset, in messages and the like,
/// and no file need exist there (<c>set.zip/S-101/cell.000</c>).
/// </param>
/// <param name="ExternalTextResolver">
/// Optional file-name → text delegate for S-101 <c>fileReference</c>
/// attributes (S-101 Feature Catalogue); <c>null</c> for non-S-101 specs or
/// loose cells with no sibling text files.
/// </param>
/// <param name="SourceFile">
/// Where to read the dataset when it's inside an asset source, such as an
/// exchange set's ZIP archive; <c>null</c> to read the file at <paramref name="Path"/>.
/// </param>
public sealed record FileDatasetInput(
    DatasetId Id,
    string Spec,
    string Path,
    Func<string, string?>? ExternalTextResolver = null,
    DatasetSourceFile? SourceFile = null)
{
    /// <summary>Whether there is a dataset to open; one in an asset source is taken to exist.</summary>
    internal bool FileExists => SourceFile is not null || File.Exists(Path);

    /// <summary>Opens the dataset as a seekable stream.</summary>
    internal Stream Open() => SourceFile is { } file
        ? AssetSourceHelpers.OpenSeekable(file.Source, file.RelativePath)
        : File.OpenRead(Path);
}

/// <summary>
/// A read-only, file-backed <see cref="IDatasetCatalog"/> built once from a
/// fixed set of dataset files — the headless counterpart to the viewer's
/// live catalog, used by the CLI <c>identify</c> command to run the same
/// pick services (<c>IdentifyFeaturesService</c> /
/// <c>SampleCoverageService</c>) the MCP surface exposes, without an open
/// viewer or MCP server.
/// </summary>
/// <remarks>
/// <para>
/// Each input is opened, sniffed to its product specification by the caller,
/// and projected via <see cref="LoadedDatasetProjector"/> so the catalog
/// entries are byte-identical to those a viewer would produce. Vector
/// products (S-101 and the GML specs) are fully materialised into managed
/// model objects; coverage products (S-102 / S-104 / S-111) are read
/// eagerly into managed value arrays, so the snapshot is self-contained and
/// no file handle is held open past <see cref="Build"/>.
/// </para>
/// <para>
/// The catalog is immutable: <see cref="Changed"/> is declared to satisfy
/// <see cref="IDatasetCatalog"/> but never raised. A file that cannot be
/// opened, parsed, or whose spec is unsupported is skipped and reported via
/// <see cref="Warnings"/> rather than failing the whole build.
/// </para>
/// </remarks>
public sealed class FileDatasetCatalog : IDatasetCatalog
{
    private FileDatasetCatalog(IReadOnlyList<LoadedDataset> datasets, IReadOnlyList<string> warnings)
    {
        Datasets = datasets;
        Warnings = warnings;
    }

    /// <inheritdoc />
    public IReadOnlyList<LoadedDataset> Datasets { get; }

    /// <summary>
    /// Human-readable warnings for inputs that were skipped (unsupported
    /// spec, missing file, or a parse failure), in input order.
    /// </summary>
    public IReadOnlyList<string> Warnings { get; }

    /// <inheritdoc />
    /// <remarks>Never raised — the catalog is a fixed, one-shot snapshot.</remarks>
    public event EventHandler<DatasetCatalogChangedEventArgs>? Changed
    {
        add { }
        remove { }
    }

    /// <summary>
    /// Builds a catalog by projecting each input file into a
    /// <see cref="LoadedDataset"/>.
    /// </summary>
    /// <param name="inputs">The dataset files to load, in the desired order.</param>
    /// <param name="transforms">
    /// Optional CRS transform factory used when projecting coverage bounds. For
    /// projected S-102 tiles (e.g. UTM) this reprojects the native grid extent
    /// into WGS-84 so <see cref="LoadedDataset.Bounds"/> matches the WGS-84
    /// point-in-bounds test used when sampling; when null a naive fallback is
    /// used, which leaves projected-tile bounds in native metres.
    /// </param>
    /// <param name="luaEngine">
    /// A Lua engine, so route checks over the catalog can portray S-101 cells
    /// for their alerts (#1127); see <see cref="LoadedDatasetProjector.Project(DatasetId, string, Stream, Func{string, string?}?, ICrsTransformFactory?, ProductRegistry?, ILuaEngine?)"/>.
    /// </param>
    /// <returns>An immutable catalog whose <see cref="Datasets"/> holds every
    /// successfully projected input and whose <see cref="Warnings"/> reports
    /// the rest.</returns>
    public static FileDatasetCatalog Build(
        IEnumerable<FileDatasetInput> inputs,
        ICrsTransformFactory? transforms = null,
        ILuaEngine? luaEngine = null)
    {
        ArgumentNullException.ThrowIfNull(inputs);

        var datasets = new List<LoadedDataset>();
        var warnings = new List<string>();

        foreach (var input in inputs)
        {
            if (input is null)
            {
                continue;
            }

            if (string.IsNullOrEmpty(input.Path) || !input.FileExists)
            {
                warnings.Add($"Skipped missing dataset file: {input.Path}");
                continue;
            }

            LoadedDataset? projected;
            try
            {
                using var stream = input.Open();
                projected = LoadedDatasetProjector.Project(
                    input.Id, input.Spec, stream, input.ExternalTextResolver, transforms, luaEngine: luaEngine);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                or FormatException or NotSupportedException or S100DatasetSchemaException or CryptographicException)
            {
                // A non-conforming HDF5 dataset (e.g. a missing required grid
                // attribute) is skipped like any other unreadable input; the
                // schema exception's message names the group, the attribute and
                // the declared edition.
                warnings.Add($"Skipped unreadable dataset '{input.Path}': {ex.Message}");
                continue;
            }

            if (projected is null)
            {
                warnings.Add(
                    $"Skipped unsupported dataset (no known product specification '{input.Spec}'): {input.Path}");
                continue;
            }

            datasets.Add(projected);
        }

        return new FileDatasetCatalog(datasets, warnings);
    }
}
