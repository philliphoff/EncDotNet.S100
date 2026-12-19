using EncDotNet.S100.DataModel;

namespace EncDotNet.S100.DynamicSources.Sonar;

/// <summary>
/// A synthetic uncharted shoal or protruding in-water hazard injected by
/// <see cref="ForwardSonarSimulator"/> for testing and evaluation.
/// </summary>
/// <param name="Position">WGS-84 centre of the hazard.</param>
/// <param name="RadiusMetres">Horizontal radius in metres over which the hazard overrides the seafloor.</param>
/// <param name="ShoalDepthMetres">
/// Minimum depth at the centre of the hazard (positive down, in metres below
/// the chart vertical datum when a water level is applied, or below waterline
/// when no water level is supplied).
/// </param>
/// <param name="Label">Optional descriptive label (for example <c>"Uncharted rock"</c>).</param>
/// <param name="IsInWaterTarget">
/// When <see langword="true"/>, returns hitting this hazard are flagged with
/// <see cref="SonarBeamReturn.IsInWaterTarget"/> so they surface as discrete
/// overlay markers.
/// </param>
public sealed record SimulatedSonarHazard(
    GeoPosition Position,
    double RadiusMetres,
    float ShoalDepthMetres,
    string? Label = null,
    bool IsInWaterTarget = false);
