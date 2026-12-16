using System.Runtime.CompilerServices;
using EncDotNet.S100.Pipelines.Vector.Portrayal;

namespace EncDotNet.S100.Datasets.S101;

/// <summary>
/// The water-level adjustment of what the S-101 Lua rules read, as a
/// decorator over an <see cref="S101PortrayalDataView"/>: a feature's depth
/// attributes, its vertical clearances and each sounding's depth are read
/// with the <see cref="S101VerticalShift"/> applied (S-98 Appendix D-3.1).
/// A feature, not a workaround; it uses the same data-view seam (design note
/// <c>docs/design/encoding-independent-portrayal.md</c> §6, hook H3).
/// </summary>
/// <remarks>Everything else passes through to the inner view unchanged.</remarks>
internal sealed class S101WaterLevelView : IPortrayalDataView
{
    private readonly S101PortrayalDataView _inner;
    private readonly S101VerticalShift _verticalShift;

    /// <summary>Creates the view.</summary>
    /// <param name="inner">The view over the encoded records.</param>
    /// <param name="verticalShift">The water level to apply.</param>
    public S101WaterLevelView(S101PortrayalDataView inner, S101VerticalShift verticalShift)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(verticalShift);
        _inner = inner;
        _verticalShift = verticalShift;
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
    public string GetCode(int handle) => _inner.GetCode(handle);

    /// <inheritdoc/>
    public string GetExternalId(int handle) => _inner.GetExternalId(handle);

    /// <inheritdoc/>
    public bool TryGetHandle(string externalId, out int handle) => _inner.TryGetHandle(externalId, out handle);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public IReadOnlyList<string> GetSimpleAttribute(int handle, string? attributePath, string attributeCode)
    {
        var values = _inner.GetSimpleAttribute(handle, attributePath, attributeCode);
        if (values.Count == 0 || !_inner.IsFeature(handle))
            return values;

        var shift = _verticalShift;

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
    /// Depth attributes and vertical clearances are visited with the water
    /// level applied, as <see cref="GetSimpleAttribute"/> reads them.
    /// </remarks>
    public void VisitAttributes(int handle, IPortrayalAttributeVisitor visitor)
    {
        ArgumentNullException.ThrowIfNull(visitor);
        if (!_inner.IsFeature(handle))
        {
            _inner.VisitAttributes(handle, visitor);
            return;
        }

        _inner.VisitAttributes(handle, new ShiftingVisitor(_verticalShift, _inner.GetRecordId(handle), visitor));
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
    /// <remarks>Each sounding of a multipoint has the water level at its position added.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public SpatialRecord? GetSpatial(SpatialId id)
    {
        var record = _inner.GetSpatial(id);
        if (record is not SpatialMultiPoint multiPoint)
            return record;

        var shift = _verticalShift;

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
