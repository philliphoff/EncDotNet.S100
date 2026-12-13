namespace EncDotNet.S100.Datasets.S102.Grids;

/// <summary>A sounding to bin: a position in the grid's CRS and a positive-down depth.</summary>
/// <param name="X">The x (easting or longitude), in the CRS's units.</param>
/// <param name="Y">The y (northing or latitude), in the CRS's units.</param>
/// <param name="Depth">The depth, positive down.</param>
/// <param name="Uncertainty">The depth's uncertainty, or <see cref="float.NaN"/> for none.</param>
public readonly record struct Sounding(double X, double Y, float Depth, float Uncertainty = float.NaN);
