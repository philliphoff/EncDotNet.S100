using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Xml;
using EncDotNet.S100.ExchangeSets;
using EncDotNet.S100.ExchangeSets.Protection;

namespace EncDotNet.S100.Viewer.Services.ProtectedData;

/// <summary>A permit file read from disk and checked, before or after it's installed.</summary>
/// <param name="Id">The SHA-256 of <c>PERMIT.XML</c> (upper-case hex).</param>
/// <param name="Permit">The exact bytes of <c>PERMIT.XML</c>.</param>
/// <param name="Signature">The exact bytes of <c>PERMIT.SIGN</c>, or <see langword="null"/> when there's none.</param>
/// <param name="Result">What authenticating it gave.</param>
internal sealed record PermitCandidate(string Id, byte[] Permit, byte[]? Signature, PermitAuthenticationResult Result);

/// <summary>An installed permit, as it stands now.</summary>
/// <param name="Reference">Its settings entry.</param>
/// <param name="File">The permit, or <see langword="null"/> when it can't be used.</param>
/// <param name="TrustedRoot">The Scheme Administrator root it chains to, when it can be used.</param>
/// <param name="Failure">Why it can't be used, or <see langword="null"/>.</param>
/// <param name="Unverified">
/// What a permit that can't be used claims to hold, only to explain a closed
/// dataset; never a source of keys. <see langword="null"/> when it can't be read.
/// </param>
internal sealed record InstalledPermit(
    InstalledPermitReference Reference, PermitFile? File, X509Certificate2? TrustedRoot, ProtectionFailure? Failure, PermitFile? Unverified);

/// <summary>
/// The permits installed in SoundCharts (S-100 Edition 5.2.1 Part 15 §15-7.4):
/// exact copies of each <c>PERMIT.XML</c> and <c>PERMIT.SIGN</c>, one folder
/// each, with an entry in settings.
/// </summary>
/// <remarks>
/// A permit's cell keys are encrypted for one hardware ID, so its files aren't
/// secret. Each is authenticated again whenever it's read: an altered copy, or
/// one whose Scheme Administrator is off, isn't used. Certificate dates are
/// checked as of when the permit was added (design note D9a).
/// </remarks>
internal sealed class InstalledPermitStore
{
    private readonly ViewerSettings _settings;
    private readonly SchemeAdministratorStore _schemeAdministrators;
    private readonly string _folder;

