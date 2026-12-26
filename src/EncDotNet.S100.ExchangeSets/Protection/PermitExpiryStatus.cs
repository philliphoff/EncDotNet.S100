namespace EncDotNet.S100.ExchangeSets.Protection;

/// <summary>Where a permit stands against its expiry date.</summary>
/// <remarks>
/// S-100 Edition 5.2.1 Part 15 §15-7.4.4. An expired permit still opens the
/// datasets issued up to its expiry date; it only stops covering later ones.
/// </remarks>
public enum PermitExpiryStatus
{
    /// <summary>The permit doesn't expire soon.</summary>
    Current,

    /// <summary>The permit expires within <see cref="StoredPermit.ExpiryWarningDays"/> days.</summary>
    ExpiringSoon,

    /// <summary>The expiry date has passed.</summary>
    Expired,
}
