using System.IO.Compression;
using System.Security.Cryptography;
using EncDotNet.S100.Core;

namespace EncDotNet.S100.ExchangeSets.Protection;

internal static class ProtectedContentReader
{
    private static readonly byte[] ZipLocalFileHeader = [0x50, 0x4B, 0x03, 0x04];

    public static async Task<byte[]> ReadAllBytesAsync(
        IAssetSource source,
        string relativePath,
        CancellationToken cancellationToken)
    {
        await using var stream = await source.OpenAsync(relativePath, cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream(
            capacity: stream.CanSeek && stream.Length <= int.MaxValue
                ? (int)stream.Length
                : 4096);
        await stream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
        return buffer.ToArray();
    }

    /// <summary>
    /// Decrypts a protected resource with the first of its candidate keys that
    /// works, then clears the keys.
    /// </summary>
    /// <exception cref="DatasetDecryptionException">No key works, or the file is damaged.</exception>
    public static byte[] DecryptDataset(byte[] ciphertext, IReadOnlyList<byte[]> cellKeys, string relativePath)
    {
        try
        {
            if (!IsWholeBlocks(ciphertext))
            {
                throw new DatasetDecryptionException(relativePath, ProtectionFailure.DataCorrupt, null);
            }

            CryptographicException? failure = null;
            foreach (var cellKey in cellKeys)
            {
                try
                {
                    var plaintext = S100Cipher.DecryptDataset(ciphertext, cellKey);
                    if (DatasetSignature.IsPlausible(plaintext, relativePath))
                    {
                        return plaintext;
                    }
                }
                catch (CryptographicException ex)
                {
                    failure = ex;
                }
            }

            throw new DatasetDecryptionException(relativePath, ProtectionFailure.WrongKey, failure);
        }
        finally
        {
            foreach (var cellKey in cellKeys)
            {
                Array.Clear(cellKey);
            }
        }
    }

    // Ciphertext that isn't whole AES blocks is damaged whatever the key.
    private static bool IsWholeBlocks(byte[] ciphertext) =>
        ciphertext.Length > 0 && ciphertext.Length % S100Cipher.BlockSize == 0;

    public static bool IsZipArchive(byte[] content) =>
        content.Length >= ZipLocalFileHeader.Length &&
        content.AsSpan(0, ZipLocalFileHeader.Length).SequenceEqual(ZipLocalFileHeader);

    /// <summary>
    /// True when <paramref name="content"/> is a ZIP archive that doesn't hold
    /// exactly one entry, so it can't be the Part 15 compressed form of a
    /// single file. Catalogue packages such as a zipped portrayal catalogue
    /// are delivered this way.
    /// </summary>
    public static bool IsMultiEntryPackage(byte[] content)
    {
        if (!IsZipArchive(content))
            return false;

        try
        {
            using var zipStream = new MemoryStream(content, writable: false);
            using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read);
            return archive.Entries.Count != 1;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    public static byte[] ExtractSingleEntry(byte[] zipBytes)
    {
        using var zipStream = new MemoryStream(zipBytes, writable: false);
        using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read);
        var entry = archive.Entries.Count == 1
            ? archive.Entries[0]
            : throw new InvalidDataException(
                $"A compressed Part 15 resource must contain exactly one entry but contained {archive.Entries.Count}.");

        using var entryStream = entry.Open();
        using var output = new MemoryStream(
            capacity: entry.Length > 0 && entry.Length <= int.MaxValue ? (int)entry.Length : 4096);
        entryStream.CopyTo(output);
        return output.ToArray();
    }
}
