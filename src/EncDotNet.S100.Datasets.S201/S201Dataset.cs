using EncDotNet.S100.Core;
using EncDotNet.S100.Core.Gml;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;

namespace EncDotNet.S100.Datasets.S201;

/// <summary>
/// Root data model for an S-201 Aids to Navigation Information dataset,
/// parsed from S-100 Part 10b GML encoding via <see cref="S201DatasetReader"/>.
/// </summary>
/// <remarks>
/// S-201 Edition 2.0.0 application schema namespace is
/// <c>http://www.iho.int/S-201/gml/cs0/1.0</c> and geometry uses the
/// S-100 GML 5.0 profile namespace
/// <c>http://www.iho.int/s100gml/5.0</c>. See the S-201 Edition 2.0.0
/// product specification (Aids to Navigation Information) and Annex A
/// Data Classification and Encoding Guide for the full feature and
/// attribute model.
/// </remarks>
public sealed class S201Dataset
{
    /// <summary>The product specification identifier (e.g. <c>"S-201"</c>).</summary>
    public string? ProductIdentifier { get; init; }

    /// <summary>
    /// The declared product-specification edition (e.g. <c>"2.0.0"</c>) read
    /// from <c>DatasetIdentificationInformation/productEdition</c>, or
    /// <c>null</c> when the dataset declares none. S-100 Part 10b.
    /// </summary>
    public string? DeclaredEdition { get; init; }

    /// <summary>The dataset identifier (gml:id of the dataset root).</summary>
    public string? DatasetIdentifier { get; init; }

    /// <summary>
    /// The outcome of the dataset-level axis-order check (issue #650), or
    /// <c>null</c> when the dataset has no positions. When it is
    /// <see cref="EncDotNet.S100.DataModel.AxisOrderOutcome.Swapped"/> the reader
    /// has already read every position longitude first.
    /// </summary>
    public EncDotNet.S100.DataModel.AxisOrderAssessment? AxisOrder { get; init; }

    /// <summary>
    /// Geometry properties given by reference (<c>xlink:href</c>, S-100 Part
    /// 10b §10b-10.1.4) that name no geometry instance in the dataset. The
    /// reader resolves every other reference, so the features carry the
    /// referenced geometry; these leave their feature without one and are
    /// reported by the <c>S201-GML-GEOM-REF</c> validation rule.
    /// </summary>
    public IReadOnlyList<EncDotNet.S100.Features.GmlUnresolvedGeometryReference> UnresolvedGeometryReferences { get; init; } = [];

    /// <summary>
    /// What the reader found about the dataset's GML encoding (S-100 Part
    /// 10b), which the S-158:100 Part 10b rules report from;
    /// <see langword="null"/> for a dataset built in memory.
    /// </summary>
    public EncDotNet.S100.Features.GmlEncodingInspection? Encoding { get; init; }

    /// <summary>Feature instances contained in the dataset.</summary>
    public required IReadOnlyList<S201Feature> Features { get; init; }

    /// <summary>Information type instances contained in the dataset.</summary>
    public required IReadOnlyList<S201InformationType> InformationTypes { get; init; }

    /// <summary>Opens an S-201 dataset from a file path.</summary>
    public static S201Dataset Open(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        using var stream = File.OpenRead(path);
        return S201DatasetReader.Read(stream);
    }

    /// <summary>Opens an S-201 dataset from a stream.</summary>
    public static S201Dataset Open(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return S201DatasetReader.Read(stream);
    }

    /// <summary>
    /// Reads only the lightweight <see cref="DatasetMetadata"/> for an S-201
    /// dataset at <paramref name="path"/> — its declared specification and
    /// geographic extent — for phased / deferred loading (issue #460).
    /// </summary>
    public static DatasetMetadata ReadMetadata(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return Open(path).ReadMetadata();
    }

    /// <summary>
    /// Reads only the lightweight <see cref="DatasetMetadata"/> for an S-201
    /// dataset from <paramref name="stream"/> (issue #460).
    /// </summary>
    public static DatasetMetadata ReadMetadata(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return Open(stream).ReadMetadata();
    }

    /// <summary>
    /// Produces the lightweight <see cref="DatasetMetadata"/> for this parsed
    /// dataset: declared specification and raw geographic extent (issue #460).
    /// </summary>
    public DatasetMetadata ReadMetadata() =>
        GmlDatasetMetadata.Create("S-201", DeclaredEdition, Features);

    /// <summary>
    /// Returns the features whose <see cref="S201Feature.Id"/> matches one
    /// of the targets referenced by <paramref name="feature"/> via the given
    /// <paramref name="role"/>. Used for resolving association xlinks such as
    /// equipment ↔ host structure (S-201 Edition 2.0.0 Annex A —
    /// <c>Structure/Equipment</c> association role) without forcing callers
    /// to walk the raw <see cref="S201Feature.FeatureReferences"/> list.
    /// </summary>
    /// <param name="feature">The source feature whose references to follow.</param>
    /// <param name="role">The xlink role / association name (e.g. <c>"theParentFeature"</c>).</param>
    public IEnumerable<S201Feature> ResolveReferencedFeatures(S201Feature feature, string role)
    {
        ArgumentNullException.ThrowIfNull(feature);
        ArgumentException.ThrowIfNullOrEmpty(role);

        if (feature.FeatureReferences.Count == 0) yield break;

        foreach (var reference in feature.FeatureReferences)
        {
            if (!string.Equals(reference.Role, role, StringComparison.Ordinal))
                continue;

            foreach (var target in Features)
            {
                if (string.Equals(target.Id, reference.TargetId, StringComparison.Ordinal))
                    yield return target;
            }
        }
    }

