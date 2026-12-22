using System.Globalization;
using System.Text.RegularExpressions;
using EncDotNet.S100.Hdf5;

namespace EncDotNet.S100.Validation;

/// <summary>
/// An open HDF5 dataset as <see cref="S158Part100Hdf5Rules"/> see it: its
/// groups and attributes as the file stores them, with the profile of the
/// product they are checked against.
/// </summary>
/// <remarks>
/// The rules read the file itself, not a product's dataset model, because the
/// model keeps neither datatypes nor group names nor attributes it doesn't
/// know. The view reads structure and attributes once; it reads values one
/// values group at a time and doesn't keep them. The file must stay open while
/// the rules run.
/// </remarks>
public sealed partial class S158Part100Hdf5View
{
    private const string FeatureInformationGroup = "Group_F";

    /// <summary>Creates a view of an open file.</summary>
    /// <param name="file">The file. It must stay open while the rules run.</param>
    /// <param name="profile">What the product specification says about the product.</param>
    public S158Part100Hdf5View(IHdf5File file, Hdf5ProductProfile profile)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(profile);
        Profile = profile;
        Root = new GroupView("/", file.Root, null, S100Part10cTables.Merge(S100Part10cTables.Root, profile.RootAttributes));

        ProductSpecification = Root.Text("productSpecification");
        DeclaredEdition = ParseEdition(ProductSpecification);
        HorizontalCrs = (int?)(Root.Integer("horizontalCRS") ?? Root.Integer("horizontalDatumValue"));

        if (file.Root.GroupNames.Contains(FeatureInformationGroup, StringComparer.Ordinal))
        {
            FeatureInformation = new FeatureInformationView(file.Root.OpenGroup(FeatureInformationGroup));
        }

