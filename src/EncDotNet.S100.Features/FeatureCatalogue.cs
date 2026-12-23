using System.Collections.Concurrent;
using EncDotNet.S100.Core;
using EncDotNet.S100.Pipelines.Vector.Portrayal;

namespace EncDotNet.S100.Features;

/// <summary>
/// An S-100 Part 5 Feature Catalogue: the root of the model produced by
/// <see cref="FeatureCatalogueReader"/>. It carries the catalogue's identity and producer
/// plus every <see cref="FeatureType"/>, <see cref="InformationType"/>, attribute,
/// <see cref="Role"/> and association the product specification defines. Wrap it in a
/// <see cref="FeatureCatalogueDecoder"/> for code-to-name lookups.
/// </summary>
/// <remarks>
/// As an <see cref="IAssociationBindingResolver"/> it tells a GML portrayal data
/// view which association a role names (<see cref="ResolveAssociationCode"/>).
/// As an <see cref="ITypeInformationResolver"/> it answers the Part 13 type
/// information host functions (<see cref="GetCodes"/>,
/// <see cref="GetFeatureType"/> and the rest).
/// </remarks>
public sealed class FeatureCatalogue : IAssociationBindingResolver, ITypeInformationResolver
{
    private readonly ConcurrentDictionary<string, RoleBinding[]> _roleBindingsByOwner = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, ObjectTypeInformation?> _featureTypeInformation = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, ObjectTypeInformation?> _informationTypeInformation = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, FeatureType>? _featureTypeByCode;
    private Dictionary<string, InformationType>? _informationTypeByCode;
    private Dictionary<string, SimpleAttributeInformation>? _simpleAttributeByCode;
    private Dictionary<string, ComplexAttributeInformation>? _complexAttributeByCode;
    private IReadOnlyList<string>?[]? _codes;

    /// <summary>Title of the catalogue (<c>S100FC:name</c>).</summary>
    public required string Name { get; init; }

    /// <summary>Subject domain the catalogue covers (<c>S100FC:scope</c>), or <see langword="null"/> when absent.</summary>
    public string? Scope { get; init; }

    /// <summary>Intended use of the catalogue (<c>S100FC:fieldOfApplication</c>), e.g. <c>"Marine Navigation"</c>; <see langword="null"/> when absent.</summary>
    public string? FieldOfApplication { get; init; }

    /// <summary>
    /// The product specification this Feature Catalogue targets, as declared
    /// in <c>&lt;S100FC:productId&gt;</c> (e.g. "S-101"). May be <c>null</c>
    /// when the source XML omits the element (some legacy bundled catalogues
    /// such as S-421 do not declare it).
    /// </summary>
    public string? ProductId { get; init; }

    /// <summary>Catalogue version as written in <c>S100FC:versionNumber</c>, e.g. <c>"2.0.0"</c>.</summary>
    public required string VersionNumber { get; init; }

    /// <summary>
    /// Publication date of this version, verbatim from <c>S100FC:versionDate</c> (normally
    /// <c>yyyy-MM-dd</c>); not parsed. Empty when the element is absent.
    /// </summary>
    public required string VersionDate { get; init; }

    /// <summary>
    /// The Feature Catalogue identity tuple <c>(ProductId, VersionNumber)</c>
    /// projected into a strongly-typed <see cref="Core.CatalogueRef"/>, or
    /// <c>null</c> when either field is missing or unparseable. This is the
    /// preferred way to identify a catalogue instance for caching and
    /// compatibility checks (S-100 Edition 5.2.1 Part 2 §6).
    /// </summary>
    public CatalogueRef? CatalogueRef { get; init; }

    /// <summary>Organisation responsible for the catalogue (<c>S100FC:producer</c>), or <see langword="null"/> when absent.</summary>
    public Producer? Producer { get; init; }

    /// <summary>Security classification of the catalogue (<c>S100FC:classification</c>), or <see langword="null"/> when absent.</summary>
    public string? Classification { get; init; }

