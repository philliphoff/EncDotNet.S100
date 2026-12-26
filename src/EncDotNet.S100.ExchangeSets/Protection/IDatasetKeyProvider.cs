namespace EncDotNet.S100.ExchangeSets.Protection;

/// <summary>
/// Resolves the S-100 Part 15 cell (product) keys that may decrypt a given
/// dataset file.
/// </summary>
/// <remarks>
/// Implementations encapsulate where keys come from — for example permits
/// unwrapped with a hardware id (<see cref="PermitKeyProvider"/>), or
/// a fixed key in tests. This is the seam that lets
/// <see cref="DecryptingAssetSource"/> stay independent of the licensing model.
/// </remarks>
public interface IDatasetKeyProvider
{
    /// <summary>
    /// Gets the 16-byte cell keys to try on a dataset, most likely first.
    /// </summary>
    /// <remarks>
    /// There can be several because an unwrapped key carries nothing to say it is
    /// right (§15-7.4.4): with more than one system, or more than one permit, only
    /// decrypting the dataset tells. The caller owns the returned arrays and
    /// clears them after use, so return copies.
    /// </remarks>
    /// <param name="datasetPath">
    /// The dataset's path in the exchange set, or its file name.
    /// </param>
    /// <returns>The keys, or an empty list when the file isn't protected.</returns>
    /// <exception cref="DatasetPermitException">
    /// The dataset is protected, and no permit authorizes it.
    /// </exception>
    IReadOnlyList<byte[]> GetCellKeys(string datasetPath);
}
