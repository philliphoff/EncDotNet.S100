using EncDotNet.S100.Core;

namespace EncDotNet.S100.ExchangeSets.Protection;

/// <summary>
/// An <see cref="IAssetSource"/> decorator that transparently decrypts (and
/// optionally decompresses) the protected files of an S-100 Part 15 exchange
/// set as they are read, so downstream dataset readers and the
/// <see cref="ExchangeSetVerifier"/> can consume plaintext through the ordinary
/// <see cref="IAssetSource"/> contract.
/// </summary>
/// <remarks>
/// <para>
/// S-100 Edition 5.2.1 Part 15 §15-5, §15-6. A file is decrypted only when the
/// catalogue declares <c>dataProtection</c> for it; other files (for example the
/// exchange catalogue or unencrypted support files) are passed through
/// unchanged. Because the digital signature is computed over
/// the unencrypted resource (§15-8.9), wrapping the source in this decorator
/// lets the existing signature verifier validate an encrypted set without
/// modification.
/// </para>
/// <para>
/// A decrypted file whose own metadata declares <c>compressionFlag</c> is the
/// single-file DEFLATE archive mandated by §15-5.2, and its sole entry is
/// returned. If it isn't a ZIP archive after all, it is returned as-is.
/// </para>
/// </remarks>
public sealed class DecryptingAssetSource : IAssetSource
{
    private readonly IAssetSource _inner;
    private readonly IDatasetKeyProvider _keyProvider;
    private readonly CatalogueDatasetIndex _datasets;
    private readonly bool _ownsInner;

    /// <summary>
    /// Creates a decrypting asset source.
    /// </summary>
    /// <param name="inner">The underlying asset source to read encrypted bytes from.</param>
    /// <param name="keyProvider">The provider that resolves cell keys per dataset.</param>
    /// <param name="catalogue">
    /// The exchange catalogue, whose dataset metadata says which files are
    /// protected and compressed.
    /// </param>
    /// <param name="ownsInner">
    /// Whether disposing this instance should also dispose <paramref name="inner"/>.
    /// Defaults to <c>true</c>.
    /// </param>
    public DecryptingAssetSource(
        IAssetSource inner,
        IDatasetKeyProvider keyProvider,
        ExchangeCatalogue catalogue,
        bool ownsInner = true)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _keyProvider = keyProvider ?? throw new ArgumentNullException(nameof(keyProvider));
        _datasets = new CatalogueDatasetIndex(catalogue);
        _ownsInner = ownsInner;
    }

    /// <inheritdoc />
    /// <exception cref="DatasetPermitException">
    /// The requested protected dataset is not authorized by its permit.
    /// </exception>
    /// <exception cref="DatasetDecryptionException">
    /// The permit authorized the dataset, but it could not be decrypted: the key
    /// is wrong, most likely because the hardware id is, or the file is damaged.
    /// </exception>
    public async Task<Stream> OpenAsync(string relativePath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(relativePath);

        // The catalogue decides what is protected; without a key there is nothing to do.
        var dataset = _datasets.Find(relativePath);
        var cellKeys = dataset is { DataProtection: true } ? _keyProvider.GetCellKeys(relativePath) : [];
        if (dataset is null || cellKeys.Count == 0)
        {
            return await _inner.OpenAsync(relativePath, cancellationToken).ConfigureAwait(false);
        }

        var ciphertext = await ProtectedContentReader.ReadAllBytesAsync(
            _inner,
            relativePath,
            cancellationToken).ConfigureAwait(false);
        var plaintext = ProtectedContentReader.DecryptDataset(ciphertext, cellKeys, relativePath);

        if (dataset.CompressionFlag && ProtectedContentReader.IsZipArchive(plaintext))
        {
            try
            {
                plaintext = ProtectedContentReader.ExtractSingleEntry(plaintext);
            }
            catch (InvalidDataException ex)
            {
                throw new DatasetDecryptionException(relativePath, ProtectionFailure.DataCorrupt, ex);
            }
        }

        return new MemoryStream(plaintext, writable: false);
    }

    /// <inheritdoc />
    public string? FindPathIgnoringCase(string relativePath) => _inner.FindPathIgnoringCase(relativePath);

    /// <inheritdoc />
    public bool IsDecrypted(string relativePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(relativePath);
        return _datasets.Find(relativePath) is { DataProtection: true };
    }

    /// <summary>
    /// Whether a permit authorizes decrypting a protected dataset, so
    /// <see cref="OpenAsync"/> doesn't refuse it. The key itself is tested only
    /// by reading the dataset.
    /// </summary>
    /// <param name="relativePath">The dataset's path in the exchange set.</param>
    /// <returns>
    /// <see langword="false"/> when no permit authorizes the dataset, or the
    /// catalogue doesn't declare it protected.
    /// </returns>
    public bool CanDecrypt(string relativePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(relativePath);
        if (_datasets.Find(relativePath) is not { DataProtection: true })
        {
            return false;
        }

        try
        {
            return _keyProvider.GetCellKeys(relativePath).Count > 0;
        }
        catch (DatasetPermitException)
        {
            return false;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_ownsInner)
        {
            _inner.Dispose();
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() =>
        _ownsInner ? _inner.DisposeAsync() : ValueTask.CompletedTask;
}
