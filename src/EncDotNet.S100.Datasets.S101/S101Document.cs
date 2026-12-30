using System.Collections.ObjectModel;

namespace EncDotNet.S100.Datasets.S101;

/// <summary>
/// Record update instruction (<c>RUIN</c>) — and the per-element variants
/// <c>SAUI</c> / <c>FAUI</c> / <c>IUIN</c> / <c>ATIN</c> — that drive sequential
/// update application.
/// </summary>
/// <remarks>
/// <para>
/// Numeric values match the ISO 8211 encoding used by S-101 (S-100 Part 10a):
/// <c>1 = Insert</c>, <c>2 = Delete</c>, <c>3 = Modify</c>. <see cref="None"/>
/// (<c>0</c>) is a non-spec sentinel meaning "no instruction recorded" — used
/// for records built in memory (for example the S-57 → S-101 translator) and as
/// the safe default before a value is read.
/// </para>
/// <para>
/// Mirrors <c>EncDotNet.S57.S57UpdateInstruction</c> so the two product
/// pipelines share a vocabulary; see the design note in the session plan.
/// </para>
/// </remarks>
public enum S101UpdateInstruction : byte
{
    /// <summary>No update instruction recorded (in-memory / base data default).</summary>
    None = 0,

    /// <summary>Insert a new record/attribute/association (<c>RUIN = 1</c>).</summary>
    Insert = 1,

    /// <summary>Delete the referenced record/attribute/association (<c>RUIN = 2</c>).</summary>
    Delete = 2,

    /// <summary>Modify the referenced record/attribute/association (<c>RUIN = 3</c>).</summary>
    Modify = 3,
}

/// <summary>
/// Parsed S-101 dataset document built directly from ISO 8211 records.
/// </summary>
/// <remarks>
/// This type is the in-memory representation consumed by
/// <see cref="S101PortrayalDataView"/> and <see cref="S101VectorSource"/>. It is
/// public so that adapters for other product specifications (for example,
/// S-57) can construct an equivalent graph in memory and reuse the S-101
/// portrayal pipeline.
/// </remarks>
public sealed class S101Document
{
    /// <summary>Dataset identification (DSID record).</summary>
    public required S101DatasetIdentification Identification { get; init; }

    /// <summary>Dataset structure information (DSSI record), including coordinate scale factors.</summary>
    public required S101DatasetStructureInfo StructureInfo { get; init; }

    /// <summary>Maps numeric feature type codes to their feature catalogue acronyms (e.g. <c>DepthArea</c>).</summary>
    public required IReadOnlyDictionary<ushort, string> FeatureTypeCatalogue { get; init; }

    /// <summary>Maps numeric attribute codes to their feature catalogue acronyms.</summary>
    public required IReadOnlyDictionary<ushort, string> AttributeTypeCatalogue { get; init; }

    /// <summary>Point spatial records keyed by record id (RCNM = 110).</summary>
    public required IReadOnlyDictionary<uint, S101PointRecord> Points { get; init; }

    /// <summary>
    /// Multi-point spatial records keyed by record id (RCNM = 115). Used by features
    /// such as <c>Sounding</c> whose portrayal expects a single feature with many
    /// 3D points.
    /// </summary>
    public IReadOnlyDictionary<uint, S101MultiPointRecord> MultiPoints { get; init; }
        = ReadOnlyDictionary<uint, S101MultiPointRecord>.Empty;

    /// <summary>
    /// The dataset's coordinate reference systems (CSID record, S-101 §5 and
    /// Annex B-5.1.9 to B-5.1.12), in CRIX order: the WGS 84 horizontal CRS
    /// and the vertical CRSs that sounding Z coordinates refer to through
    /// their <c>VCID</c>. Empty when the dataset has no CSID record, as in an
    /// update dataset.
    /// </summary>
    public IReadOnlyList<S101CoordinateReferenceSystem> CoordinateReferenceSystems { get; init; } = [];

