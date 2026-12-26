namespace EncDotNet.S100.Portrayals.Application;

/// <summary>
/// The part of the screen a dynamic feature's glyph covers, for picking: every
/// point within <see cref="RadiusMillimetres"/> of a stem that starts at the
/// feature's position. Without a stem it's a disc around the position.
/// </summary>
/// <remarks>
/// Lengths are in the symbols' own SVG millimetres, so the area scales with
/// the glyph as it's drawn, and stays the same size on screen at every zoom.
/// </remarks>
/// <param name="RadiusMillimetres">The distance from the stem that's still on the glyph.</param>
/// <param name="StemLengthMillimetres">The stem's length; 0 for a disc.</param>
/// <param name="StemDirectionDegrees">Where the stem points from the position, in degrees true.</param>
public readonly record struct DynamicFeaturePickArea(
    double RadiusMillimetres,
    double StemLengthMillimetres = 0,
    double StemDirectionDegrees = 0)
{
    /// <summary>The distance from the stem to a point, in millimetres; compare it with <see cref="RadiusMillimetres"/>.</summary>
    /// <param name="eastMillimetres">How far east of the feature's position the point is.</param>
    /// <param name="northMillimetres">How far north of the feature's position the point is.</param>
    /// <returns>The distance.</returns>
    public double DistanceFromStem(double eastMillimetres, double northMillimetres)
    {
        var (sin, cos) = Math.SinCos(StemDirectionDegrees * Math.PI / 180.0);
        var along = Math.Clamp((eastMillimetres * sin) + (northMillimetres * cos), 0, Math.Max(0, StemLengthMillimetres));
        return Math.Sqrt(
            Math.Pow(eastMillimetres - (along * sin), 2) + Math.Pow(northMillimetres - (along * cos), 2));
    }
}
