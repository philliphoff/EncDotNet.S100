namespace EncDotNet.S100.Pipelines.Vector.Portrayal;

/// <summary>
/// A spatial object of a feature's geometry that is masked
/// (S-100 Part 10a <c>MASK</c> field; Part 10b §10b-10.1.7 <c>maskReference</c>).
/// </summary>
/// <param name="Spatial">The masked spatial object, normally a curve or composite curve.</param>
/// <param name="Kind">Why it is masked.</param>
public readonly record struct SpatialMask(SpatialId Spatial, SpatialMaskKind Kind);
