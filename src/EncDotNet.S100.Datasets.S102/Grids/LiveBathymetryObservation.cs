namespace EncDotNet.S100.Datasets.S102.Grids;

/// <summary>
/// A single georeferenced depth observation to ingest into a
/// <see cref="LiveBathymetryGrid"/>.
/// </summary>
/// <param name="X">Easting / X coordinate in the grid's native horizontal CRS.</param>
/// <param name="Y">Northing / Y coordinate in the grid's native horizontal CRS.</param>
/// <param name="Depth">Depth in metres (positive down; negative for drying heights).</param>
/// <param name="Uncertainty">Estimated vertical uncertainty in metres, or <see cref="float.NaN"/> when unavailable.</param>
/// <param name="Confidence">Normalized observation confidence in <c>[0, 1]</c>. Defaults to <c>1</c>.</param>
/// <param name="ObservedUtc">UTC observation timestamp.</param>
public readonly record struct LiveBathymetryObservation(
    double X,
    double Y,
    float Depth,
    float Uncertainty = float.NaN,
    float Confidence = 1f,
    DateTimeOffset ObservedUtc = default);
