using System.ComponentModel;

namespace EncDotNet.S100.Datasets.Pipelines.Catalog;

/// <summary>
/// The kind of change reported by an <see cref="IDatasetCatalog"/>.
/// </summary>
public enum DatasetCatalogChangeKind
{
    /// <summary>A single dataset was added.</summary>
    [Description("A single dataset was added.")]
    Added,

    /// <summary>A single dataset was removed.</summary>
    [Description("A single dataset was removed.")]
    Removed,

    /// <summary>A single dataset was replaced (same ID, different payload).</summary>
    [Description("A single dataset was replaced (same ID, different payload).")]
    Replaced,

    /// <summary>Multiple datasets changed atomically; <see cref="DatasetCatalogChangedEventArgs.DatasetId"/> is <c>null</c>.</summary>
    [Description("Multiple datasets changed atomically; DatasetId is null.")]
    Batch,

    /// <summary>
    /// Datasets the host has open but hasn't read were added or removed.
    /// <see cref="IDatasetCatalog.Datasets"/> is unchanged, but
    /// <see cref="IDatasetCatalog.ReadAreaAsync"/> may now read more or
    /// report fewer unread; <see cref="DatasetCatalogChangedEventArgs.DatasetId"/> is <c>null</c>.
    /// </summary>
    [Description("Datasets the host has open but hasn't read were added or removed; the catalog's datasets are unchanged and DatasetId is null.")]
    UnreadChanged,
}

/// <summary>Event payload for <see cref="IDatasetCatalog.Changed"/>.</summary>
public sealed class DatasetCatalogChangedEventArgs : EventArgs
{
    /// <summary>The kind of change.</summary>
    [Description("The kind of change reported (added, removed, replaced, batch).")]
    public required DatasetCatalogChangeKind Kind { get; init; }

    /// <summary>
    /// The dataset that changed, or <c>null</c> when
    /// <see cref="Kind"/> is <see cref="DatasetCatalogChangeKind.Batch"/>
    /// or <see cref="DatasetCatalogChangeKind.UnreadChanged"/>.
    /// </summary>
    [Description("Identifier of the dataset that changed, or null when Kind is Batch or UnreadChanged.")]
    public DatasetId? DatasetId { get; init; }
}