    /// <summary>
    /// The vertical datum of the dataset's first vertical CRS, the datum of
    /// sounding depths (S-101 §5.3), or <see langword="null"/> when the
    /// dataset has no vertical CRS with a datum.
    /// </summary>
    /// <remarks>
    /// The vertical CRS applies only to depths held in Z coordinates. Depths,
    /// heights and clearances held in attributes take their datum from the
    /// <c>SoundingDatum</c> and <c>VerticalDatumOfData</c> meta features
    /// (S-101 §5.1, note).
    /// </remarks>
    public S101VerticalDatum? SoundingVerticalDatum
        => CoordinateReferenceSystems.FirstOrDefault(c => c.IsVertical && c.VerticalDatum is not null)?.VerticalDatum;

    /// <summary>Curve segment records keyed by record id (RCNM = 120).</summary>
    public required IReadOnlyDictionary<uint, S101CurveSegmentRecord> CurveSegments { get; init; }

    /// <summary>Composite curve records keyed by record id (RCNM = 125).</summary>
    public required IReadOnlyDictionary<uint, S101CompositeCurveRecord> CompositeCurves { get; init; }

    /// <summary>Surface records keyed by record id (RCNM = 130).</summary>
    public required IReadOnlyDictionary<uint, S101SurfaceRecord> Surfaces { get; init; }

    /// <summary>Feature records in dataset order.</summary>
    public required IReadOnlyList<S101FeatureRecord> Features { get; init; }

    /// <summary>Information type records keyed by record id.</summary>
    public required IReadOnlyDictionary<uint, S101InformationRecord> InformationTypes { get; init; }

    /// <summary>Maps numeric information type codes to their feature catalogue acronyms.</summary>
    public required IReadOnlyDictionary<ushort, string> InformationTypeCatalogue { get; init; }

    /// <summary>Maps numeric information association codes to their feature catalogue acronyms.</summary>
    public required IReadOnlyDictionary<ushort, string> InformationAssociationCatalogue { get; init; }

    /// <summary>Maps numeric feature association codes to their feature catalogue acronyms.</summary>
    public required IReadOnlyDictionary<ushort, string> FeatureAssociationCatalogue { get; init; }

    /// <summary>Maps numeric role codes to their feature catalogue acronyms.</summary>
    public required IReadOnlyDictionary<ushort, string> RoleCatalogue { get; init; }

    /// <summary>
    /// Applies a single sequential update document onto this document and returns
    /// a new, merged <see cref="S101Document"/> (this instance is not mutated).
    /// </summary>
    /// <param name="update">
    /// An update dataset (application profile <c>2</c>) parsed into the same
    /// <see cref="S101Document"/> shape. Record-level <c>RUIN</c> and the inlined
    /// per-element instructions (<c>SAUI</c> / <c>FAUI</c> / <c>IUIN</c> /
    /// <c>ATIN</c>) drive insert / delete / modify per S-100 Part 10a.
    /// </param>
    /// <returns>A new document reflecting the applied changes.</returns>
    /// <remarks>
    /// Mirrors <c>EncDotNet.S57.S57Document.ApplyChanges</c>: there is no separate
    /// update document type, and merging is a pure document-to-document operation.
    /// This single-step merge does not validate edition or update preconditions; use
    /// <see cref="S101UpdateApplicator.Apply(S101Document, IReadOnlyList{S101Document}, out S101UpdateReport)"/>
    /// for sequenced, best-effort application with a report.
    /// </remarks>
    public S101Document ApplyChanges(S101Document update)
    {
        ArgumentNullException.ThrowIfNull(update);
        return S101UpdateApplicator.ApplySingle(this, update, messages: null);
    }
}

/// <summary>DSID — Dataset Identification record.</summary>
public sealed record S101DatasetIdentification
{
    /// <summary>Record name (RCNM) value identifying this as a DSID record.</summary>
    public byte RecordName { get; init; }

    /// <summary>Record identification number (RCID) within the dataset.</summary>
    public uint RecordId { get; init; }

