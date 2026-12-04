using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Services.McpCapabilities;

/// <summary>
/// The viewer's <see cref="ICatalogueEditionController"/>, behind MCP
/// <c>set_catalogue_version</c>: sets the policy through the
/// <see cref="CatalogueRegistry"/>, as the Catalogues activity's Edition
/// chooser does, waits for the product's datasets to redraw and reports which
/// edition draws each.
/// </summary>
internal sealed class ViewerCatalogueEditionController : ICatalogueEditionController
{
    private readonly CatalogueRegistry _registry;
    private readonly CatalogueRedrawCoordinator _redraw;
    private readonly Func<IEnumerable<DatasetEntry>> _entries;
    private readonly Func<Func<Task>, Task> _onUiThread;

    /// <summary>Creates the controller.</summary>
    /// <param name="registry">Holds and saves the policy.</param>
    /// <param name="redraw">Redraws the product's datasets after a change.</param>
    /// <param name="entries">The datasets in the panel.</param>
    /// <param name="onUiThread">Runs work on the UI thread; <see cref="UiThread.InvokeAsync(Func{Task})"/> in the app.</param>
    public ViewerCatalogueEditionController(
        CatalogueRegistry registry,
        CatalogueRedrawCoordinator redraw,
        Func<IEnumerable<DatasetEntry>> entries,
        Func<Func<Task>, Task> onUiThread)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(redraw);
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(onUiThread);
        _registry = registry;
        _redraw = redraw;
        _entries = entries;
        _onUiThread = onUiThread;
    }

    /// <inheritdoc />
    public IReadOnlyList<string> VersionedProducts => CatalogueEditions.VersionedProducts;

    /// <inheritdoc />
    public IReadOnlyList<SpecVersion> GetBundledVersions(string product) => CatalogueEditions.GetBundledVersions(product);

    /// <inheritdoc />
    public CatalogueEditionPolicy GetPolicy(string product) => _registry.Editions.GetPolicy(product);

    /// <inheritdoc />
    public async Task<IReadOnlyList<CatalogueEditionInUse>> SetPolicyAsync(
        string product, CatalogueEditionPolicy policy, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(product);
        cancellationToken.ThrowIfCancellationRequested();
        var name = SpecName.Normalize(product);

        IReadOnlyList<CatalogueEditionInUse> inUse = [];
        await _onUiThread(async () =>
        {
            // The same path as the Edition chooser: saved, then the product's
            // datasets redraw. Setting the current policy redraws nothing.
            if (_registry.SetEditionPolicy(name, policy))
                await _redraw.LastRedraw.ConfigureAwait(true);
            inUse = [.. _entries()
                .Where(e => SpecName.TryNormalize(e.ProductSpec, out var spec) && spec == name)
                .Select(e => e.CatalogueEdition is { } choice ? new CatalogueEditionInUse(e.Id.Value, choice, e.ValuesNotInEdition) : null)
                .OfType<CatalogueEditionInUse>()];
        }).ConfigureAwait(false);
        return inUse;
    }
}
