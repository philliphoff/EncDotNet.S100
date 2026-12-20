namespace EncDotNet.S100.Addins.Sdk.Ais;

/// <summary>
/// A box of latitude and longitude, in WGS-84 degrees, that the host wants
/// targets in.
/// </summary>
/// <remarks>
/// The host sends boxes within ±180° with the west edge first, and splits one
/// that crosses the antimeridian in two. A box whose <see cref="West"/> is
/// greater than its <see cref="East"/> is taken to cross it.
/// </remarks>
/// <param name="South">The southern edge.</param>
/// <param name="West">The western edge.</param>
/// <param name="North">The northern edge.</param>
/// <param name="East">The eastern edge.</param>
public sealed record AisArea(double South, double West, double North, double East)
{
    /// <summary>Whether a position is in the box, edges included.</summary>
    /// <param name="latitude">The latitude, in degrees.</param>
    /// <param name="longitude">The longitude, in degrees.</param>
    /// <returns><c>true</c> when it is.</returns>
    public bool Contains(double latitude, double longitude)
    {
        if (latitude < South || latitude > North)
        {
            return false;
        }

        return West <= East
            ? longitude >= West && longitude <= East
            : longitude >= West || longitude <= East;
    }
}
