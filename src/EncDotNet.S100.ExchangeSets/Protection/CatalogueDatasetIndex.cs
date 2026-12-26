namespace EncDotNet.S100.ExchangeSets.Protection;

/// <summary>
/// Finds a catalogue's dataset metadata by path, or by file name alone when the
/// path isn't the catalogue's.
/// </summary>
internal sealed class CatalogueDatasetIndex
{
    private readonly ILookup<string, DatasetDiscoveryMetadata> _byFileName;

    public CatalogueDatasetIndex(ExchangeCatalogue catalogue)
    {
        ArgumentNullException.ThrowIfNull(catalogue);
        _byFileName = catalogue.DatasetDiscoveryMetadata
            .ToLookup(d => GetFileName(d.RelativePath), StringComparer.OrdinalIgnoreCase);
        Datasets = catalogue.DatasetDiscoveryMetadata;
    }

    /// <summary>Every dataset record, in catalogue order.</summary>
    public IReadOnlyList<DatasetDiscoveryMetadata> Datasets { get; }

    /// <summary>
    /// The record for a file. Several can share a file name: the same name in
    /// two folders, or a withdrawal beside the dataset that replaces it. The one
    /// with the same path wins, then one that isn't a withdrawal.
    /// </summary>
    public DatasetDiscoveryMetadata? Find(string path)
    {
        var normalized = Normalize(path);
        return _byFileName[GetFileName(path)]
            .OrderByDescending(d => string.Equals(Normalize(d.RelativePath), normalized, StringComparison.OrdinalIgnoreCase))
            .ThenBy(d => d.IsWithdrawal)
            .FirstOrDefault();
    }

    public static string GetFileName(string path)
    {
        var separator = path.LastIndexOfAny(['/', '\\']);
        return separator >= 0 ? path[(separator + 1)..] : path;
    }

    private static string Normalize(string path) => path.Replace('\\', '/').TrimStart('/');
}