    /// <summary>Encoding specification identifier (e.g. <c>S-100 Part 10b</c>).</summary>
    public string EncodingSpecification { get; init; } = "";

    /// <summary>Edition of the encoding specification.</summary>
    public string EncodingSpecificationEdition { get; init; } = "";

    /// <summary>Product specification identifier (e.g. <c>INT.IHO.S-101.1.0</c>).</summary>
    public string ProductSpecification { get; init; } = "";

    /// <summary>Edition of the product specification.</summary>
    public string ProductSpecificationEdition { get; init; } = "";

    /// <summary>Application profile identifier.</summary>
    public string ApplicationProfile { get; init; } = "";

    /// <summary>Dataset name (file basename without extension).</summary>
    public string DatasetName { get; init; } = "";

    /// <summary>Human-readable dataset title.</summary>
    public string DatasetTitle { get; init; } = "";

    /// <summary>Dataset reference date in ISO 8601 form.</summary>
    public string DatasetReferenceDate { get; init; } = "";

    /// <summary>Dataset language code (e.g. <c>eng</c>).</summary>
    public string DatasetLanguage { get; init; } = "";

    /// <summary>Dataset abstract (DSID/DSAB), when present.</summary>
    public string DatasetAbstract { get; init; } = "";

    /// <summary>
    /// Producer-supplied dataset edition string (DSID/DSED), when present.
    /// </summary>
    /// <remarks>
    /// Populated inconsistently across producers (some emit e.g. <c>1.0</c>,
    /// others leave it empty), so it is captured for reference but is not the
    /// authoritative edition source for update sequencing — prefer the exchange
    /// catalogue's <c>editionNumber</c>. S-100 Part 10a.
    /// </remarks>
    public string DatasetEdition { get; init; } = "";

    /// <summary>
    /// The edition number in <see cref="DatasetEdition"/>: its leading whole
    /// number (<c>4</c> for a base cell's <c>4</c> and an update's <c>4.1</c>),
    /// or <see langword="null"/> when it's empty or doesn't start with one.
    /// </summary>
    public int? EditionNumber
    {
        get
        {
            var edition = DatasetEdition.AsSpan().Trim();
            var dot = edition.IndexOf('.');
            var whole = dot < 0 ? edition : edition[..dot];
            return int.TryParse(whole, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var number)
                ? number
                : null;
        }
    }

    /// <summary>
    /// Update number of this dataset within its edition: <c>0</c> for a base
    /// cell, <c>1..n</c> for sequential updates.
    /// </summary>
    /// <remarks>
    /// Derived from the dataset file extension carried in DSID/DSNM
    /// (<c>….000</c> = base, <c>….001</c> = update 1, …). This is the reliable
    /// per-dataset update number and matches the exchange catalogue's
    /// <c>updateNumber</c>. S-100 Part 10a / S-101.
    /// </remarks>
    public int UpdateNumber { get; init; }

    /// <summary>
    /// <see langword="true"/> when this dataset is a sequential update
    /// (application profile <c>2</c>) rather than a base/new dataset
    /// (application profile <c>1</c>), per DSID/PROF.
    /// </summary>
    /// <remarks>S-100 Part 10a — application profile distinguishes base vs update datasets.</remarks>
    public bool IsUpdate => ApplicationProfile == "2";
}

/// <summary>DSSI — Dataset Structure Information record.</summary>
public sealed class S101DatasetStructureInfo
{
    /// <summary>Coordinate multiplication factor for X (longitude). Use 10<sup>7</sup> when zero.</summary>
    public uint CoordinateMultiplicationFactorX { get; init; }

    /// <summary>Coordinate multiplication factor for Y (latitude). Use 10<sup>7</sup> when zero.</summary>
    public uint CoordinateMultiplicationFactorY { get; init; }

    /// <summary>Coordinate multiplication factor for Z (depth/height). Use 10<sup>7</sup> when zero.</summary>
    public uint CoordinateMultiplicationFactorZ { get; init; }
}

