using EncDotNet.S100.Portrayals;

namespace EncDotNet.S100.Datasets.Pipelines;

/// <summary>
/// A dataset processor whose portrayal can apply portrayal workarounds
/// (encoding-independent portrayal design note §6): named adaptations of
/// defects in the upstream catalogue. Hosts list the applied and skipped
/// workarounds, as the viewer's dataset inspector and the MCP
/// <c>select_dataset</c> tool do.
/// </summary>
public interface IPortrayalWorkaroundSource
{
    /// <summary>
    /// The workarounds matched for the catalogue that draws the dataset,
    /// matched once per catalogue load.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matched set; <see cref="PortrayalWorkaroundSet.Empty"/> when the product has none.</returns>
    ValueTask<PortrayalWorkaroundSet> GetPortrayalWorkaroundsAsync(CancellationToken cancellationToken = default);
}
