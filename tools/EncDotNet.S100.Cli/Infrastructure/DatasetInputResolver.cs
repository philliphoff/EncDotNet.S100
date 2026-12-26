using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Grib;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.TropicalCyclones;

namespace EncDotNet.S100.Cli.Infrastructure;

/// <summary>
/// Resolves the CLI's shared dataset-input grammar — a positional dataset,
/// exchange set (directory / <c>CATALOG.XML</c> / <c>.zip</c>) or plain
/// folder of datasets, repeated <c>--layer</c> options, and an exchange set
/// given with <c>--from</c> — to the list of <see cref="FileDatasetInput"/> a
/// <see cref="FileDatasetCatalog"/> is built from.
/// </summary>
/// <remarks>
/// Shared by <c>s100 identify</c> and <c>s100 mcp serve</c> so both build a
/// byte-identical catalog. The forms combine (each command decides which it
/// accepts together): an exchange set's datasets come first, then a folder's,
/// then single files. Datasets whose product specification is unsupported,
/// whose file is missing, or that fail to parse are skipped with a warning
/// rather than failing the whole resolution.
/// </remarks>
internal static class DatasetInputResolver
{
    /// <summary>
    /// Resolves the input grammar to dataset files, each detected to its
    /// product specification and paired with an S-101 external text resolver
    /// where applicable.
    /// </summary>
    /// <param name="input">The positional input (a single dataset, an exchange set or a plain folder of datasets), or <c>null</c>.</param>
    /// <param name="layers">Repeated <c>--layer</c> paths; empty when unused.</param>
    /// <param name="exchangeSet">Explicit <c>--from</c> exchange-set source, or <c>null</c>.</param>
    /// <param name="only">Optional comma-separated spec filter for the exchange-set form.</param>
    /// <param name="warnings">Accumulates human-readable skip warnings, in input order.</param>
    /// <param name="exchangeSetResolution">
    /// Set to the disposable that owns the opened exchange sets, which the
    /// datasets are read from; the caller must dispose it once the catalog is
    /// no longer needed. <c>null</c> when no exchange set
    /// was opened.
    /// </param>
    /// <param name="specHint">
    /// Optional product-spec hint (e.g. <c>"S-102"</c>, <c>"s102"</c>) that
    /// forces the spec for the <b>single-file</b> forms instead of
    /// auto-detecting it. Ignored for exchange sets and folders. When provided, the
    /// file is loaded as that spec even if auto-detection would fail.
    /// </param>
    /// <param name="keys">Opens the data-protected datasets of exchange sets; <c>null</c> to skip them.</param>
    public static List<FileDatasetInput> Resolve(
        string? input,
        string[] layers,
        string? exchangeSet,
        string? only,
        List<string> warnings,
        out IDisposable? exchangeSetResolution,
        string? specHint = null,
        ProtectedDataKeys? keys = null)
    {
        var skipped = new List<SkippedDataset>();
        var inputs = Resolve(input, layers, exchangeSet, only, skipped, out exchangeSetResolution, specHint, keys);
        warnings.AddRange(skipped.Select(s => s.Warning));
        return inputs;
    }

