namespace EncDotNet.S100.Tracking;

/// <summary>
/// Data-quality or kinematic anomalies detected while ingesting observations
/// for a target.
/// </summary>
[Flags]
public enum TargetAnomaly
{
    /// <summary>No anomalies detected.</summary>
    None = 0,

    /// <summary>Observation carried an out-of-range or Null Island (0, 0) coordinate.</summary>
    ImplausiblePosition = 1 << 0,

    /// <summary>Observation implied a speed above the configured physical plausibility limit.</summary>
    ImplausibleJump = 1 << 1,

    /// <summary>
    /// Repeated implausible jumps suggest two vessels are transmitting the same
    /// identifier (shared or spoofed MMSI).
    /// </summary>
    AmbiguousIdentity = 1 << 2,

    /// <summary>Observation timestamp was earlier than the latest accepted fix.</summary>
    OutOfOrderTimestamp = 1 << 3,
}
