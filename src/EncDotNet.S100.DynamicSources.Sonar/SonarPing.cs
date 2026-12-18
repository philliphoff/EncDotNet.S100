namespace EncDotNet.S100.DynamicSources.Sonar;

/// <summary>
/// One forward-looking sonar ping containing the vessel pose, swath geometry,
/// and beam returns.
/// </summary>
public sealed class SonarPing
{
    /// <summary>
    /// Creates a sonar ping.
    /// </summary>
    /// <param name="pose">Synchronized vessel pose at ping time.</param>
    /// <param name="maxRangeMetres">Configured sonar maximum range in metres.</param>
    /// <param name="horizontalFieldOfViewDegrees">Total horizontal sector width in degrees (e.g. <c>90</c>).</param>
    /// <param name="returns">Beam returns captured by the ping.</param>
    public SonarPing(
        SonarVesselPose pose,
        double maxRangeMetres,
        double horizontalFieldOfViewDegrees,
        IReadOnlyList<SonarBeamReturn> returns)
    {
        if (!double.IsFinite(maxRangeMetres) || maxRangeMetres <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxRangeMetres), maxRangeMetres, "Max range must be positive and finite.");
        }

        if (!double.IsFinite(horizontalFieldOfViewDegrees) || horizontalFieldOfViewDegrees <= 0 || horizontalFieldOfViewDegrees > 360)
        {
            throw new ArgumentOutOfRangeException(nameof(horizontalFieldOfViewDegrees), horizontalFieldOfViewDegrees, "Horizontal field of view must be in (0, 360].");
        }

        ArgumentNullException.ThrowIfNull(returns);

        Pose = pose;
        MaxRangeMetres = maxRangeMetres;
        HorizontalFieldOfViewDegrees = horizontalFieldOfViewDegrees;
        Returns = returns;
    }

    /// <summary>Vessel pose at ping time.</summary>
    public SonarVesselPose Pose { get; }

    /// <summary>Configured maximum sonar range in metres.</summary>
    public double MaxRangeMetres { get; }

    /// <summary>Total horizontal angular swath width in degrees.</summary>
    public double HorizontalFieldOfViewDegrees { get; }

    /// <summary>Beam returns captured in this ping.</summary>
    public IReadOnlyList<SonarBeamReturn> Returns { get; }
}
