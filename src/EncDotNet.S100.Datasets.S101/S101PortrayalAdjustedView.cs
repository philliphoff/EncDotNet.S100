using System.Runtime.CompilerServices;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines.Vector.Portrayal;

namespace EncDotNet.S100.Datasets.S101;

/// <summary>
/// The S-101 portrayal adjustments, as a decorator over an
/// <see cref="S101PortrayalDataView"/>: what the Lua rules read differs from
/// the encoded data in two ways (design note
/// <c>docs/design/encoding-independent-portrayal.md</c> §6, hook H3).
/// </summary>
/// <remarks>
/// <list type="bullet">
///   <item>
///     <b>Legacy feature names.</b> <see cref="GetCode"/> maps a feature class
///     name from an earlier S-101 edition to the name the catalogue in use
///     defines (<see cref="S101LegacyFeatureNames"/>), so its rule module is
///     dispatched (S-100 Part 9a §9a-13). A name the catalogue defines is
///     never changed. Information types keep their codes.
///   </item>
///   <item>
///     <b>Water level.</b> With an <see cref="S101VerticalShift"/>, a feature's
///     depth attributes, its vertical clearances and each sounding's depth are
///     read with the water level applied (S-98 Appendix D-3.1).
///   </item>
/// </list>
/// Everything else passes through to the inner view unchanged.
/// </remarks>
internal sealed class S101PortrayalAdjustedView : IPortrayalDataView
{
    private readonly S101PortrayalDataView _inner;
    private readonly FeatureCatalogue _featureCatalogue;
    private readonly S101VerticalShift? _verticalShift;

    // The portrayal code of each feature handle, filled on first read. A race
    // computes the same string twice, which is harmless.
    private readonly string?[] _featureCodes;

