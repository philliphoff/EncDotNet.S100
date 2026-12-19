namespace EncDotNet.S100.DynamicSources.Sonar;

/// <summary>
/// Configuration for the deterministic <see cref="ForwardSonarSimulator"/>.
/// </summary>
public sealed class ForwardSonarSimulatorOptions
{
    /// <summary>The <see cref="SonarPing.SourceId"/> of the simulated pings. Defaults to <c>"simulator"</c>.</summary>
    public string SourceId { get; init; } = "simulator";

    /// <summary>Maximum detection range ahead of the transducer, in metres. Defaults to <c>150</c>.</summary>
    public double MaxRangeMetres { get; init; } = 150.0;

    /// <summary>Minimum detection range (near-field blanking distance), in metres. Defaults to <c>5</c>.</summary>
    public double MinRangeMetres { get; init; } = 5.0;

    /// <summary>Total horizontal field of view in degrees. Defaults to <c>90</c>.</summary>
    public double HorizontalFieldOfViewDegrees { get; init; } = 90.0;

    /// <summary>Number of angular beams across the sector. Defaults to <c>45</c>.</summary>
    public int BeamCount { get; init; } = 45;

    /// <summary>Along-beam range sampling step in metres. Defaults to <c>2.0</c>.</summary>
    public double RangeStepMetres { get; init; } = 2.0;

    /// <summary>Base vertical uncertainty at zero range, in metres. Defaults to <c>0.15</c>.</summary>
    public double BaseUncertaintyMetres { get; init; } = 0.15;

    /// <summary>Additional vertical uncertainty per metre of horizontal range. Defaults to <c>0.005</c>.</summary>
    public double RangeUncertaintyFactor { get; init; } = 0.005;

    /// <summary>
    /// Standard deviation of deterministic Gaussian depth noise in metres.
    /// Defaults to <c>0</c> (noise-free, exact deterministic depths).
    /// </summary>
    public double NoiseStdDevMetres { get; init; }

    /// <summary>PRNG seed used when <see cref="NoiseStdDevMetres"/> is positive. Defaults to <c>42</c>.</summary>
    public int Seed { get; init; } = 42;

    /// <summary>
    /// When <see langword="true"/>, beams landing outside charted coverage emit
    /// no return; when <see langword="false"/>, <see cref="FallbackDepthMetres"/>
    /// is used. Defaults to <see langword="true"/>.
    /// </summary>
    public bool OmitUnchartedReturns { get; init; } = true;

    /// <summary>
    /// Synthetic charted depth in metres used when
    /// <see cref="OmitUnchartedReturns"/> is <see langword="false"/> and no
    /// charted depth covers the beam point. Defaults to <c>15.0</c>.
    /// </summary>
    public double FallbackDepthMetres { get; init; } = 15.0;

    /// <summary>Synthetic uncharted shoals or obstacles overlaid on top of charted bathymetry.</summary>
    public IReadOnlyList<SimulatedSonarHazard> InjectedHazards { get; init; } = [];
}