    public InstalledPermitStore(ViewerSettings settings, SchemeAdministratorStore schemeAdministrators, string folder)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(schemeAdministrators);
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        _settings = settings;
        _schemeAdministrators = schemeAdministrators;
        _folder = folder;
    }

    /// <summary>Raised after a permit is added or removed.</summary>
    public event EventHandler? Changed;

    /// <summary>The installed permits' settings entries, in the order they were added.</summary>
    public IReadOnlyList<InstalledPermitReference> References => _settings.InstalledPermits;

    /// <summary>Whether this permit is already installed.</summary>
    public bool Contains(string id) => _settings.InstalledPermits.Any(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Reads and authenticates a permit without installing it.</summary>
    /// <param name="permitPath">The permit file.</param>
    /// <param name="signaturePath">Its signature file, or <see langword="null"/>.</param>
    /// <param name="now">The time its certificates must be valid at.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <exception cref="IOException">A file can't be read.</exception>
    /// <exception cref="UnauthorizedAccessException">A file can't be read.</exception>
    public async Task<PermitCandidate> ReadAsync(
        string permitPath, string? signaturePath, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var anchors = AnchorsAt(now);
        return await Task.Run(async () =>
        {
            var permit = await File.ReadAllBytesAsync(permitPath, cancellationToken).ConfigureAwait(false);
            var signature = signaturePath is null ? null : await File.ReadAllBytesAsync(signaturePath, cancellationToken).ConfigureAwait(false);
            var result = await AuthenticateAsync(permit, signature, anchors, cancellationToken).ConfigureAwait(false);
            return new PermitCandidate(Convert.ToHexString(SHA256.HashData(permit)), permit, signature, result);
        }, cancellationToken).ConfigureAwait(true);
    }

    /// <summary>Installs an authenticated permit; one that's already installed is left alone.</summary>
    /// <param name="candidate">The permit.</param>
    /// <param name="name">What to list it as.</param>
    /// <param name="now">The time it was authenticated at.</param>
    /// <exception cref="ArgumentException">The permit isn't authenticated.</exception>
    /// <exception cref="IOException">It can't be saved.</exception>
    /// <exception cref="UnauthorizedAccessException">It can't be saved.</exception>
    public void Add(PermitCandidate candidate, string name, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!candidate.Result.IsAuthenticated || candidate.Signature is null)
            throw new ArgumentException("Only an authenticated permit can be installed.", nameof(candidate));
        if (Contains(candidate.Id))
            return;

        var folder = Path.Combine(_folder, candidate.Id);
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, PermitFileWriter.PermitFileName), candidate.Permit);
        File.WriteAllBytes(Path.Combine(folder, PermitFileWriter.SignatureFileName), candidate.Signature);
        _settings.InstalledPermits.Add(new InstalledPermitReference { Id = candidate.Id, Name = name.Trim(), AddedAt = now });
        Commit();
    }

    /// <summary>Removes a permit and its files.</summary>
    /// <param name="id">The <see cref="InstalledPermitReference.Id"/>.</param>
    public void Remove(string id)
    {
        if (_settings.InstalledPermits.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) is not { } reference)
            return;
        _settings.InstalledPermits.Remove(reference);
        DeleteFiles(reference);
        Commit();
    }

    /// <summary>Removes every permit and its files, before all settings are reset.</summary>
    public void RemoveAll()
    {
        if (_settings.InstalledPermits.Count == 0)
            return;
        foreach (var reference in _settings.InstalledPermits)
            DeleteFiles(reference);
        _settings.InstalledPermits.Clear();
        Commit();
    }

    /// <summary>Reads and authenticates every installed permit.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    public async Task<IReadOnlyList<InstalledPermit>> LoadAsync(CancellationToken cancellationToken)
    {
        // Settings and roots belong to the UI thread, so take them before leaving it.
        var permits = _settings.InstalledPermits.Select(p => (Reference: p, Anchors: AnchorsAt(p.AddedAt))).ToArray();
        if (permits.Length == 0)
            return [];
        return await Task.Run<IReadOnlyList<InstalledPermit>>(async () =>
        {
            var loaded = new List<InstalledPermit>(permits.Length);
            foreach (var (reference, anchors) in permits)
                loaded.Add(await LoadAsync(reference, anchors, cancellationToken).ConfigureAwait(false));
            return loaded;
        }, cancellationToken).ConfigureAwait(true);
    }

    private async Task<InstalledPermit> LoadAsync(InstalledPermitReference reference, TrustAnchorOptions anchors, CancellationToken cancellationToken)
    {
        if (FolderOf(reference) is not { } folder)
            return new InstalledPermit(reference, null, null, ProtectionFailure.PermitInvalid, null);
        byte[] permit;
        byte[] signature;
        try
        {
            permit = await File.ReadAllBytesAsync(Path.Combine(folder, PermitFileWriter.PermitFileName), cancellationToken).ConfigureAwait(false);
            signature = await File.ReadAllBytesAsync(Path.Combine(folder, PermitFileWriter.SignatureFileName), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new InstalledPermit(reference, null, null, ProtectionFailure.PermitInvalid, null);
        }

        var result = await AuthenticateAsync(permit, signature, anchors, cancellationToken).ConfigureAwait(false);
        return result.PermitFile is { } file
            ? new InstalledPermit(reference, file, result.Verification.TrustedRoot, null, null)
            : new InstalledPermit(reference, null, null, result.Failure, ReadUnverified(permit));
    }

    // The signature names PERMIT.XML, which is what §15-7.4.1 calls the file, so
    // a copy the user's browser saved as "PERMIT (1).XML" still authenticates.
    private static async Task<PermitAuthenticationResult> AuthenticateAsync(
        byte[] permit, byte[]? signature, TrustAnchorOptions anchors, CancellationToken cancellationToken)
    {
        using var permitStream = new MemoryStream(permit, writable: false);
        using var signatureStream = signature is null ? null : new MemoryStream(signature, writable: false);
        return await PermitSignatureVerifier.AuthenticateAsync(
            permitStream, signatureStream, PermitFileWriter.PermitFileName, anchors, cancellationToken).ConfigureAwait(false);
    }

    private static PermitFile? ReadUnverified(byte[] permit)
    {
        try
        {
            using var stream = new MemoryStream(permit, writable: false);
            return PermitFile.Read(stream);
        }
        catch (Exception ex) when (ex is XmlException or FormatException)
        {
            return null;
        }
    }

    private TrustAnchorOptions AnchorsAt(DateTimeOffset time) =>
        new() { TrustedRoots = _schemeAdministrators.TrustAnchors().TrustedRoots, VerificationTime = time };

    // The id comes from settings, so only what this store could have written
    // names a folder.
    private string? FolderOf(InstalledPermitReference reference) =>
        reference.Id.Length == SHA256.HashSizeInBytes * 2 && reference.Id.All(char.IsAsciiHexDigit)
            ? Path.Combine(_folder, reference.Id)
            : null;

    private void DeleteFiles(InstalledPermitReference reference)
    {
        if (FolderOf(reference) is not { } folder)
            return;
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Unlisted, the files are never read again; adding the permit again replaces them.
        }
    }

    private void Commit()
    {
        _settings.Save();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
