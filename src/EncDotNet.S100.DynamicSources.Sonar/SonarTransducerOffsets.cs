namespace EncDotNet.S100.DynamicSources.Sonar;

/// <summary>
/// Lever-arm offsets of the forward-looking sonar transducer relative to the
/// vessel's GNSS / consistent common reference point (CCRP) and waterline.
/// </summary>
public sealed record SonarTransducerOffsets
{
    /// <summary>
    /// Horizontal distance forward of the CCRP in metres (positive toward bow,
    /// negative toward stern).
    /// </summary>
    public double ForwardMetres { get; init; }

    /// <summary>
    /// Horizontal distance starboard of the CCRP in metres (positive to
    /// starboard, negative to port).
    /// </summary>
    public double StarboardMetres { get; init; }

    /// <summary>
    /// Vertical depth of the transducer acoustic face below the vessel's
    /// waterline in metres (positive down). Added to raw below-transducer
    /// depths to obtain instantaneous water depth below the waterline.
    /// </summary>
    public double DepthBelowWaterlineMetres { get; init; }

    /// <summary>
    /// Computes transducer lever-arm offsets from hull geometry and the
    /// transducer's position aft of the bow and starboard of centreline.
    /// </summary>
    /// <param name="vessel">Vessel hull geometry giving the CCRP location.</param>
    /// <param name="aftOfBowMetres">Distance of the transducer aft of the bow, in metres.</param>
    /// <param name="starboardOfCentrelineMetres">
    /// Distance of the transducer starboard of the hull centreline, in metres
    /// (negative to port).
    /// </param>
    /// <param name="depthBelowWaterlineMetres">Transducer depth below the waterline, in metres (positive down).</param>
    /// <returns>The lever-arm offsets relative to the CCRP.</returns>
    public static SonarTransducerOffsets FromHull(
        DynamicVesselGeometry vessel,
        double aftOfBowMetres,
        double starboardOfCentrelineMetres,
        double depthBelowWaterlineMetres)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        var centrelineFromPort = vessel.BeamMetres * 0.5;
        var transducerFromPort = centrelineFromPort + starboardOfCentrelineMetres;
        return new SonarTransducerOffsets
        {
            ForwardMetres = vessel.BowOffsetMetres - aftOfBowMetres,
            StarboardMetres = transducerFromPort - vessel.PortOffsetMetres,
            DepthBelowWaterlineMetres = depthBelowWaterlineMetres,
        };
    }
}
