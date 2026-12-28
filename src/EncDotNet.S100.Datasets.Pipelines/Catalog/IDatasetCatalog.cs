using EncDotNet.S100.Datasets.Pipelines.Geometry;
using EncDotNet.S100.Datasets.Pipelines.Query;

namespace EncDotNet.S100.Datasets.Pipelines.Catalog;

/// <summary>
/// Read-only view onto the set of datasets currently loaded by a host
/// (e.g. a viewer, CLI, or headless service).
/// </summary>
/// <remarks>
/// <para>
/// The catalog exposes state as a property — <see cref="Datasets"/> — rather
/// than as a method, because "what is loaded right now" reads more
/// naturally as state than as an operation. Implementations must publish
/// a fresh <see cref="IReadOnlyList{T}"/> on every change so that
/// consumers can capture the reference once and use it for the duration
/// of a single tool invocation without taking any lock.
/// </para>
/// <para>
/// Coverage payloads (S-102, S-104, S-111) carry live handles whose
/// lifetime is owned by the host, not the catalog. Tools must therefore
/// treat coverage reads as best-effort: a dataset may be unloaded between
/// the catalog snapshot and the actual read. Tool implementations catch
/// <see cref="ObjectDisposedException"/> and surface
/// <see cref="DatasetClosedDuringQuery"/>.
/// </para>
/// </remarks>
public interface IDatasetCatalog
{
    /// <summary>
    /// Atomic, immutable snapshot of all datasets currently loaded.
    /// Implementations publish a fresh array on every change; consumers
    /// may capture the reference for the duration of an operation
    /// without locking.
    /// </summary>
    IReadOnlyList<LoadedDataset> Datasets { get; }

    /// <summary>
    /// Raised after <see cref="Datasets"/> has been updated. The event
    /// reports what changed; consumers needing the new state read
    /// <see cref="Datasets"/> directly.
    /// </summary>
    event EventHandler<DatasetCatalogChangedEventArgs>? Changed;

    /// <summary>
    /// Reads the datasets of an area that the host has open but hasn't read
    /// yet, so <see cref="Datasets"/> holds them once this completes. A host
    /// that reads a large exchange set only as its map shows it (the viewer)
    /// would otherwise answer from what the map has been to. Call it before
    /// deciding what is or isn't in an area, and read <see cref="Datasets"/>
    /// afterwards.
    /// </summary>
    /// <param name="area">
    /// Boxes that make up the area, most wanted first; one whose west edge is
    /// greater than its east crosses ±180°.
    /// </param>
    /// <param name="products">
    /// The products to read, such as <c>S-104</c>, as the exchange set declares
    /// them (an S-57 cell is <c>S-57</c>), or <see langword="null"/> for every one.
    /// </param>
    /// <param name="cancellationToken">Stops waiting. Datasets already being read are still added.</param>
    /// <returns>
    /// What the area still lacks. The default, for a host that reads every
    /// dataset it opens, completes at once with <see cref="DatasetAreaRead.Complete"/>.
    /// </returns>
    /// <remarks>
    /// <see cref="Changed"/> is raised for each dataset read. A catalog that
    /// wraps another must forward this to it. <see cref="CatalogAreaReader"/>
    /// reads an area in several requests and keeps what they lacked.
    /// </remarks>
    Task<DatasetAreaRead> ReadAreaAsync(
        IReadOnlyList<GeoBoundingBox> area,
        IReadOnlyCollection<string>? products = null,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(DatasetAreaRead.Complete);

    /// <summary>
    /// The names of the datasets the host has open and hasn't read, wherever
    /// they lie, for an answer about everything open rather than an area.
    /// </summary>
    /// <param name="products">The products to list, as for <see cref="ReadAreaAsync"/>, or <see langword="null"/> for every one.</param>
    /// <returns>The names, in order; empty, the default, for a host that reads every dataset it opens. A catalog that wraps another must forward this to it.</returns>
    IReadOnlyList<string> ListUnread(IReadOnlyCollection<string>? products = null) => [];
}
