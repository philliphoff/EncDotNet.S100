namespace EncDotNet.S100.ExchangeSets.Protection;

/// <summary>
/// One dataset permit in a <see cref="PermitStore"/>, with the header and
/// product it came under.
/// </summary>
/// <remarks>S-100 Edition 5.2.1 Part 15 §15-7.4.2 to §15-7.4.4.</remarks>
public sealed class StoredPermit
{
    /// <summary>
    /// How many days before its expiry date a permit counts as
    /// <see cref="PermitExpiryStatus.ExpiringSoon"/>, as in the S-164
    /// expiring-permit tests.
    /// </summary>
    public const int ExpiryWarningDays = 30;

    internal StoredPermit(
        PermitHeader header,
        string productId,
        DataPermit permit,
        IReadOnlyList<DataClientSystem> systems)
    {
        Header = header;
        ProductId = productId;
        Permit = permit;
        Systems = systems;
    }

    /// <summary>The header the permit came under: its Data Server, issue date and addressee.</summary>
    public PermitHeader Header { get; }

    /// <summary>The product specification id the permit is listed under (for example <c>S-101</c>).</summary>
    public string ProductId { get; }

    /// <summary>The dataset permit.</summary>
    public DataPermit Permit { get; }

    /// <summary>
    /// Whether the permit is, or may be, for one of the store's systems.
    /// <see langword="false"/> when its header names a system the store doesn't have.
    /// </summary>
    public bool IsForKnownSystem => Systems.Count > 0;

    /// <summary>The systems whose hardware id may unwrap the permit's key.</summary>
    internal IReadOnlyList<DataClientSystem> Systems { get; }

    /// <summary>Where the permit stands against its expiry date.</summary>
    /// <param name="asOf">The date to judge at, normally today.</param>
    /// <returns>The status.</returns>
    public PermitExpiryStatus GetExpiryStatus(DateOnly asOf) =>
        Permit.IsExpired(asOf) ? PermitExpiryStatus.Expired
        : Permit.Expiry.DayNumber - asOf.DayNumber <= ExpiryWarningDays ? PermitExpiryStatus.ExpiringSoon
        : PermitExpiryStatus.Current;
}
