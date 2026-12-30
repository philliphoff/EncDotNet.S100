namespace EncDotNet.S100.Datasets.Pipelines.Catalog;

/// <summary>
/// What <see cref="IDatasetCatalog.ReadAreaAsync"/> did: once it completes,
/// every dataset of the area the host can read is in
/// <see cref="IDatasetCatalog.Datasets"/>, except <see cref="Unread"/>.
/// </summary>
/// <param name="Unread">
/// The names of the datasets that may lie in the area and aren't read, because
/// reading them failed or because the area holds more than the host reads at
/// once. A consumer that reports what isn't there (no danger, no chart) must
/// say that these weren't looked at.
/// </param>
public sealed record DatasetAreaRead(IReadOnlyList<string> Unread)
{
    /// <summary>Everything in the area is read.</summary>
    public static DatasetAreaRead Complete { get; } = new([]);

    /// <summary>
    /// Whether some of <see cref="Unread"/> were left because the area holds
    /// more than the host reads at once, rather than because reading them failed.
    /// The same request again reads more of them.
    /// </summary>
    public bool ReachedLimit { get; init; }

    /// <summary>Whether everything in the area is read.</summary>
    public bool IsComplete => Unread.Count == 0;
}
