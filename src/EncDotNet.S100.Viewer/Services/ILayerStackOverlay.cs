using EncDotNet.S100.Interoperability;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// Something the viewer draws over the charts itself, not from a dataset or
/// a dynamic source, that the Layer stack lists with a checkbox to show or
/// hide it, such as the shore watch's watch areas.
/// </summary>
internal interface ILayerStackOverlay
{
    /// <summary>A stable id, also in the row's automation id.</summary>
    string Id { get; }

    /// <summary>The row's name.</summary>
    string DisplayName { get; }

    /// <summary>A line under the name, or <see langword="null"/>.</summary>
    string? Description { get; }

    /// <summary>The S-98 display plane it is drawn in.</summary>
    S98DisplayPlane Plane { get; }

    /// <summary>Whether there's anything to list: the row shows only then.</summary>
    bool IsAvailable { get; }

    /// <summary>Whether it is drawn.</summary>
    bool IsVisible { get; set; }

    /// <summary>Raised after <see cref="IsAvailable"/>, <see cref="IsVisible"/> or <see cref="Description"/> changes, on the UI thread.</summary>
    event EventHandler? Changed;
}
