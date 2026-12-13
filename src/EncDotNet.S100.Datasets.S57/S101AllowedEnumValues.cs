using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using EncDotNet.S100.Features;
using EncDotNet.S100.Specifications;

namespace EncDotNet.S100.Datasets.S57;

/// <summary>
/// Lookup of allowable enumerate values per S-101 simple attribute, derived
/// from the bundled S-101 Feature Catalogue.
/// </summary>
/// <remarks>
/// <para>
/// The IHO "S-57 to S-101 Conversion Guidance" (Edition 0.0.1, January 2021)
/// repeatedly states, against many feature classes, that "Values populated in
/// S-57 for these attributes other than the allowable values will not be
/// converted across to S-101" — pointing at S-101 DCEG clauses for the
/// per-feature allowable lists.
/// </para>
/// <para>
/// This helper enforces a strict baseline: any S-57 value mapped to an S-101
/// enumerate-typed attribute must appear in that attribute's
/// <see cref="SimpleAttribute.ListedValues"/>. The S-101 FC's listed values
/// are a superset of any per-feature DCEG drop set, so anything failing this
/// check is definitely invalid in S-101 regardless of feature class.
/// Per-feature DCEG drop sets (further restricting the allowed values for a
/// specific feature class) are out of scope here and may be layered on top
/// later.
/// </para>
/// <para>
/// Non-enumerate attributes (real, integer, text, date, …) and unknown
/// attribute codes are treated as unconstrained and pass through.
/// </para>
/// </remarks>
public sealed class S101AllowedEnumValues
{
    // Attribute code → (listed value code → label).
    private readonly FrozenDictionary<string, FrozenDictionary<string, string>> _byAttributeCode;

    private static readonly ConcurrentDictionary<string, Lazy<S101AllowedEnumValues>> BySpec =
        new(StringComparer.OrdinalIgnoreCase);

    private S101AllowedEnumValues(FrozenDictionary<string, FrozenDictionary<string, string>> byAttributeCode)
    {
        _byAttributeCode = byAttributeCode;
    }

    /// <summary>
    /// Lazily-loaded singleton built from the S-101 Feature Catalogue
    /// embedded in <see cref="Specification"/>.
    /// </summary>
    public static S101AllowedEnumValues Default => ForSpec("S-101");

    /// <summary>
    /// The allowable-value lookup built from the bundled Feature Catalogue of
    /// <paramref name="catalogueSpec"/> (e.g. <c>"S-101"</c> or <c>"S-401"</c>), loaded
    /// on first use and shared thereafter. Lets the S-57 translation check its
    /// output against whichever S-100 product it targets.
    /// </summary>
    /// <param name="catalogueSpec">The product whose bundled Feature Catalogue to use.</param>
    /// <returns>The shared lookup for that catalogue.</returns>
    /// <exception cref="InvalidOperationException">No Feature Catalogue is bundled for <paramref name="catalogueSpec"/>.</exception>
    public static S101AllowedEnumValues ForSpec(string catalogueSpec)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(catalogueSpec);
        return BySpec.GetOrAdd(catalogueSpec, static spec => new(() => Load(spec))).Value;
    }

    /// <summary>
    /// Builds an instance from a parsed S-101 <see cref="FeatureCatalogue"/>.
    /// </summary>
    public static S101AllowedEnumValues FromFeatureCatalogue(FeatureCatalogue catalogue)
    {
        ArgumentNullException.ThrowIfNull(catalogue);

        var dict = new Dictionary<string, FrozenDictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var sa in catalogue.SimpleAttributes)
        {
            if (!string.Equals(sa.ValueType, "enumeration", StringComparison.OrdinalIgnoreCase))
                continue;
            if (sa.ListedValues.Count == 0)
                continue;

            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var lv in sa.ListedValues)
            {
                if (!string.IsNullOrEmpty(lv.Code))
                    values.TryAdd(lv.Code, lv.Label);
            }
            dict[sa.Code] = values.ToFrozenDictionary(StringComparer.Ordinal);
        }

        return new S101AllowedEnumValues(dict.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Returns <c>true</c> if <paramref name="value"/> is an allowable code
    /// for the S-101 simple attribute named <paramref name="s101AttributeCode"/>.
    /// </summary>
    /// <remarks>
    /// Returns <c>true</c> for any attribute that is not enumerate-typed or
    /// is not present in the bundled FC, so non-enum attributes pass through
    /// unchanged.
    /// </remarks>
    public bool IsAllowed(string s101AttributeCode, string value)
    {
        if (string.IsNullOrEmpty(s101AttributeCode))
            return true;
        if (!_byAttributeCode.TryGetValue(s101AttributeCode, out var allowed))
            return true; // not an enumerate attribute (or unknown) → no constraint
        return allowed.ContainsKey(value);
    }

    /// <summary>
    /// Gets the catalogue label of the listed value <paramref name="value"/>
    /// of the enumerate attribute <paramref name="s101AttributeCode"/>, such as
    /// <c>Mean Sea Level</c> for <c>verticalDatum</c> 3.
    /// </summary>
    /// <param name="s101AttributeCode">The S-101 simple attribute code.</param>
    /// <param name="value">The listed value code.</param>
    /// <param name="label">The value's label, or <see langword="null"/> when it isn't listed.</param>
    /// <returns><see langword="true"/> when the attribute is enumerate-typed and lists <paramref name="value"/>.</returns>
    public bool TryGetLabel(string s101AttributeCode, string value, [NotNullWhen(true)] out string? label)
    {
        label = null;
        return !string.IsNullOrEmpty(s101AttributeCode)
            && _byAttributeCode.TryGetValue(s101AttributeCode, out var allowed)
            && allowed.TryGetValue(value, out label);
    }

    /// <summary>
    /// Returns <c>true</c> if the named S-101 attribute is enumerate-typed
    /// (i.e. carries a closed list of allowable codes).
    /// </summary>
    public bool IsEnumerated(string s101AttributeCode)
        => !string.IsNullOrEmpty(s101AttributeCode)
        && _byAttributeCode.ContainsKey(s101AttributeCode);

    private static S101AllowedEnumValues Load(string catalogueSpec)
    {
        using var stream = Specification.TryOpenFeatureCatalogue(catalogueSpec)
            ?? throw new InvalidOperationException(
                $"Bundled {catalogueSpec} Feature Catalogue not found in EncDotNet.S100.Specifications.");
        var fc = FeatureCatalogueReader.Read(stream);
        return FromFeatureCatalogue(fc);
    }
}