/// <summary>
/// One CRS component of the CSID record: a CRSH field with, for a vertical
/// CRS, its CSAX and VDAT fields (S-101 Annex B-5.1.10 to B-5.1.12).
/// </summary>
public sealed record S101CoordinateReferenceSystem
{
    /// <summary>CRS type (CRST) of a 2D geographic CRS.</summary>
    public const int GeographicType = 1;

    /// <summary>CRS type (CRST) of a vertical CRS.</summary>
    public const int VerticalType = 5;

    /// <summary>CRS index (CRIX): 1 for the horizontal CRS, greater than 1 for vertical CRSs.</summary>
    public int Index { get; init; }

    /// <summary>CRS type (CRST): 1 = 2D geographic, 5 = vertical.</summary>
    public int Type { get; init; }

    /// <summary>Coordinate system type (CSTY): 1 = ellipsoidal, 3 = vertical.</summary>
    public int CoordinateSystemType { get; init; }

    /// <summary>CRS name (CRNM), such as <c>WGS84</c> or <c>Depth - mean sea level</c>.</summary>
    public string Name { get; init; } = "";

    /// <summary>CRS identifier (CRSI), such as <c>4326</c>; empty for a vertical CRS.</summary>
    public string Identifier { get; init; } = "";

    /// <summary>CRS source (CRSS): 2 = EPSG, 255 = not applicable.</summary>
    public int Source { get; init; }

    /// <summary>CRS source information (SCRI); normally omitted.</summary>
    public string SourceInformation { get; init; } = "";

    /// <summary>The coordinate system axes (CSAX) of a vertical CRS.</summary>
    public IReadOnlyList<S101CoordinateAxis> Axes { get; init; } = [];

    /// <summary>The vertical datum (VDAT) of a vertical CRS.</summary>
    public S101VerticalDatum? VerticalDatum { get; init; }

    /// <summary>Whether this is a vertical CRS (CRST 5).</summary>
    public bool IsVertical => Type == VerticalType;
}

/// <summary>A CSAX coordinate system axis (S-101 Annex B-5.1.11).</summary>
/// <param name="AxisType">Axis type (AXTY): 12 = gravity-related depth.</param>
/// <param name="UnitOfMeasure">Axis unit of measure (AXUM): 4 = metre.</param>
public sealed record S101CoordinateAxis(int AxisType, int UnitOfMeasure);

/// <summary>A VDAT vertical datum field (S-101 Annex B-5.1.12).</summary>
public sealed record S101VerticalDatum
{
    /// <summary>Datum source (DTSR) for a datum from the feature catalogue.</summary>
    public const int FeatureCatalogueSource = 2;

    /// <summary>Datum name (DTNM), such as <c>mean sea level</c>.</summary>
    public string Name { get; init; } = "";

    /// <summary>
    /// Datum identifier (DTID). With <see cref="Source"/> 2 it's the code of
    /// the datum in the feature catalogue's <c>verticalDatum</c> enumeration,
    /// such as <c>3</c> for mean sea level.
    /// </summary>
    public string Identifier { get; init; } = "";

    /// <summary>Datum source (DTSR): 2 = feature catalogue.</summary>
    public int Source { get; init; }

    /// <summary>Datum source information (SCRI); normally omitted.</summary>
    public string SourceInformation { get; init; } = "";

    /// <summary>
    /// The feature catalogue <c>verticalDatum</c> code this datum names, or
    /// <see langword="null"/> when its source isn't the feature catalogue or
    /// its identifier isn't a code.
    /// </summary>
    public int? FeatureCatalogueCode
        => Source == FeatureCatalogueSource
            && int.TryParse(Identifier, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var code)
            && code > 0
                ? code
                : null;
}

/// <summary>PRID + C2IT — Point record with a single 2D coordinate.</summary>
public sealed class S101PointRecord
{
    /// <summary>Record identification number.</summary>
    public uint RecordId { get; init; }

