using EncDotNet.S100.Datasets.S101;

namespace EncDotNet.S100.Datasets.Pipelines.Navigation;

/// <summary>One sounding of an S-101 cell.</summary>
/// <param name="Lat">Latitude in decimal degrees.</param>
/// <param name="Lon">Longitude in decimal degrees.</param>
/// <param name="Depth">Depth in metres, positive down.</param>
/// <param name="FeatureId">The record id of the <c>Sounding</c> feature.</param>
internal readonly record struct S101ChartedSounding(double Lat, double Lon, double Depth, string FeatureId)
{
    /// <summary>Reads every sounding of a cell, sorted by latitude.</summary>
    /// <remarks>
    /// Soundings are multipoint records with a depth per point (S-100
    /// Part 10a §10a-6); see <see cref="S101SoundingSampler"/> for the same decoding.
    /// </remarks>
    /// <param name="document">The cell.</param>
    /// <returns>The soundings.</returns>
    public static List<S101ChartedSounding> Read(S101Document document)
    {
        double cmfx = document.StructureInfo.CoordinateMultiplicationFactorX;
        double cmfy = document.StructureInfo.CoordinateMultiplicationFactorY;
        double cmfz = document.StructureInfo.CoordinateMultiplicationFactorZ;
        if (cmfx == 0) cmfx = 10_000_000;
        if (cmfy == 0) cmfy = 10_000_000;
        if (cmfz == 0) cmfz = 10;

        var result = new List<S101ChartedSounding>();
        foreach (var feature in document.Features)
        {
            if (!document.FeatureTypeCatalogue.TryGetValue(feature.FeatureTypeCode, out var name)
                || !string.Equals(name, S101SoundingSampler.SoundingFeatureType, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var id = feature.RecordId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            foreach (var association in feature.SpatialAssociations)
            {
                if (document.MultiPoints.TryGetValue(association.RecordId, out var multiPoint))
                {
                    foreach (var (y, x, z) in multiPoint.Points)
                    {
                        result.Add(new S101ChartedSounding(y / cmfy, x / cmfx, z / cmfz, id));
                    }
                }
            }
        }

        result.Sort((a, b) => a.Lat.CompareTo(b.Lat));
        return result;
    }
}
