using System.ComponentModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Query;

namespace EncDotNet.S100.Mcp.Tools.Mutable;

/// <summary>Request payload for <see cref="CloseDatasetTool"/>.</summary>
public sealed record CloseDatasetRequest(
    [property: Description("Catalog id of the dataset to unload.")] string? Id = null);

/// <summary>Result payload for <see cref="CloseDatasetTool"/>.</summary>
public sealed record CloseDatasetResult(
    [property: Description("The id that was requested.")] string Id,
    [property: Description("True when a dataset was removed.")] bool Removed,
    [property: Description("Number of datasets removed (0 for an unknown id).")] int Count,
    [property: Description("Metadata for the datasets that were removed.")] IReadOnlyList<RemovedDataset> RemovedDatasets);

/// <summary>
/// Mutating tool that unloads an open dataset by its catalog id, whether or not
/// the host has read it yet.
/// Renderer-neutral: it drives the shared <see cref="IMutableDatasetCatalog"/>.
/// An unknown / already-removed id resolves gracefully as a non-error
/// <c>removed:false</c> result.
/// </summary>
public sealed class CloseDatasetTool
{
    /// <summary>The MCP tool name as exposed to clients.</summary>
    public const string Name = "close_dataset";

    private readonly IMutableDatasetCatalog _catalog;

    /// <summary>Creates the tool bound to a mutable catalog.</summary>
    public CloseDatasetTool(IMutableDatasetCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        _catalog = catalog;
    }

    /// <summary>Unloads the dataset matching the requested id.</summary>
    public Task<ToolResult<CloseDatasetResult>> InvokeAsync(
        CloseDatasetRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var id = request.Id;
        if (string.IsNullOrWhiteSpace(id))
        {
            return Task.FromResult(ToolResult<CloseDatasetResult>.Err(new InvalidArgument(
                "id", "a non-empty dataset id is required")));
        }
        id = id.Trim();

        // An id that isn't (or is no longer) open removes nothing.
        var removed = _catalog.Remove(new DatasetId(id));

        return Task.FromResult(ToolResult<CloseDatasetResult>.Ok(new CloseDatasetResult(
            Id: id,
            Removed: removed.Count > 0,
            Count: removed.Count,
            RemovedDatasets: removed)));
    }
}
