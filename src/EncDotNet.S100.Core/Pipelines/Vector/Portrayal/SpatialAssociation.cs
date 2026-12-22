namespace EncDotNet.S100.Pipelines.Vector.Portrayal;

/// <summary>
/// A use of a spatial object by a feature, or by another spatial object (a
/// composite curve's component or a surface's ring), as the Part 13 host
/// function <c>HostFeatureGetSpatialAssociations</c> reports it
/// (S-100 Part 13 §13-8.2.1; Part 3 §3-5.3.5 spatial attributes).
/// </summary>
/// <param name="Spatial">The spatial object used.</param>
/// <param name="Orientation">The direction in which it is used.</param>
/// <param name="ScaleMinimum">
/// The scale minimum of the spatial attribute (S-100 Part 10b §10b-10.1.7;
/// <c>SMIN</c> in Part 10a), or <c>null</c> when none is encoded.
/// </param>
/// <param name="ScaleMaximum">
/// The scale maximum of the spatial attribute (S-100 Part 10b §10b-10.1.7;
/// <c>SMAX</c> in Part 10a), or <c>null</c> when none is encoded.
/// </param>
public readonly record struct SpatialAssociation(
    SpatialId Spatial,
    SpatialOrientation Orientation,
    int? ScaleMinimum = null,
    int? ScaleMaximum = null);
