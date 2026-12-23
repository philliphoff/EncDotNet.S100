using EncDotNet.S100.Hdf5;

namespace EncDotNet.S100.Validation;

/// <summary>The text format of a string attribute in an S-100 HDF5 file (S-100 Part 10c Table 10c-1).</summary>
public enum Hdf5TextFormat
{
    /// <summary>Any text.</summary>
    Any,

    /// <summary>A complete date in ISO 8601 basic format, for example <c>20260131</c>.</summary>
    Date,

    /// <summary>A complete time in ISO 8601 basic format, for example <c>123000Z</c> or <c>123000+0100</c>.</summary>
    Time,

    /// <summary>A complete date-time in ISO 8601 basic format, for example <c>20260131T123000Z</c>.</summary>
    DateTime,

    /// <summary>An ISO 8601 duration, for example <c>PT6H</c>.</summary>
    Duration,

    /// <summary>An absolute <c>http</c> or <c>https</c> URL.</summary>
    HttpUrl,
}

/// <summary>
/// What a specification table says about one attribute (carrier metadata) of
/// an S-100 HDF5 group: its name, type, multiplicity and permitted values.
/// </summary>
/// <param name="Name">The attribute's camel-case name.</param>
/// <param name="Class">The datatype class the specification gives.</param>
public sealed record Hdf5AttributeRule(string Name, Hdf5TypeClass Class)
{
    /// <summary>The size in bytes the specification gives, or <see langword="null"/> when it doesn't give one.</summary>
    public int? Size { get; init; }

    /// <summary>Whether the specification asks for a signed or unsigned integer, or <see langword="null"/> when it doesn't say.</summary>
    public bool? IsSigned { get; init; }

    /// <summary>
    /// Whether an enumeration is accepted for an integer, for a code list one
    /// table types as an enumeration and another as an integer (S-102
    /// Ed 3.0.0 Tables 10-2 and 10-6, <c>verticalDatumReference</c>).
    /// </summary>
    public bool AcceptsEnumeration { get; init; }

    /// <summary>Whether the attribute is mandatory (multiplicity 1).</summary>
    public bool IsMandatory { get; init; }

    /// <summary>
    /// The data coding formats for which <see cref="IsMandatory"/> applies,
    /// or <see langword="null"/> for all of them.
    /// </summary>
    public IReadOnlyCollection<int>? MandatoryFormats { get; init; }

    /// <summary>
    /// A condition on the group that holds the attribute for
    /// <see cref="IsMandatory"/> to apply, or <see langword="null"/> when it
    /// always does.
    /// </summary>
    public Func<IHdf5Group, bool>? MandatoryWhen { get; init; }

    /// <summary>The permitted codes, or <see langword="null"/> when any is.</summary>
    public IReadOnlyCollection<long>? AllowedValues { get; init; }

    /// <summary>The smallest permitted number, or <see langword="null"/>.</summary>
    public double? Minimum { get; init; }

    /// <summary>The largest permitted number, or <see langword="null"/>.</summary>
    public double? Maximum { get; init; }

    /// <summary>A number outside <see cref="Minimum"/>–<see cref="Maximum"/> that means "unknown", such as −1.</summary>
    public double? UnknownValue { get; init; }

    /// <summary>The text format of a string attribute.</summary>
    public Hdf5TextFormat Format { get; init; }

    /// <summary>The only permitted text, or <see langword="null"/>.</summary>
    public string? RequiredText { get; init; }

    internal bool MandatoryFor(int? dataCodingFormat, IHdf5Group group) =>
        IsMandatory
        && (MandatoryFormats is null || (dataCodingFormat is { } format && MandatoryFormats.Contains(format)))
        && (MandatoryWhen is null || MandatoryWhen(group));
}

/// <summary>
/// An attribute of a coverage feature, stored as a member of the
/// <c>values</c> records and described in <c>Group_F</c> (S-100 Part 10c
/// §10c-9.5).
/// </summary>
/// <param name="Code">The attribute's code in the feature catalogue.</param>
/// <param name="Class">The datatype class of its values.</param>
/// <param name="IsMandatory">Whether the feature catalogue makes it mandatory.</param>
public sealed record Hdf5FeatureAttribute(string Code, Hdf5TypeClass Class, bool IsMandatory)
{
    /// <summary>The value written where there is none.</summary>
    public double? FillValue { get; init; }

    /// <summary>The smallest value the product specification allows, or <see langword="null"/>.</summary>
    public double? Lower { get; init; }

    /// <summary>The largest value the product specification allows, or <see langword="null"/>.</summary>
    public double? Upper { get; init; }

    /// <summary>Whether <see cref="Upper"/> itself is outside the range.</summary>
    public bool UpperIsExclusive { get; init; }
}