    /// <summary>Simple attributes (<c>S100_FC_SimpleAttributes</c>), in catalogue order; empty when the section is absent.</summary>
    public IReadOnlyList<SimpleAttribute> SimpleAttributes { get; init; } = [];

    /// <summary>Complex attributes (<c>S100_FC_ComplexAttributes</c>), in catalogue order; empty when the section is absent.</summary>
    public IReadOnlyList<ComplexAttribute> ComplexAttributes { get; init; } = [];

    /// <summary>Association roles (<c>S100_FC_Roles</c>), in catalogue order; empty when the section is absent.</summary>
    public IReadOnlyList<Role> Roles { get; init; } = [];

    /// <summary>Information associations (<c>S100_FC_InformationAssociations</c>), in catalogue order; empty when the section is absent.</summary>
    public IReadOnlyList<InformationAssociation> InformationAssociations { get; init; } = [];

    /// <summary>Feature associations (<c>S100_FC_FeatureAssociations</c>), in catalogue order; empty when the section is absent.</summary>
    public IReadOnlyList<FeatureAssociation> FeatureAssociations { get; init; } = [];

    /// <summary>Information types (<c>S100_FC_InformationTypes</c>), in catalogue order; empty when the section is absent.</summary>
    public IReadOnlyList<InformationType> InformationTypes { get; init; } = [];

    /// <summary>Feature types (<c>S100_FC_FeatureTypes</c>), in catalogue order; empty when the section is absent.</summary>
    public IReadOnlyList<FeatureType> FeatureTypes { get; init; } = [];

