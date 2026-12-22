namespace EncDotNet.S100.DynamicSources.Position;

/// <summary>Desired accuracy vs. power trade-off requested when subscribing to a position source.</summary>
public enum PositionAccuracyPreference
{
    /// <summary>No explicit preference; use the provider's default.</summary>
    Unspecified = 0,

    /// <summary>Full GNSS / RTK accuracy for active navigation display.</summary>
    High = 1,

    /// <summary>Balanced accuracy and power usage.</summary>
    Balanced = 2,

    /// <summary>Coarse / network-level accuracy sufficient for rough location.</summary>
    Coarse = 3,
}
