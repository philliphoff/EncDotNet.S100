using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// A charted vessel speed limit within a <see cref="ComplianceZone"/>,
/// optionally scoped to a named vessel class (S-101 <c>vesselSpeedLimit</c>).
/// </summary>
public sealed record ComplianceSpeedLimit
{
    /// <summary>Creates a vessel speed limit.</summary>
    /// <param name="maximumSpeed">The maximum permitted speed; must be finite and non-negative.</param>
    /// <param name="vesselClass">The vessel class the limit applies to (S-101 <c>vesselClass</c>), or <see langword="null"/> for all vessels.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maximumSpeed"/> is negative, NaN, or infinite.</exception>
    public ComplianceSpeedLimit(Speed maximumSpeed, string? vesselClass = null)
    {
        if (maximumSpeed.TotalMetresPerSecond < 0
            || double.IsNaN(maximumSpeed.TotalMetresPerSecond)
            || double.IsInfinity(maximumSpeed.TotalMetresPerSecond))
        {
            throw new ArgumentOutOfRangeException(nameof(maximumSpeed), maximumSpeed, "Maximum speed must be finite and non-negative.");
        }

        MaximumSpeed = maximumSpeed;
        VesselClass = string.IsNullOrWhiteSpace(vesselClass) ? null : vesselClass.Trim();
    }

    /// <summary>The maximum permitted speed.</summary>
    public Speed MaximumSpeed { get; }

    /// <summary>The vessel class the limit applies to, or <see langword="null"/> when it applies to all vessels.</summary>
    public string? VesselClass { get; }
}
