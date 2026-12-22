namespace EncDotNet.S100.Pipelines.Vector.Portrayal;

/// <summary>
/// One spatial object of an <see cref="IPortrayalDataView"/>, as the Part 13
/// host function <c>HostGetSpatial</c> returns it (S-100 Part 13 §13-8.2.1;
/// Part 3 §3-6.5). The concrete type is one of <see cref="SpatialPoint"/>,
/// <see cref="SpatialMultiPoint"/>, <see cref="SpatialCurve"/>,
/// <see cref="SpatialCompositeCurve"/> and <see cref="SpatialSurface"/>.
/// </summary>
/// <remarks>
/// Records are views: coordinates are decimal degrees on WGS 84, scaled from
/// the encoded integers on access where the encoding stores them that way
/// (S-100 Part 10a coordinate multiplication factors), and nothing is copied
/// from the dataset.
/// </remarks>
public abstract class SpatialRecord
{
    /// <summary>The identifier of the spatial object.</summary>
    public required SpatialId Id { get; init; }

    /// <summary>
    /// The information associations of the spatial object, for example to a
    /// <c>SpatialQuality</c> information type through the
    /// <c>theQualityInformation</c> role (S-100 Part 10b §10b-11.3; the
    /// <c>INAS</c> field of a spatial record in Part 10a). Empty when it has
    /// none.
    /// </summary>
    public IReadOnlyList<PortrayalAssociation> InformationAssociations { get; init; } = [];
}
