using Avalonia.Controls;
using EncDotNet.S100.DataModel;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// Adds items to the map's context menu for a place on the chart, such as
/// the shore watch's <b>Draw watch area here</b>. Contributors are asked
/// each time the menu opens, after own ship's items and before
/// <b>Look up in reference</b>.
/// </summary>
internal interface IMapMenuContributor
{
    /// <summary>The items for <paramref name="at"/>, or none.</summary>
    /// <param name="at">Where the menu was opened, on the chart.</param>
    IReadOnlyList<MenuItem> ItemsAt(GeoPosition at);
}
