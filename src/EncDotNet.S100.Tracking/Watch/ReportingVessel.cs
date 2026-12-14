using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// A vessel as the <see cref="ReportingMonitor"/> needs it: who it is, and the
/// facts a <see cref="ReportingRule"/> asks about.
/// </summary>
/// <param name="Id">The vessel's tracking id, such as <see cref="TargetId.ForMmsi"/>.</param>
public sealed record ReportingVessel(TargetId Id)
{
    /// <summary>The vessel's name, such as its AIS name; <see langword="null"/> when unknown.</summary>
    public string? Name { get; init; }

    /// <summary>The vessel's length overall, such as AIS dimensions A + B; <see langword="null"/> when unknown.</summary>
    public Length? Length { get; init; }

    /// <summary>
    /// The vessel's AIS "type of ship and cargo type" (ITU-R M.1371-5 Table
    /// 53, 0–99); <see langword="null"/> when unknown.
    /// </summary>
    public int? ShipType { get; init; }
}
