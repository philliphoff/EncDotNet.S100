using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.DynamicSources;

/// <summary>
/// A source that does nothing until it's started, such as one that reads a
/// network input or polls a feed. A host starts it once it's shown.
/// </summary>
public interface IStartableDynamicSource : IDynamicFeatureSource
{
    /// <summary>Starts the source's background work. Calling it again does nothing.</summary>
    void Start();
}

/// <summary>
/// A source that can pause its work while it isn't shown, keeping the
/// features it has, such as a polled feed that stops polling.
/// </summary>
public interface IPausableDynamicSource : IDynamicFeatureSource
{
    /// <summary>Whether the source does its work; <see langword="false"/> pauses it.</summary>
    bool IsActive { get; set; }
}

/// <summary>
/// A source that fetches only the area a host shows, such as station
/// observations fetched for the stations in view.
/// </summary>
public interface IAreaFilteredDynamicSource : IDynamicFeatureSource
{
    /// <summary>Sets the area the host shows; <see langword="null"/> when there's no view yet.</summary>
    /// <param name="area">The area.</param>
    void UpdateArea(BoundingBox? area);
}

/// <summary>
/// A source that can fetch several separate areas, such as AIS for the area in
/// view and for the water around own ship, wherever the view is.
/// </summary>
public interface IMultiAreaDynamicSource : IAreaFilteredDynamicSource
{
    /// <summary>Sets the areas to fetch, replacing the last ones.</summary>
    /// <param name="areas">The areas, at least one. A box may cross the antimeridian.</param>
    void UpdateAreas(IReadOnlyList<BoundingBox> areas);
}

/// <summary>
/// A source that tracks specific vessels by MMSI regardless of the area in
/// view, so pinned targets keep updating even when panned away or zoomed out.
/// </summary>
public interface IPinnedTargetsDynamicSource : IDynamicFeatureSource
{
    /// <summary>
    /// Sets the pinned vessel MMSIs, replacing the previous set. Pass an empty
    /// collection to clear all pinned targets.
    /// </summary>
    /// <param name="mmsis">The MMSIs to keep pinned.</param>
    void UpdatePinnedMmsis(IReadOnlyCollection<uint> mmsis);
}

/// <summary>
/// A source that reports its last failure, such as a feed whose last fetch
/// failed, so a host can say it's failing rather than only quiet.
/// </summary>
public interface IDynamicSourceHealth : IDynamicFeatureSource
{
    /// <summary>The last failure, or <see langword="null"/> when the last attempt succeeded.</summary>
    Exception? LastError { get; }
}
