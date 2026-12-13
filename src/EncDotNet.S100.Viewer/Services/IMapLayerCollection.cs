using Mapsui.Layers;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// Manages the basemap, overlay, route and tool layer bands owned by the
/// viewer; own ship draws in the dynamic-feature band between the route and
/// tool bands.
/// </summary>
/// <remarks>
/// Implementations delegate band ownership and ordering to
/// <see cref="EncDotNet.S100.Renderers.Mapsui.MapsuiLayerBands"/>.
/// </remarks>
internal interface IMapLayerCollection
{
    /// <summary>Sets or clears the single basemap layer.</summary>
    void SetBasemapLayer(ILayer? layer);

    /// <summary>Adds a layer to the overlay band.</summary>
    void AddOverlayLayer(ILayer layer);

    /// <summary>Removes a layer from the overlay band.</summary>
    void RemoveOverlayLayer(ILayer layer);

    /// <summary>Adds a layer to the route band, above the overlays and below own ship.</summary>
    void AddRouteLayer(ILayer layer);

    /// <summary>Removes a layer from the route band.</summary>
    void RemoveRouteLayer(ILayer layer);

    /// <summary>Adds a layer to the tool band.</summary>
    void AddToolLayer(ILayer layer);

    /// <summary>Removes a layer from the tool band.</summary>
    void RemoveToolLayer(ILayer layer);
}