    /// <summary>Y coordinate (latitude × CMFY).</summary>
    public int Y { get; init; }

    /// <summary>X coordinate (longitude × CMFX).</summary>
    public int X { get; init; }

    /// <summary>
    /// Z coordinate (depth or height × CMFZ) when the point is encoded as a
    /// 3-D tuple (<c>C3IT</c>), or <see langword="null"/> for a 2-D tuple
    /// (<c>C2IT</c>) (S-100 Part 10a §10a-5.5; S-101 Annex B §6.1.14).
    /// </summary>
    public int? Z { get; init; }

    /// <summary>Record version (RVER); increments as the record is updated. S-100 Part 10a.</summary>
    public int RecordVersion { get; init; }

    /// <summary>Record update instruction (RUIN). <see cref="S101UpdateInstruction.Insert"/> for base cells. S-100 Part 10a.</summary>
    public S101UpdateInstruction UpdateInstruction { get; init; }

    /// <summary>
    /// The record's information associations (INAS), such as a
    /// SpatialQuality for the geometry (S-101 Annex B; DCEG §2.4.7, §24.5).
    /// </summary>
    public IReadOnlyList<S101InformationAssociation> InformationAssociations { get; init; } = [];
}

/// <summary>
/// MPID + C3IL — Multi-point spatial record carrying many 3D coordinate triples.
/// Used by S-101 features whose portrayal pipeline expects a <c>MultiPoint</c>
/// primitive type, most notably <c>Sounding</c>.
/// </summary>
public sealed class S101MultiPointRecord
{
    /// <summary>Record identification number.</summary>
    public uint RecordId { get; init; }

    /// <summary>3D coordinates: Y (× CMFY), X (× CMFX), Z (× CMFZ) — typically depth.</summary>
    public IReadOnlyList<(int Y, int X, int Z)> Points { get; init; }
        = [];

    /// <summary>Record version (RVER); increments as the record is updated. S-100 Part 10a.</summary>
    public int RecordVersion { get; init; }

    /// <summary>Record update instruction (RUIN). S-100 Part 10a.</summary>
    public S101UpdateInstruction UpdateInstruction { get; init; }

    /// <summary>
    /// The record's information associations (INAS), such as a
    /// SpatialQuality for the geometry (S-101 Annex B; DCEG §2.4.7, §24.5).
    /// </summary>
    public IReadOnlyList<S101InformationAssociation> InformationAssociations { get; init; } = [];
}

/// <summary>CRID + PTAS + C2IL — Curve segment with start/end point refs and intermediate coordinates.</summary>
public sealed class S101CurveSegmentRecord
{
    /// <summary>Record identification number.</summary>
    public uint RecordId { get; init; }

    /// <summary>Begin and end point associations (PTAS field). Topology = 1 marks begin, 2 marks end.</summary>
    public IReadOnlyList<S101PointAssociation> PointAssociations { get; init; } = [];

    /// <summary>Intermediate coordinates between begin and end points, in (Y, X) order.</summary>
    public IReadOnlyList<(int Y, int X)> IntermediateCoordinates { get; init; } = [];

    /// <summary>
    /// The segment's interpolation (<c>SEGH</c> <c>INTP</c>, S-100 Part 10a
    /// §10a-5.7.2): <see cref="LoxodromicInterpolation"/> (4) for S-101, which
    /// allows no other (S-101 PS §4.8.1). <c>0</c> when the record has no
    /// <c>SEGH</c> field.
    /// </summary>
    public byte Interpolation { get; init; } = LoxodromicInterpolation;

    /// <summary>The <c>SEGH</c> <c>INTP</c> value for loxodromic interpolation (S-100 Part 10a §10a-5.7.2).</summary>
    public const byte LoxodromicInterpolation = 4;

    /// <summary>Record version (RVER); increments as the record is updated. S-100 Part 10a.</summary>
    public int RecordVersion { get; init; }

    /// <summary>Record update instruction (RUIN). S-100 Part 10a.</summary>
    public S101UpdateInstruction UpdateInstruction { get; init; }