        Containers = [.. file.Root.GroupNames
            .Where(n => n != FeatureInformationGroup)
            .Order(StringComparer.Ordinal)
            .Select(n => new ContainerView(n, file.Root.OpenGroup(n), profile.Feature(n)))];
    }

    /// <summary>What the product specification says about the product.</summary>
    public Hdf5ProductProfile Profile { get; }

    /// <summary>The dataset's <c>productSpecification</c>, or <see langword="null"/> when it has none.</summary>
    public string? ProductSpecification { get; }

    /// <summary>
    /// The product specification edition the dataset declares, or
    /// <see langword="null"/> when <see cref="ProductSpecification"/> doesn't
    /// give one.
    /// </summary>
    public Version? DeclaredEdition { get; }

    /// <summary>
    /// Whether the dataset declares an edition of the product specification
    /// older than the one <see cref="Profile"/> describes. Such a dataset
    /// follows other tables (S-111 Ed 1.0 has <c>horizontalDatumValue</c>
    /// where Ed 2.0.0 has <c>horizontalCRS</c>), so only the rules that
    /// don't depend on them run.
    /// </summary>
    public bool IsOlderEdition => DeclaredEdition is { } declared && declared < Profile.Edition;

    /// <summary>
    /// The EPSG code of the dataset's horizontal CRS (−1 when user defined):
    /// <c>horizontalCRS</c>, or the older editions'
    /// <c>horizontalDatumValue</c>.
    /// </summary>
    public int? HorizontalCrs { get; }

    internal GroupView Root { get; }

    internal FeatureInformationView? FeatureInformation { get; }

    /// <summary>The groups under the root other than <c>Group_F</c>, which should all be feature containers.</summary>
    internal IReadOnlyList<ContainerView> Containers { get; }

    /// <summary>The containers of feature types the product defines.</summary>
    internal IEnumerable<ContainerView> KnownContainers => Containers.Where(c => c.Feature is not null);

    /// <summary>The instances of <see cref="KnownContainers"/>.</summary>
    internal IEnumerable<InstanceView> Instances => KnownContainers.SelectMany(c => c.Instances);

    /// <summary>The range and reprojection checks for positions in the dataset's horizontal CRS.</summary>
    internal GridGeoreferencing Georeferencing(ValidationContext context) =>
        // A user-defined geodetic CRS has latitudes and longitudes too.
        GridGeoreferencing.For(HorizontalCrs == -1 && Root.Integer("typeOfHorizontalCRS") == 1 ? null : HorizontalCrs, context);

    /// <summary>
    /// An instance's extent in the dataset's CRS: its own bounding box, or
    /// the root's where the product lets it be left out and the CRS is
    /// geographic. <see langword="null"/> when incomplete or not finite.
    /// </summary>
    internal Extent? ExtentOf(InstanceView instance, GridGeoreferencing georeferencing)
    {
        if (instance.HasAnyBound)
        {
            return ReadExtent(instance, null);
        }

        return instance.Container.Feature is { InstanceMayUseDatasetBounds: true } && georeferencing.Kind == HorizontalCrsKind.Geographic
            ? ReadExtent(Root, Profile.RootBoundsTolerance)
            : null;
    }

    /// <summary>The dataset's bounding box, in degrees.</summary>
    internal Extent? RootExtent => ReadExtent(Root, Profile.RootBoundsTolerance);

    private static Extent? ReadExtent(GroupView group, double? tolerance)
    {
        if (group.Number(S100Part10cTables.BoundingBox[0]) is { } west
            && group.Number(S100Part10cTables.BoundingBox[1]) is { } east
            && group.Number(S100Part10cTables.BoundingBox[2]) is { } south
            && group.Number(S100Part10cTables.BoundingBox[3]) is { } north
            && double.IsFinite(west) && double.IsFinite(east) && double.IsFinite(south) && double.IsFinite(north))
        {
            // The bounds are single precision: allow two units in the last place.
            var rounding = 2 * Math.ScaleB(new[] { west, east, south, north }.Max(Math.Abs), -23);
            return new Extent(west, east, south, north, Math.Max(tolerance ?? 0, Math.Max(rounding, 1e-6)));
        }

        return null;
    }

    private static Version? ParseEdition(string? productSpecification)
    {
        if (productSpecification is null || EditionPattern().Match(productSpecification) is not { Success: true } match)
        {
            return null;
        }

        return int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var major)
            && int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var minor)
            ? new Version(major, minor)
            : null;
    }

    [GeneratedRegex(@"S-?\d{3}\.(\d+)\.(\d+)(?:\.\d+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex EditionPattern();

    /// <summary>A rectangle in the dataset's CRS and how far a position may miss its edges.</summary>
    internal readonly record struct Extent(double West, double East, double South, double North, double Tolerance)
    {
        public double Width => East - West;

        public double Height => North - South;

        public bool Contains(double x, double y) =>
            x >= West - Tolerance && x <= East + Tolerance && y >= South - Tolerance && y <= North + Tolerance;
    }

    /// <summary>A group, with its attributes read on demand and the rules that apply to them.</summary>
    internal class GroupView(string path, IHdf5Group group, string? featureCode, IReadOnlyDictionary<string, Hdf5AttributeRule> attributeRules)
    {
        private readonly Lazy<IReadOnlyList<string>> _attributeNames = new(() => [.. group.AttributeNames.Order(StringComparer.Ordinal)]);

        /// <summary>The group's path in the file.</summary>
        public string Path { get; } = path;

        public IHdf5Group Group { get; } = group;

        /// <summary>The feature type the group belongs to.</summary>
        public string? FeatureCode { get; } = featureCode;

        /// <summary>The rules for the group's attributes, by name.</summary>
        public IReadOnlyDictionary<string, Hdf5AttributeRule> AttributeRules { get; } = attributeRules;

        public IReadOnlyList<string> AttributeNames => _attributeNames.Value;

        public bool Has(string attribute) => Group.AttributeExists(attribute);

        public Hdf5TypeInfo? TypeOf(string attribute) => Group.TryGetAttributeType(attribute);

        /// <summary>An integer or enumeration attribute, or <see langword="null"/> when absent or of another type.</summary>
        public long? Integer(string attribute) =>
            TypeOf(attribute) is { Class: Hdf5TypeClass.Integer or Hdf5TypeClass.Enumeration } ? Group.ReadInt64Attribute(attribute) : null;

        /// <summary>A numeric attribute, or <see langword="null"/> when absent or of another type.</summary>
        public double? Number(string attribute) => TypeOf(attribute) switch
        {
            { Class: Hdf5TypeClass.Float, Size: 4 or 8 } => Group.ReadDoubleAttribute(attribute),
            { Class: Hdf5TypeClass.Integer or Hdf5TypeClass.Enumeration } => Group.ReadInt64Attribute(attribute),
            _ => null,
        };

        /// <summary>A text attribute, or <see langword="null"/> when absent or of another type.</summary>
        public string? Text(string attribute) =>
            TypeOf(attribute) is { Class: Hdf5TypeClass.String } ? Group.ReadStringAttribute(attribute) : null;

        public bool HasDataset(string name) => Group.DatasetNames.Contains(name, StringComparer.Ordinal);
    }

    /// <summary><c>Group_F</c>, the feature information group (S-100 Part 10c §10c-9.5).</summary>
    internal sealed class FeatureInformationView(IHdf5Group group)
        : GroupView("/" + FeatureInformationGroup, group, null, new Dictionary<string, Hdf5AttributeRule>())
    {
        private readonly Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string>>?> _descriptions = new(StringComparer.Ordinal);

        /// <summary>The <c>featureCode</c> entries, or <see langword="null"/> when the dataset is missing or isn't text.</summary>
        public IReadOnlyList<string>? FeatureCodes { get; } = group.TryReadStringArray("featureCode");

        /// <summary>
        /// The rows of a feature description dataset, with the text of each
        /// component, or <see langword="null"/> when there is no such compound
        /// dataset.
        /// </summary>
        public IReadOnlyList<IReadOnlyDictionary<string, string>>? Description(string featureCode)
        {
            if (!_descriptions.TryGetValue(featureCode, out var rows))
            {
                rows = Group.TryReadCompoundRecords(featureCode)?
                    .Select(r => (IReadOnlyDictionary<string, string>)r.ToDictionary(
                        m => m.Key,
                        m => Convert.ToString(m.Value, CultureInfo.InvariantCulture) ?? string.Empty,
                        StringComparer.Ordinal))
                    .ToList();
                _descriptions[featureCode] = rows;
            }

            return rows;
        }
    }

    /// <summary>A feature container group (S-100 Part 10c §10c-9.6).</summary>
    internal sealed class ContainerView : GroupView
    {
        public ContainerView(string name, IHdf5Group group, Hdf5FeatureProfile? feature)
            : base("/" + name, group, name, S100Part10cTables.Merge(S100Part10cTables.Container, feature?.ContainerAttributes ?? []))
        {
            Name = name;
            Feature = feature;
            DataCodingFormat = (int?)Integer("dataCodingFormat");
            AxisNames = group.TryReadStringArray("axisNames");

            var instanceRules = S100Part10cTables.Merge(
                S100Part10cTables.Instance.Concat(S100Part10cTables.InstanceOverrides), feature?.InstanceAttributes ?? []);
            var valuesRules = S100Part10cTables.Merge(S100Part10cTables.ValuesGroup, feature?.ValuesGroupAttributes ?? []);
            var instances = new List<InstanceView>();
            var others = new List<string>();
            foreach (var child in group.GroupNames.Order(StringComparer.Ordinal))
            {
                if (child.StartsWith(name + ".", StringComparison.Ordinal)
                    && child.Length > name.Length + 1
                    && child.AsSpan(name.Length + 1).IndexOfAnyExceptInRange('0', '9') < 0)
                {
                    instances.Add(new InstanceView(this, child, group.OpenGroup(child), instanceRules, valuesRules));
                }
                else
                {
                    others.Add(child);
                }
            }

            Instances = instances;
            OtherGroups = others;
        }

        public string Name { get; }

        /// <summary>The product's profile of the feature type, or <see langword="null"/> when the product doesn't define it.</summary>
        public Hdf5FeatureProfile? Feature { get; }

        public int? DataCodingFormat { get; }

        public IReadOnlyList<string>? AxisNames { get; }

        public IReadOnlyList<InstanceView> Instances { get; }

        /// <summary>Child groups that aren't named as instances.</summary>
        public IReadOnlyList<string> OtherGroups { get; }
    }

    /// <summary>A feature instance group (S-100 Part 10c §10c-9.7).</summary>
    internal sealed class InstanceView : GroupView
    {
        private static readonly string[] ReservedGroups = ["Positioning", "Group_TL", "Group_IDX"];

        public InstanceView(
            ContainerView container, string name, IHdf5Group group,
            IReadOnlyDictionary<string, Hdf5AttributeRule> attributeRules,
            IReadOnlyDictionary<string, Hdf5AttributeRule> valuesRules)
            : base($"{container.Path}/{name}", group, container.Name, attributeRules)
        {
            Container = container;
            // The instance can override container attributes (§10c-9.7.1).
            DataCodingFormat = (int?)Integer("dataCodingFormat") ?? container.DataCodingFormat;
            ValuesGroups = [.. group.GroupNames
                .Where(n => !ReservedGroups.Contains(n, StringComparer.Ordinal))
                .OrderBy(n => n.Length).ThenBy(n => n, StringComparer.Ordinal)
                .Select(n => new ValuesGroupView(n, $"{Path}/{n}", group.OpenGroup(n), container.Name, valuesRules))];
            Positioning = Child("Positioning");
            Tiling = Child("Group_TL");
            Indexes = Child("Group_IDX");
        }

        public ContainerView Container { get; }

        public int? DataCodingFormat { get; }

        /// <summary>Every child group that isn't reserved for something else, whatever its name.</summary>
        public IReadOnlyList<ValuesGroupView> ValuesGroups { get; }

        public GroupView? Positioning { get; }

        public GroupView? Tiling { get; }

        public GroupView? Indexes { get; }

        public bool HasAnyBound => S100Part10cTables.BoundingBox.Any(Has);

        public bool HasAllBounds => S100Part10cTables.BoundingBox.All(Has);

        /// <summary>An integer the instance or, failing that, its container gives.</summary>
        public long? EffectiveInteger(string attribute) => Integer(attribute) ?? Container.Integer(attribute);

        /// <summary>Text the instance or, failing that, its container gives.</summary>
        public string? EffectiveText(string attribute) => Text(attribute) ?? Container.Text(attribute);

        /// <summary>The grid of a regular grid instance, or <see langword="null"/> when it isn't one or lacks an attribute.</summary>
        public GridView? Grid => DataCodingFormat is 2 or 9
            && Number("gridOriginLongitude") is { } x && Number("gridOriginLatitude") is { } y
            && Number("gridSpacingLongitudinal") is { } dx && Number("gridSpacingLatitudinal") is { } dy
            && Integer("numPointsLongitudinal") is { } columns && Integer("numPointsLatitudinal") is { } rows
                ? new GridView(x, y, dx, dy, columns, rows)
                : null;

        /// <summary>The <c>values</c> record count or shape the instance's metadata gives a values group (Table 10c-17).</summary>
        public IReadOnlyList<ulong>? ExpectedShape(ValuesGroupView values) => DataCodingFormat switch
        {
            2 or 9 when Integer("numPointsLatitudinal") is >= 0 and var rows && Integer("numPointsLongitudinal") is >= 0 and var columns =>
                [(ulong)rows, (ulong)columns],
            1 when Integer("numberOfStations") is >= 0 and var stations => [(ulong)stations],
            3 or 5 or 6 or 7 when Integer("numberOfNodes") is >= 0 and var nodes => [(ulong)nodes],
            4 or 8 when (values.Integer("numberOfTimes") ?? Integer("numberOfTimes")) is >= 0 and var times => [(ulong)times],
            _ => null,
        };

        private GroupView? Child(string name) => Group.GroupNames.Contains(name, StringComparer.Ordinal)
            ? new GroupView($"{Path}/{name}", Group.OpenGroup(name), Container.Name, new Dictionary<string, Hdf5AttributeRule>())
            : null;
    }

    /// <summary>A regular grid's georeferencing.</summary>
    internal readonly record struct GridView(double OriginX, double OriginY, double SpacingX, double SpacingY, long Columns, long Rows)
    {
        /// <summary>Whether the spacings are usable for further checks.</summary>
        public bool HasValidSpacing => SpacingX > 0 && SpacingY > 0 && double.IsFinite(SpacingX) && double.IsFinite(SpacingY);

        public double FarX => OriginX + (SpacingX * Math.Max(0, Columns - 1));

        public double FarY => OriginY + (SpacingY * Math.Max(0, Rows - 1));
    }

    /// <summary>A values group (S-100 Part 10c §10c-9.11).</summary>
    internal sealed class ValuesGroupView(
        string name, string path, IHdf5Group group, string featureCode, IReadOnlyDictionary<string, Hdf5AttributeRule> attributeRules)
        : GroupView(path, group, featureCode, attributeRules)
    {
        public string Name { get; } = name;

        /// <summary>The type of <c>values</c>, or <see langword="null"/> when there is no such dataset.</summary>
        public Hdf5TypeInfo? ValuesType => Group.TryGetDatasetType("values");

        /// <summary>
        /// Reads each numeric component of <c>values</c>. Plain numbers have
        /// one component, named <paramref name="plainName"/>.
        /// </summary>
        public IReadOnlyDictionary<string, double[]> ReadValues(string plainName)
        {
            if (ValuesType is not { } type)
            {
                return new Dictionary<string, double[]>();
            }

            if (type.Class == Hdf5TypeClass.Compound)
            {
                var raw = Group.ReadRawCompoundDataset("values");
                return raw.Members
                    .Where(m => m.Kind != CompoundMemberKind.Other)
                    .ToDictionary(m => m.Name, m => Decode(raw, m), StringComparer.Ordinal);
            }

            return ReadPlain(type) is { } values
                ? new Dictionary<string, double[]>(StringComparer.Ordinal) { [plainName] = values }
                : new Dictionary<string, double[]>();
        }

        private double[]? ReadPlain(Hdf5TypeInfo type) => (type.Class, type.Size, type.IsSigned ?? false) switch
        {
            (Hdf5TypeClass.Float, 4, _) => Array.ConvertAll(Group.ReadDataset<float>("values"), v => (double)v),
            (Hdf5TypeClass.Float, 8, _) => Group.ReadDataset<double>("values"),
            (Hdf5TypeClass.Integer or Hdf5TypeClass.Enumeration, 1, false) => Array.ConvertAll(Group.ReadDataset<byte>("values"), v => (double)v),
            (Hdf5TypeClass.Integer or Hdf5TypeClass.Enumeration, 1, true) => Array.ConvertAll(Group.ReadDataset<sbyte>("values"), v => (double)v),
            (Hdf5TypeClass.Integer or Hdf5TypeClass.Enumeration, 2, false) => Array.ConvertAll(Group.ReadDataset<ushort>("values"), v => (double)v),
            (Hdf5TypeClass.Integer or Hdf5TypeClass.Enumeration, 2, true) => Array.ConvertAll(Group.ReadDataset<short>("values"), v => (double)v),
            (Hdf5TypeClass.Integer or Hdf5TypeClass.Enumeration, 4, false) => Array.ConvertAll(Group.ReadDataset<uint>("values"), v => (double)v),
            (Hdf5TypeClass.Integer or Hdf5TypeClass.Enumeration, 4, true) => Array.ConvertAll(Group.ReadDataset<int>("values"), v => (double)v),
            (Hdf5TypeClass.Integer, 8, true) => Array.ConvertAll(Group.ReadDataset<long>("values"), v => (double)v),
            (Hdf5TypeClass.Integer, 8, false) => Array.ConvertAll(Group.ReadDataset<ulong>("values"), v => (double)v),
            _ => null,
        };

        private static double[] Decode(RawCompoundDataset raw, CompoundMemberInfo member)
        {
            var values = new double[raw.RecordCount];
            for (int i = 0; i < values.Length; i++)
            {
                var bytes = raw.Data.AsSpan((i * raw.RecordSize) + member.Offset, member.Size);
                values[i] = member.Kind switch
                {
                    CompoundMemberKind.Float32 => BitConverter.ToSingle(bytes),
                    CompoundMemberKind.Float64 => BitConverter.ToDouble(bytes),
                    CompoundMemberKind.Int8 => (sbyte)bytes[0],
                    CompoundMemberKind.UInt8 => bytes[0],
                    CompoundMemberKind.Int16 => BitConverter.ToInt16(bytes),
                    CompoundMemberKind.UInt16 => BitConverter.ToUInt16(bytes),
                    CompoundMemberKind.Int32 => BitConverter.ToInt32(bytes),
                    CompoundMemberKind.UInt32 => BitConverter.ToUInt32(bytes),
                    CompoundMemberKind.Int64 => BitConverter.ToInt64(bytes),
                    CompoundMemberKind.UInt64 => BitConverter.ToUInt64(bytes),
                    _ => double.NaN,
                };
            }

            return values;
        }
    }
}
