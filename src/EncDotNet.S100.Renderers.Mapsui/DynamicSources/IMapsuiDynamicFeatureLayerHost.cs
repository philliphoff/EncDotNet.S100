using Mapsui.Layers;

namespace EncDotNet.S100.Renderers.Mapsui.DynamicSources;

/// <summary>
/// A minimal dynamic-feature-band target: adds and removes layers in the band
/// above the overlays and routes and below the tools. Implemented by
/// <see cref="MapsuiLayerBands"/>.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="S100DynamicSourceHost"/> depends only on this interface so it can
/// attach dynamic-source layers over either the reusable session's
/// <see cref="MapsuiLayerBands"/> or a UI host's own layer-band adapter, without
/// a dependency on any particular host type.
/// </para>
/// <para>
/// Implementations mutate the underlying map directly and do <b>not</b> marshal
/// to a UI thread; the caller marshals (see
/// <see cref="S100DynamicSourceHost"/>'s marshal callback).
/// </para>
/// </remarks>
public interface IMapsuiDynamicFeatureLayerHost
{
    /// <summary>
    /// Adds a layer to the dynamic-feature band, above the overlay and route
    /// bands and below the tool band.
    /// </summary>
    /// <param name="layer">The dynamic-feature layer to add.</param>
    void AddDynamicFeatureLayer(ILayer layer);

    /// <summary>Removes a layer from the dynamic-feature band.</summary>
    /// <param name="layer">The dynamic-feature layer to remove.</param>
    void RemoveDynamicFeatureLayer(ILayer layer);
}