    /// <summary>
    /// The record's information associations (INAS), such as a
    /// SpatialQuality for the geometry (S-101 Annex B; DCEG §2.4.7, §24.5).
    /// </summary>
    public IReadOnlyList<S101InformationAssociation> InformationAssociations { get; init; } = [];
}

/// <summary>Point-topology association from the PTAS field.</summary>
/// <param name="RecordName">RCNM of the referenced record (typically 110 = Point).</param>
/// <param name="RecordId">RCID of the referenced record.</param>
/// <param name="Topology">Topology indicator: 1 = begin, 2 = end.</param>
public readonly record struct S101PointAssociation(byte RecordName, uint RecordId, byte Topology);

/// <summary>CCID + CUCO — Composite curve referencing curve segments.</summary>
public sealed class S101CompositeCurveRecord
{
    /// <summary>Record identification number.</summary>
    public uint RecordId { get; init; }

    /// <summary>Curve component associations in traversal order.</summary>
    public IReadOnlyList<S101CurveUsage> CurveComponents { get; init; } = [];

    /// <summary>Record version (RVER); increments as the record is updated. S-100 Part 10a.</summary>
    public int RecordVersion { get; init; }

    /// <summary>Record update instruction (RUIN). S-100 Part 10a.</summary>
    public S101UpdateInstruction UpdateInstruction { get; init; }

    /// <summary>
    /// The record's information associations (INAS), such as a
    /// SpatialQuality for the geometry (S-101 Annex B; DCEG §2.4.7, §24.5).
    /// </summary>
    public IReadOnlyList<S101InformationAssociation> InformationAssociations { get; init; } = [];
}

/// <summary>Curve usage from the CUCO field.</summary>
/// <param name="RecordName">RCNM of the referenced curve record.</param>
/// <param name="RecordId">RCID of the referenced curve record.</param>
/// <param name="Orientation">Orientation: 1 = forward, 2 = reverse.</param>
public readonly record struct S101CurveUsage(byte RecordName, uint RecordId, byte Orientation);

/// <summary>SRID + RIAS — Surface record with ring associations to curves.</summary>
public sealed class S101SurfaceRecord
{
    /// <summary>Record identification number.</summary>
    public uint RecordId { get; init; }

    /// <summary>Ring associations: exterior (USAG = 1) or interior (USAG = 2) rings of curves.</summary>
    public IReadOnlyList<S101RingAssociation> RingAssociations { get; init; } = [];

    /// <summary>Record version (RVER); increments as the record is updated. S-100 Part 10a.</summary>
    public int RecordVersion { get; init; }

    /// <summary>Record update instruction (RUIN). S-100 Part 10a.</summary>
    public S101UpdateInstruction UpdateInstruction { get; init; }

    /// <summary>
    /// The record's information associations (INAS), such as a
    /// SpatialQuality for the geometry (S-101 Annex B; DCEG §2.4.7, §24.5).
    /// </summary>
    public IReadOnlyList<S101InformationAssociation> InformationAssociations { get; init; } = [];
}

/// <summary>Ring association from the RIAS field.</summary>
/// <param name="RecordName">RCNM of the referenced curve or composite curve record.</param>
/// <param name="RecordId">RCID of the referenced record.</param>
/// <param name="Orientation">Orientation: 1 = forward, 2 = reverse.</param>
/// <param name="Usage">Usage: 1 = exterior, 2 = interior.</param>
public readonly record struct S101RingAssociation(byte RecordName, uint RecordId, byte Orientation, byte Usage);

/// <summary>FRID + FOID + ATTR + SPAS + FACS + INAS — Feature record.</summary>
public sealed class S101FeatureRecord
{
    /// <summary>Record identification number.</summary>
    public uint RecordId { get; init; }

    /// <summary>Numeric feature type code (resolved against <see cref="S101Document.FeatureTypeCatalogue"/>).</summary>
    public ushort FeatureTypeCode { get; init; }

