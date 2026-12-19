namespace EncDotNet.S100.Datasets.S102.Grids;

/// <summary>
/// A depth sounding expressed in a vessel's local horizontal frame relative to
/// a sensor origin, for fast affine ingestion into
/// <see cref="LiveBathymetryGrid"/> without per-point CRS reprojection.
/// </summary>
/// <param name="ForwardMetres">Distance ahead of the sensor origin in metres (positive forward).</param>
/// <param name="StarboardMetres">Distance abeam of the sensor origin in metres (positive starboard).</param>
/// <param name="Depth">Depth in metres (positive down).</param>
/// <param name="Uncertainty">Estimated vertical uncertainty in metres, or <see cref="float.NaN"/> when unavailable.</param>
/// <param name="Confidence">Normalized observation confidence in <c>[0, 1]</c>. Defaults to <c>1</c>.</param>
public readonly record struct LocalFrameSounding(
    double ForwardMetres,
    double StarboardMetres,
    float Depth,
    float Uncertainty = float.NaN,
    float Confidence = 1f);
