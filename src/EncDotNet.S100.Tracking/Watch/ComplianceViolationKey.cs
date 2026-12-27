namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// Deterministic identity of a <see cref="ComplianceViolation"/>: the vessel,
/// the compliance zone, and the single compliance rule being violated.
/// </summary>
/// <param name="VesselId">The violating vessel's tracking identifier.</param>
/// <param name="ZoneId">The <see cref="ComplianceZone.Id"/> of the zone.</param>
/// <param name="Rule">The specific <see cref="ComplianceRuleKind"/> being violated.</param>
public readonly record struct ComplianceViolationKey(TargetId VesselId, string ZoneId, ComplianceRuleKind Rule)
{
    /// <inheritdoc/>
    public override string ToString() => $"{VesselId}/{ZoneId}/{Rule}";
}