    /// <summary>
    /// Resolves the association a role names on an instance of
    /// <paramref name="ownerTypeCode"/> that points at an instance of
    /// <paramref name="targetTypeCode"/>, for encodings that record only the
    /// role (S-100 Part 10b §10b-11.4.1).
    /// </summary>
    /// <remarks>
    /// The first of these that applies:
    /// <list type="number">
    /// <item><description>A feature or information binding of the owner type
    /// or one of its supertypes (S-100 Part 5 <c>featureBinding</c> and
    /// <c>informationBinding</c>) with the role and a target type list that
    /// names <paramref name="targetTypeCode"/>.</description></item>
    /// <item><description>The first such binding with the role, whatever its
    /// targets.</description></item>
    /// <item><description>The first association definition that lists the
    /// role (S-100 Part 5 <c>S100_FC_FeatureAssociation</c> and
    /// <c>S100_FC_InformationAssociation</c>), information associations first
    /// when the target is an information type. This covers roles on spatial
    /// objects, such as <c>theQualityInformation</c>, which no type
    /// binds.</description></item>
    /// </list>
    /// Codes compare case-insensitively, as the Lua host functions match
    /// them. Results per owner type are cached; the method is safe for
    /// concurrent callers.
    /// </remarks>
    /// <param name="ownerTypeCode">
    /// The feature or information type code of the instance that carries the
    /// role, or <c>null</c> for a role on a spatial object.
    /// </param>
    /// <param name="roleCode">The role code.</param>
    /// <param name="targetTypeCode">The target's type code, or <c>null</c> when unknown.</param>
    /// <returns>The association code, or <c>null</c> when the catalogue doesn't know the role.</returns>
    public string? ResolveAssociationCode(string? ownerTypeCode, string roleCode, string? targetTypeCode)
    {
        ArgumentNullException.ThrowIfNull(roleCode);

        if (!string.IsNullOrEmpty(ownerTypeCode))
        {
            string? firstForRole = null;
            if (!_roleBindingsByOwner.TryGetValue(ownerTypeCode, out var bindings))
                bindings = _roleBindingsByOwner.GetOrAdd(ownerTypeCode, CollectRoleBindings(ownerTypeCode));
            foreach (var binding in bindings)
            {
                if (!string.Equals(binding.Role, roleCode, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (targetTypeCode is not null
                    && binding.Targets.Contains(targetTypeCode, StringComparer.OrdinalIgnoreCase))
                {
                    return binding.Association;
                }

                firstForRole ??= binding.Association;
            }

            if (firstForRole is not null)
                return firstForRole;
        }

        var targetIsInformation = targetTypeCode is not null && InformationTypeLookup().ContainsKey(targetTypeCode);
        return targetIsInformation
            ? FindAssociation(InformationAssociations, roleCode) ?? FindAssociation(FeatureAssociations, roleCode)
            : FindAssociation(FeatureAssociations, roleCode) ?? FindAssociation(InformationAssociations, roleCode);
    }

    /// <inheritdoc/>
    /// <remarks>Codes compare case-insensitively, as for <see cref="ResolveAssociationCode"/>.</remarks>
    public bool? IsAssociationBound(string ownerTypeCode, string roleCode, string associationCode, string? targetTypeCode)
    {
        ArgumentNullException.ThrowIfNull(ownerTypeCode);
        ArgumentNullException.ThrowIfNull(roleCode);
        ArgumentNullException.ThrowIfNull(associationCode);

        if (!FeatureTypeLookup().ContainsKey(ownerTypeCode) && !InformationTypeLookup().ContainsKey(ownerTypeCode))
            return null;

        var bindings = _roleBindingsByOwner.GetOrAdd(ownerTypeCode, CollectRoleBindings);
        var targets = targetTypeCode is null ? null : WithSupertypes(targetTypeCode);
        return bindings.Any(b =>
            string.Equals(b.Role, roleCode, StringComparison.OrdinalIgnoreCase)
            && string.Equals(b.Association, associationCode, StringComparison.OrdinalIgnoreCase)
            && (targets is null || b.Targets.Any(targets.Contains)));
    }

    private HashSet<string> WithSupertypes(string typeCode)
    {
        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var code = typeCode;
        while (code is not null && codes.Add(code))
        {
            code = FeatureTypeLookup().TryGetValue(code, out var featureType) ? featureType.SuperType
                : InformationTypeLookup().TryGetValue(code, out var informationType) ? informationType.SuperType
                : null;
        }

        return codes;
    }

    /// <summary>
    /// The codes of every item of <paramref name="kind"/>, in catalogue order
    /// (S-100 Part 13 §13-8.2.2, for example <c>HostGetFeatureTypeCodes</c>).
    /// </summary>
    /// <param name="kind">The kind of item.</param>
    public IReadOnlyList<string> GetCodes(CatalogueItemKind kind)
    {
        var codes = _codes ?? LazyInitializer.EnsureInitialized(ref _codes, () => new IReadOnlyList<string>?[7]);
        var index = (int)kind;
        if ((uint)index >= (uint)codes.Length)
            throw new ArgumentOutOfRangeException(nameof(kind), kind, null);

        return Volatile.Read(ref codes[index]) ?? (codes[index] = kind switch
        {
            CatalogueItemKind.FeatureType => [.. FeatureTypes.Select(t => t.Code)],
            CatalogueItemKind.InformationType => [.. InformationTypes.Select(t => t.Code)],
            CatalogueItemKind.SimpleAttribute => [.. SimpleAttributes.Select(a => a.Code)],
            CatalogueItemKind.ComplexAttribute => [.. ComplexAttributes.Select(a => a.Code)],
            CatalogueItemKind.Role => [.. Roles.Select(r => r.Code)],
            CatalogueItemKind.InformationAssociation => [.. InformationAssociations.Select(a => a.Code)],
            _ => [.. FeatureAssociations.Select(a => a.Code)],
        });
    }

    /// <summary>
    /// The feature type <paramref name="code"/> with the attribute bindings it
    /// declares and inherits (S-100 Part 5 §5-4.2.1 and §5-4.2.3; Part 13
    /// §13-8.2.2 <c>HostGetFeatureTypeInfo</c>), or <c>null</c> when the
    /// catalogue doesn't define it.
    /// </summary>
    /// <param name="code">The feature type code, compared case-insensitively.</param>
    public ObjectTypeInformation? GetFeatureType(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        return _featureTypeInformation.GetOrAdd(code, static (key, catalogue) =>
            catalogue.FeatureTypeLookup().TryGetValue(key, out var type)
                ? new ObjectTypeInformation
                {
                    Code = type.Code,
                    Name = type.Name,
                    IsAbstract = type.IsAbstract,
                    AttributeBindings = catalogue.InheritedBindings(type.AttributeBindings, type.SuperType, isFeature: true),
                }
                : null,
            this);
    }

    /// <summary>
    /// The information type <paramref name="code"/> with the attribute
    /// bindings it declares and inherits (S-100 Part 5 §5-4.2.1 and §5-4.2.2;
    /// Part 13 §13-8.2.2 <c>HostGetInformationTypeInfo</c>), or <c>null</c>
    /// when the catalogue doesn't define it.
    /// </summary>
    /// <param name="code">The information type code, compared case-insensitively.</param>
    public ObjectTypeInformation? GetInformationType(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        return _informationTypeInformation.GetOrAdd(code, static (key, catalogue) =>
            catalogue.InformationTypeLookup().TryGetValue(key, out var type)
                ? new ObjectTypeInformation
                {
                    Code = type.Code,
                    Name = type.Name,
                    IsAbstract = type.IsAbstract,
                    AttributeBindings = catalogue.InheritedBindings(type.AttributeBindings, type.SuperType, isFeature: false),
                }
                : null,
            this);
    }

    /// <summary>
    /// The simple attribute <paramref name="code"/> (S-100 Part 5 §5-4.2.6;
    /// Part 13 §13-8.2.2 <c>HostGetSimpleAttributeTypeInfo</c>), or
    /// <c>null</c> when the catalogue doesn't define it.
    /// </summary>
    /// <param name="code">The attribute code, compared case-insensitively.</param>
    public SimpleAttributeInformation? GetSimpleAttribute(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        var lookup = _simpleAttributeByCode ?? LazyInitializer.EnsureInitialized(ref _simpleAttributeByCode, () => SimpleAttributes
            .GroupBy(a => a.Code, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => new SimpleAttributeInformation
                {
                    Code = g.First().Code,
                    Name = g.First().Name,
                    ValueType = g.First().ValueType,
                    ListedValues = [.. g.First().ListedValues.Select(v => new ListedValueInformation(v.Label, v.Code))],
                },
                StringComparer.OrdinalIgnoreCase));
        return lookup.GetValueOrDefault(code);
    }

    /// <summary>
    /// The complex attribute <paramref name="code"/> (S-100 Part 5 §5-4.2.8;
    /// Part 13 §13-8.2.2 <c>HostGetComplexAttributeTypeInfo</c>), or
    /// <c>null</c> when the catalogue doesn't define it.
    /// </summary>
    /// <param name="code">The attribute code, compared case-insensitively.</param>
    public ComplexAttributeInformation? GetComplexAttribute(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        var lookup = _complexAttributeByCode ?? LazyInitializer.EnsureInitialized(ref _complexAttributeByCode, () => ComplexAttributes
            .GroupBy(a => a.Code, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => new ComplexAttributeInformation
                {
                    Code = g.First().Code,
                    Name = g.First().Name,
                    SubAttributeBindings =
                    [
                        .. g.First().SubAttributeBindings.Select(b => new AttributeBindingInformation(
                            b.AttributeRef, b.Multiplicity.Lower, b.Multiplicity.Upper, b.Sequential)),
                    ],
                },
                StringComparer.OrdinalIgnoreCase));
        return lookup.GetValueOrDefault(code);
    }

    // The type's own bindings, then those of each supertype not already bound,
    // nearest first; a cyclic supertype chain stops at the first repeat.
    private AttributeBindingInformation[] InheritedBindings(
        IReadOnlyList<AttributeBinding> own, string? superType, bool isFeature)
    {
        var bindings = new List<AttributeBindingInformation>(own.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Add(own);

        var types = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var code = superType;
        while (code is not null && types.Add(code))
        {
            if (isFeature && FeatureTypeLookup().TryGetValue(code, out var featureType))
            {
                Add(featureType.AttributeBindings);
                code = featureType.SuperType;
            }
            else if (!isFeature && InformationTypeLookup().TryGetValue(code, out var informationType))
            {
                Add(informationType.AttributeBindings);
                code = informationType.SuperType;
            }
            else
            {
                break;
            }
        }

        return [.. bindings];

        void Add(IReadOnlyList<AttributeBinding> declared)
        {
            foreach (var binding in declared)
            {
                if (seen.Add(binding.AttributeRef))
                {
                    bindings.Add(new AttributeBindingInformation(
                        binding.AttributeRef, binding.Multiplicity.Lower, binding.Multiplicity.Upper, binding.Sequential));
                }
            }
        }
    }

    private static string? FindAssociation(IReadOnlyList<InformationAssociation> associations, string roleCode)
    {
        foreach (var association in associations)
        {
            if (association.RoleRefs.Contains(roleCode, StringComparer.OrdinalIgnoreCase))
                return association.Code;
        }

        return null;
    }

    private static string? FindAssociation(IReadOnlyList<FeatureAssociation> associations, string roleCode)
    {
        foreach (var association in associations)
        {
            if (association.RoleRefs.Contains(roleCode, StringComparer.OrdinalIgnoreCase))
                return association.Code;
        }

        return null;
    }

    // The bindings of a type and its supertypes, nearest first; a cyclic
    // supertype chain stops at the first repeat.
    private RoleBinding[] CollectRoleBindings(string ownerTypeCode)
    {
        var bindings = new List<RoleBinding>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var code = ownerTypeCode;
        while (code is not null && seen.Add(code))
        {
            if (FeatureTypeLookup().TryGetValue(code, out var featureType))
            {
                foreach (var binding in featureType.FeatureBindings)
                    bindings.Add(new RoleBinding(binding.RoleRef, binding.AssociationRef, Targets(binding.FeatureTypeRefs, binding.FeatureTypeRef)));
                foreach (var binding in featureType.InformationBindings)
                    bindings.Add(new RoleBinding(binding.RoleRef, binding.AssociationRef, Targets(binding.InformationTypeRefs, binding.InformationTypeRef)));
                code = featureType.SuperType;
            }
            else if (InformationTypeLookup().TryGetValue(code, out var informationType))
            {
                foreach (var binding in informationType.InformationBindings)
                    bindings.Add(new RoleBinding(binding.RoleRef, binding.AssociationRef, Targets(binding.InformationTypeRefs, binding.InformationTypeRef)));
                code = informationType.SuperType;
            }
            else
            {
                break;
            }
        }

        return [.. bindings];

        static IReadOnlyList<string> Targets(IReadOnlyList<string> refs, string first) =>
            refs.Count > 0 ? refs : [first];
    }

    private Dictionary<string, FeatureType> FeatureTypeLookup() =>
        _featureTypeByCode ?? LazyInitializer.EnsureInitialized(ref _featureTypeByCode, () => FeatureTypes
            .GroupBy(t => t.Code, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase));

    private Dictionary<string, InformationType> InformationTypeLookup() =>
        _informationTypeByCode ?? LazyInitializer.EnsureInitialized(ref _informationTypeByCode, () => InformationTypes
            .GroupBy(t => t.Code, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase));

    private readonly record struct RoleBinding(string Role, string Association, IReadOnlyList<string> Targets);
}