    /// <summary>
    /// Returns the information types whose <see cref="S201InformationType.Id"/>
    /// matches one of the bindings on <paramref name="feature"/> via the
    /// given <paramref name="role"/>. Used to walk feature → information-type
    /// associations such as <c>AtoNStatus</c> (binding to
    /// <see cref="S201InformationType"/> instances of type
    /// <c>AtonStatusInformation</c>).
    /// </summary>
    public IEnumerable<S201InformationType> ResolveReferencedInformationTypes(S201Feature feature, string role)
    {
        ArgumentNullException.ThrowIfNull(feature);
        ArgumentException.ThrowIfNullOrEmpty(role);

        if (feature.InformationReferences.Count == 0) yield break;

        foreach (var reference in feature.InformationReferences)
        {
            if (!string.Equals(reference.Role, role, StringComparison.Ordinal))
                continue;

            foreach (var target in InformationTypes)
            {
                if (string.Equals(target.Id, reference.TargetId, StringComparison.Ordinal))
                    yield return target;
            }
        }
    }
}

/// <summary>
/// A geographic feature parsed from an S-201 GML dataset. Concrete feature
/// classes include AtoN structures (<c>Lighthouse</c>, <c>Landmark</c>,
/// <c>CardinalBuoy</c>, <c>LateralBeacon</c>, …), equipment
/// (<c>LightSectored</c>, <c>FogSignal</c>, <c>RadarReflector</c>),
/// AIS aids (<c>VirtualAISAidToNavigation</c>,
/// <c>PhysicalAISAidToNavigation</c>, <c>SyntheticAISAidToNavigation</c>),
/// aggregations (<c>AtonAggregation</c>, <c>AtonAssociation</c>), and
/// dataset metadata features such as <c>DataCoverage</c>. See the S-201
/// Edition 2.0.0 Feature Catalogue for the full set.
/// </summary>
public sealed class S201Feature : IS100Feature
{
    /// <summary>The GML identifier of the feature.</summary>
    public required string Id { get; init; }

    /// <summary>The feature type code (PascalCase, e.g. <c>"LateralBuoy"</c>).</summary>
    public required string FeatureType { get; init; }

    /// <summary>The geometry primitive type.</summary>
    public S100GeometryType GeometryType { get; init; }

    /// <summary>Point geometries (latitude, longitude pairs).</summary>
    public IReadOnlyList<GeoPosition> Points { get; init; } = [];

    /// <summary>Curve geometries as ordered coordinate sequences.</summary>
    public IReadOnlyList<IReadOnlyList<GeoPosition>> Curves { get; init; } = [];

    /// <summary>Surface exterior ring coordinates.</summary>
    public IReadOnlyList<GeoPosition> ExteriorRing { get; init; } = [];

    /// <summary>Surface interior ring coordinates (holes).</summary>
    public IReadOnlyList<IReadOnlyList<GeoPosition>> InteriorRings { get; init; } = [];

    /// <summary>
    /// The thematic attributes in encoded order, with multiplicity and nested
    /// complex attributes kept (S-100 Part 3 §3-5.3).
    /// </summary>
    public required S100AttributeSet Attributes { get; init; }

    /// <inheritdoc/>
    public IReadOnlyList<GmlSpatialAttribute> SpatialAttributes { get; init; } = [];

    /// <summary>
    /// Every association of the feature, in encoded order (S-100 Part 10b
    /// §10b-11.4.1). <see cref="InformationReferences"/> and
    /// <see cref="FeatureReferences"/> split them by target.
    /// </summary>
    public IReadOnlyList<GmlReference> References { get; init; } = [];

    /// <summary>
    /// The associations whose target is an information type (e.g.
    /// <c>AtoNStatus</c> bindings to <see cref="S201InformationType"/>
    /// instances such as <c>AtonStatusInformation</c>,
    /// <c>PositioningInformation</c>, <c>SpatialQuality</c>,
    /// <c>AtoNFixingMethod</c>). Preserved so XSLT portrayal rules can
    /// resolve cross-references.
    /// </summary>
    public required IReadOnlyList<GmlReference> InformationReferences { get; init; }

    /// <summary>
    /// The associations whose target is not an information type in the
    /// dataset: feature-to-feature references (e.g. <c>theParentFeature</c> /
    /// <c>theSubordinateFeature</c> on the <c>Structure/Equipment</c>
    /// association — S-201 Edition 2.0.0 Annex A).
    /// </summary>
    public required IReadOnlyList<GmlReference> FeatureReferences { get; init; }
}

/// <summary>
/// An information type instance parsed from an S-201 GML dataset
/// (e.g. <c>AtonStatusInformation</c>, <c>PositioningInformation</c>,
/// <c>SpatialQuality</c>, <c>AtoNFixingMethod</c>).
/// </summary>
public sealed class S201InformationType : IS100InformationType
{
    /// <summary>The GML identifier.</summary>
    public required string Id { get; init; }

    /// <summary>The information type code (e.g. <c>"AtonStatusInformation"</c>).</summary>
    public required string TypeCode { get; init; }

    /// <summary>
    /// The thematic attributes in encoded order, with multiplicity and nested
    /// complex attributes kept (S-100 Part 3 §3-5.3).
    /// </summary>
    public required S100AttributeSet Attributes { get; init; }

    /// <summary>
    /// The associations of the information type, in encoded order (S-100
    /// Part 10b §10b-11.4.1).
    /// </summary>
    public IReadOnlyList<GmlReference> References { get; init; } = [];
}