    /// <summary>Creates the adjusted view.</summary>
    /// <param name="inner">The view over the encoded records.</param>
    /// <param name="featureCatalogue">The feature catalogue the rules are written against.</param>
    /// <param name="verticalShift">The water level to apply, or <see langword="null"/> for charted values.</param>
    public S101PortrayalAdjustedView(S101PortrayalDataView inner, FeatureCatalogue featureCatalogue, S101VerticalShift? verticalShift)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(featureCatalogue);
        _inner = inner;
        _featureCatalogue = featureCatalogue;
        _verticalShift = verticalShift;
        _featureCodes = new string?[inner.FeatureHandles.Length];
    }

    /// <summary>The view over the encoded records.</summary>
    public S101PortrayalDataView Inner => _inner;

    /// <inheritdoc/>
    public ReadOnlySpan<int> FeatureHandles => _inner.FeatureHandles;

    /// <inheritdoc/>
    public ReadOnlySpan<int> InformationHandles => _inner.InformationHandles;

    /// <inheritdoc/>
    public bool IsFeature(int handle) => _inner.IsFeature(handle);

    /// <inheritdoc/>
    /// <remarks>A feature's code is its legacy-normalised class name; see the class remarks.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public string GetCode(int handle)
    {
        if (!_inner.IsFeature(handle))
            return _inner.GetCode(handle);

        return _featureCodes[handle] ??= S101LegacyFeatureNames.Normalize(
            _inner.GetCode(handle),
            attributeCode => _inner.GetSimpleAttribute(handle, null, attributeCode) is { Count: > 0 } values ? values[0] : null,
            code => _featureCatalogue.GetFeatureType(code) is not null);
    }

    /// <inheritdoc/>
    public string GetExternalId(int handle) => _inner.GetExternalId(handle);

    /// <inheritdoc/>
    public bool TryGetHandle(string externalId, out int handle) => _inner.TryGetHandle(externalId, out handle);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public IReadOnlyList<string> GetSimpleAttribute(int handle, string? attributePath, string attributeCode)
    {
        var values = _inner.GetSimpleAttribute(handle, attributePath, attributeCode);
        if (_verticalShift is not { } shift || values.Count == 0 || !_inner.IsFeature(handle))
            return values;

        var featureId = _inner.GetRecordId(handle);
        if (shift.ForFeature(featureId) is { } height && S101VerticalShift.DepthAttributes.Contains(attributeCode))
            return Shifted(values, height);

        // Clearance §2.5: more water, less clearance.
        if (string.Equals(attributeCode, S101VerticalShift.ClearanceValueAttribute, StringComparison.OrdinalIgnoreCase)
            && attributePath is not null
            && S101VerticalShift.InnermostComplex(attributePath) is { } complex
            && shift.ForClearance(featureId, complex) is { } aboveDatum)
        {
            return Shifted(values, -aboveDatum);
        }

        return values;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// With a water level, depth attributes and vertical clearances are
    /// visited with it applied, as <see cref="GetSimpleAttribute"/> reads them.
    /// </remarks>
    public void VisitAttributes(int handle, IPortrayalAttributeVisitor visitor)
    {
        ArgumentNullException.ThrowIfNull(visitor);
        if (_verticalShift is not { } shift || !_inner.IsFeature(handle))
        {
            _inner.VisitAttributes(handle, visitor);
            return;
        }

        _inner.VisitAttributes(handle, new ShiftingVisitor(shift, _inner.GetRecordId(handle), visitor));
    }

    /// <inheritdoc/>
    public int GetComplexAttributeCount(int handle, string? attributePath, string attributeCode) =>
        _inner.GetComplexAttributeCount(handle, attributePath, attributeCode);

    /// <inheritdoc/>
    public IReadOnlyList<PortrayalAssociation> GetAssociations(int handle) => _inner.GetAssociations(handle);

    /// <inheritdoc/>
    public IReadOnlyList<SpatialAssociation> GetSpatialAssociations(int featureHandle) => _inner.GetSpatialAssociations(featureHandle);

    /// <inheritdoc/>
    public IReadOnlyList<SpatialMask> GetMasks(int featureHandle) => _inner.GetMasks(featureHandle);

    /// <inheritdoc/>
    /// <remarks>With a water level, each sounding of a multipoint has the water level at its position added.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public SpatialRecord? GetSpatial(SpatialId id)
    {
        var record = _inner.GetSpatial(id);
        if (_verticalShift is not { } shift || record is not SpatialMultiPoint multiPoint)
            return record;

        var depths = new double[multiPoint.Z.Count];
        for (var i = 0; i < depths.Length; i++)
        {
            var depth = multiPoint.Z[i];
            var position = multiPoint.Positions[i];
            depths[i] = shift.ForSounding(position.Latitude, position.Longitude) is { } height
                ? Math.Round(depth + height, 2)
                : depth;
        }

        return new SpatialMultiPoint
        {
            Id = multiPoint.Id,
            Positions = multiPoint.Positions,
            Z = depths,
            InformationAssociations = multiPoint.InformationAssociations,
        };
    }

    /// <inheritdoc/>
    public ReadOnlySpan<int> GetFeaturesUsingSpatial(SpatialId id) => _inner.GetFeaturesUsingSpatial(id);

    // Applies the water level to the values GetSimpleAttribute would shift.
    private sealed class ShiftingVisitor(S101VerticalShift shift, uint featureId, IPortrayalAttributeVisitor inner)
        : IPortrayalAttributeVisitor
    {
        private readonly Stack<string> _complex = new();

        public void SimpleAttribute(string code, string value)
        {
            if (shift.ForFeature(featureId) is { } height && S101VerticalShift.DepthAttributes.Contains(code))
                value = S101VerticalShift.Shift(value, height);
            else if (string.Equals(code, S101VerticalShift.ClearanceValueAttribute, StringComparison.OrdinalIgnoreCase)
                && _complex.TryPeek(out var complex)
                && shift.ForClearance(featureId, complex) is { } aboveDatum)
                value = S101VerticalShift.Shift(value, -aboveDatum);

            inner.SimpleAttribute(code, value);
        }

        public void BeginComplexAttribute(string code)
        {
            _complex.Push(code);
            inner.BeginComplexAttribute(code);
        }

        public void EndComplexAttribute()
        {
            _complex.Pop();
            inner.EndComplexAttribute();
        }
    }

    private static string[] Shifted(IReadOnlyList<string> values, double height)
    {
        var shifted = new string[values.Count];
        for (var i = 0; i < shifted.Length; i++)
            shifted[i] = S101VerticalShift.Shift(values[i], height);
        return shifted;
    }
}