    /// <summary>
    /// Resolves the input grammar as <see cref="Resolve(string?, string[], string?, string?, List{string}, out IDisposable?, string?)"/>
    /// does, keeping each dataset skipped with why (issue #1583) rather than its warning alone.
    /// </summary>
    /// <param name="input">The positional input (a single dataset, an exchange set or a plain folder of datasets), or <c>null</c>.</param>
    /// <param name="layers">Repeated <c>--layer</c> paths; empty when unused.</param>
    /// <param name="exchangeSet">Explicit <c>--from</c> exchange-set source, or <c>null</c>.</param>
    /// <param name="only">Optional comma-separated spec filter for the exchange-set form.</param>
    /// <param name="skipped">Accumulates the datasets skipped, in input order.</param>
    /// <param name="exchangeSetResolution">Set to the disposable that owns the opened exchange sets; <c>null</c> when none was opened.</param>
    /// <param name="specHint">Optional product-spec hint for the single-file forms.</param>
    /// <param name="keys">Opens the data-protected datasets of exchange sets; <c>null</c> to skip them.</param>
    public static List<FileDatasetInput> Resolve(
        string? input,
        string[] layers,
        string? exchangeSet,
        string? only,
        List<SkippedDataset> skipped,
        out IDisposable? exchangeSetResolution,
        string? specHint = null,
        ProtectedDataKeys? keys = null)
    {
        exchangeSetResolution = null;
        var inputs = new List<FileDatasetInput>();
        var usedIds = new HashSet<string>(StringComparer.Ordinal);
        var resolutions = new List<IDisposable>();

        var positionalIsExchangeSet = !string.IsNullOrWhiteSpace(input) && ExchangeSetInput.LooksLikeExchangeSet(input);
        var exchangeSets = new[] { exchangeSet, positionalIsExchangeSet ? input : null }
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Cast<string>()
            .ToArray();

        IReadOnlySet<string>? onlySpecs = string.IsNullOrWhiteSpace(only) ? null : ParseOnlySpecs(only);
        foreach (var source in exchangeSets)
            AddExchangeSet(source, onlySpecs, inputs, usedIds, skipped, resolutions, keys);

        if (!positionalIsExchangeSet && !string.IsNullOrWhiteSpace(input) && Directory.Exists(input))
            AddFolder(input, onlySpecs, inputs, usedIds, skipped, resolutions, keys);

        var paths = layers.Concat(!positionalIsExchangeSet && !string.IsNullOrWhiteSpace(input) && !Directory.Exists(input) ? [input!] : []);
        foreach (var path in paths)
        {
            if (!File.Exists(path))
            {
                // A cell of an NIS file geodatabase (<path>.gdb/<DSNM>) opens as its translated S-57 cell (#1777).
                if (NisCells.ResolveCellPath(path, out var cellError) is { } cell)
                {
                    inputs.Add(new FileDatasetInput(
                        new DatasetId(UniqueId(cell.Id, usedIds)), NisCells.Spec, cell.File,
                        BuildExternalTextResolver(NisCells.Spec, cell.File)));
                    continue;
                }
                skipped.Add(cellError is null
                    ? SkippedDataset.Missing(path, path)
                    : new SkippedDataset(path, SkippedDatasetKind.Unsupported, cellError, cellError));
                continue;
            }

            // A caller-supplied spec hint forces the product for the single-file
            // forms; otherwise auto-detect from the file.
            var spec = !string.IsNullOrWhiteSpace(specHint)
                ? NormalizeSpecHint(specHint)
                : DatasetPipelineFactory.DetectProductSpec(path);
            if (spec is null)
            {
                skipped.Add(SkippedDataset.Unrecognized(path));
                continue;
            }

            var id = UniqueId(Path.GetFileName(path), usedIds);
            inputs.Add(new FileDatasetInput(
                new DatasetId(id), spec, path, BuildExternalTextResolver(spec, path)));
        }

        exchangeSetResolution = resolutions.Count switch
        {
            0 => null,
            1 => resolutions[0],
            _ => new Disposables(resolutions),
        };
        return inputs;
    }

    private static void AddExchangeSet(
        string source, IReadOnlySet<string>? onlySpecs, List<FileDatasetInput> inputs, HashSet<string> usedIds,
        List<SkippedDataset> skipped, List<IDisposable> resolutions, ProtectedDataKeys? keys, string? idPrefix = null)
    {
        var resolution = ExchangeSetLayerResolution.Resolve(source, onlySpecs, keys);
        resolutions.Add(resolution);
        skipped.AddRange(resolution.Skipped);

        foreach (var layer in resolution.Layers)
        {
            var id = UniqueId(idPrefix is null ? layer.File.RelativePath : $"{idPrefix}/{layer.File.RelativePath}", usedIds);
            inputs.Add(new FileDatasetInput(
                new DatasetId(id), layer.Spec, layer.Path,
                layer.Spec is "S-101" or "S-57"
                    ? new ExternalTextFileResolver(layer.File.Source, layer.File.RelativePath).AsDelegate()
                    : null,
                layer.File));
        }
    }

