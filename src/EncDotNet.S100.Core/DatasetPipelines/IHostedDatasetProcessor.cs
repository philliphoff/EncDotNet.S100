using EncDotNet.S100.Datasets.Pipelines.Portrayal;

namespace EncDotNet.S100.Datasets.Pipelines;

/// <summary>
/// A processor over a source that a host runs, such as a live feed built from
/// a <c>SourceRegistration</c>: the host starts it, pauses it while it's
/// hidden or outside its activation range, and tells it the area in view.
/// </summary>
/// <remarks>
/// A file dataset needs none of this. A hosted processor owns its source, so
/// disposing the processor stops the source.
/// </remarks>
public interface IHostedDatasetProcessor : IDatasetProcessor, IAsyncDisposable
{
    /// <summary>Starts the source's background work. Calling it again does nothing.</summary>
    void Start();

    /// <summary>
    /// Whether the source does its work. A host sets it to <see langword="false"/>
    /// while the dataset is hidden or outside its activation range; the
    /// features already loaded stay.
    /// </summary>
    bool IsActive { get; set; }

    /// <summary>Sets the area in view, for sources that fetch only that area.</summary>
    /// <param name="area">The area, or <see langword="null"/> when there's no view yet.</param>
    void UpdateArea(GeographicBounds? area);

    /// <summary>
    /// Sets several separate areas, for a host that also wants data for places
    /// that aren't in view. A source that fetches only one area gets the first.
    /// </summary>
    /// <param name="areas">The areas, at least one, the area in view first.</param>
    void UpdateAreas(IReadOnlyList<GeographicBounds> areas) => UpdateArea(areas[0]);

    /// <summary>
    /// Sets the pinned vessel MMSIs that the source should keep tracking
    /// regardless of the area in view. Sources that do not support pinned
    /// targets ignore this call.
    /// </summary>
    /// <param name="mmsis">The MMSIs to keep pinned, replacing the previous set.</param>
    void UpdatePinnedMmsis(IReadOnlyCollection<uint> mmsis)
    {
    }

    /// <summary>
    /// When the source last delivered data, or <see langword="null"/> before it
    /// has. A host compares it with <c>SourceRegistration.StaleAfter</c>.
    /// </summary>
    DateTimeOffset? LastUpdated => null;

    /// <summary>The source's last failure, or <see langword="null"/> when there's none.</summary>
    Exception? LastError => null;
}
