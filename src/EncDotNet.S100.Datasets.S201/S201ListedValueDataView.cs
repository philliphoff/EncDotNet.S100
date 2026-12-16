using EncDotNet.S100.Pipelines.Vector.Portrayal;

namespace EncDotNet.S100.Datasets.S201;

/// <summary>
/// A data-view decorator that presents S-201 listed values as the numeric
/// codes the IALA portrayal catalogue compares against, whichever engine runs
/// it (encoding-independent portrayal design note §6, hook H3).
/// </summary>
/// <remarks>
/// <para>
/// <b>The defect.</b> Real S-201 producers encode listed values as their
/// labels (<c>Starboard-Hand Lateral Mark</c>), while the upstream
/// <c>main_PaperChart.xsl</c> predicates match the Feature Catalogue's
/// numeric codes (<c>categoryOfLateralMark=2</c>; S-201 Edition 2.0.0 Annex C2,
/// S-100 Part 10b §10b-8.2.4). Every simple value is passed through
/// <see cref="S201ListedValueIndex.Normalize"/>: a label the bundled FC lists
/// for that attribute becomes its code, and anything else passes through, so a
/// dataset that already encodes codes is unchanged.
/// </para>
/// <para>
/// <b>Defaults.</b> A buoy or beacon that carries only its category gets the
/// <c>buoyShape</c> and <c>colour</c> IALA-A conventions imply when it has
/// none, so the catalogue picks a specific symbol rather than the generic
/// <c>BOYGEN03</c>. They follow the feature's other top-level attributes.
/// </para>
/// <para>
/// The decorator is registered on the S-201 portrayal profile. The
/// portrayal-workaround registry (#2087) will take it over as a named H3
/// workaround.
/// </para>
/// </remarks>
public sealed class S201ListedValueDataView : IPortrayalDataView
{
    private readonly IPortrayalDataView _inner;

    /// <summary>Wraps <paramref name="inner"/>.</summary>
    /// <param name="inner">The S-201 dataset's view.</param>
    public S201ListedValueDataView(IPortrayalDataView inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        _inner = inner;
    }

    /// <inheritdoc/>
    public ReadOnlySpan<int> FeatureHandles => _inner.FeatureHandles;

    /// <inheritdoc/>
    public ReadOnlySpan<int> InformationHandles => _inner.InformationHandles;

    /// <inheritdoc/>
    public bool IsFeature(int handle) => _inner.IsFeature(handle);

    /// <inheritdoc/>
    public string GetCode(int handle) => _inner.GetCode(handle);

    /// <inheritdoc/>
    public string GetExternalId(int handle) => _inner.GetExternalId(handle);

    /// <inheritdoc/>
    public bool TryGetHandle(string externalId, out int handle) => _inner.TryGetHandle(externalId, out handle);

    /// <inheritdoc/>
    public IReadOnlyList<string> GetSimpleAttribute(int handle, string? attributePath, string attributeCode)
    {
        var values = _inner.GetSimpleAttribute(handle, attributePath, attributeCode);
        if (values.Count == 0)
        {
            if (string.IsNullOrEmpty(attributePath) && _inner.IsFeature(handle))
            {
                foreach (var (code, value) in Defaults(handle))
                {
                    if (code == attributeCode)
                        return [value];
                }
            }

            return values;
        }

        string[]? normalized = null;
        for (var i = 0; i < values.Count; i++)
        {
            var value = S201ListedValueIndex.Normalize(attributeCode, values[i]);
            if (normalized is null && !ReferenceEquals(value, values[i]))
            {
                normalized = new string[values.Count];
                for (var j = 0; j < i; j++)
                    normalized[j] = values[j];
            }

            if (normalized is not null)
                normalized[i] = value;
        }

        return normalized ?? values;
    }

    /// <inheritdoc/>
    public int GetComplexAttributeCount(int handle, string? attributePath, string attributeCode) =>
        _inner.GetComplexAttributeCount(handle, attributePath, attributeCode);

    /// <inheritdoc/>
    public void VisitAttributes(int handle, IPortrayalAttributeVisitor visitor)
    {
        ArgumentNullException.ThrowIfNull(visitor);
        if (!_inner.IsFeature(handle))
        {
            _inner.VisitAttributes(handle, new Normalizing(visitor, null));
            return;
        }

        var present = new HashSet<string>(StringComparer.Ordinal);
        _inner.VisitAttributes(handle, new Normalizing(visitor, present));
        foreach (var (code, value) in Defaults(handle))
        {
            if (present.Add(code))
                visitor.SimpleAttribute(code, value);
        }
    }

