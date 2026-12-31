namespace EncDotNet.S100.Navigation;

/// <summary>
/// Deterministic identity of a debounced <see cref="LiveUkcAlert"/> tracked by
/// <see cref="LiveUkcMonitor"/>: the vessel identifier and the finding kind.
/// </summary>
/// <param name="VesselId">Identifier of the vessel.</param>
/// <param name="Kind">Kind of UKC or look-ahead hazard finding.</param>
public readonly record struct LiveUkcAlertKey(string VesselId, LiveUkcFindingKind Kind)
{
    /// <inheritdoc/>
    public override string ToString() => $"{VesselId}/{Kind}";
}
