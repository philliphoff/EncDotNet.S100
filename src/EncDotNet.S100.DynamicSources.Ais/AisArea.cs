using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.DynamicSources.Ais;

/// <summary>Puts the boxes of an <see cref="AisSubscriptionRequest"/> in the form drivers take.</summary>
internal static class AisArea
{
    /// <summary>Brings every box within ±180°, splitting one that crosses the antimeridian.</summary>
    /// <param name="areas">The boxes.</param>
    /// <exception cref="ArgumentException"><paramref name="areas"/> is empty.</exception>
    public static IReadOnlyList<BoundingBox> Normalize(IReadOnlyList<BoundingBox> areas)
    {
        if (areas.Count == 0)
        {
            throw new ArgumentException("Give at least one area, or null for everywhere.", nameof(areas));
        }

        var result = new List<BoundingBox>(areas.Count + 1);
        foreach (var area in areas)
        {
            if (area.WestLongitude >= -180 && area.EastLongitude <= 180 && area.WestLongitude <= area.EastLongitude)
            {
                result.Add(area);
                continue;
            }

            if (area.EastLongitude - area.WestLongitude >= 360)
            {
                result.Add(With(area, -180, 180));
                continue;
            }

            var west = Wrap(area.WestLongitude);
            var east = Wrap(area.EastLongitude);
            if (west <= east)
            {
                result.Add(With(area, west, east));
                continue;
            }

            if (west < 180)
            {
                result.Add(With(area, west, 180));
            }

            if (east > -180)
            {
                result.Add(With(area, -180, east));
            }
        }

        return result;
    }

    private static BoundingBox With(BoundingBox area, double west, double east) =>
        new(area.SouthLatitude, west, area.NorthLatitude, east);

    private static double Wrap(double longitude) =>
        longitude is >= -180 and <= 180 ? longitude : longitude - (360 * Math.Floor((longitude + 180) / 360));
}
