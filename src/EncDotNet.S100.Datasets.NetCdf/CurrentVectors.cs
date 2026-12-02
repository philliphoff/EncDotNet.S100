namespace EncDotNet.S100.Datasets.NetCdf;

/// <summary>Speed and direction from eastward and northward velocity.</summary>
internal static class CurrentVectors
{
    private const double MetresPerSecondToKnots = 3600.0 / 1852.0;

    /// <summary>
    /// The speed in knots and the direction toward which the current flows,
    /// in degrees clockwise from true north from 0 up to 360, of a velocity
    /// with eastward component <paramref name="eastward"/> and northward
    /// component <paramref name="northward"/> in metres per second. The
    /// direction is <c>atan2(u, v)</c>: north 0°, east 90°, south 180°,
    /// west 270°. A calm current (both zero) has direction 0. Either
    /// component missing (NaN) gives NaN for both.
    /// </summary>
    public static (float Knots, float ToDirection) FromComponents(float eastward, float northward)
    {
        if (float.IsNaN(eastward) || float.IsNaN(northward))
        {
            return (float.NaN, float.NaN);
        }

        double speed = Math.Sqrt(((double)eastward * eastward) + ((double)northward * northward));
        double direction = speed == 0 ? 0 : Math.Atan2(eastward, northward) * 180.0 / Math.PI;
        return ((float)(speed * MetresPerSecondToKnots), Normalize(direction));
    }

    /// <summary>A direction in degrees, wrapped to 0 up to 360.</summary>
    public static float Normalize(double degrees)
    {
        double wrapped = degrees % 360.0;
        if (wrapped < 0)
        {
            wrapped += 360.0;
        }

        // A float rounding of a value just below 360 lands on 360.
        float result = (float)wrapped;
        return result >= 360f ? 0f : result;
    }

    /// <summary>Converts a speed in metres per second to knots.</summary>
    public static float ToKnots(float metresPerSecond) => (float)(metresPerSecond * MetresPerSecondToKnots);
}
