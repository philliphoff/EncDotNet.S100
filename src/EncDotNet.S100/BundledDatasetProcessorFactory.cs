using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Scripting;

namespace EncDotNet.S100;

/// <summary>
/// A ready-to-use <see cref="IDatasetProcessorFactory"/> seeded with the
/// official S-100 feature and portrayal catalogues bundled in
/// <c>EncDotNet.S100.Specifications</c> and supporting every built-in product.
/// </summary>
/// <remarks>
/// <para>
/// Hand it to <c>S100MapsuiOptions.DatasetPipelineFactory</c> (or any other
/// <see cref="IDatasetProcessorFactory"/> consumer) so a host can load datasets
/// from a path without hand-wiring the portrayal / feature catalogue managers,
/// the Lua engine, the CRS transform factory, and the product registry. This is
/// the one-call replacement for the multi-step bootstrap a host would otherwise
/// copy from the viewer or CLI.
/// </para>
/// <para>
/// The factory owns long-lived catalogue managers whose parse caches survive for
/// its lifetime; <see cref="Dispose"/> releases them, so keep one instance alive
/// for as long as datasets are loaded and dispose it with (or before) the owning
/// session.
/// </para>
/// </remarks>
public sealed class BundledDatasetProcessorFactory : IDatasetProcessorFactory, IDisposable
{
    private readonly S100PipelineHost _host;
    private bool _disposed;

    private BundledDatasetProcessorFactory(S100PipelineHost host) => _host = host;

    /// <summary>
    /// Creates a factory seeded with the bundled official catalogues for every
    /// available product specification.
    /// </summary>
    public static BundledDatasetProcessorFactory Create() =>
        Create(LuaEngineKinds.Default);

    /// <summary>
    /// Creates a factory seeded with the bundled official catalogues for every
    /// available product specification, running Lua portrayal on the given
    /// engine.
    /// </summary>
    /// <param name="luaEngine">The Lua engine that runs the portrayal rules.</param>
    /// <returns>The factory.</returns>
    public static BundledDatasetProcessorFactory Create(LuaEngineKind luaEngine) =>
        Create(luaEngine, CatalogueEditionPolicy.Latest);

    /// <summary>
    /// Creates a factory seeded with the bundled official catalogues for every
    /// available product specification, running Lua portrayal on the given
    /// engine and drawing charts with the bundled catalogue edition
    /// <paramref name="catalogueEdition"/> chooses, for every product that
    /// bundles several.
    /// </summary>
    /// <param name="luaEngine">The Lua engine that runs the portrayal rules.</param>
    /// <param name="catalogueEdition">Which bundled catalogue edition draws each chart.</param>
    /// <returns>The factory.</returns>
    public static BundledDatasetProcessorFactory Create(LuaEngineKind luaEngine, CatalogueEditionPolicy catalogueEdition) =>
        Create(luaEngine, catalogueEdition, ChartTheme.Ecdis);

    /// <summary>
    /// Creates a factory seeded with the bundled official catalogues for every
    /// available product specification, running Lua portrayal on the given
    /// engine, drawing charts with <paramref name="catalogueEdition"/>, and
    /// applying <paramref name="chartTheme"/> to S-101 / S-57 charts.
    /// </summary>
    /// <param name="luaEngine">The Lua engine that runs the portrayal rules.</param>
    /// <param name="catalogueEdition">Which bundled catalogue edition draws each chart.</param>
    /// <param name="chartTheme">The visual portrayal theme for S-101 and S-57 charts.</param>
    /// <returns>The factory.</returns>
    public static BundledDatasetProcessorFactory Create(
        LuaEngineKind luaEngine,
        CatalogueEditionPolicy catalogueEdition,
        ChartTheme chartTheme) =>
        new(S100PipelineHost.Create(luaEngine: luaEngine, catalogueEdition: catalogueEdition, chartTheme: chartTheme));

    /// <summary>
    /// Which bundled catalogue edition draws each product's charts. Set a
    /// product's policy here to change the edition of processors created
    /// afterwards; reopen its datasets to redraw them.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The factory has been disposed.</exception>
    public CatalogueEditions CatalogueEditions
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _host.CatalogueEditions;
        }
    }

    /// <summary>
    /// The visual portrayal theme applied to bundled S-101 and S-57 charts.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The factory has been disposed.</exception>
    public ChartTheme ChartTheme
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _host.ChartTheme;
        }
    }

    /// <summary>
    /// Switches the chart theme on the bundled S-101 portrayal catalogues.
    /// Reopen existing S-101 / S-57 datasets to redraw them with the new theme.
    /// </summary>
    /// <param name="chartTheme">The theme to apply.</param>
    /// <returns><see langword="true"/> when the theme changed.</returns>
    /// <exception cref="ObjectDisposedException">The factory has been disposed.</exception>
    public bool SetChartTheme(ChartTheme chartTheme)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _host.SetChartTheme(chartTheme);
    }

    /// <inheritdoc />
    public IDatasetProcessor CreateProcessor(string path)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _host.Factory.CreateProcessor(path);
    }

    /// <summary>
    /// Creates a processor for the file at <paramref name="path"/>, honouring an
    /// optional caller-declared product specification
    /// (<paramref name="declaredProductSpec"/>) — e.g. a <c>--spec</c> hint or an
    /// exchange-set catalogue spec — instead of re-detecting it from the file.
    /// When the declared spec is null, blank, or unrecognised, detection from the
    /// file is used, identical to <see cref="CreateProcessor(string)"/>. Lets a
    /// host load a dataset whose product cannot be sniffed from its bytes but is
    /// known from an out-of-band source.
    /// </summary>
    /// <param name="path">Path to the dataset file on the local file system.</param>
    /// <param name="declaredProductSpec">
    /// The caller-declared product specification (e.g. <c>"S-101"</c>), or
    /// <c>null</c>/blank to detect the product from the file instead.
    /// </param>
    /// <returns>The dataset processor for the file.</returns>
    public IDatasetProcessor CreateProcessor(string path, string? declaredProductSpec)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        // A folder that is one dataset (a GRIB2 run, #1075) is detected and built by path.
        if (string.IsNullOrWhiteSpace(declaredProductSpec) || System.IO.Directory.Exists(path))
            return _host.Factory.CreateProcessor(path);

        var full = System.IO.Path.GetFullPath(path);
        var directory = System.IO.Path.GetDirectoryName(full)
            ?? throw new ArgumentException("Path must include a directory.", nameof(path));
        var source = Core.FileSystemAssetSource.Create(directory);
        return _host.CreateProcessor(source, System.IO.Path.GetFileName(full), declaredProductSpec);
    }

    /// <inheritdoc />
    public IDatasetProcessor CreateProcessor(
        Core.IAssetSource source,
        string relativePath,
        string? declaredProductSpec = null,
        IReadOnlyDictionary<string, string>? supportFiles = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _host.Factory.CreateProcessor(source, relativePath, declaredProductSpec, supportFiles);
    }

    /// <inheritdoc />
    public IDatasetProcessor CreateProcessorWithFilesystemUpdates(string path)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _host.Factory.CreateProcessorWithFilesystemUpdates(path);
    }

    /// <summary>Releases the bundled catalogue managers and their caches.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _host.Dispose();
    }
}
