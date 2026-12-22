using EncDotNet.S100.Core;
using EncDotNet.S100.Core.Gml;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;

namespace EncDotNet.S100.Datasets.S128;

/// <summary>
/// Root data model for an IHO S-128 (Catalogue of Nautical Products) dataset,
/// parsed from S-100 Part 10b GML encoding via <see cref="S128DatasetReader"/>.
/// </summary>
/// <remarks>
/// S-128 (edition 2.0.0) catalogues describe the nautical products produced
/// by an agency (charts, ENCs, S-1xx services) together with their coverage
/// extents, currency, and distribution metadata. See S-128 § 12 for the
/// Feature Catalogue and § 13 for the Portrayal Catalogue.
/// </remarks>
public sealed class S128Dataset
{
    /// <summary>The product specification identifier (e.g. <c>"S-128"</c>).</summary>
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
    /// reported by the <c>S128-GML-GEOM-REF</c> validation rule.
    /// </summary>
    public IReadOnlyList<EncDotNet.S100.Features.GmlUnresolvedGeometryReference> UnresolvedGeometryReferences { get; init; } = [];

    /// <summary>
    /// What the reader found about the dataset's GML encoding (S-100 Part
    /// 10b), which the S-158:100 Part 10b rules report from;
    /// <see langword="null"/> for a dataset built in memory.
    /// </summary>
    public EncDotNet.S100.Features.GmlEncodingInspection? Encoding { get; init; }

    /// <summary>Feature instances contained in the dataset.</summary>
    /// <remarks>
    /// In S-128 2.0.0 every member of the catalogue (including metadata
    /// records such as <c>DistributorInformation</c> that the FC declares as
    /// information types) is encoded as a child of <c>&lt;members&gt;</c> and
    /// is rendered through the XSLT portrayal pipeline. The reader therefore
    /// surfaces every <c>&lt;member&gt;</c>/<c>&lt;members&gt;</c> child here
    /// and reserves <see cref="InformationTypes"/> for explicit
    /// <c>&lt;imember&gt;</c>/<c>&lt;imembers&gt;</c> entries, which are
    /// permitted by the encoding for forward compatibility.
    /// </remarks>
    public required IReadOnlyList<S128Feature> Features { get; init; }

    /// <summary>
    /// Information type instances carried in <c>&lt;imember&gt;</c> /
    /// <c>&lt;imembers&gt;</c> wrappers. Empty for the official 2.0.0 sample.
    /// </summary>
    public required IReadOnlyList<S128InformationType> InformationTypes { get; init; }

    /// <summary>
    /// Catalogue product entries — the subset of <see cref="Features"/> whose
    /// FeatureType is one of the navigational product classes
    /// (<c>ElectronicProduct</c>, <c>PhysicalProduct</c>, <c>S100Service</c>).
    /// Built lazily on first access.
    /// </summary>
    public IReadOnlyList<S128ProductEntry> Entries
    {
        get
        {
            _entries ??= Features
                .Where(S128ProductEntry.IsProductFeature)
                .Select(f => new S128ProductEntry(f))
                .ToArray();
            return _entries;
        }
    }
    private S128ProductEntry[]? _entries;

    /// <summary>Opens an S-128 dataset from a file path.</summary>
    public static S128Dataset Open(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        using var stream = File.OpenRead(path);
        return S128DatasetReader.Read(stream);
    }

    /// <summary>Opens an S-128 dataset from a stream.</summary>
    public static S128Dataset Open(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return S128DatasetReader.Read(stream);
    }

    /// <summary>
    /// Reads only the lightweight <see cref="DatasetMetadata"/> for an S-128
    /// dataset at <paramref name="path"/> — its declared specification and
    /// geographic extent — for phased / deferred loading (issue #460).
    /// </summary>
    public static DatasetMetadata ReadMetadata(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return Open(path).ReadMetadata();
    }

    /// <summary>
    /// Reads only the lightweight <see cref="DatasetMetadata"/> for an S-128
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
        GmlDatasetMetadata.Create("S-128", DeclaredEdition, Features);
}

/// <summary>
/// A feature parsed from an S-128 GML dataset.
/// </summary>
/// <remarks>
/// See S-128 § 12 (Feature Catalogue) for the enumerated feature types.
/// The reader is namespace-driven and does not gate on a hard-coded
/// feature-type allow-list, so producer extensions are surfaced as well.
/// </remarks>
public sealed class S128Feature : IS100Feature
{
    /// <summary>The GML identifier of the feature.</summary>
    public required string Id { get; init; }

    /// <summary>
    /// The feature type code, taken from the GML element local name (e.g.
    /// <c>ElectronicProduct</c>, <c>PhysicalProduct</c>, <c>S100Service</c>,
    /// <c>DistributorInformation</c>).
    /// </summary>
    public required string FeatureType { get; init; }

    /// <summary>The geometry primitive type associated with the feature.</summary>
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
    /// Outgoing <c>xlink:href</c> references carried directly on the feature
    /// (e.g. <c>elementContainer</c>, <c>theReference</c>), in encoded order
    /// (S-100 Part 10b §10b-11.4.1).
    /// </summary>
    public required IReadOnlyList<GmlReference> References { get; init; }
}

/// <summary>
/// An information type instance parsed from an S-128 <c>&lt;imember&gt;</c>
/// or <c>&lt;imembers&gt;</c> wrapper.
/// </summary>
public sealed class S128InformationType : IS100InformationType
{
    /// <summary>The GML identifier.</summary>
    public required string Id { get; init; }

    /// <summary>The information type code (taken from the element local name).</summary>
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
