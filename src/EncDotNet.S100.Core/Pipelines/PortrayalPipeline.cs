using EncDotNet.S100.Pipelines.Coverage;
using EncDotNet.S100.Pipelines.Vector;

namespace EncDotNet.S100.Pipelines;

/// <summary>
/// Façade that drives the appropriate inner portrayal pipeline
/// (<see cref="VectorPipeline"/> for feature-based products,
/// <see cref="CoveragePipeline"/> for gridded coverage products) and
/// returns the result as the unified <see cref="IPortrayalLayer"/> type.
/// </summary>
/// <remarks>
/// Use the strongly-typed <c>ProcessAsync</c> overloads when you know which
/// kind of source you have. Callers that need to dispatch on the produced
/// layer type can pattern-match the returned <see cref="IPortrayalLayer"/>
/// against <see cref="IVectorLayer"/> or <see cref="StyledCoverageLayer"/>.
/// </remarks>
public sealed class PortrayalPipeline
{
    private readonly CoveragePipeline _coveragePipeline = new();

    /// <summary>
    /// Drives the vector portrayal pipeline with the rule executor of the
    /// catalogue's selected engine (see <see cref="PortrayalEngineSelector"/>)
    /// and returns the result as an <see cref="IPortrayalLayer"/>. The runtime
    /// type is <see cref="IVectorLayer"/>.
    /// </summary>
    /// <param name="executor">The rule executor of the catalogue's selected engine.</param>
    /// <param name="catalogue">The catalogue whose viewing-group and display-plane state filters the output.</param>
    /// <param name="mariner">Optional mariner settings passed to the executor.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="ArgumentNullException"><paramref name="executor"/> or <paramref name="catalogue"/> is <see langword="null"/>.</exception>
    public async Task<IPortrayalLayer> ProcessAsync(
        IVectorRuleExecutor executor,
        IVectorPortrayalCatalogue catalogue,
        MarinerSettings? mariner = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(executor);
        ArgumentNullException.ThrowIfNull(catalogue);
        return await new VectorPipeline(executor).ProcessAsync(catalogue, mariner, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Drives the coverage portrayal pipeline and returns the result as an
    /// <see cref="IPortrayalLayer"/>. The runtime type is
    /// <see cref="StyledCoverageLayer"/>.
    /// </summary>
    /// <param name="source">The coverage source.</param>
    /// <param name="style">The coverage style.</param>
    /// <param name="viewport">Optional map viewport for viewport-scoped
    /// sampling (issue #487). When <see langword="null"/> the full grid is
    /// sampled.</param>
    /// <param name="wgs84ToNative">Optional CRS transform from WGS-84 to the
    /// grid's native CRS. Required when <paramref name="viewport"/> is supplied
    /// and the grid CRS is not EPSG:4326.</param>
    /// <param name="mariner">Optional mariner settings.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<IPortrayalLayer> ProcessAsync(
        ICoverageSource source,
        ICoverageStyle style,
        Viewport? viewport = null,
        ICrsTransform? wgs84ToNative = null,
        MarinerSettings? mariner = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(style);
        return await _coveragePipeline
            .ProcessAsync(source, style, viewport, wgs84ToNative, mariner, cancellationToken)
            .ConfigureAwait(false);
    }
}
