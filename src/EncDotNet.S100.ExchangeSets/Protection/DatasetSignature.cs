namespace EncDotNet.S100.ExchangeSets.Protection;

/// <summary>
/// Recognizes the first bytes of the S-100 dataset encodings, to tell a
/// correctly decrypted dataset from the noise a wrong key gives.
/// </summary>
/// <remarks>
/// The PKCS#7 padding check alone (S-100 Part 15 §15-6.2.2) passes about one
/// wrong key in 256. The encodings are ISO 8211 (Part 10a), GML (Part 10b) and
/// HDF5 (Part 10c); a compressed dataset is a ZIP archive (Part 15 §15-5.2).
/// </remarks>
internal static class DatasetSignature
{
    private static ReadOnlySpan<byte> Hdf5 => [0x89, 0x48, 0x44, 0x46, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>
    /// Whether <paramref name="content"/> can be the dataset (or its compressed
    /// form) that <paramref name="path"/> names. Content under an extension that
    /// says nothing about its encoding is always accepted.
    /// </summary>
    public static bool IsPlausible(byte[] content, string path)
    {
        if (ProtectedContentReader.IsZipArchive(content))
        {
            return true;
        }

        var extension = Path.GetExtension(CatalogueDatasetIndex.GetFileName(path)).ToLowerInvariant();
        return extension switch
        {
            ".h5" or ".hdf5" => IsHdf5(content),
            ".gml" or ".xml" => IsXml(content),
            [_, >= '0' and <= '9', >= '0' and <= '9', >= '0' and <= '9'] => IsIso8211(content),
            _ => true,
        };
    }

    // The superblock is at 0, or after a user block at 512, 1024, 2048, …
    private static bool IsHdf5(ReadOnlySpan<byte> content)
    {
        for (long offset = 0; offset + Hdf5.Length <= content.Length; offset = offset == 0 ? 512 : offset * 2)
        {
            if (content[(int)offset..].StartsWith(Hdf5))
            {
                return true;
            }
        }

        return false;
    }

    // A record length of five digits, and "L" for the data descriptive record's leader.
    private static bool IsIso8211(ReadOnlySpan<byte> content) =>
        content.Length > 6 && content[..5].IndexOfAnyExceptInRange((byte)'0', (byte)'9') < 0 && content[6] == (byte)'L';

    private static bool IsXml(ReadOnlySpan<byte> content)
    {
        if (content.StartsWith<byte>([0xFF, 0xFE]) || content.StartsWith<byte>([0xFE, 0xFF]))
        {
            return true; // UTF-16
        }

        if (content.StartsWith<byte>([0xEF, 0xBB, 0xBF]))
        {
            content = content[3..];
        }

        content = content.TrimStart(" \t\r\n"u8);
        return content.Length > 1 && content[0] == (byte)'<' &&
            (content[1] is (byte)'?' or (byte)'!' or (byte)'_' || char.IsAsciiLetter((char)content[1]));
    }
}