/// <summary>
/// What a product specification says about one coverage feature type: its
/// attributes, the data coding formats it may use, and the carrier metadata
/// it adds to or restricts from S-100 Part 10c.
/// </summary>
public sealed record Hdf5FeatureProfile
{
    /// <summary>The feature type's code, which names its container group.</summary>
    public required string Code { get; init; }

    /// <summary>The feature type's attributes.</summary>
    public required IReadOnlyList<Hdf5FeatureAttribute> Attributes { get; init; }

    /// <summary>The <c>dataCodingFormat</c> values the product allows.</summary>
    public required IReadOnlyCollection<int> DataCodingFormats { get; init; }

    /// <summary>
    /// The feature container attributes the product adds, or whose S-100
    /// Table 10c-10 rule it replaces.
    /// </summary>
    public IReadOnlyList<Hdf5AttributeRule> ContainerAttributes { get; init; } = [];

    /// <summary>
    /// The feature instance attributes the product adds, or whose S-100
    /// Table 10c-12 rule it replaces.
    /// </summary>
    public IReadOnlyList<Hdf5AttributeRule> InstanceAttributes { get; init; } = [];

    /// <summary>
    /// The values group attributes the product adds, or whose S-100
    /// Table 10c-19 rule it replaces.
    /// </summary>
    public IReadOnlyList<Hdf5AttributeRule> ValuesGroupAttributes { get; init; } = [];

    /// <summary>
    /// Pairs of container or values group attributes that hold a minimum and
    /// its maximum, such as <c>minimumDepth</c> and <c>maximumDepth</c>.
    /// </summary>
    public IReadOnlyList<(string Minimum, string Maximum)> OrderedAttributes { get; init; } = [];

    /// <summary>
    /// The columns the product allows in <c>featureAttributeTable</c> besides
    /// the identifier (S-100 Part 10c §10c-9.6.2); empty when the feature
    /// type has no such table.
    /// </summary>
    public IReadOnlyCollection<string> FeatureAttributeTableColumns { get; init; } = [];

    /// <summary>
    /// Whether <c>values</c> holds the single attribute as plain numbers
    /// instead of compound records (S-102 Ed 3.0.0 §10.2.11).
    /// </summary>
    public bool HasPlainValues { get; init; }

    /// <summary>
    /// Whether an instance may leave out its bounding box when it is the same
    /// as the dataset's (S-104 Ed 2.0.0 Table 12-3).
    /// </summary>
    public bool InstanceMayUseDatasetBounds { get; init; }

    internal Hdf5FeatureAttribute? Attribute(string code) =>
        Attributes.FirstOrDefault(a => string.Equals(a.Code, code, StringComparison.Ordinal));
}

/// <summary>
/// What a product specification says about an HDF5-encoded product, for
/// <see cref="S158Part100Hdf5Rules"/>: the S-100 Part 10c rules read the
/// generic tables from S-100 and everything a check leaves to "the Product
/// Specification" from here.
/// </summary>
/// <remarks>
/// The attribute lists hold only what the product adds to the S-100 tables or
/// changes in them; a rule with the same name as an S-100 one replaces it.
/// </remarks>
public sealed record Hdf5ProductProfile
{
    /// <summary>The product, for example <c>S-102</c>.</summary>
    public required string Product { get; init; }

    /// <summary>
    /// The product specification edition the profile describes. A dataset that
    /// declares an older one isn't checked against the profile's tables; see
    /// <see cref="S158Part100Hdf5View.IsOlderEdition"/>.
    /// </summary>
    public required Version Edition { get; init; }

    /// <summary>The coverage feature types of the product.</summary>
    public required IReadOnlyList<Hdf5FeatureProfile> Features { get; init; }

    /// <summary>
    /// The root group attributes the product adds, or whose S-100
    /// Table 10c-6 rule it replaces.
    /// </summary>
    public IReadOnlyList<Hdf5AttributeRule> RootAttributes { get; init; } = [];

    /// <summary>Whether the product allows an EPSG code (or −1, user defined) as its <c>horizontalCRS</c>.</summary>
    public required Func<int, bool> IsHorizontalCrsAllowed { get; init; }

    /// <summary>The CRSs <see cref="IsHorizontalCrsAllowed"/> accepts, as text for messages.</summary>
    public required string AllowedHorizontalCrs { get; init; }

    /// <summary>
    /// The IHO vertical datum codes (<c>S100_VerticalAndSoundingDatum</c>) the
    /// product allows when <c>verticalDatumReference</c> is 1.
    /// </summary>
    public required IReadOnlyCollection<long> VerticalDatums { get; init; }

    /// <summary>
    /// How far, in degrees, an instance may reach outside the root bounding
    /// box, for products that round the box: S-104 and S-111 Ed 2.0.0
    /// Table 12-1 need it only to two decimal places.
    /// </summary>
    public double RootBoundsTolerance { get; init; } = 1e-4;

    internal Hdf5FeatureProfile? Feature(string code) =>
        Features.FirstOrDefault(f => string.Equals(f.Code, code, StringComparison.Ordinal));
}
