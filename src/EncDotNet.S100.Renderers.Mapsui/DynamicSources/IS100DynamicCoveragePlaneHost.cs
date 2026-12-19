using EncDotNet.S100.Interoperability;
using Mapsui.Layers;

namespace EncDotNet.S100.Renderers.Mapsui.DynamicSources;

/// <summary>
/// Narrow abstraction for hosts that place live dynamic coverage layers onto a
/// specific <see cref="S98DisplayPlane"/> (for example
/// <see cref="S98DisplayPlane.Bathymetry"/> above static S-102 and strictly
/// below <see cref="S98DisplayPlane.BaseChartOver"/>) without treating them as
/// official S-102 datasets or triggering S-98 <c>R-101-102-B</c> suppression.
/// </summary>
public interface IS100DynamicCoveragePlaneHost
{
    /// <summary>
    /// Attaches <paramref name="layer"/> at <paramref name="plane"/> with
    /// <paramref name="withinPlanePriority"/>.
    /// </summary>
    /// <param name="layer">The Mapsui layer to attach.</param>
    /// <param name="plane">Target S-98 display plane.</param>
    /// <param name="withinPlanePriority">Ascending priority within <paramref name="plane"/> (higher draws later).</param>
    void AddDynamicCoverageLayer(ILayer layer, S98DisplayPlane plane, int withinPlanePriority);

    /// <summary>
    /// Detaches a previously attached dynamic coverage layer.
    /// </summary>
    /// <param name="layer">The layer to remove.</param>
    void RemoveDynamicCoverageLayer(ILayer layer);
}
