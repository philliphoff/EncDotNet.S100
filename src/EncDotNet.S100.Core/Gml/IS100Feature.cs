using EncDotNet.S100.DataModel;
namespace EncDotNet.S100.Features;

/// <summary>
/// Encoding-neutral shape shared by all S-100 feature instances,
/// regardless of how they are encoded on disk.
/// </summary>
/// <remarks>
/// Implemented by per-spec GML feature classes (e.g. <c>S124Feature</c>,
/// <c>S421Feature</c>) and by the generic vector-pipeline
/// <see cref="EncDotNet.S100.Pipelines.Vector.Feature"/> used by the
/// ISO 8211-encoded S-101 / S-57 path, so that generic pipeline
/// components (<see cref="EncDotNet.S100.Pipelines.Vector.FeatureGeometryProvider{TFeature}"/>,
/// shared FeatureXML builders, extent calculators) and the MCP query
/// tools can operate over any S-100 product without encoding-specific
/// coupling.
/// </remarks>
public interface IS100Feature
{
    /// <summary>The identifier of the feature (GML id, or decimal RCID for S-101).</summary>
    string Id { get; }

    /// <summary>The feature type code (the GML element local name, or the S-101 acronym).</summary>
    string FeatureType { get; }

    /// <summary>The geometry primitive type.</summary>
    S100GeometryType GeometryType { get; }

    /// <summary>Point geometries (latitude, longitude pairs).</summary>
    IReadOnlyList<GeoPosition> Points { get; }

    /// <summary>Curve geometries as ordered coordinate sequences.</summary>
    IReadOnlyList<IReadOnlyList<GeoPosition>> Curves { get; }

    /// <summary>Surface exterior ring coordinates.</summary>
    IReadOnlyList<GeoPosition> ExteriorRing { get; }

    /// <summary>Surface interior ring coordinates (holes).</summary>
    IReadOnlyList<IReadOnlyList<GeoPosition>> InteriorRings { get; }

    /// <summary>
    /// The feature's surfaces, each with its own holes. A feature with several
    /// surfaces lists each; <see cref="ExteriorRing"/> and
    /// <see cref="InteriorRings"/> then hold them all joined, which is not a
    /// valid polygon, so area tests should use this instead. By default a
    /// single surface built from <see cref="ExteriorRing"/> and
    /// <see cref="InteriorRings"/>, or none when there is no exterior ring.
    /// </summary>
    IReadOnlyList<SurfacePart> Surfaces =>
        ExteriorRing.Count > 0 ? [new SurfacePart(ExteriorRing, InteriorRings)] : [];

    /// <summary>
    /// The feature's thematic attributes in encoded order, with every value of
    /// a multi-valued attribute and every level of nested complex attributes
    /// (S-100 Part 3 §3-5.3). Use <see cref="S100AttributeSet.TryGetValue"/>
    /// for "first value of code X".
    /// </summary>
    S100AttributeSet Attributes { get; }

    /// <summary>
    /// The feature's associations to other features and information types,
    /// one per encoded role (S-100 Part 10b §10b-11.4.1). Empty for sources
    /// that carry no associations.
    /// </summary>
    IReadOnlyList<GmlReference> References => [];

    /// <summary>
    /// The feature's spatial attributes as encoded: the spatial object each
    /// geometry property points at, with its scale range, masks and the
    /// spatial object's information associations (S-100 Part 3 §3-5.3.5;
    /// Part 10b §10b-10.1.7, §10b-11.3). Empty for sources that don't keep
    /// them.
    /// </summary>
    IReadOnlyList<GmlSpatialAttribute> SpatialAttributes => [];
}

/// <summary>
/// Encoding-neutral shape shared by all S-100 information type instances.
/// </summary>
public interface IS100InformationType
{
    /// <summary>The identifier.</summary>
    string Id { get; }

    /// <summary>The information type code.</summary>
    string TypeCode { get; }

    /// <summary>
    /// The thematic attributes in encoded order, with multiplicity and
    /// nesting kept (S-100 Part 3 §3-5.3).
    /// </summary>
    S100AttributeSet Attributes { get; }

    /// <summary>
    /// The associations to features and other information types, one per
    /// encoded role (S-100 Part 10b §10b-11.4.1).
    /// </summary>
    IReadOnlyList<GmlReference> References { get; }
}