    /// <summary>Producing agency code (FOID.AGEN).</summary>
    public ushort ProducingAgency { get; init; }

    /// <summary>Feature identification number within the producing agency (FOID.FIDN).</summary>
    public uint FeatureIdentificationNumber { get; init; }

    /// <summary>Feature identification subdivision (FOID.FIDS).</summary>
    public ushort FeatureIdentificationSubdivision { get; init; }

    /// <summary>Flat list of attributes; complex attributes are represented as a marker row followed by their sub-rows.</summary>
    public IReadOnlyList<S101Attribute> Attributes { get; init; } = [];

    /// <summary>Spatial associations linking the feature to point/curve/composite-curve/surface records.</summary>
    public IReadOnlyList<S101SpatialAssociation> SpatialAssociations { get; init; } = [];

    /// <summary>Associations to other feature records.</summary>
    public IReadOnlyList<S101FeatureAssociation> FeatureAssociations { get; init; } = [];

    /// <summary>Associations to information type records.</summary>
    public IReadOnlyList<S101InformationAssociation> InformationAssociations { get; init; } = [];

    /// <summary>
    /// The masked spatial types of the feature (the <c>MASK</c> field, S-100 Part 10a;
    /// S-101 PS §4.8.3 and Annex B): curves of the feature's geometry that are
    /// truncated by the dataset limit or whose portrayal is suppressed. Empty, and
    /// shared, for a feature without masks.
    /// </summary>
    public IReadOnlyList<S101MaskedSpatialType> Masks { get; init; } = [];

    /// <summary>Record version (RVER); increments as the record is updated. S-100 Part 10a.</summary>
    public int RecordVersion { get; init; }

    /// <summary>Record update instruction (RUIN). <see cref="S101UpdateInstruction.Insert"/> for base cells. S-100 Part 10a.</summary>
    public S101UpdateInstruction UpdateInstruction { get; init; }
}

/// <summary>IRID + ATTR — Information type record.</summary>
public sealed class S101InformationRecord
{
    /// <summary>Record identification number.</summary>
    public uint RecordId { get; init; }

    /// <summary>Numeric information type code.</summary>
    public ushort InformationTypeCode { get; init; }

    /// <summary>Flat list of attributes; complex attributes use the same marker convention as feature records.</summary>
    public IReadOnlyList<S101Attribute> Attributes { get; init; } = [];

    /// <summary>Record version (RVER); increments as the record is updated. S-100 Part 10a.</summary>
    public int RecordVersion { get; init; }

    /// <summary>Record update instruction (RUIN). S-100 Part 10a.</summary>
    public S101UpdateInstruction UpdateInstruction { get; init; }
}

/// <summary>Attribute value from the ATTR field.</summary>
/// <param name="NumericCode">Numeric attribute code resolved against <see cref="S101Document.AttributeTypeCatalogue"/>.</param>
/// <param name="Index">Position (from 1) among the attributes with the same code and parent, so a repeat is numbered 1, 2, 3; maps to ATIX (S-100 Part 10a §10a-5.1.1).</param>
/// <param name="Value">Attribute value as a string; numeric and enumerated values are stringified.</param>
/// <param name="ParentIndex">Position (from 1) in the attribute list of the complex attribute this one belongs to; 0 when top-level. Maps to PAIX. A parent comes before its children.</param>
/// <param name="UpdateInstruction">Per-attribute update instruction (ATIN) used during update application; <see cref="S101UpdateInstruction.None"/> in base cells.</param>
public readonly record struct S101Attribute(
    ushort NumericCode,
    ushort Index,
    string Value,
    ushort ParentIndex = 0,
    S101UpdateInstruction UpdateInstruction = S101UpdateInstruction.None);

