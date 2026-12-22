using EncDotNet.S100.Core;
using EncDotNet.S100.Core.Gml;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;

namespace EncDotNet.S100.Datasets.S123;

/// <summary>
/// Root data model for an S-123 Marine Radio Services dataset, parsed from
/// S-100 Part 10b GML encoding by <see cref="S123DatasetReader"/>.
/// </summary>
/// <remarks>
/// The S-123 Edition 2.0.0 application schema namespace is
/// <c>http://www.iho.int/S123/2.0</c> over the S-100 GML 5.0 profile
/// (<c>http://www.iho.int/s100gml/5.0</c>). Features and information types
/// share one <c>&lt;S123:members&gt;</c> container (S-123 Edition 2.0.0
/// §10.2). See the S-123 Feature Catalogue Edition 2.0.0 for the full model.
/// </remarks>
public sealed class S123Dataset
{
    /// <summary>
    /// The product identifier the dataset declares in
    /// <c>DatasetIdentificationInformation/productIdentifier</c> (e.g.
    /// <c>"S-123"</c>), or <c>"S-123"</c> when it declares none.
    /// </summary>
    public string? ProductIdentifier { get; init; }

    /// <summary>
    /// The declared product-specification edition (e.g. <c>"2.0"</c>) read
    /// from <c>DatasetIdentificationInformation/productEdition</c>, or
    /// <c>null</c> when the dataset declares none. S-100 Part 10b.
    /// </summary>
    public string? DeclaredEdition { get; init; }

    /// <summary>The dataset title from <c>DatasetIdentificationInformation/datasetTitle</c>, or <c>null</c>.</summary>
    public string? DatasetTitle { get; init; }

    /// <summary>The dataset identifier (<c>gml:id</c> of the dataset root).</summary>
    public string? DatasetIdentifier { get; init; }

    /// <summary>
    /// The outcome of the dataset-level axis-order check, or <c>null</c> when
    /// the dataset has no positions. When it is
    /// <see cref="AxisOrderOutcome.Swapped"/> the reader has already read every
    /// position longitude first (S-100 Part 10b §6.2).
    /// </summary>
    public AxisOrderAssessment? AxisOrder { get; init; }

    /// <summary>
    /// Geometry properties given by reference (<c>xlink:href</c>, S-100 Part
    /// 10b §10b-10.1.4) that name no geometry in the dataset; reported by the
    /// <c>S123-GML-GEOM-REF</c> validation rule.
    /// </summary>
    public IReadOnlyList<GmlUnresolvedGeometryReference> UnresolvedGeometryReferences { get; init; } = [];

    /// <summary>
    /// What the reader found about the dataset's GML encoding (S-100 Part
    /// 10b), which the S-158:100 Part 10b rules report from;
    /// <see langword="null"/> for a dataset built in memory.
    /// </summary>
    public GmlEncodingInspection? Encoding { get; init; }

    /// <summary>Feature instances contained in the dataset, in encoded order.</summary>
    public required IReadOnlyList<S123Feature> Features { get; init; }

    /// <summary>Information type instances contained in the dataset, in encoded order.</summary>
    public required IReadOnlyList<S123InformationType> InformationTypes { get; init; }

    /// <summary>Opens an S-123 dataset from a file path.</summary>
    /// <param name="path">The path of the GML file.</param>
    public static S123Dataset Open(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        using var stream = File.OpenRead(path);
        return S123DatasetReader.Read(stream);
    }

    /// <summary>Opens an S-123 dataset from a stream.</summary>
    /// <param name="stream">A stream holding the GML document.</param>
    public static S123Dataset Open(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return S123DatasetReader.Read(stream);
    }

    /// <summary>
    /// Reads only the lightweight <see cref="DatasetMetadata"/> for the S-123
    /// dataset at <paramref name="path"/>: its declared specification and
    /// geographic extent.
    /// </summary>
    /// <param name="path">The path of the GML file.</param>
    public static DatasetMetadata ReadMetadata(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return Open(path).ReadMetadata();
    }

    /// <summary>
    /// Reads only the lightweight <see cref="DatasetMetadata"/> for an S-123
    /// dataset from <paramref name="stream"/>.
    /// </summary>
    /// <param name="stream">A stream holding the GML document.</param>
    public static DatasetMetadata ReadMetadata(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return Open(stream).ReadMetadata();
    }

    /// <summary>
    /// The lightweight <see cref="DatasetMetadata"/> of this parsed dataset:
    /// declared specification and raw geographic extent.
    /// </summary>
    public DatasetMetadata ReadMetadata() =>
        GmlDatasetMetadata.Create("S-123", DeclaredEdition, Features);
}

/// <summary>
/// A feature parsed from an S-123 GML dataset, such as a <c>RadioStation</c>,
/// <c>NAVAREA</c> or <c>NAVTEXServiceArea</c> (S-123 Feature Catalogue
/// Edition 2.0.0; <see cref="S123FeatureTypes"/>).
/// </summary>
public sealed class S123Feature : IS100Feature
{
    /// <summary>The GML identifier of the feature.</summary>
    public required string Id { get; init; }

    /// <summary>The feature type code (e.g. <c>"RadioStation"</c>).</summary>
    public required string FeatureType { get; init; }

    /// <summary>The geometry primitive type; <see cref="S100GeometryType.None"/> for an aggregate.</summary>
    public S100GeometryType GeometryType { get; init; }

    /// <summary>Point geometries.</summary>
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
    /// Information and feature association references (<c>xlink:href</c>),
    /// each with its role name, such as <c>theTransmissionDetails</c> or
    /// <c>serviceProvider</c>.
    /// </summary>
    public required IReadOnlyList<GmlReference> References { get; init; }
}

/// <summary>
/// An information type instance parsed from an S-123 GML dataset, such as
/// <c>TransmissionDetails</c>, <c>ContactDetails</c> or <c>ServiceHours</c>
/// (S-123 Feature Catalogue Edition 2.0.0; <see cref="S123InformationTypes"/>).
/// </summary>
public sealed class S123InformationType : IS100InformationType
{
    /// <summary>The GML identifier.</summary>
    public required string Id { get; init; }

    /// <summary>The information type code (e.g. <c>"ContactDetails"</c>).</summary>
    public required string TypeCode { get; init; }

    /// <summary>
    /// The thematic attributes in encoded order, with multiplicity and nested
    /// complex attributes kept (S-100 Part 3 §3-5.3).
    /// </summary>
    public required S100AttributeSet Attributes { get; init; }

    /// <summary>
    /// Information association references (<c>xlink:href</c>), such as a
    /// <c>RadioControlCentre</c>'s <c>theContactDetails</c>.
    /// </summary>
    public IReadOnlyList<GmlReference> References { get; init; } = [];
}
