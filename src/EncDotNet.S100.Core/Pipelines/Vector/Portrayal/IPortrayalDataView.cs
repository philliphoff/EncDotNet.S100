namespace EncDotNet.S100.Pipelines.Vector.Portrayal;

/// <summary>
/// A read-only, encoding-neutral view of one dataset's features, information
/// types, attributes, associations and spatial objects, as portrayal reads
/// them (S-100 Part 9 §9-7 and Part 9a §9a-7 to §9a-10, both describing the
/// Part 3 General Feature Model; Part 13 §13-8.2.1 data access functions).
/// </summary>
/// <remarks>
/// <para>
/// The view follows the Part 13 host data-access functions, the more
/// demanding of the two portrayal inputs: Lua asks for one feature, attribute
/// or spatial object at a time, by identifier and attribute path. The Part 9
/// FeatureXML input can be written from the same calls.
/// </para>
/// <para>
/// <b>A view, not a copy.</b> Implementations wrap the model their reader
/// already built (ISO 8211 records, or the parsed GML features and their
/// geometry). Build a view once per dataset; nothing is copied per render.
/// </para>
/// <para>
/// <b>Handles.</b> Features and information types are addressed by dense
/// integer handles: the features are <c>0</c> to <c>FeatureHandles.Length - 1</c>,
/// in dataset order, and the information types follow them. A handle outside
/// that range throws <see cref="ArgumentOutOfRangeException"/>.
/// </para>
/// <para>
/// <b>Spatial objects are records</b> addressed by <see cref="SpatialId"/>.
/// ISO 8211 views expose the real records, so features that share an edge
/// share its record. GML views key a record by geometry instance, so features
/// that share a geometry by reference (S-100 Part 10b §10b-10.1.4) get the
/// same record.
/// </para>
/// <para>
/// Implementations are safe for concurrent readers.
/// </para>
/// </remarks>
public interface IPortrayalDataView
{
    /// <summary>The feature handles, in dataset order.</summary>
    ReadOnlySpan<int> FeatureHandles { get; }

    /// <summary>The information type handles, in dataset order.</summary>
    ReadOnlySpan<int> InformationHandles { get; }

    /// <summary>
    /// <c>true</c> when <paramref name="handle"/> is a feature, <c>false</c>
    /// when it is an information type.
    /// </summary>
    /// <param name="handle">A feature or information type handle.</param>
    bool IsFeature(int handle);

    /// <summary>
    /// The feature type or information type code of <paramref name="handle"/>,
    /// as encoded (S-100 Part 5 type codes).
    /// </summary>
    /// <param name="handle">A feature or information type handle.</param>
    string GetCode(int handle);

    /// <summary>
    /// The identifier the dataset gives <paramref name="handle"/>, as the rest
    /// of the pipeline uses it for drawing instructions, pick and cache keys:
    /// the <c>gml:id</c> for GML, the record identifier for ISO 8211.
    /// </summary>
    /// <param name="handle">A feature or information type handle.</param>
    string GetExternalId(int handle);

    /// <summary>
    /// Finds the handle for an identifier returned by <see cref="GetExternalId"/>.
    /// </summary>
    /// <param name="externalId">The external identifier.</param>
    /// <param name="handle">The handle, when found.</param>
    /// <returns><c>true</c> when the dataset has an object with that identifier.</returns>
    bool TryGetHandle(string externalId, out int handle);

    /// <summary>
    /// The values of the simple attribute <paramref name="attributeCode"/>
    /// within the complex attribute instance that <paramref name="attributePath"/>
    /// addresses, in encoded order, as <c>HostFeatureGetSimpleAttribute</c>
    /// returns them (S-100 Part 13 §13-8.2.1). Empty values are left out.
    /// </summary>
    /// <param name="handle">A feature or information type handle.</param>
    /// <param name="attributePath">
    /// A Part 13 attribute path: <c>code:index</c> steps separated by
    /// <c>;</c>, with 1-based instance indices, such as
    /// <c>sectorCharacteristics:1;lightSector:2</c>; empty or <c>null</c> for
    /// the top level (S-100 Part 13 §13-6.2).
    /// </param>
    /// <param name="attributeCode">The simple attribute code.</param>
    /// <returns>The values; empty when the path or the attribute doesn't exist.</returns>
    IReadOnlyList<string> GetSimpleAttribute(int handle, string? attributePath, string attributeCode);

    /// <summary>
    /// The number of instances of the complex attribute
    /// <paramref name="attributeCode"/> within the complex attribute instance
    /// that <paramref name="attributePath"/> addresses, as
    /// <c>HostFeatureGetComplexAttributeCount</c> returns it (S-100 Part 13
    /// §13-8.2.1).
    /// </summary>
    /// <param name="handle">A feature or information type handle.</param>
    /// <param name="attributePath">A Part 13 attribute path; see <see cref="GetSimpleAttribute"/>.</param>
    /// <param name="attributeCode">The complex attribute code.</param>
    int GetComplexAttributeCount(int handle, string? attributePath, string attributeCode);

    /// <summary>
    /// Visits every thematic attribute of <paramref name="handle"/> in encoded
    /// order, with repeated values and nested complex attributes, as the Part 9
    /// FeatureXML input writes them (S-100 Part 9 §9-7). Simple attributes
    /// without a value are left out, as <see cref="GetSimpleAttribute"/> leaves
    /// them out; a complex attribute instance is visited even when none of its
    /// sub-attributes has a value.
    /// </summary>
    /// <param name="handle">A feature or information type handle.</param>
    /// <param name="visitor">Receives the attributes.</param>
    void VisitAttributes(int handle, IPortrayalAttributeVisitor visitor);

    /// <summary>
    /// The feature and information associations of <paramref name="handle"/>
    /// whose target is in the dataset, in encoded order (S-100 Part 3 §3-5.4;
    /// Part 13 §13-8.2.1).
    /// </summary>
    /// <param name="handle">A feature or information type handle.</param>
    IReadOnlyList<PortrayalAssociation> GetAssociations(int handle);

    /// <summary>
    /// The spatial objects a feature uses, in encoded order, as
    /// <c>HostFeatureGetSpatialAssociations</c> returns them (S-100 Part 13
    /// §13-8.2.1). Empty for a feature without geometry or an information type.
    /// </summary>
    /// <param name="featureHandle">A feature handle.</param>
    IReadOnlyList<SpatialAssociation> GetSpatialAssociations(int featureHandle);

    /// <summary>
    /// The spatial objects of a feature's geometry that are masked
    /// (S-100 Part 10a <c>MASK</c>; Part 10b §10b-10.1.7). Empty when none are.
    /// </summary>
    /// <param name="featureHandle">A feature handle.</param>
    IReadOnlyList<SpatialMask> GetMasks(int featureHandle);

    /// <summary>
    /// The spatial object <paramref name="id"/>, as <c>HostGetSpatial</c>
    /// returns it (S-100 Part 13 §13-8.2.1).
    /// </summary>
    /// <param name="id">The spatial identifier.</param>
    /// <returns>The record, or <c>null</c> when the dataset has no such spatial object.</returns>
    SpatialRecord? GetSpatial(SpatialId id);

    /// <summary>
    /// The features that use spatial object <paramref name="id"/>, directly or
    /// through a composite curve or a surface ring, each once, in dataset
    /// order, as <c>HostSpatialGetAssociatedFeatureIDs</c> returns them
    /// (S-100 Part 13 §13-8.2.1).
    /// </summary>
    /// <param name="id">The spatial identifier.</param>
    ReadOnlySpan<int> GetFeaturesUsingSpatial(SpatialId id);
}