/// <summary>Spatial association from the SPAS field.</summary>
/// <param name="RecordName">RCNM of the referenced spatial record (110 / 120 / 125 / 130).</param>
/// <param name="RecordId">RCID of the referenced spatial record.</param>
/// <param name="Orientation">Orientation: 1 = forward, 2 = reverse.</param>
/// <param name="UpdateInstruction">Per-pointer update instruction (SAUI) used during update application; <see cref="S101UpdateInstruction.None"/> in base cells.</param>
/// <param name="ScaleMinimum">
/// The scale minimum of the association (<c>SMIN</c>), or <see langword="null"/>
/// when it isn't encoded. S-101 doesn't use it (S-101 PS §4.8.2).
/// </param>
/// <param name="ScaleMaximum">
/// The scale maximum of the association (<c>SMAX</c>), or <see langword="null"/>
/// when it isn't encoded. S-101 doesn't use it (S-101 PS §4.8.2).
/// </param>
public readonly record struct S101SpatialAssociation(
    byte RecordName,
    uint RecordId,
    byte Orientation,
    S101UpdateInstruction UpdateInstruction = S101UpdateInstruction.None,
    uint? ScaleMinimum = null,
    uint? ScaleMaximum = null);

/// <summary>
/// A masked spatial type from the feature record's <c>MASK</c> field (S-100 Part 10a):
/// a curve or composite curve of the feature's geometry that is masked.
/// </summary>
/// <param name="RecordName">RCNM of the masked spatial record (<c>RRNM</c>): 120 curve or 125 composite curve.</param>
/// <param name="RecordId">RCID of the masked spatial record (<c>RRID</c>).</param>
/// <param name="Indicator">Why the record is masked (<c>MIND</c>).</param>
/// <param name="UpdateInstruction">Per-mask update instruction (<c>MUIN</c>) used during update application; <see cref="S101UpdateInstruction.None"/> in base cells.</param>
public readonly record struct S101MaskedSpatialType(
    byte RecordName,
    uint RecordId,
    S101MaskIndicator Indicator,
    S101UpdateInstruction UpdateInstruction = S101UpdateInstruction.None);

/// <summary>The mask indicator (<c>MIND</c>) of a masked spatial type (S-100 Part 10a).</summary>
public enum S101MaskIndicator : byte
{
    /// <summary>No or an unknown indicator.</summary>
    None = 0,

    /// <summary>The curve is truncated by the dataset limit (<c>MIND = 1</c>).</summary>
    TruncatedByDatasetLimit = 1,

    /// <summary>The curve's portrayal is suppressed (<c>MIND = 2</c>).</summary>
    SuppressPortrayal = 2,
}

/// <summary>Feature association from the FACS field: links a feature to another feature.</summary>
/// <param name="NumericCode">Numeric association code resolved against <see cref="S101Document.FeatureAssociationCatalogue"/>.</param>
/// <param name="RecordId">RCID of the associated feature record.</param>
/// <param name="RoleCode">Numeric role code resolved against <see cref="S101Document.RoleCatalogue"/>.</param>
/// <param name="UpdateInstruction">Per-pointer update instruction (FAUI) used during update application; <see cref="S101UpdateInstruction.None"/> in base cells.</param>
public readonly record struct S101FeatureAssociation(
    ushort NumericCode,
    uint RecordId,
    ushort RoleCode,
    S101UpdateInstruction UpdateInstruction = S101UpdateInstruction.None);

/// <summary>Information association from the INAS field: links a feature to an information type record.</summary>
/// <param name="NumericCode">Numeric association code resolved against <see cref="S101Document.InformationAssociationCatalogue"/>.</param>
/// <param name="RecordId">RCID of the associated information type record.</param>
/// <param name="RoleCode">Numeric role code resolved against <see cref="S101Document.RoleCatalogue"/>.</param>
/// <param name="UpdateInstruction">Per-pointer update instruction (IUIN) used during update application; <see cref="S101UpdateInstruction.None"/> in base cells.</param>
public readonly record struct S101InformationAssociation(
    ushort NumericCode,
    uint RecordId,
    ushort RoleCode,
    S101UpdateInstruction UpdateInstruction = S101UpdateInstruction.None);
