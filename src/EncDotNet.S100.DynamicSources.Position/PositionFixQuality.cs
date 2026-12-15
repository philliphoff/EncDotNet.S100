namespace EncDotNet.S100.DynamicSources.Position;

/// <summary>Quality or origin class of a <see cref="PositionFix"/>.</summary>
public enum PositionFixQuality
{
    /// <summary>Fix quality was not reported by the provider.</summary>
    Unknown = 0,

    /// <summary>The provider explicitly reports no valid fix.</summary>
    NoFix = 1,

    /// <summary>Coarse network-derived location (Wi-Fi, cellular, or IP).</summary>
    Network = 2,

    /// <summary>Standalone autonomous GNSS fix (GPS, Galileo, GLONASS, BeiDou).</summary>
    Autonomous = 3,

    /// <summary>Differential GNSS or SBAS (DGPS, WAAS, EGNOS) fix.</summary>
    Differential = 4,

    /// <summary>Real-Time Kinematic (RTK) float solution.</summary>
    RtkFloat = 5,

    /// <summary>Real-Time Kinematic (RTK) fixed-integer solution.</summary>
    RtkFixed = 6,

    /// <summary>Dead-reckoned or estimated fix from an external sensor.</summary>
    DeadReckoned = 7,

    /// <summary>Synthetic or simulated fix.</summary>
    Simulated = 8,
}
