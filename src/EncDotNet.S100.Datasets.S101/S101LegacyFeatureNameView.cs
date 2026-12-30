using System.Runtime.CompilerServices;
using EncDotNet.S100.Pipelines.Vector.Portrayal;

namespace EncDotNet.S100.Datasets.S101;

/// <summary>
/// A decorator over a dataset's <see cref="IPortrayalDataView"/> that reads a
/// feature class name from an earlier S-101 edition as the name the feature
/// catalogue in use defines (<see cref="S101LegacyFeatureNames"/>), so the
/// Lua dispatcher finds its rule module (S-100 Part 9a §9a-13). The
/// <see cref="S101PortrayalWorkarounds.LegacyFeatureNames"/> workaround (design
/// note §6, hook H3).
/// </summary>
/// <remarks>
/// <para>
/// A name the catalogue defines is never changed, and information types keep
/// their codes.
/// </para>
/// <para>
/// S-101 FC 2.1.0 also binds <c>orientationValue</c> directly on
/// <c>TidalStreamFloodEbb</c>, <c>CurrentNonGravitational</c> and
/// <c>tidalStreamValue</c>, where earlier editions nest it in
/// <c>orientation</c>. Where a rule finds none, the nested one is read, so the
/// 2.1.0 rules still draw an earlier cell's stream arrows.
/// </para>
/// <para>Everything else passes through to the inner view.</para>
/// </remarks>
internal sealed class S101LegacyFeatureNameView : IPortrayalDataView
{
    private readonly IPortrayalDataView _inner;
    private readonly ITypeInformationResolver _featureCatalogue;

    // The portrayal code of each feature handle, filled on first read. A race
    // computes the same string twice, which is harmless.
    private readonly string?[] _featureCodes;

    /// <summary>Creates the view.</summary>
    /// <param name="inner">The dataset's view.</param>
    /// <param name="featureCatalogue">The feature catalogue the rules are written against.</param>
    public S101LegacyFeatureNameView(IPortrayalDataView inner, ITypeInformationResolver featureCatalogue)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(featureCatalogue);
        _inner = inner;
        _featureCatalogue = featureCatalogue;
        var size = 0;
        foreach (var handle in inner.FeatureHandles)
            size = Math.Max(size, handle + 1);
        _featureCodes = new string?[size];
    }

    /// <summary>The decorated view.</summary>
    public IPortrayalDataView Inner => _inner;

    /// <inheritdoc/>
    public ReadOnlySpan<int> FeatureHandles => _inner.FeatureHandles;

    /// <inheritdoc/>
    public ReadOnlySpan<int> InformationHandles => _inner.InformationHandles;

    /// <inheritdoc/>
    public bool IsFeature(int handle) => _inner.IsFeature(handle);

    /// <inheritdoc/>
    /// <remarks>A feature's code is its legacy-normalised class name.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public string GetCode(int handle)
    {
        if (!_inner.IsFeature(handle) || (uint)handle >= (uint)_featureCodes.Length)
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
    /// <remarks>Reads an <c>orientationValue</c> nested in <c>orientation</c> where there's none beside it.</remarks>
    public IReadOnlyList<string> GetSimpleAttribute(int handle, string? attributePath, string attributeCode)
    {
        var values = _inner.GetSimpleAttribute(handle, attributePath, attributeCode);
        return values.Count == 0 && attributeCode == "orientationValue"
            ? _inner.GetSimpleAttribute(handle, string.IsNullOrEmpty(attributePath) ? "orientation:1" : attributePath + ";orientation:1", attributeCode)
            : values;
    }

    /// <inheritdoc/>
    public void VisitAttributes(int handle, IPortrayalAttributeVisitor visitor) => _inner.VisitAttributes(handle, visitor);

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
    public SpatialRecord? GetSpatial(SpatialId id) => _inner.GetSpatial(id);

    /// <inheritdoc/>
    public ReadOnlySpan<int> GetFeaturesUsingSpatial(SpatialId id) => _inner.GetFeaturesUsingSpatial(id);
}