    /// <summary>The extensions of loose dataset files in a plain folder, as the Library indexes them.</summary>
    private static readonly string[] FolderDatasetExtensions = [".000", ".h5", ".hdf5", ".gml"];

    /// <summary>
    /// Adds a plain folder: each exchange set in it (a folder holding a
    /// catalogue, not searched further) and every loose dataset file, searched
    /// recursively. A folder holding a GRIB2 model run is one dataset, and
    /// a folder holding one storm's NHC advisory zips is another, both at
    /// once when it holds both (#1677). Other archives are left for the
    /// caller to open directly, with a warning.
    /// </summary>
    private static void AddFolder(
        string folder, IReadOnlySet<string>? onlySpecs, List<FileDatasetInput> inputs, HashSet<string> usedIds,
        List<SkippedDataset> skipped, List<IDisposable> resolutions, ProtectedDataKeys? keys)
    {
        var root = Path.GetFullPath(folder);
        var pending = new Stack<string>();
        pending.Push(root);
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
        while (pending.Count > 0)
        {
            var directory = pending.Pop();
            var relative = Path.GetRelativePath(root, directory).Replace(Path.DirectorySeparatorChar, '/');
            if (directory != root && ExchangeSetInput.LooksLikeExchangeSet(directory))
            {
                AddExchangeSet(directory, onlySpecs, inputs, usedIds, skipped, resolutions, keys, relative);
                continue;
            }

            // An NIS file geodatabase is one S-57 dataset per source cell, translated into the cache (#1777).
            if (NisCells.IsGeodatabase(directory))
            {
                if (IsIncluded(NisCells.Spec, onlySpecs) && NisCells.Materialize(directory, skipped) is { } cells)
                {
                    var gdbId = directory == root ? Path.GetFileName(root) : relative;
                    foreach (var cell in cells)
                    {
                        inputs.Add(new FileDatasetInput(
                            new DatasetId(UniqueId($"{gdbId}/{cell.DatasetName}", usedIds)), NisCells.Spec, cell.Path,
                            BuildExternalTextResolver(NisCells.Spec, cell.Path)));
                    }
                }
                continue;
            }

            // A folder holding one weather model run (GRIB2 files, one per forecast hour) is one dataset (#1075),
            // as is a folder of one storm's NHC advisory zips (#1294). Each kind is detected on its own, so a
            // folder holding both is two datasets (#1677).
            var folderId = directory == root ? Path.GetFileName(root) : relative;
            var isGribRun = GribRunFolder.IsRunFolder(directory);
            if (isGribRun && IsIncluded(GribDatasetProcessor.SpecName, onlySpecs))
            {
                inputs.Add(new FileDatasetInput(
                    new DatasetId(UniqueId(folderId, usedIds)), GribDatasetProcessor.SpecName, directory, null));
            }

            var advisory = NhcAdvisoryFiles.Find(directory);
            string? advisoryStorm = null;
            if (advisory is not null)
            {
                NhcAdvisoryFiles.TryParseFileName(Path.GetFileName(advisory.ForecastZip), out _, out advisoryStorm, out _);
                if (IsIncluded(TropicalCycloneDatasetProcessor.SpecName, onlySpecs))
                {
                    // Beside a GRIB2 run, the folder's path is the run's: the advisory is read from its
                    // latest forecast zip, which finds the same siblings, so each dataset keeps a path of its own.
                    var (id, path) = isGribRun
                        ? (Path.GetRelativePath(root, advisory.ForecastZip).Replace(Path.DirectorySeparatorChar, '/'), advisory.ForecastZip)
                        : (folderId, directory);
                    inputs.Add(new FileDatasetInput(
                        new DatasetId(UniqueId(id, usedIds)), TropicalCycloneDatasetProcessor.SpecName, path, null));
                }
            }

            foreach (var file in Directory.EnumerateFiles(directory, "*", options).Order(StringComparer.Ordinal))
            {
                if (isGribRun && GribRunFolder.IsGrib2(file))
                    continue;
                var extension = Path.GetExtension(file);
                if (string.Equals(extension, ".zip", StringComparison.OrdinalIgnoreCase))
                {
                    // The advisory folder's storm's zips are the folder's advisory dataset (#1294).
                    if (advisoryStorm is not null
                        && NhcAdvisoryFiles.TryParseFileName(Path.GetFileName(file), out _, out var storm, out _)
                        && string.Equals(storm, advisoryStorm, StringComparison.Ordinal))
                    {
                        continue;
                    }
                    skipped.Add(new SkippedDataset(
                        file,
                        SkippedDatasetKind.Unsupported,
                        "Skipped: an archive in a folder. Serve it on its own.",
                        $"Skipped archive in a folder (open it directly): {file}"));
                    continue;
                }
                if (!FolderDatasetExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
                    continue;

                var spec = DatasetPipelineFactory.DetectProductSpec(file);
                if (spec is null)
                {
                    // A dataset's extension that no product claims: said, as a single file is.
                    skipped.Add(SkippedDataset.Unrecognized(file));
                    continue;
                }

                if (!IsIncluded(spec, onlySpecs))
                    continue;

                var id = UniqueId(Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/'), usedIds);
                inputs.Add(new FileDatasetInput(new DatasetId(id), spec, file, BuildExternalTextResolver(spec, file)));
            }

            foreach (var child in Directory.EnumerateDirectories(directory, "*", options).Order(StringComparer.Ordinal).Reverse())
                pending.Push(child);
        }
    }

    /// <summary>Disposes several exchange-set resolutions as one.</summary>
    private sealed class Disposables(IReadOnlyList<IDisposable> items) : IDisposable
    {
        public void Dispose()
        {
            foreach (var item in items)
                item.Dispose();
        }
    }

    /// <summary>
    /// Builds a file-name → text resolver for an S-101 / S-57 cell's
    /// <c>fileReference</c> attributes rooted at the cell's own directory, so
    /// referenced text is surfaced. Returns <c>null</c> for other specs.
    /// </summary>
    private static Func<string, string?>? BuildExternalTextResolver(string spec, string path)
    {
        if (spec is not ("S-101" or "S-57"))
            return null;

        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (string.IsNullOrEmpty(directory))
            return null;

        var source = FileSystemAssetSource.Create(directory);
        return new ExternalTextFileResolver(source, Path.GetFileName(path)).AsDelegate();
    }

    /// <summary>
    /// Normalises a product-spec hint to the canonical <c>S-NNN</c> form the
    /// projector switches on (e.g. <c>"s102"</c>, <c>"S102"</c>, <c>"s-102"</c>
    /// → <c>"S-102"</c>). An unrecognised shape is passed through trimmed so the
    /// projector rejects it as unsupported.
    /// </summary>
    private static string NormalizeSpecHint(string hint)
    {
        var compact = hint.Trim().Replace("-", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
        if (compact.Length > 1 && compact[0] == 'S' && compact[1..].All(char.IsDigit))
        {
            return $"S-{compact[1..]}";
        }
        return hint.Trim();
    }

    private static string UniqueId(string candidate, HashSet<string> used)
    {
        var id = string.IsNullOrEmpty(candidate) ? "dataset" : candidate;
        if (used.Add(id))
            return id;

        for (var i = 2; ; i++)
        {
            var next = $"{id}#{i}";
            if (used.Add(next))
                return next;
        }
    }

    /// <summary>Whether <paramref name="spec"/> passes the <c>--only</c> filter; everything does without one.</summary>
    private static bool IsIncluded(string spec, IReadOnlySet<string>? onlySpecs) =>
        onlySpecs is null || onlySpecs.Contains(NormalizeOnlyToken(spec));

    private static IReadOnlySet<string> ParseOnlySpecs(string only) =>
        only.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(NormalizeOnlyToken)
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// Normalises a spec token to the CATALOG.XML-comparable form the exchange
    /// set resolver expects: hyphens removed and upper-cased
    /// (e.g. <c>s-101</c> → <c>S101</c>).
    /// </summary>
    private static string NormalizeOnlyToken(string token) =>
        token.Replace("-", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
}
