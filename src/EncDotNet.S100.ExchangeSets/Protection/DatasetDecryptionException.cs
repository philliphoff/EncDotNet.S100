using System.Security.Cryptography;
using EncDotNet.S100.Core;

namespace EncDotNet.S100.ExchangeSets.Protection;

/// <summary>
/// The exception thrown when a protected dataset's permit authorized it, but
/// the dataset could not be decrypted.
/// </summary>
/// <remarks>
/// <para>
/// S-100 Edition 5.2.1 Part 15 §15-6, §15-7.4.4. <see cref="Failure"/> tells the
/// two causes apart. <see cref="ProtectionFailure.WrongKey"/>: a dataset permit's
/// encrypted cell key is a bare AES block with no checksum, so unwrapping it with
/// the wrong hardware id silently yields a different key, and the mismatch only
/// shows when that key fails to decrypt the dataset. The most likely causes are a
/// wrong hardware id, a hardware id recovered with the wrong manufacturer key
/// (<c>M_KEY</c>), or a permit issued for a different Data Client; a dataset
/// damaged in place can look the same. <see cref="ProtectionFailure.DataCorrupt"/>:
/// the file is damaged whatever the key, such as a truncated download.
/// </para>
/// <para>
/// A wrong key is detected by the PKCS#7 padding check and by the first bytes of
/// the ISO 8211, GML and HDF5 encodings. For a file whose extension names none of
/// these there is only the padding check, which about one wrong key in 256
/// passes. Permit policy refusals, such as an edition mismatch, are reported
/// separately by <see cref="DatasetPermitException"/> before any decryption is
/// attempted.
/// </para>
/// </remarks>
public sealed class DatasetDecryptionException : CryptographicException, ICodedException
{
    /// <summary>
    /// Creates an exception for a dataset that could not be decrypted.
    /// </summary>
    /// <param name="datasetPath">The relative path of the protected dataset.</param>
    /// <param name="failure">
    /// <see cref="ProtectionFailure.WrongKey"/> or <see cref="ProtectionFailure.DataCorrupt"/>.
    /// </param>
    /// <param name="innerException">The underlying decryption failure.</param>
    public DatasetDecryptionException(string datasetPath, ProtectionFailure failure, Exception? innerException)
        : base(CreateMessage(datasetPath, failure), innerException)
    {
        DatasetPath = datasetPath;
        Failure = failure;
    }

    /// <summary>The relative path of the protected dataset that failed to decrypt.</summary>
    public string DatasetPath { get; }

    /// <summary>Whether the key is wrong or the file is damaged.</summary>
    public ProtectionFailure Failure { get; }

    /// <inheritdoc />
    public ErrorCode ErrorCode => ProtectionErrors.Of(Failure);

    private static string CreateMessage(string datasetPath, ProtectionFailure failure)
    {
        ArgumentException.ThrowIfNullOrEmpty(datasetPath);
        var detail = failure switch
        {
            ProtectionFailure.WrongKey =>
                $"The cell key from the dataset permit could not decrypt protected dataset '{datasetPath}'. " +
                "The hardware id is most likely wrong (or was recovered with the wrong manufacturer key), " +
                "or the permit was issued for a different Data Client.",
            ProtectionFailure.DataCorrupt =>
                $"Protected dataset '{datasetPath}' is damaged or incomplete, so it can't be decrypted.",
            _ => throw new ArgumentOutOfRangeException(
                nameof(failure), failure, "A decryption failure is WrongKey or DataCorrupt."),
        };
        return $"{ProtectionErrors.Of(failure).Id}: {detail}";
    }
}
