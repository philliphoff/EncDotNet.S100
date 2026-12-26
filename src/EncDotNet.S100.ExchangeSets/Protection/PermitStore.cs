namespace EncDotNet.S100.ExchangeSets.Protection;

/// <summary>
/// The authenticated permits a client holds, merged from any number of permit
/// files and Data Servers, with the systems they were issued for.
/// </summary>
/// <remarks>
/// <para>
/// S-100 Edition 5.2.1 Part 15 §15-7.4 makes the client responsible for managing
/// permits from several Data Servers, and §15-7.4.1 requires it to merge them. A
/// permit file can also address several systems (§15-7.4.3).
/// </para>
/// <para>
/// A store is immutable and safe to share between threads; build a new one when
/// permits are added or removed. It holds permits in memory only: keeping them,
/// and keeping hardware ids secret, is up to the host.
/// </para>
/// </remarks>
public sealed class PermitStore
{
    /// <summary>Creates a store.</summary>
    /// <param name="systems">
    /// The client's systems. May be empty, in which case the permits can be
    /// listed but none authorizes a dataset.
    /// </param>
    /// <param name="permitFiles">
    /// Permit files authenticated with <see cref="PermitSignatureVerifier.AuthenticateAsync"/>.
    /// </param>
    /// <exception cref="ArgumentException">A permit file isn't authenticated.</exception>
    public PermitStore(IEnumerable<DataClientSystem> systems, IEnumerable<PermitFile> permitFiles)
    {
        ArgumentNullException.ThrowIfNull(systems);
        ArgumentNullException.ThrowIfNull(permitFiles);

        Systems = [.. systems];
        var permits = new List<StoredPermit>();
        foreach (var file in permitFiles)
        {
            if (!file.IsAuthenticated)
            {
                throw new ArgumentException(
                    "The permit must be authenticated with PERMIT.SIGN before its keys can be used.",
                    nameof(permitFiles));
            }

            foreach (var group in file.Groups)
            {
                var addressees = SystemsFor(group.Header);
                permits.AddRange(group.Products.SelectMany(
                    product => product.Value,
                    (product, permit) => new StoredPermit(group.Header, product.Key, permit, addressees)));
            }
        }

        // Newest first, so a renewed permit wins over the one it replaces. The
        // sort is stable: permits issued together keep their file order.
        Permits =
        [
            .. permits
                .OrderByDescending(p => p.Header.IssueDate ?? DateOnly.MinValue)
                .ThenByDescending(p => p.Permit.Expiry),
        ];
    }

    /// <summary>The client's systems.</summary>
    public IReadOnlyList<DataClientSystem> Systems { get; }

    /// <summary>Every permit held, most recently issued first.</summary>
    public IReadOnlyList<StoredPermit> Permits { get; }

    // The systems a permit header addresses (§15-7.4.2): the one with its user
    // permit, else those whose user permit isn't known, which may be it.
    private IReadOnlyList<DataClientSystem> SystemsFor(PermitHeader header)
    {
        if (string.IsNullOrWhiteSpace(header.UserPermit))
        {
            return Systems;
        }

        var addressee = header.UserPermit.Trim();
        DataClientSystem[] named =
        [
            .. Systems.Where(s => s.UserPermit is { } userPermit &&
                string.Equals(userPermit.ToString(), addressee, StringComparison.OrdinalIgnoreCase)),
        ];
        return named.Length > 0 ? named : [.. Systems.Where(s => s.UserPermit is null)];
    }
}
