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
/// </remarks>
public sealed class FeatureCatalogue : IAssociationBindingResolver
{
    private readonly ConcurrentDictionary<string, RoleBinding[]> _roleBindingsByOwner = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, FeatureType>? _featureTypeByCode;
    private Dictionary<string, InformationType>? _informationTypeByCode;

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
