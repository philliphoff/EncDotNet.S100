namespace EncDotNet.S100.Navigation;

/// <summary>
/// The under-keel clearance rule the passage check and the live look-ahead
/// share, so they can't disagree.
/// </summary>
internal static class UkcRule
{
    /// <summary>The clearance under the keel in a depth of water below the surface.</summary>
    public static double Clearance(double waterDepthMeters, double draftMeters, double squatMeters) =>
        waterDepthMeters - draftMeters - squatMeters;

    /// <summary>How a clearance compares with the required UKC.</summary>
    public static ClearanceBand Band(double clearanceMeters, double requiredMeters, double tightMarginMeters) =>
        clearanceMeters < requiredMeters
            ? ClearanceBand.Below
            : clearanceMeters < requiredMeters + tightMarginMeters ? ClearanceBand.Tight : ClearanceBand.Meets;
}
