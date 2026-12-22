namespace EncDotNet.S100.DynamicSources.Sonar;

/// <summary>
/// A single sonar return expressed in the transducer's horizontal vessel frame.
/// </summary>
/// <param name="ForwardMetres">Horizontal distance ahead of the transducer in metres (positive forward).</param>
/// <param name="StarboardMetres">Horizontal distance abeam of the transducer in metres (positive starboard).</param>
/// <param name="DepthBelowTransducerMetres">
/// Vertical distance below the transducer acoustic face in metres (positive down).
/// </param>
/// <param name="UncertaintyMetres">Estimated vertical uncertainty in metres, or <see cref="float.NaN"/> when unavailable.</param>
/// <param name="Confidence">Normalized beam confidence in <c>[0, 1]</c>. Defaults to <c>1</c>.</param>
/// <param name="IsInWaterTarget">
/// <see langword="true"/> when the return represents a discrete in-water or
/// protruding obstacle (for example submerged debris or a reef pinnacle) that
/// should also be surfaced as a hazard feature on the overlay.
/// </param>
public readonly record struct SonarBeamReturn(
    double ForwardMetres,
    double StarboardMetres,
    float DepthBelowTransducerMetres,
    float UncertaintyMetres = float.NaN,
    float Confidence = 1f,
    bool IsInWaterTarget = false)
{
    /// <summary>
    /// Converts a polar sonar beam return (slant range, azimuth relative to bow,
    /// and depression angle below horizontal) into a vessel-frame
    /// <see cref="SonarBeamReturn"/>.
    /// </summary>
    /// <param name="slantRangeMetres">Slant range from transducer to return in metres (must be non-negative).</param>
    /// <param name="azimuthDegrees">Azimuth clockwise from bow in degrees (negative to port, positive to starboard).</param>
    /// <param name="depressionDegrees">Depression angle below the horizontal plane in degrees (positive downward).</param>
    /// <param name="uncertaintyMetres">Estimated vertical uncertainty in metres, or <see cref="float.NaN"/>.</param>
    /// <param name="confidence">Normalized beam confidence in <c>[0, 1]</c>.</param>
    /// <param name="isInWaterTarget">Whether the return is flagged as a protruding in-water hazard.</param>
    /// <returns>The vessel-frame Cartesian sonar return.</returns>
    public static SonarBeamReturn FromPolar(
        double slantRangeMetres,
        double azimuthDegrees,
        double depressionDegrees,
        float uncertaintyMetres = float.NaN,
        float confidence = 1f,
        bool isInWaterTarget = false)
    {
        if (!double.IsFinite(slantRangeMetres) || slantRangeMetres < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(slantRangeMetres), slantRangeMetres, "Slant range must be finite and non-negative.");
        }

        var azRad = azimuthDegrees * (Math.PI / 180.0);
        var depRad = depressionDegrees * (Math.PI / 180.0);
        var horizontalRange = slantRangeMetres * Math.Cos(depRad);
        var forward = horizontalRange * Math.Cos(azRad);
        var starboard = horizontalRange * Math.Sin(azRad);
        var depth = (float)(slantRangeMetres * Math.Sin(depRad));

        return new SonarBeamReturn(
            forward,
            starboard,
            depth,
            uncertaintyMetres,
            confidence,
            isInWaterTarget);
    }
}
