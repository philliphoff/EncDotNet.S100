using EncDotNet.S100.Interoperability;
using EncDotNet.S100.Renderers.Mapsui.DynamicSources;
using Mapsui.Layers;

namespace EncDotNet.S100.Renderers.Mapsui;

// Dynamic coverage layers (for example live forward-looking sonar swaths) placed
// on an S-98 display plane without being treated as official S-102 datasets or
// triggering S-98 R-101-102-B suppression. Once attached, high-rate updates
// repaint dirty tiles in-place without triggering a stack recompose.
public sealed partial class MapsuiDatasetLayerSession : IS100DynamicCoveragePlaneHost
{
    private const string DynamicCoverageSourceIdPrefix = "__dynamic_coverage__:";
    private readonly List<DynamicCoveragePlaneEntry> _dynamicCoverages = [];
    private long _nextDynamicCoverageId;

    private sealed record DynamicCoveragePlaneEntry(
        string SourceId,
        ILayer Layer,
        S98DisplayPlane Plane,
        int WithinPlanePriority);

    /// <inheritdoc />
    public void AddDynamicCoverageLayer(ILayer layer, S98DisplayPlane plane, int withinPlanePriority)
    {
        ArgumentNullException.ThrowIfNull(layer);

        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_dynamicCoverages.Any(entry => ReferenceEquals(entry.Layer, layer)))
            {
                return;
            }

            var sourceId = FormattableString.Invariant($"{DynamicCoverageSourceIdPrefix}{++_nextDynamicCoverageId}");
            _dynamicCoverages.Add(new DynamicCoveragePlaneEntry(sourceId, layer, plane, withinPlanePriority));
            ComposeLayers();
        }
    }

    /// <inheritdoc />
    public void RemoveDynamicCoverageLayer(ILayer layer)
    {
        ArgumentNullException.ThrowIfNull(layer);

        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            var removed = _dynamicCoverages.RemoveAll(entry => ReferenceEquals(entry.Layer, layer));
            if (removed > 0)
            {
                ComposeLayers();
            }
        }
    }
}