    /// <inheritdoc/>
    public IReadOnlyList<PortrayalAssociation> GetAssociations(int handle) => _inner.GetAssociations(handle);

    /// <inheritdoc/>
    public IReadOnlyList<SpatialAssociation> GetSpatialAssociations(int featureHandle) => _inner.GetSpatialAssociations(featureHandle);

    /// <inheritdoc/>
    public IReadOnlyList<SpatialMask> GetMasks(int featureHandle) => _inner.GetMasks(featureHandle);

    /// <inheritdoc/>
    public SpatialRecord? GetSpatial(SpatialId id) => _inner.GetSpatial(id);

    /// <inheritdoc/>
    public ReadOnlySpan<int> GetFeaturesUsingSpatial(SpatialId id) => _inner.GetFeaturesUsingSpatial(id);

    // The defaults for a feature that lacks them; a default is used only when
    // the feature has no value of its own for that attribute.
    private (string Code, string Value)[] Defaults(int handle)
    {
        var featureType = _inner.GetCode(handle);
        string? Category()
        {
            var values = _inner.GetSimpleAttribute(handle, null, "categoryOfLateralMark");
            return values.Count > 0 ? S201ListedValueIndex.Normalize("categoryOfLateralMark", values[0]) : null;
        }

        var defaults = DefaultsFor(featureType, featureType is "LateralBuoy" or "LateralBeacon" ? Category() : null);
        if (defaults.Length == 0)
            return defaults;

        var missing = new List<(string, string)>(defaults.Length);
        foreach (var (code, value) in defaults)
        {
            if (_inner.GetSimpleAttribute(handle, null, code).Count == 0)
                missing.Add((code, value));
        }

        return [.. missing];
    }

    /// <summary>
    /// The <c>buoyShape</c> and <c>colour</c> codes IALA-A conventions give a
    /// mark of <paramref name="featureType"/> (and lateral category), in the
    /// order they are added. Codes are the S-201 Edition 2.0.0 Feature
    /// Catalogue's listed values (<c>buoyShape</c>: 1 conical, 2 can,
    /// 3 spherical, 4 pillar; <c>colour</c>: 2 black, 3 red, 4 green, 6 yellow).
    /// </summary>
    /// <param name="featureType">The feature type code.</param>
    /// <param name="lateralCategory">The <c>categoryOfLateralMark</c> code, for lateral marks.</param>
    internal static (string Code, string Value)[] DefaultsFor(string featureType, string? lateralCategory) => featureType switch
    {
        "LateralBuoy" => lateralCategory switch
        {
            "1" => [("buoyShape", "2"), ("colour", "3")], // Port-hand: can, red.
            "2" => [("buoyShape", "1"), ("colour", "4")], // Starboard-hand: conical, green.
            "3" => [("buoyShape", "2"), ("colour", "3")], // Preferred channel to starboard: can, red with green band.
            "4" => [("buoyShape", "1"), ("colour", "4")], // Preferred channel to port: conical, green with red band.
            _ => [],
        },
        "LateralBeacon" => lateralCategory switch
        {
            "1" or "3" => [("colour", "3")],
            "2" or "4" => [("colour", "4")],
            _ => [],
        },
        "CardinalBuoy" => [("buoyShape", "4"), ("colour", "2")], // Pillar, black (band sequence varies).
        "IsolatedDangerBuoy" => [("buoyShape", "4"), ("colour", "2")], // Pillar, black with red bands.
        "SafeWaterBuoy" => [("buoyShape", "3"), ("colour", "3")], // Spherical, red with white stripes.
        "SpecialPurposeGeneralBuoy" or "InstallationBuoy" => [("buoyShape", "4"), ("colour", "6")], // Pillar, yellow.
        _ => [],
    };

    // Normalizes simple values and records the top-level codes that carry one.
    private sealed class Normalizing(IPortrayalAttributeVisitor inner, HashSet<string>? present) : IPortrayalAttributeVisitor
    {
        private int _depth;

        public void SimpleAttribute(string code, string value)
        {
            if (_depth == 0)
                present?.Add(code);
            inner.SimpleAttribute(code, S201ListedValueIndex.Normalize(code, value));
        }

        public void BeginComplexAttribute(string code)
        {
            _depth++;
            inner.BeginComplexAttribute(code);
        }

        public void EndComplexAttribute()
        {
            _depth--;
            inner.EndComplexAttribute();
        }
    }
}
