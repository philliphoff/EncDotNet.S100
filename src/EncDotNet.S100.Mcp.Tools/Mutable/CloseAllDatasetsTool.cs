using System.ComponentModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Query;

namespace EncDotNet.S100.Mcp.Tools.Mutable;

/// <summary>Result payload for <see cref="CloseAllDatasetsTool"/>.</summary>
public sealed record CloseAllDatasetsResult(
    [property: Description("True when at least one dataset was removed.")] bool Removed,
    [property: Description("Number of datasets removed, read or not.")] int Count,
    [property: Description("Metadata for the removed datasets that had been read; those not read are only counted, in Deferred.")] IReadOnlyList<RemovedDataset> RemovedDatasets,
    [property: Description("How many of the removed datasets were open but hadn't been read yet.")] int Deferred);

/// <summary>
/// Mutating tool that unloads every open dataset, including those the host hasn't
/// read yet. Renderer-neutral: it drives the shared <see cref="IMutableDatasetCatalog"/>.
/// </summary>
public sealed class CloseAllDatasetsTool
{
    /// <summary>The MCP tool name as exposed to clients.</summary>
    public const string Name = "close_all_datasets";

    private readonly IMutableDatasetCatalog _catalog;

    /// <summary>Creates the tool bound to a mutable catalog.</summary>
    public CloseAllDatasetsTool(IMutableDatasetCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        _catalog = catalog;
    }

    /// <summary>Unloads every open dataset.</summary>
    public Task<ToolResult<CloseAllDatasetsResult>> InvokeAsync(CancellationToken ct = default)
    {
        var removed = _catalog.RemoveAll();

        // A large exchange set can have thousands of unread cells: count them
        // rather than list them, as open_dataset does.
        var read = removed.Where(d => !d.Deferred).ToList();

        return Task.FromResult(ToolResult<CloseAllDatasetsResult>.Ok(new CloseAllDatasetsResult(
            Removed: removed.Count > 0,
            Count: removed.Count,
            RemovedDatasets: read,
            Deferred: removed.Count - read.Count)));
    }
}
